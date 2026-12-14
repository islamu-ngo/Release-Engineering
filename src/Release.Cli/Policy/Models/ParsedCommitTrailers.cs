using Release.Cli.Primitives;

namespace Release.Cli.Policy.Models;

internal sealed record ParsedCommitTrailers(
    bool HasBreakingFooter,
    string? BreakingDescription,
    bool ExplicitSkip,
    string? SkipReason,
    ChangeId? ChangeId);
