using Release.Cli.Primitives;

namespace Release.Cli.Configuration;

internal sealed record RepositoryConfig(
    string Slug,
    string DisplayName,
    string DefaultBranch,
    string PublicationBase);

internal sealed record TrustConfig(
    SafeRelativePath AllowedSignersPath,
    OpenSshNamespace ChecksumNamespace);

internal sealed record PolicyPathsConfig(
    SafeRelativePath ReleasePolicyPath,
    SafeRelativePath ScopeRegistryPath,
    SafeRelativePath? ToolchainLockPath,
    SafeRelativePath? CliffConfigPath);

internal sealed record PackageDeliverableConfig(
    string Id,
    string Surface,
    string Rid,
    string Format,
    string Sbom,
    string? FilePattern = null);

internal sealed record DeliverablesConfig(
    IReadOnlyList<string> Images,
    IReadOnlyList<PackageDeliverableConfig> Packages);

internal sealed record ContractDifferConfig(
    string Kind,
    IReadOnlyList<SafeRelativePath> Paths,
    SafeRelativePath? Root = null,
    SafeRelativePath? BaselineArchiveFile = null);

internal sealed record ContractsConfig(
    IReadOnlyList<ContractDifferConfig> Differs);

internal sealed record ChangelogConfig(
    SafeRelativePath PublicPage,
    SafeRelativePath ManifestPath,
    SafeRelativePath ArchiveRoot);

internal sealed record ReleaseConfig(
    int SchemaVersion,
    RepositoryConfig Repository,
    TrustConfig Trust,
    PolicyPathsConfig Policy,
    DeliverablesConfig Deliverables,
    ContractsConfig Contracts,
    ChangelogConfig Changelog);
