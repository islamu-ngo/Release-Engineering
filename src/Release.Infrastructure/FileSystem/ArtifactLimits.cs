namespace Release.Infrastructure.FileSystem;

internal static class ArtifactLimits
{
    internal const long MetadataFileBytes = 16L * 1024 * 1024;
    internal const long BinaryFileBytes = 1024L * 1024 * 1024;

    // Git storage constrains new members, not reads of historical archives.
    internal static long ForNewMember(long tierLimit) => Math.Min(tierLimit, 100L * 1024 * 1024);
}
