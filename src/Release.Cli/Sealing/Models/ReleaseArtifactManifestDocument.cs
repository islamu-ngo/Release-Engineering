namespace Release.Cli.Sealing.Models;

internal sealed record ReleaseArtifactManifestDocument(
    int SchemaVersion,
    string RepositorySlug,
    string Version,
    string TagName,
    string CommitOid,
    IReadOnlyList<SealedArtifactEntry> Artifacts);
