namespace Release.Infrastructure.Json;

internal sealed record ToolchainLockDocument(
    int SchemaVersion,
    IReadOnlyList<ToolchainToolEntry> Tools);
