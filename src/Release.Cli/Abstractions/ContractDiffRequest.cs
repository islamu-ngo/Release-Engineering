using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;

namespace Release.Application.Inputs;

internal sealed record ContractDiffRequest(
    string RepositoryRoot,
    GitOid? BaseCommitOid,
    GitOid HeadCommitOid,
    bool IsInitialRelease,
    ContractDifferConfig DifferConfig,
    string? ToolchainCacheDirectory = null,
    string? OverrideToolchainLockPath = null);
