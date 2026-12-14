using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Trust;

namespace Release.Cli.Commands;

internal sealed class CommandContextLoader(
    GlobalCommandOptions globalOptions,
    GitRepositoryValidator gitValidator,
    ReleaseConfigLoader configLoader,
    ReleasePolicyLoader policyLoader,
    ICommandOutput output)
{
    private const string DefaultConfigRelativePath = "eng/release/release.config.yaml";

    private readonly GlobalCommandOptions _globalOptions = globalOptions;
    private readonly GitRepositoryValidator _gitValidator = gitValidator;
    private readonly ReleaseConfigLoader _configLoader = configLoader;
    private readonly ReleasePolicyLoader _policyLoader = policyLoader;
    private readonly ICommandOutput _output = output;

    public async Task<OperationResult<LoadedCommandContext>> LoadAsync(
        ParseResult parseResult,
        bool requireGitRepository = true,
        CancellationToken cancellationToken = default)
    {
        string? repoArg = parseResult.GetValue(_globalOptions.RepoPath);
        string startDir = string.IsNullOrWhiteSpace(repoArg) ? Directory.GetCurrentDirectory() : Path.GetFullPath(repoArg);

        string repoRoot;
        if (requireGitRepository)
        {
            OperationResult<string> resolved = await _gitValidator.ResolveRepositoryRootAsync(startDir, cancellationToken);
            if (!resolved.IsSuccess)
            {
                return OperationResult<LoadedCommandContext>.FailFrom(resolved);
            }

            repoRoot = resolved.Value!;
        }
        else
        {
            repoRoot = startDir;
        }

        string? configArg = parseResult.GetValue(_globalOptions.ConfigPath);
        string configFullPath = ResolveConfigPath(repoRoot, configArg);

        OperationResult<ReleaseConfig> configResult = _configLoader.LoadFromFile(configFullPath);
        if (!configResult.IsSuccess)
        {
            return OperationResult<LoadedCommandContext>.FailFrom(configResult);
        }

        return OperationResult<LoadedCommandContext>.Ok(new LoadedCommandContext(repoRoot, configResult.Value!));
    }

    public OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> LoadPolicies(LoadedCommandContext context)
    {
        OperationResult<string> policyPath = PathSafety.ResolveContainedPath(
            context.RepositoryRoot, context.Config.Policy.ReleasePolicyPath);
        OperationResult<string> scopePath = PathSafety.ResolveContainedPath(
            context.RepositoryRoot, context.Config.Policy.ScopeRegistryPath);

        if (!policyPath.IsSuccess)
        {
            return OperationResult<(ReleasePolicy, ScopeRegistry)>.FailFrom(policyPath);
        }

        if (!scopePath.IsSuccess)
        {
            return OperationResult<(ReleasePolicy, ScopeRegistry)>.FailFrom(scopePath);
        }

        OperationResult<ReleasePolicy> policy = _policyLoader.LoadPolicyFromFile(policyPath.Value!);
        if (!policy.IsSuccess)
        {
            return OperationResult<(ReleasePolicy, ScopeRegistry)>.FailFrom(policy);
        }

        OperationResult<ScopeRegistry> scopes = _policyLoader.LoadScopeRegistryFromFile(scopePath.Value!);
        if (!scopes.IsSuccess)
        {
            return OperationResult<(ReleasePolicy, ScopeRegistry)>.FailFrom(scopes);
        }

        return OperationResult<(ReleasePolicy, ScopeRegistry)>.Ok((policy.Value!, scopes.Value!));
    }

    public static string? ResolveToolchainLockOverridePath(LoadedCommandContext context)
    {
        if (context.Config.Policy.ToolchainLockPath is not { } rel)
        {
            return null;
        }

        OperationResult<string> resolved = PathSafety.ResolveContainedPath(context.RepositoryRoot, rel);
        return resolved.IsSuccess ? resolved.Value : null;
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
        return failed.ExitCode;
    }

    public int EmitFailure<T>(OperationResult<T> failed) => EmitFailure(failed.ToNonGeneric());
}
