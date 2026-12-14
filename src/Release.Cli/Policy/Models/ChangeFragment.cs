using Release.Cli.Primitives;

namespace Release.Cli.Policy.Models;

internal sealed record ChangeFragment(
    int SchemaVersion,
    ChangeId Id,
    string Type,
    string Scope,
    string Group,
    string Title,
    string Summary,
    bool Backport,
    IReadOnlyList<ChangeImpactEntry> Impacts);
