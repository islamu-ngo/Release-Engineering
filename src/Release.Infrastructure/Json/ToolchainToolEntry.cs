namespace Release.Infrastructure.Json;

internal sealed record ToolchainToolEntry(
    string Tool,
    string Version,
    IReadOnlyList<ToolchainPlatformEntry> Platforms);
