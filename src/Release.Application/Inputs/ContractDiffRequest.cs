namespace Release.Application.Inputs;

public sealed record ContractDiffRequest(
    string RepositoryRoot,
    GitOid? BaseCommitOid,
    GitOid HeadCommitOid,
    bool IsInitialRelease,
    ContractDifferConfig DifferConfig,
    string? ToolchainCacheDirectory = null,
    string? OverrideToolchainLockPath = null);
