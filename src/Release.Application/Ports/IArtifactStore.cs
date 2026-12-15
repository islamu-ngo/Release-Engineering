namespace Release.Application.Ports;

public interface IArtifactStore
{
    Task<OperationResult<SealedReleaseOutcome>> SealAsync(
        ReleaseConfig config, ReleaseIdentity identity, string directory, string? preparedDirectory,
        string outputDirectory, CancellationToken cancellationToken);
    Task<OperationResult<ReleasePackageManifestDocument>> BuildPackagesAsync(
        DeliverablesConfig deliverables, string directory, SemVerVersion version, GitOid commit, CancellationToken cancellationToken);
    Task<OperationResult> WriteAsync(string path, ContractDiffDocument comparison, CancellationToken cancellationToken);
    Task<OperationResult> WriteAsync(string path, ReleasePackageManifestDocument packages, CancellationToken cancellationToken);
}
