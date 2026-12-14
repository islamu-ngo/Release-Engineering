using Release.Cli.Primitives;

namespace Release.Cli.Abstractions;

internal interface IGitObjectReader
{
    Task<OperationResult<string>> ReadBlobTextAsync(
        string repositoryRoot,
        GitOid commitOid,
        SafeRelativePath path,
        CancellationToken cancellationToken = default);

    Task<OperationResult<IReadOnlyList<SafeRelativePath>>> ListTreeFilesAsync(
        string repositoryRoot,
        GitOid commitOid,
        string? pathPrefix = null,
        CancellationToken cancellationToken = default);

    Task<OperationResult<bool>> FileExistsAtCommitAsync(
        string repositoryRoot,
        GitOid commitOid,
        SafeRelativePath path,
        CancellationToken cancellationToken = default);
}
