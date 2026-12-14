using Release.Cli.Abstractions;

namespace Release.Cli.Differs;

internal static class ContractDiffVocabulary
{
    public static IReadOnlyList<ContractDiffEntry> SortDeterministically(IEnumerable<ContractDiffEntry> entries) =>
        entries
            .OrderByDescending(e => SeverityRank(e.Severity))
            .ThenBy(e => e.Family, StringComparer.Ordinal)
            .ThenBy(e => e.Target, StringComparer.Ordinal)
            .ThenBy(e => e.Kind, StringComparer.Ordinal)
            .ThenBy(e => e.RuleId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(e => e.Summary, StringComparer.Ordinal)
            .ToList();

    public static bool ContainsBreaking(IEnumerable<ContractDiffEntry> entries) =>
        entries.Any(e => string.Equals(e.Severity, ContractDiffWireFormat.ToWireValue(ContractDiffSeverity.Breaking), StringComparison.Ordinal));

    private static int SeverityRank(string severity) =>
        severity switch
        {
            "breaking" => 3,
            "warning" => 2,
            "info" => 1,
            _ => 0,
        };
}
