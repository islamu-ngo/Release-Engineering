namespace Release.Application.Ports;

public interface ILedgerWriter
{
    Task<OperationResult<LedgerLayout>> ResolveAsync(
        ReleaseConfig config, string repositoryRoot, string? archiveOverride, CancellationToken cancellationToken);

    Task<OperationResult<PublicChangelogSyncResult>> WriteAsync(
        LedgerLayout layout, PublicationManifestDocument publicationManifest,
        bool checkOnly, CancellationToken cancellationToken);
}
