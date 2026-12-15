using Release.Core.Values;

namespace Release.Core.Models;

public sealed record ParsedCommitTrailers(
    bool HasBreakingFooter,
    string? BreakingDescription,
    bool ExplicitSkip,
    string? SkipReason,
    ChangeId? ChangeId);
