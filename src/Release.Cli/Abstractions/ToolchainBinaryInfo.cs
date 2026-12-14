using Release.Cli.Primitives;

namespace Release.Cli.Abstractions;

internal sealed record ToolchainBinaryInfo(
    string ToolName,
    string Version,
    string Platform,
    string ExecutablePath,
    Sha256Digest ExecutableSha256);
