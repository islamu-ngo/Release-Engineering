namespace Release.Application.Operations;

public sealed class CreateChange(IReleaseInputs inputs, IChangeFragmentStore store)
{
    public Task<OperationResult<(ChangeId Id, string Path)>> RunAsync(
        string repositoryRoot, ReleaseConfig config, SemVerVersion version, string? directory, ChangeDraft draft,
        CancellationToken cancellationToken)
    {
        var input = inputs.Resolve(repositoryRoot, config, version, directory);
        return input.IsSuccess
            ? store.CreateAsync(input.Value!.VersionTree, input.Value.Selected, draft, cancellationToken)
            : Task.FromResult(OperationResult.FailFrom<(ChangeId, string)>(input));
    }
}
