using System.CommandLine;

namespace Release.Cli.Binding;

internal sealed class CommandContextLoader(
    GlobalCommandOptions globalOptions,
    IReleaseHistory gitValidator,
    IRepositoryFiles files,
    ICommandOutput output)
{
    private const string DefaultConfigRelativePath = "eng/release/release.config.yaml";

    private readonly GlobalCommandOptions _globalOptions = globalOptions;
    private readonly IReleaseHistory _gitValidator = gitValidator;
    private readonly ICommandOutput _output = output;

    public async Task<OperationResult<LoadedCommandContext>> LoadAsync(
        ParseResult parseResult,
        bool requireGitRepository = true,
        CancellationToken cancellationToken = default)
    {
        string startDir = ResolveStartDirectory(parseResult);

        string repoRoot;
        if (requireGitRepository)
        {
            OperationResult<string> resolved = await _gitValidator.ResolveRepositoryRootAsync(startDir, cancellationToken);
            if (!resolved.IsSuccess)
            {
                return OperationResult.FailFrom<LoadedCommandContext>(resolved);
            }

            repoRoot = resolved.Value!;
        }
        else
        {
            repoRoot = startDir;
        }

        string? configArg = parseResult.GetValue(_globalOptions.ConfigPath);
        if (configArg is not null && string.IsNullOrWhiteSpace(configArg))
        {
            return OperationResult.Fail<LoadedCommandContext>(
                DiagnosticCodes.ConfigPathInvalid, "Provide a nonempty --config path.", FailureKind.Usage);
        }

        string configFullPath = ResolveConfigPath(repoRoot, configArg);

        var configResult = files.LoadConfiguration(configFullPath);
        if (!configResult.IsSuccess)
        {
            return OperationResult.FailFrom<LoadedCommandContext>(configResult);
        }

        return OperationResult.Ok<LoadedCommandContext>(new LoadedCommandContext(repoRoot, configResult.Value!));
    }

    public OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> LoadPolicies(LoadedCommandContext context) =>
        files.LoadPolicies(context.RepositoryRoot, context.Config.Policy);

    public OperationResult<string> ResolveSigners(LoadedCommandContext context, string? explicitPath) =>
        files.ResolvePath(context.RepositoryRoot, context.Config.Trust.AllowedSignersPath, explicitPath);

    public async Task<OperationResult<ToolSelection>> SelectToolsAsync(
        ParseResult parseResult, string? requested, CancellationToken cancellationToken)
    {
        // Only a genuinely absent default allows bootstrap. A failed load is never a default.
        if (parseResult.GetValue(_globalOptions.ConfigPath) is null)
        {
            string root = ResolveStartDirectory(parseResult);
            var present = files.HasConfiguration(root, Path.Combine(root, DefaultConfigRelativePath));
            if (!present.IsSuccess)
            {
                return OperationResult.FailFrom<ToolSelection>(present);
            }

            if (!present.Value)
            {
                return ToolSelection.Create(requested, overrideLockPath: null);
            }
        }

        var context = await LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
        if (!context.IsSuccess)
        {
            return OperationResult.FailFrom<ToolSelection>(context);
        }

        var source = ResolveToolchainLockOverridePath(context.Value!);
        return source.IsSuccess
            ? ToolSelection.Create(requested, source.Value)
            : OperationResult.FailFrom<ToolSelection>(source);
    }

    public OperationResult<string?> ResolveToolchainLockOverridePath(LoadedCommandContext context) =>
        files.ResolveLock(context.RepositoryRoot, context.Config.Policy.ToolchainLockPath);

    private string ResolveStartDirectory(ParseResult parseResult)
    {
        string? repo = parseResult.GetValue(_globalOptions.RepoPath);
        return string.IsNullOrWhiteSpace(repo) ? Directory.GetCurrentDirectory() : Path.GetFullPath(repo);
    }

    private static string ResolveConfigPath(string repoRoot, string? configArg)
    {
        if (string.IsNullOrWhiteSpace(configArg))
        {
            return Path.Combine(repoRoot, DefaultConfigRelativePath);
        }

        return Path.IsPathRooted(configArg)
            ? Path.GetFullPath(configArg)
            : Path.GetFullPath(Path.Combine(repoRoot, configArg));
    }

    public int EmitFailure(OperationResult failed)
    {
        _output.WriteErrorLine($"[{failed.DiagnosticCode ?? "error"}] {failed.Message}");
        return ExitCodes.FromResult(failed);
    }

}
