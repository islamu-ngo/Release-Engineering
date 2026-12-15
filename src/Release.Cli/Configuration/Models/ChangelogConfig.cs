using Release.Core.Values;

namespace Release.Cli.Configuration.Models;

internal sealed record ChangelogConfig(
    SafeRelativePath PublicPage,
    SafeRelativePath ManifestPath,
    SafeRelativePath ArchiveRoot);
