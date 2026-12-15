namespace Release.Application.Ports;

public interface IToolchainStore
{
    string ResolveDefaultCacheDirectory();

    string ResolveCurrentPlatform();

    OperationResult<ToolchainBinaryInfo> VerifyTool(
        string toolName,
        string? cacheDirectory = null,
        string? platform = null,
        string? overrideLockPath = null);
}
