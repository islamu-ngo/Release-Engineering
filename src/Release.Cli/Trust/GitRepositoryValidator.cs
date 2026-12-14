using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Trust;

internal sealed class GitRepositoryValidator(IProcessRunner processRunner)
{
    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<OperationResult<string>> ResolveRepositoryRootAsync(
        string startDirectory,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest("git", ["-C", startDirectory, "rev-parse", "--show-toplevel"], Timeout: TimeSpan.FromSeconds(15)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult<string>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Value.StandardOut))
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.ConfigNotFound,
                $"Directory '{startDirectory}' is not inside a Git repository: {result.Value.StandardError.Trim()}",
                ExitCodeCategory.NotConfigured);
        }

        return OperationResult<string>.Ok(Path.GetFullPath(result.Value.StandardOut.Trim()));
    }

    public async Task<OperationResult<GitOid>> ResolveCommitOidAsync(
        string repoRoot,
        string rev,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest("git", ["-C", repoRoot, "rev-parse", "--verify", $"{rev}^{{commit}}"], Timeout: TimeSpan.FromSeconds(15)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult<GitOid>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult<GitOid>.Fail(
                DiagnosticCodes.TagTargetMismatch,
                $"Unable to resolve Git commit '{rev}': {result.Value.StandardError.Trim()}");
        }

        return GitOid.Parse(result.Value.StandardOut.Trim());
    }

    public async Task<OperationResult<IReadOnlyList<GitCommitRecord>>> ReadCommitRangeAsync(
        string repoRoot,
        string rangeSpec,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest(
                "git",
                ["-C", repoRoot, "log", "--format=%H%x1f%B%x1e", rangeSpec],
                Timeout: TimeSpan.FromSeconds(30)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult<IReadOnlyList<GitCommitRecord>>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult<IReadOnlyList<GitCommitRecord>>.Fail(
                DiagnosticCodes.CommitFormatInvalid,
                $"Failed reading Git commit range '{rangeSpec}': {result.Value.StandardError.Trim()}");
        }

        List<GitCommitRecord> records = [];
        string[] rawRecords = result.Value.StandardOut.Split('\x1e', StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawRecord in rawRecords)
        {
            string trimmed = rawRecord.TrimStart('\n', '\r');
            int sep = trimmed.IndexOf('\x1f');
            if (sep <= 0)
            {
                continue;
            }

            OperationResult<GitOid> oid = GitOid.Parse(trimmed[..sep].Trim());
            if (!oid.IsSuccess)
            {
                return OperationResult<IReadOnlyList<GitCommitRecord>>.FailFrom(oid);
            }

            string message = trimmed[(sep + 1)..].Trim();
            records.Add(new GitCommitRecord(oid.Value, message));
        }

        return OperationResult<IReadOnlyList<GitCommitRecord>>.Ok(records);
    }

    public async Task<OperationResult<string>> GetTagObjectTypeAsync(
        string repoRoot,
        string tagName,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest("git", ["-C", repoRoot, "cat-file", "-t", $"refs/tags/{tagName}"], Timeout: TimeSpan.FromSeconds(15)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult<string>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.TagNotAnnotated,
                $"Git tag 'refs/tags/{tagName}' does not exist: {result.Value.StandardError.Trim()}");
        }

        return OperationResult<string>.Ok(result.Value.StandardOut.Trim());
    }

    public async Task<OperationResult<GitOid>> GetTagObjectOidAsync(
        string repoRoot,
        string tagName,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest("git", ["-C", repoRoot, "rev-parse", "--verify", $"refs/tags/{tagName}"], Timeout: TimeSpan.FromSeconds(15)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult<GitOid>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult<GitOid>.Fail(
                DiagnosticCodes.TagNotAnnotated,
                $"Unable to resolve tag object OID for 'refs/tags/{tagName}'.");
        }

        return GitOid.Parse(result.Value.StandardOut.Trim());
    }

    public Task<OperationResult<GitOid>> ResolveTagTargetCommitOidAsync(
        string repoRoot,
        string tagName,
        CancellationToken cancellationToken = default) =>
        ResolveCommitOidAsync(repoRoot, $"refs/tags/{tagName}", cancellationToken);
}
