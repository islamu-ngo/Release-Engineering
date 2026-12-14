using Release.Cli.Primitives;

namespace Release.Cli.Abstractions;

internal sealed record ToolchainBinaryInfo(
    string ToolName,
    string Version,
    string Platform,
    string ExecutablePath,
    Sha256Digest ExecutableSha256);

internal interface IToolchainStore
{
    string ResolveDefaultCacheDirectory();

    string ResolveCurrentPlatform();

    OperationResult<ToolchainBinaryInfo> VerifyTool(
        string toolName,
        string? cacheDirectory = null,
        string? platform = null,
        string? overrideLockPath = null);
}
