namespace Release.Application.Ports;

public interface IToolchainDownloader
{
    Task<OperationResult<ToolchainBinaryInfo>> EnsureToolAsync(
        string toolName,
        string? cacheDirectory = null,
        string? platform = null,
        string? overrideLockPath = null,
        CancellationToken cancellationToken = default);
}
