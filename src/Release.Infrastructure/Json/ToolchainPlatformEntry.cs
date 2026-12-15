namespace Release.Infrastructure.Json;

internal sealed record ToolchainPlatformEntry(
    string Platform,
    string Executable,
    string ExecutableSha256,
    string Archive,
    string ArchiveSha256,
    string Source);
