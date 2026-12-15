namespace Release.Application.Outputs;

public sealed record ReleaseImageManifestDocument(
    int SchemaVersion,
    string Version,
    string CommitOid,
    IReadOnlyList<ReleaseImageEntry> Images);
