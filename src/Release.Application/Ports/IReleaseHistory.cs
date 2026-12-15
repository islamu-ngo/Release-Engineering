namespace Release.Application.Ports;

public interface IReleaseHistory
{
    Task<OperationResult<string>> ResolveRepositoryRootAsync(string startDirectory, CancellationToken cancellationToken = default);
    Task<OperationResult<GitOid>> ResolveCommitOidAsync(string repoRoot, string rev, CancellationToken cancellationToken = default);
    Task<OperationResult<GitOid>> ResolveTagTargetCommitOidAsync(string repoRoot, string tagName, CancellationToken cancellationToken = default);
    Task<OperationResult<IReadOnlyList<GitCommitRecord>>> ReadCommitRangeAsync(
        string repoRoot, string rangeSpec, CancellationToken cancellationToken = default);
}
