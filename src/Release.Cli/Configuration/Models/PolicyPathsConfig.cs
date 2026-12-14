using Release.Cli.Primitives;

namespace Release.Cli.Configuration.Models;

internal sealed record PolicyPathsConfig(
    SafeRelativePath ReleasePolicyPath,
    SafeRelativePath ScopeRegistryPath,
    SafeRelativePath? ToolchainLockPath,
    SafeRelativePath? CliffConfigPath);
