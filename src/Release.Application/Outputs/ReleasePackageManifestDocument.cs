namespace Release.Application.Outputs;

public sealed record ReleasePackageManifestDocument(
    int SchemaVersion,
    string Version,
    string CommitOid,
    IReadOnlyList<ReleasePackageEntry> Packages);
