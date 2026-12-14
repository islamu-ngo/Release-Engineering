namespace Release.Cli.Toolchain.Models;

internal sealed record ToolchainToolEntry(
    string Tool,
    string Version,
    IReadOnlyList<ToolchainPlatformEntry> Platforms);
