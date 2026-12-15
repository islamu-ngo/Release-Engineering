namespace Release.Application.Outputs;

public sealed record PublicChangelogSyncResult(
    bool IsInSync,
    int ReleaseCount,
    string ManifestPath,
    string PublicPagePath);
