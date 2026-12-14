namespace Release.Cli.Toolchain.Models;

internal sealed record ToolchainLockDocument(
    int SchemaVersion,
    IReadOnlyList<ToolchainToolEntry> Tools);
