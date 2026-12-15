namespace Release.Infrastructure.Git;

public sealed class GitRepositoryValidator(IProcessRunner processRunner) : IReleaseHistory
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
        const int maximumHistoryBytes = 256 * 1024 * 1024;
        GitHistoryCapture capture = new();
        var result = await _processRunner.RunAsync(new ProcessExecutionRequest(
            FileName: "git",
            Arguments: ["-C", repoRoot, "log", "-z", "--format=%H%x1f%B", "--end-of-options", rangeSpec, "--"],
            Timeout: TimeSpan.FromSeconds(30),
            MaximumStandardOutputBytes: maximumHistoryBytes,
            Output: capture), cancellationToken);
        return capture.Complete(result);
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
