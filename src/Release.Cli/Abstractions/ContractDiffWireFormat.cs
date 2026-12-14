namespace Release.Cli.Abstractions;

internal static class ContractDiffWireFormat
{
    public static string ToWireValue(ContractDiffFamily family) =>
        family switch
        {
            ContractDiffFamily.OpenApi => "openapi",
            ContractDiffFamily.Configuration => "configuration",
            ContractDiffFamily.JsonSchemas => "json-schemas",
            ContractDiffFamily.Migrations => "migrations",
            ContractDiffFamily.DefinitionStore => "definition-store",
            _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Unsupported contract diff family."),
        };

    public static string ToWireValue(ContractDiffSeverity severity) =>
        severity switch
        {
            ContractDiffSeverity.Info => "info",
            ContractDiffSeverity.Warning => "warning",
            ContractDiffSeverity.Breaking => "breaking",
            _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unsupported contract diff severity."),
        };

    public static ContractDiffEntry CreateEntry(
        ContractDiffFamily family,
        ContractDiffSeverity severity,
        string kind,
        string target,
        string summary,
        string? ruleId = null,
        string? path = null) =>
        new(
            ToWireValue(family),
            ToWireValue(severity),
            kind,
            target,
            summary,
            ruleId,
            path);
}
