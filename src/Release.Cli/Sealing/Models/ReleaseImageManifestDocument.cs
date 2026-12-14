namespace Release.Cli.Sealing.Models;

internal sealed record ReleaseImageManifestDocument(
    int SchemaVersion,
    string Version,
    string CommitOid,
    IReadOnlyList<ReleaseImageEntry> Images);
