namespace Release.Application.Strategies;

public static class ContractDiffVocabulary
{
    public static string FamilyName(ContractDiffFamily family) =>
        family switch
        {
            ContractDiffFamily.OpenApi => "openapi",
            ContractDiffFamily.Configuration => "configuration",
            ContractDiffFamily.JsonSchemas => "json-schemas",
            ContractDiffFamily.Migrations => "migrations",
            ContractDiffFamily.DefinitionStore => "definition-store",
            _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Unsupported contract diff family."),
        };

    public static IReadOnlyList<ContractDiffEntry> SortDeterministically(IEnumerable<ContractDiffEntry> entries) =>
        entries
            .OrderByDescending(e => e.Severity)
            .ThenBy(e => ContractDiffVocabulary.FamilyName(e.Family), StringComparer.Ordinal)
            .ThenBy(e => e.Target, StringComparer.Ordinal)
            .ThenBy(e => e.Kind, StringComparer.Ordinal)
            .ThenBy(e => e.RuleId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(e => e.Summary, StringComparer.Ordinal)
            .ToList();

    public static bool ContainsBreaking(IEnumerable<ContractDiffEntry> entries) =>
        entries.Any(entry => entry.IsBreaking());

}
