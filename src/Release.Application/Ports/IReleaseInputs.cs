namespace Release.Application.Ports;

public interface IReleaseInputs
{
    OperationResult<ReleaseInputDirectory> Resolve(string repositoryRoot, ReleaseConfig config, SemVerVersion version, string? explicitDirectory);
    OperationResult<ReleaseManifestInput> Load(string releaseDirectory, ReleasePolicy policy);
    Task<OperationResult<IReadOnlyList<PublicationImage>>> LoadImagesAsync(
        PreparationRequest request, GitOid head, CancellationToken cancellationToken);
    Task<OperationResult<IReadOnlyList<PublicationPackage>>> LoadPackagesAsync(
        PreparationRequest request, GitOid head, CancellationToken cancellationToken);
}
