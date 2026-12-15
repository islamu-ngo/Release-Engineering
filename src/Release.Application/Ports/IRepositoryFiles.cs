namespace Release.Application.Ports;

public interface IRepositoryFiles
{
    OperationResult<ReleaseConfig> LoadConfiguration(string path);
    OperationResult<bool> HasConfiguration(string repositoryRoot, string path);
    OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> LoadPolicies(string repositoryRoot, PolicyPathsConfig paths);
    OperationResult<string?> ResolveLock(string repositoryRoot, SafeRelativePath? configured);
    OperationResult<string> ResolvePath(string repositoryRoot, SafeRelativePath configured, string? explicitPath);
    Task<OperationResult<string>> ReadMessageAsync(string path, int maximumBytes, CancellationToken cancellationToken);
}
