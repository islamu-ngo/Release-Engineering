using Release.Cli.Primitives;

namespace Release.Cli.Toolchain.Models;

internal sealed record ResolvedToolLockEntry(
    string ToolName,
    string Version,
    string Platform,
    string ExecutableName,
    Sha256Digest ExecutableSha256,
    string ArchiveName,
    Sha256Digest ArchiveSha256,
    Uri SourceUri);
