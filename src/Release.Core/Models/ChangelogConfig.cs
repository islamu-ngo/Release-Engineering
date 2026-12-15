using Release.Core.Values;

namespace Release.Core.Models;

public sealed record ChangelogConfig(
    SafeRelativePath PublicPage,
    SafeRelativePath ManifestPath,
    SafeRelativePath ArchiveRoot);
