using Release.Cli.Abstractions;

namespace Release.Cli.Differs;

internal static class ContractDiffVocabulary
{
    public static IReadOnlyList<ContractDiffEntry> SortDeterministically(IEnumerable<ContractDiffEntry> entries) =>
        entries
            .OrderByDescending(e => e.Severity)
            .ThenBy(e => ContractDiffWireFormat.ToWireValue(e.Family), StringComparer.Ordinal)
            .ThenBy(e => e.Target, StringComparer.Ordinal)
            .ThenBy(e => e.Kind, StringComparer.Ordinal)
            .ThenBy(e => e.RuleId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(e => e.Summary, StringComparer.Ordinal)
            .ToList();

    public static bool ContainsBreaking(IEnumerable<ContractDiffEntry> entries) =>
        entries.Any(entry => entry.IsBreaking());

}
