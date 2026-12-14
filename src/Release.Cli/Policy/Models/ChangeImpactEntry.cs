namespace Release.Cli.Policy.Models;

internal sealed record ChangeImpactEntry(
    string Category,
    string Disposition,
    string Detail,
    string Reference,
    string? ChangeId = null);
