namespace Release.Application.Ports;

public interface ILedgerWriter
{
    Task<OperationResult<PublicChangelogSyncResult>> WriteAsync(
        ReleaseConfig config, string repositoryRoot, PublicationManifestDocument publicationManifest,
        bool checkOnly, CancellationToken cancellationToken);
}
