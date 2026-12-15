namespace Release.Core.Models;

public sealed record RepositoryConfig(
    string Slug,
    string DisplayName,
    string DefaultBranch,
    string PublicationBase);
