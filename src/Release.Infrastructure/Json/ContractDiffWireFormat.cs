namespace Release.Infrastructure.Json;

internal static class ContractDiffWireFormat
{
    public static string ToWireValue(ContractDiffFamily family) => ContractDiffVocabulary.FamilyName(family);

    public static string ToWireValue(ContractDiffSeverity severity) =>
        severity switch
        {
            ContractDiffSeverity.Info => "info",
            ContractDiffSeverity.Warning => "warning",
            ContractDiffSeverity.Breaking => "breaking",
            _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unsupported contract diff severity."),
        };

}
