using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Toolchain;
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
        string startDir = ResolveStartDirectory(parseResult);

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
        if (configArg is not null && string.IsNullOrWhiteSpace(configArg))
        {
            return OperationResult<LoadedCommandContext>.Fail(
                DiagnosticCodes.ConfigPathInvalid, "Provide a nonempty --config path.", ExitCodeCategory.Usage);
        }

        string configFullPath = ResolveConfigPath(repoRoot, configArg);

        OperationResult<ReleaseConfig> configResult;
        try
        {
            configResult = _configLoader.LoadFromFile(configFullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<LoadedCommandContext>.Fail(
                "config_unreadable", "Cannot read the selected configuration.", ExitCodeCategory.NotConfigured);
        }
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

    public async Task<OperationResult<ToolSelection>> SelectToolsAsync(
        ParseResult parseResult, string? requested, CancellationToken cancellationToken)
    {
        // Only a genuinely absent default allows bootstrap. A failed load is never a default.
        if (parseResult.GetValue(_globalOptions.ConfigPath) is null)
        {
            try
            {
                string root = ResolveStartDirectory(parseResult);
                string path = Path.Combine(root, DefaultConfigRelativePath);
                OperationResult containment = PathSafety.EnsureNoSymlinkOrReparsePointInChain(path, root);
                if (!containment.IsSuccess)
                {
                    return OperationResult<ToolSelection>.FailFrom(containment);
                }

                _ = File.GetAttributes(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return ToolSelection.Create(requested, overrideLockPath: null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return OperationResult<ToolSelection>.Fail(
                    "config_unreadable", "Cannot inspect the default configuration.", ExitCodeCategory.NotConfigured);
            }
        }

        var context = await LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
        if (!context.IsSuccess)
        {
            return OperationResult<ToolSelection>.FailFrom(context);
        }

        var source = ResolveToolchainLockOverridePath(context.Value!);
        return source.IsSuccess
            ? ToolSelection.Create(requested, source.Value)
            : OperationResult<ToolSelection>.FailFrom(source);
    }

    public static OperationResult<string?> ResolveToolchainLockOverridePath(LoadedCommandContext context)
    {
        if (context.Config.Policy.ToolchainLockPath is not { } rel)
        {
            return OperationResult<string?>.Ok(null);
        }

        OperationResult<string> resolved = PathSafety.ResolveContainedPath(context.RepositoryRoot, rel);
        if (!resolved.IsSuccess)
        {
            return OperationResult<string?>.FailFrom(resolved);
        }

        // A disabled differ must not conceal a broken explicit lock.
        try
        {
            var loaded = ToolchainLockLoader.LoadFromFile(resolved.Value!);
            return loaded.IsSuccess
                ? OperationResult<string?>.Ok(resolved.Value)
                : OperationResult<string?>.FailFrom(loaded);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<string?>.Fail(
                "toolchain_lock_unreadable", "Cannot read the configured toolchain lock.", ExitCodeCategory.NotConfigured);
        }
    }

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
        return failed.ExitCode;
    }

    public int EmitFailure<T>(OperationResult<T> failed) => EmitFailure(failed.ToNonGeneric());
}
