namespace Release.Infrastructure.FileSystem;

public sealed class RepositoryFiles : IRepositoryFiles
{
    private readonly ReleaseConfigLoader _configLoader = new();
    private readonly ReleasePolicyLoader _policyLoader = new();

    public OperationResult<ReleaseConfig> LoadConfiguration(string path)
    {
        try
        {
            return _configLoader.LoadFromFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<ReleaseConfig>("config_unreadable", "Cannot read the selected configuration.", FailureKind.NotConfigured);
        }
    }

    public OperationResult<bool> HasConfiguration(string repositoryRoot, string path)
    {
        try
        {
            var safe = PathSafety.EnsureNoSymlinkOrReparsePointInChain(path, repositoryRoot);
            if (!safe.IsSuccess)
            {
                return OperationResult.FailFrom<bool>(safe);
            }

            _ = File.GetAttributes(path);
            return OperationResult.Ok(true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return OperationResult.Ok(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<bool>("config_unreadable", "Cannot inspect the default configuration.", FailureKind.NotConfigured);
        }
    }

    public OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> LoadPolicies(string repositoryRoot, PolicyPathsConfig paths)
    {
        OperationResult<string> policyPath = PathSafety.ResolveContainedPath(
            repositoryRoot, paths.ReleasePolicyPath);
        OperationResult<string> scopePath = PathSafety.ResolveContainedPath(
            repositoryRoot, paths.ScopeRegistryPath);

        if (!policyPath.IsSuccess)
        {
            return OperationResult.FailFrom<(ReleasePolicy, ScopeRegistry)>(policyPath);
        }

        if (!scopePath.IsSuccess)
        {
            return OperationResult.FailFrom<(ReleasePolicy, ScopeRegistry)>(scopePath);
        }

        OperationResult<ReleasePolicy> policy = _policyLoader.LoadPolicyFromFile(policyPath.Value!);
        if (!policy.IsSuccess)
        {
            return OperationResult.FailFrom<(ReleasePolicy, ScopeRegistry)>(policy);
        }

        OperationResult<ScopeRegistry> scopes = _policyLoader.LoadScopeRegistryFromFile(scopePath.Value!);
        if (!scopes.IsSuccess)
        {
            return OperationResult.FailFrom<(ReleasePolicy, ScopeRegistry)>(scopes);
        }

        return OperationResult.Ok<(ReleasePolicy, ScopeRegistry)>((policy.Value!, scopes.Value!));
    }

    public OperationResult<string?> ResolveLock(string repositoryRoot, SafeRelativePath? configured)
    {
        if (configured is not { } rel)
        {
            return OperationResult.Ok<string?>(null);
        }

        OperationResult<string> resolved = PathSafety.ResolveContainedPath(repositoryRoot, rel);
        if (!resolved.IsSuccess)
        {
            return OperationResult.FailFrom<string?>(resolved);
        }

        // A disabled differ must not conceal a broken explicit lock.
        try
        {
            var loaded = ToolchainLockLoader.LoadFromFile(resolved.Value!);
            return loaded.IsSuccess
                ? OperationResult.Ok<string?>(resolved.Value)
                : OperationResult.FailFrom<string?>(loaded);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<string?>(
                "toolchain_lock_unreadable", "Cannot read the configured toolchain lock.", FailureKind.NotConfigured);
        }
    }

    public OperationResult<string> ResolvePath(string repositoryRoot, SafeRelativePath configured, string? explicitPath) =>
        string.IsNullOrWhiteSpace(explicitPath)
            ? PathSafety.ResolveContainedPath(repositoryRoot, configured)
            : OperationResult.Ok(Path.GetFullPath(explicitPath));

    public async Task<OperationResult<string>> ReadMessageAsync(string path, int maximumBytes, CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(path);
        var capture = await CapturedMetadata.ReadAsync(fullPath, Path.GetDirectoryName(fullPath) ?? fullPath, maximumBytes, cancellationToken);
        if (capture.IsSuccess)
        {
            return OperationResult.Ok(capture.Value!.Text);
        }

        return capture.DiagnosticCode switch
        {
            DiagnosticCodes.ArtifactSizeCeilingExceeded => OperationResult.Fail<string>(DiagnosticCodes.CommitMessageTooLarge,
                $"Commit message exceeds {maximumBytes} bytes."),
            DiagnosticCodes.ArtifactMissing => OperationResult.Fail<string>(DiagnosticCodes.CommitMessageEmpty,
                "Cannot read the commit message file.", FailureKind.NotConfigured),
            _ => OperationResult.FailFrom<string>(capture),
        };
    }
}
