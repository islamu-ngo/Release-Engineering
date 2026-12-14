using Release.Cli.Configuration;
using Release.Cli.Primitives;

namespace Release.Cli.Abstractions;

internal sealed record ContractDiffEntry(
    string Family,
    string Severity,
    string Kind,
    string Target,
    string Summary,
    string? RuleId = null,
    string? Path = null);

internal sealed record ContractDiffRequest(
    string RepositoryRoot,
    GitOid? BaseCommitOid,
    GitOid HeadCommitOid,
    bool IsInitialRelease,
    ContractDifferConfig DifferConfig,
    string? ToolchainCacheDirectory = null,
    string? OverrideToolchainLockPath = null);

internal interface IContractDiffer
{
    string Kind { get; }

    Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default);
}
