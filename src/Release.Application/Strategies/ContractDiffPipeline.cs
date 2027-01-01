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

        var coverage = ContractDiffVocabulary.OrderedFamilies.ToDictionary(
            family => family, family => new ComparisonCoverage(family, CoverageState.Disabled, 0));
        List<ContractDiffEntry> allEntries = [];

        foreach (ContractDifferConfig differConfig in contractsConfig.Differs)
        {
            if (!_differsByKind.TryGetValue(differConfig.Kind, out IContractDiffer? differ))
            {
                return OperationResult.Fail<ContractDiffDocument>(
                    DiagnosticCodes.ConfigDifferInvalid,
                    $"Configured contract differ '{differConfig.Kind}' is not registered.");
            }

            var targets = await PairedTargets.DiscoverAsync(
                _reader, repositoryRoot, differConfig, baseCommitOid, headCommitOid, cancellationToken);
            if (!targets.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(targets);
            }

            ContractDiffFamily family = differConfig.Family;
            if (coverage[family].State != CoverageState.Disabled)
            {
                return OperationResult.Fail<ContractDiffDocument>(DiagnosticCodes.ConfigDifferInvalid,
                    "A comparison family cannot be selected twice.");
            }

            if (baseCommitOid is null)
            {
                coverage[family] = new ComparisonCoverage(family, CoverageState.NoBaseline, 0);
                continue;
            }

            ContractDiffRequest request = new(
                targets.Value!,
                toolchainCacheDirectory,
                pins);

            OperationResult<IReadOnlyList<ContractDiffEntry>> diffResult = await differ.DiffAsync(request, cancellationToken);
            if (!diffResult.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(diffResult);
            }

            var findings = diffResult.Value!.ToArray();
            if (findings.Any(entry => entry is null || entry.Family != family))
            {
                return OperationResult.Fail<ContractDiffDocument>(DiagnosticCodes.ContractDiffFailed,
                    "A finding does not belong to the selected comparison family.");
            }

            coverage[family] = new ComparisonCoverage(family, CoverageState.Compared, request.Targets.Count);
            allEntries.AddRange(findings);
        }

        return ContractDiffDocument.Create(origin, baseCommitOid, headCommitOid,
            ContractDiffVocabulary.OrderedFamilies.Select(family => coverage[family]), allEntries);
    }
}
