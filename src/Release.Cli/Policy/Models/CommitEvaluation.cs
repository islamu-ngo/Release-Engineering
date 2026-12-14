using Release.Cli.Primitives;

namespace Release.Cli.Policy.Models;

internal sealed record CommitEvaluation(
    GitOid? Oid,
    string Type,
    string Scope,
    string Subject,
    bool IsBreaking,
    string? BreakingDescription,
    ChangeId? ChangeId,
    bool ExplicitSkip,
    string? SkipReason,
    string? Group,
    CommitVisibility Visibility);
