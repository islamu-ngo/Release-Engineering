using Release.Core.Values;

namespace Release.Core.Models;

public sealed record PolicyPathsConfig(
    SafeRelativePath ReleasePolicyPath,
    SafeRelativePath ScopeRegistryPath,
    SafeRelativePath? ToolchainLockPath,
    SafeRelativePath? CliffConfigPath);
