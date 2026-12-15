namespace Release.Core.Models;

public sealed record ChangeImpactEntry(
    string Category,
    string Disposition,
    string Detail,
    string Reference,
    string? ChangeId = null);
