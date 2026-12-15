using Release.Cli.Abstractions;
using Release.Cli.Primitives;

namespace Release.Cli.Tests.Infrastructure;

internal sealed class InMemoryGitObjectReader : IGitObjectReader
{
    private readonly Dictionary<(string Commit, string Path), string> _blobs = new();

    public Task<OperationResult> RequireCommitAsync(string repositoryRoot, GitOid commitOid, CancellationToken cancellationToken) =>
        Task.FromResult(_blobs.Keys.Any(key => key.Commit == commitOid.Value)
            ? OperationResult.Ok()
            : OperationResult.Fail(DiagnosticCodes.ContractDiffFailed, "Unknown fixture revision."));

    public void AddFile(GitOid commitOid, string relativePath, string content)
    {
        _blobs[(commitOid.Value, relativePath)] = content;
    }

    public Task<OperationResult<string>> ReadBlobTextAsync(
        string repositoryRoot,
        GitOid commitOid,
        SafeRelativePath path,
        CancellationToken cancellationToken = default)
    {
        return _blobs.TryGetValue((commitOid.Value, path.Value), out string? content)
            ? Task.FromResult(OperationResult<string>.Ok(content))
            : Task.FromResult(OperationResult<string>.Fail(DiagnosticCodes.ContractDiffFailed, $"Blob not found: {path.Value}"));
    }

    public Task<OperationResult<IReadOnlyList<SafeRelativePath>>> ListTreeFilesAsync(
        string repositoryRoot,
        GitOid commitOid,
        string? pathPrefix = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedPrefix = string.IsNullOrWhiteSpace(pathPrefix)
            ? null
            : pathPrefix.TrimEnd('/') + "/";

        IReadOnlyList<SafeRelativePath> matches = _blobs.Keys
            .Where(k => string.Equals(k.Commit, commitOid.Value, StringComparison.Ordinal))
            .Select(k => k.Path)
            .Where(p => normalizedPrefix is null
                || string.Equals(p, pathPrefix, StringComparison.Ordinal)
                || p.StartsWith(normalizedPrefix, StringComparison.Ordinal))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => new SafeRelativePath(p))
            .ToList();

        return Task.FromResult(OperationResult<IReadOnlyList<SafeRelativePath>>.Ok(matches));
    }

    public Task<OperationResult<bool>> FileExistsAtCommitAsync(
        string repositoryRoot,
        GitOid commitOid,
        SafeRelativePath path,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<bool>.Ok(_blobs.ContainsKey((commitOid.Value, path.Value))));
}
