namespace Release.Application.Ports;

public interface IToolchainDownloader
{
    Task<OperationResult<ToolchainBinaryInfo>> EnsureToolAsync(
        ResolvedToolLockEntry entry,
        string? cacheDirectory = null,
        CancellationToken cancellationToken = default);
}
