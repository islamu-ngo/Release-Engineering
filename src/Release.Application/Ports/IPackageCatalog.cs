namespace Release.Application.Ports;

/// <summary>Builds a manifest from staged package deliverables and writes that manifest without sealing the release.</summary>
public interface IPackageCatalog
{
    Task<OperationResult<ReleasePackageManifestDocument>> BuildPackagesAsync(
        DeliverablesConfig deliverables, string directory, SemVerVersion version, GitOid commit, CancellationToken cancellationToken);
    Task<OperationResult> WriteAsync(string path, ReleasePackageManifestDocument packages, CancellationToken cancellationToken);
}
