namespace Release.Application.Outputs;

public sealed record PublicChangelogSyncResult(
    bool Checked,
    int ReleaseCount,
    string ManifestPath,
    Sha256Digest ManifestSha256,
    string PublicPagePath);
