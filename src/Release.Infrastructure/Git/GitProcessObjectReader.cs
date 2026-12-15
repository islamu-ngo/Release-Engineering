namespace Release.Infrastructure.Git;

public sealed class GitProcessObjectReader(IProcessRunner processRunner) : IGitObjectReader
{
    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<OperationResult> RequireCommitAsync(string repositoryRoot, GitOid commitOid, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(new ProcessExecutionRequest(
            "git", ["-C", repositoryRoot, "cat-file", "-t", commitOid.Value], Timeout: TimeSpan.FromSeconds(15)), cancellationToken);
        if (!result.IsSuccess)
        {
            return result;
        }

        return result.Value!.ExitCode == 0 && result.Value.StandardOut.Trim() == "commit"
            ? OperationResult.Ok()
            : OperationResult.Fail(DiagnosticCodes.ContractDiffFailed, $"Expected a readable Git commit at {commitOid.ShortValue}.");
    }

    public async Task<OperationResult<string>> ReadBlobTextAsync(
        string repositoryRoot,
        GitOid commitOid,
        SafeRelativePath path,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest(
                FileName: "git",
                Arguments: ["-C", repositoryRoot, "cat-file", "blob", $"{commitOid.Value}:{path.Value}"],
                Timeout: TimeSpan.FromSeconds(30)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult.FailFrom<string>(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult.Fail<string>(
                DiagnosticCodes.ContractDiffFailed,
                $"Failed reading Git blob '{commitOid.ShortValue}:{path.Value}': {result.Value.StandardError.Trim()}");
        }

        return OperationResult.Ok<string>(result.Value.StandardOut);
    }

    public async Task<OperationResult<IReadOnlyList<GitTreeFile>>> ListTreeFilesAsync(
        string repositoryRoot,
        GitOid commitOid,
        string? pathPrefix = null,
        CancellationToken cancellationToken = default)
    {
        List<string> args = ["-C", repositoryRoot, "--literal-pathspecs", "ls-tree", "-rz", commitOid.Value];
        if (!string.IsNullOrWhiteSpace(pathPrefix))
        {
            args.Add("--");
            args.Add(pathPrefix.TrimEnd('/') + "/");
        }

        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest("git", args, Timeout: TimeSpan.FromSeconds(30)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<GitTreeFile>>(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult.Fail<IReadOnlyList<GitTreeFile>>(
                DiagnosticCodes.ContractDiffFailed,
                $"Failed listing Git tree at '{commitOid.ShortValue}': {result.Value.StandardError.Trim()}");
        }

        List<GitTreeFile> files = [];
        foreach (string line in result.Value.StandardOut.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = line.IndexOf('\t', StringComparison.Ordinal);
            string[] fields = separator > 0 ? line[..separator].Split(' ') : [];
            if (fields is not ["100644" or "100755", "blob", var hash])
            {
                return OperationResult.Fail<IReadOnlyList<GitTreeFile>>(DiagnosticCodes.ContractDiffFailed,
                    "Expected a regular file in the contract tree.");
            }

            var path = SafeRelativePath.Parse(line[(separator + 1)..]);
            if (!path.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<GitTreeFile>>(path);
            }

            var blob = GitOid.Parse(hash);
            if (!blob.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<GitTreeFile>>(blob);
            }

            files.Add(new GitTreeFile(path.Value, blob.Value));
        }

        return OperationResult.Ok<IReadOnlyList<GitTreeFile>>(files.OrderBy(file => file.Path.Value, StringComparer.Ordinal).ToArray());
    }

    public async Task<OperationResult<bool>> FileExistsAtCommitAsync(
        string repositoryRoot,
        GitOid commitOid,
        SafeRelativePath path,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ProcessExecutionResult> result = await _processRunner.RunAsync(
            new ProcessExecutionRequest(
                FileName: "git",
                Arguments: ["-C", repositoryRoot, "--literal-pathspecs", "ls-tree", "-z", commitOid.Value, "--", path.Value],
                Timeout: TimeSpan.FromSeconds(15)),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return OperationResult.FailFrom<bool>(result);
        }

        ProcessExecutionResult listing = result.Value!;
        if (listing.ExitCode == 0 && listing.StandardOut.Length == 0)
        {
            return OperationResult.Ok<bool>(false);
        }

        if (listing.ExitCode != 0 || !listing.StandardOut.StartsWith("100", StringComparison.Ordinal)
            || !listing.StandardOut.EndsWith($"\t{path.Value}\0", StringComparison.Ordinal))
        {
            return OperationResult.Fail<bool>(DiagnosticCodes.ContractDiffFailed, $"Expected a regular file at {commitOid.ShortValue}:{path.Value}.");
        }

        return OperationResult.Ok<bool>(true);
    }
}
