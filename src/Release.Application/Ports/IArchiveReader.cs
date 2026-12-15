namespace Release.Application.Ports;

public interface IArchiveReader
{
    OperationResult<IReadOnlyList<string>> ListVersionDirectories(string archiveRoot);
    Task<OperationResult<VerifiedBundle>> ReadAsync(
        ReleaseConfig config, string directory, SemVerVersion version, GitOid? expectedCommit, CancellationToken cancellationToken);
}
