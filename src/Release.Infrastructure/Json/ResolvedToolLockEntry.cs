namespace Release.Infrastructure.Json;

internal sealed record ResolvedToolLockEntry(
    string ToolName,
    string Version,
    string Platform,
    string ExecutableName,
    Sha256Digest ExecutableSha256,
    string ArchiveName,
    Sha256Digest ArchiveSha256,
    Uri SourceUri);
