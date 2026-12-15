namespace Release.Application.Outputs;

public sealed record ToolchainBinaryInfo(
    string ToolName,
    string Version,
    string Platform,
    string ExecutablePath,
    Sha256Digest ExecutableSha256);
