namespace Release.Cli.Configuration.Models;

internal sealed record RepositoryConfig(
    string Slug,
    string DisplayName,
    string DefaultBranch,
    string PublicationBase);
