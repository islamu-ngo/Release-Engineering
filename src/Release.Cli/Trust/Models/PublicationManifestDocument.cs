namespace Release.Cli.Trust.Models;

internal sealed record PublicationManifestDocument(
    int SchemaVersion,
    string RepositorySlug,
    string ChecksumNamespace,
    IReadOnlyList<PublicationReleaseRecord> Releases);
