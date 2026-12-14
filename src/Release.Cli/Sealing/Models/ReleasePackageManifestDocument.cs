namespace Release.Cli.Sealing.Models;

internal sealed record ReleasePackageManifestDocument(
    int SchemaVersion,
    string Version,
    string CommitOid,
    IReadOnlyList<ReleasePackageEntry> Packages);
