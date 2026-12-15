namespace Release.Application.Outputs;

public sealed record PublicationManifestDocument(
    int SchemaVersion,
    string RepositorySlug,
    string ChecksumNamespace,
    IReadOnlyList<PublicationReleaseRecord> Releases);
