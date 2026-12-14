namespace Release.Cli.Configuration.Models;

internal sealed record ReleaseConfig(
    int SchemaVersion,
    RepositoryConfig Repository,
    TrustConfig Trust,
    PolicyPathsConfig Policy,
    DeliverablesConfig Deliverables,
    ContractsConfig Contracts,
    ChangelogConfig Changelog);
