namespace Release.Application.Strategies;

public sealed class ContractDiffPipeline
{
    private readonly Dictionary<DifferKind, IContractDiffer> _differsByKind;
    private readonly IGitObjectReader _reader;

    internal ContractDiffPipeline(IEnumerable<IContractDiffer> differs, IGitObjectReader reader)
    {
        _reader = reader;
        _differsByKind = differs.ToDictionary(differ => differ.Kind);
        if (_differsByKind.Keys.Any(kind => !Enum.IsDefined(kind)))
        {
            throw new ArgumentException("Unknown contract differ registration.", nameof(differs));
        }
    }

    public static ContractDiffPipeline CreateComplete(IEnumerable<IContractDiffer> differs, IGitObjectReader reader)
    {
        ContractDiffPipeline pipeline = new(differs, reader);
        if (pipeline._differsByKind.Count != Enum.GetValues<DifferKind>().Length)
        {
            throw new ArgumentException("Register exactly one strategy for each contract differ kind.", nameof(differs));
        }

        return pipeline;
    }

    public async Task<OperationResult<ContractDiffDocument>> RunAsync(
        string repositoryRoot,
        ContractsConfig contractsConfig,
        GitOid? baseCommitOid,
        GitOid headCommitOid,
        ComparisonOrigin origin,
        string? toolchainCacheDirectory = null,
        ToolPins? pins = null,
        CancellationToken cancellationToken = default)
    {
        if (origin != ComparisonOrigin.InitialRelease && baseCommitOid is null)
        {
            return OperationResult.Fail<ContractDiffDocument>(
                DiagnosticCodes.ReleaseBaselineMissing,
                "Base commit OID is required unless --initial-release is explicitly enabled.");
        }

        GitOid[] endpoints = baseCommitOid is { } baseline ? [baseline, headCommitOid] : [headCommitOid];
        foreach (GitOid endpoint in endpoints.Distinct())
        {
            OperationResult commit = await _reader.RequireCommitAsync(repositoryRoot, endpoint, cancellationToken);
            if (!commit.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(commit);
            }
        }

        Dictionary<string, ComparisonCoverage> coverage = Enum.GetValues<ContractDiffFamily>()
            .Select(ContractDiffVocabulary.FamilyName)
            .ToDictionary(family => family, family => new ComparisonCoverage(family, "disabled", 0), StringComparer.Ordinal);
        List<ContractDiffEntry> allEntries = [];

        foreach (ContractDifferConfig differConfig in contractsConfig.Differs)
        {
            if (!_differsByKind.TryGetValue(differConfig.Kind, out IContractDiffer? differ))
            {
                return OperationResult.Fail<ContractDiffDocument>(
                    DiagnosticCodes.ConfigDifferInvalid,
                    $"Configured contract differ '{differConfig.Kind}' is not registered.");
            }

            var targets = differConfig.Kind == DifferKind.EfMigrations
                ? await MigrationSelection.DiscoverAsync(_reader, repositoryRoot, differConfig, baseCommitOid, headCommitOid, cancellationToken)
                : await SelectFilesAsync(repositoryRoot, differConfig, endpoints, cancellationToken);
            if (!targets.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(targets);
            }

            string family = ContractDiffVocabulary.FamilyName(differConfig.Family);
            if (baseCommitOid is null)
            {
                coverage[family] = new ComparisonCoverage(family, "no-baseline", 0);
                continue;
            }

            ContractDiffRequest request = new(
                repositoryRoot,
                baseCommitOid,
                headCommitOid,
                origin == ComparisonOrigin.InitialRelease,
                targets.Value!,
                toolchainCacheDirectory,
                pins);

            OperationResult<IReadOnlyList<ContractDiffEntry>> diffResult = await differ.DiffAsync(request, cancellationToken);
            if (!diffResult.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(diffResult);
            }

            coverage[family] = new ComparisonCoverage(family, "compared", request.Targets.Count);
            allEntries.AddRange(diffResult.Value!);
        }

        IReadOnlyList<ContractDiffEntry> sorted = ContractDiffVocabulary.SortDeterministically(allEntries);
        return OperationResult.Ok<ContractDiffDocument>(new ContractDiffDocument(
            SchemaVersion: 1,
            BaselineStatus: origin switch
            {
                ComparisonOrigin.InitialRelease => "initial-release",
                ComparisonOrigin.ExplicitOids => "explicit-oids",
                ComparisonOrigin.ResolvedTag => "tag-anchored",
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            },
            BaseCommitOid: baseCommitOid?.Value,
            HeadCommitOid: headCommitOid.Value,
            Coverage: coverage.Values.OrderBy(item => item.Family, StringComparer.Ordinal).ToArray(),
            HasBreakingChanges: ContractDiffVocabulary.ContainsBreaking(sorted),
            Changes: sorted));
    }

    private async Task<OperationResult<ComparisonTargets>> SelectFilesAsync(
        string repositoryRoot, ContractDifferConfig plan, GitOid[] endpoints, CancellationToken cancellationToken)
    {
        HashSet<string> targets = new(StringComparer.Ordinal);
        IEnumerable<SafeRelativePath> selections = plan.Root is { } root ? [root] : plan.Paths;
        foreach (SafeRelativePath selection in selections)
        {
            HashSet<string> selected = new(StringComparer.Ordinal);
            foreach (GitOid endpoint in endpoints.Distinct())
            {
                if (plan.Root is null)
                {
                    var exists = await _reader.FileExistsAtCommitAsync(repositoryRoot, endpoint, selection, cancellationToken);
                    if (!exists.IsSuccess)
                    {
                        return OperationResult.FailFrom<ComparisonTargets>(exists);
                    }

                    if (exists.Value)
                    {
                        selected.Add(selection.Value);
                    }

                    continue;
                }

                var files = await _reader.ListTreeFilesAsync(repositoryRoot, endpoint, selection.Value, cancellationToken);
                if (!files.IsSuccess)
                {
                    return OperationResult.FailFrom<ComparisonTargets>(files);
                }

                selected.UnionWith(SelectTargets(plan.Kind, selection, files.Value!.Select(file => file.Path).ToArray()));
            }

            if (selected.Count == 0)
            {
                return OperationResult.Fail<ComparisonTargets>("contract_target_missing", $"No {plan.Kind} targets at '{selection.Value}' in the selected commits.");
            }

            targets.UnionWith(selected);
        }

        return targets.Count == 0
            ? OperationResult.Fail<ComparisonTargets>("contract_target_missing", $"No targets configured for {plan.Kind}.")
            : OperationResult.Ok<ComparisonTargets>(new FileSelection(plan.Paths, plan.Root, targets.Count));
    }

    private static IEnumerable<string> SelectTargets(DifferKind kind, SafeRelativePath root, IReadOnlyList<SafeRelativePath> files) =>
        kind switch
        {
            DifferKind.JsonSchemas => files.Select(path => path.Value).Where(path => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)),
            DifferKind.DefinitionStore => DefinitionStoreContractDiffer.ExtractStoreKeys(root.Value, files),
            _ => throw new InvalidOperationException("The selected differ does not support root discovery."),
        };
}
