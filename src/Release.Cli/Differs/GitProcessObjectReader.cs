using Release.Cli.Abstractions;
using Release.Cli.Primitives;

namespace Release.Cli.Differs;

internal sealed class GitProcessObjectReader(IProcessRunner processRunner) : IGitObjectReader
{
    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<OperationResult> RequireCommitAsync(string repositoryRoot, GitOid commitOid, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(new ProcessExecutionRequest(
            "git", ["-C", repositoryRoot, "cat-file", "-t", commitOid.Value], Timeout: TimeSpan.FromSeconds(15)), cancellationToken);
        if (!result.IsSuccess)
        {
            return result.ToNonGeneric();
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
            return OperationResult<string>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.ContractDiffFailed,
                $"Failed reading Git blob '{commitOid.ShortValue}:{path.Value}': {result.Value.StandardError.Trim()}");
        }

        return OperationResult<string>.Ok(result.Value.StandardOut);
    }

    public async Task<OperationResult<IReadOnlyList<SafeRelativePath>>> ListTreeFilesAsync(
        string repositoryRoot,
        GitOid commitOid,
        string? pathPrefix = null,
        CancellationToken cancellationToken = default)
    {
        List<string> args = ["-C", repositoryRoot, "--literal-pathspecs", "ls-tree", "-rz", "--name-only", commitOid.Value];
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
            return OperationResult<IReadOnlyList<SafeRelativePath>>.FailFrom(result);
        }

        if (result.Value!.ExitCode != 0)
        {
            return OperationResult<IReadOnlyList<SafeRelativePath>>.Fail(
                DiagnosticCodes.ContractDiffFailed,
                $"Failed listing Git tree at '{commitOid.ShortValue}': {result.Value.StandardError.Trim()}");
        }

        List<SafeRelativePath> files = [];
        string[] lines = result.Value.StandardOut.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            OperationResult<SafeRelativePath> parsed = SafeRelativePath.Parse(rawLine);
            if (!parsed.IsSuccess)
            {
                return OperationResult<IReadOnlyList<SafeRelativePath>>.FailFrom(parsed);
            }

            files.Add(parsed.Value);
        }

        return OperationResult<IReadOnlyList<SafeRelativePath>>.Ok(
            files.OrderBy(p => p.Value, StringComparer.Ordinal).ToList());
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
            return OperationResult<bool>.FailFrom(result);
        }

        ProcessExecutionResult listing = result.Value!;
        if (listing.ExitCode == 0 && listing.StandardOut.Length == 0)
        {
            return OperationResult<bool>.Ok(false);
        }

        if (listing.ExitCode != 0 || !listing.StandardOut.StartsWith("100", StringComparison.Ordinal)
            || !listing.StandardOut.EndsWith($"\t{path.Value}\0", StringComparison.Ordinal))
        {
            return OperationResult<bool>.Fail(DiagnosticCodes.ContractDiffFailed, $"Expected a regular file at {commitOid.ShortValue}:{path.Value}.");
        }

        return OperationResult<bool>.Ok(true);
    }
}
