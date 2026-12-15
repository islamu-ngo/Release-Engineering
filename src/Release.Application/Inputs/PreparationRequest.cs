namespace Release.Application.Inputs;

public sealed record PreparationRequest(
    string RepositoryRoot,
    ReleaseConfig Config,
    ReleasePolicy Policy,
    ScopeRegistry Scopes,
    SemVerVersion Version,
    string? ReleaseDirectory,
    string? ImageManifest,
    string? PackageManifest,
    string? OutputDirectory,
    string? ToolchainLock,
    bool DryRun);
