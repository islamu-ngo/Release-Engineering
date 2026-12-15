using Release.Core.Values;

namespace Release.Core.Models;

public sealed record CommitEvaluation(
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
