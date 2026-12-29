namespace Release.Application.Strategies;

public static class ContractDiffVocabulary
{
    internal static IReadOnlyList<ContractDiffFamily> OrderedFamilies { get; } =
        Array.AsReadOnly(Enum.GetValues<ContractDiffFamily>().OrderBy(FamilyName, StringComparer.Ordinal).ToArray());

    public static string OriginName(ComparisonOrigin origin) => origin switch
    {
        ComparisonOrigin.InitialRelease => "initial-release",
        ComparisonOrigin.ExplicitOids => "explicit-oids",
        ComparisonOrigin.ResolvedTag => "tag-anchored",
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
    };

    public static string StateName(CoverageState state) => state switch
    {
        CoverageState.Disabled => "disabled",
        CoverageState.NoBaseline => "no-baseline",
        CoverageState.Compared => "compared",
        _ => throw new ArgumentOutOfRangeException(nameof(state)),
    };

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
            .ToList().AsReadOnly();

    public static bool ContainsBreaking(IEnumerable<ContractDiffEntry> entries) =>
        entries.Any(entry => entry.IsBreaking());

}
