using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Core.Values;

namespace Release.Cli.Trust;

internal sealed class GitRepositoryValidator(IProcessRunner processRunner) : IReleaseHistory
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
            return OperationResult.FailFrom<string>(result);
        }

        if (result.Value!.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Value.StandardOut))
        {
            return OperationResult.Fail<string>(
                DiagnosticCodes.ConfigNotFound,
                $"Directory '{startDirectory}' is not inside a Git repository: {result.Value.StandardError.Trim()}",
                FailureKind.NotConfigured);
        }

        return OperationResult.Ok<string>(Path.GetFullPath(result.Value.StandardOut.Trim()));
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
            return OperationResult.FailFrom<GitOid>(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult.Fail<GitOid>(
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
            return OperationResult.FailFrom<IReadOnlyList<GitCommitRecord>>(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult.Fail<IReadOnlyList<GitCommitRecord>>(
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
                return OperationResult.FailFrom<IReadOnlyList<GitCommitRecord>>(oid);
            }

            string message = trimmed[(sep + 1)..].Trim();
            records.Add(new GitCommitRecord(oid.Value, message));
        }

        return OperationResult.Ok<IReadOnlyList<GitCommitRecord>>(records);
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
            return OperationResult.FailFrom<string>(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult.Fail<string>(
                DiagnosticCodes.TagNotAnnotated,
                $"Git tag 'refs/tags/{tagName}' does not exist: {result.Value.StandardError.Trim()}");
        }

        return OperationResult.Ok<string>(result.Value.StandardOut.Trim());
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
            return OperationResult.FailFrom<GitOid>(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult.Fail<GitOid>(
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
