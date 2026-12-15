namespace Release.Application.Outputs;

public sealed record PublicationCommit(
    string Id, string DisplayId, string Message, string Header, string Group, string Scope,
    bool Breaking, string? BreakingDescription, string? Title, string? Summary, bool Backport);
