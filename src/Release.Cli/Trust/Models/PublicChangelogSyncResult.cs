namespace Release.Cli.Trust.Models;

internal sealed record PublicChangelogSyncResult(
    bool IsInSync,
    int ReleaseCount,
    string ManifestPath,
    string PublicPagePath);
