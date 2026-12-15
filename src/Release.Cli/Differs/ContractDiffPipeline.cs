using Release.Application.Inputs;
using Release.Application.Ports;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Differs.Models;
using Release.Core.Values;

namespace Release.Cli.Differs;

internal sealed class ContractDiffPipeline(IEnumerable<IContractDiffer> differs, IGitObjectReader reader)
{
    private readonly Dictionary<string, IContractDiffer> _differsByKind =
        differs.ToDictionary(d => d.Kind, StringComparer.Ordinal);

    public async Task<OperationResult<ContractDiffDocument>> RunAsync(
        string repositoryRoot,
        ContractsConfig contractsConfig,
        GitOid? baseCommitOid,
        GitOid headCommitOid,
        ComparisonOrigin origin,
        string? toolchainCacheDirectory = null,
        string? overrideToolchainLockPath = null,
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
            OperationResult commit = await reader.RequireCommitAsync(repositoryRoot, endpoint, cancellationToken);
            if (!commit.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(commit);
            }
        }

        Dictionary<string, ComparisonCoverage> coverage = Enum.GetValues<ContractDiffFamily>()
            .Select(ContractDiffWireFormat.ToWireValue)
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

            var targets = await CountTargetsAsync(repositoryRoot, differConfig, endpoints, cancellationToken);
            if (!targets.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(targets);
            }

            string family = differConfig.Kind switch
            {
                "oasdiff" => "openapi",
                "ef-migrations" => "migrations",
                _ => differConfig.Kind,
            };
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
                differConfig,
                toolchainCacheDirectory,
                overrideToolchainLockPath);

            OperationResult<IReadOnlyList<ContractDiffEntry>> diffResult = await differ.DiffAsync(request, cancellationToken);
            if (!diffResult.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDiffDocument>(diffResult);
            }

            coverage[family] = new ComparisonCoverage(family, "compared", targets.Value);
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

    private async Task<OperationResult<int>> CountTargetsAsync(
        string repositoryRoot, ContractDifferConfig plan, GitOid[] endpoints, CancellationToken cancellationToken)
    {
        HashSet<string> targets = new(StringComparer.Ordinal);
        IEnumerable<SafeRelativePath> selections = plan.Root is { } root ? [root] : plan.Paths;
        foreach (SafeRelativePath selection in selections)
        {
            HashSet<string> selected = new(StringComparer.Ordinal);
            foreach (GitOid endpoint in endpoints.Distinct())
            {
                if (plan.Root is null && plan.Kind != "ef-migrations")
                {
                    var exists = await reader.FileExistsAtCommitAsync(repositoryRoot, endpoint, selection, cancellationToken);
                    if (!exists.IsSuccess)
                    {
                        return OperationResult.FailFrom<int>(exists);
                    }

                    if (exists.Value)
                    {
                        selected.Add(selection.Value);
                    }

                    continue;
                }

                var files = await reader.ListTreeFilesAsync(repositoryRoot, endpoint, selection.Value, cancellationToken);
                if (!files.IsSuccess)
                {
                    return OperationResult.FailFrom<int>(files);
                }

                selected.UnionWith(SelectTargets(plan.Kind, selection, files.Value!));
            }

            if (selected.Count == 0)
            {
                return OperationResult.Fail<int>("contract_target_missing", $"No {plan.Kind} targets at '{selection.Value}' in the selected commits.");
            }

            targets.UnionWith(selected);
        }

        return targets.Count == 0
            ? OperationResult.Fail<int>("contract_target_missing", $"No targets configured for {plan.Kind}.")
            : OperationResult.Ok<int>(targets.Count);
    }

    private static IEnumerable<string> SelectTargets(string kind, SafeRelativePath root, IReadOnlyList<SafeRelativePath> files) =>
        kind switch
        {
            "ef-migrations" => files.Where(EfMigrationContractDiffer.IsMigrationSourceFile).Select(path => path.Value),
            "json-schemas" => files.Select(path => path.Value).Where(path => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)),
            "definition-store" => DefinitionStoreContractDiffer.ExtractStoreKeys(root.Value, files),
            _ => throw new InvalidOperationException("The selected differ does not support root discovery."),
        };
}
