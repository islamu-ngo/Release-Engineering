namespace Release.Application.Ports;

public interface IChangeFragmentStore
{
    Task<OperationResult<(ChangeId Id, string Path)>> CreateAsync(
        string versionTree, string releaseDirectory, ChangeDraft draft, CancellationToken cancellationToken);
}
