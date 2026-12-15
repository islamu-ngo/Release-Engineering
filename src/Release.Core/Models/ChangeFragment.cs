using Release.Core.Values;

namespace Release.Core.Models;

public sealed record ChangeFragment(
    int SchemaVersion,
    ChangeId Id,
    string Type,
    string Scope,
    string Group,
    string Title,
    string Summary,
    bool Backport,
    IReadOnlyList<ChangeImpactEntry> Impacts);
