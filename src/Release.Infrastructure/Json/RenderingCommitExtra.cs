namespace Release.Infrastructure.Json;

internal sealed record RenderingCommitExtra(
    string DisplayId,
    string? Title,
    string? Summary,
    bool Backport,
    string? BreakingDescription);
