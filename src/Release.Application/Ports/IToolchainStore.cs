namespace Release.Application.Ports;

public interface IToolchainStore
{
    string ResolveDefaultCacheDirectory();

    string ResolveCurrentPlatform();

    OperationResult<ToolchainBinaryInfo> VerifyTool(ResolvedToolLockEntry entry, string? cacheDirectory = null);
}
