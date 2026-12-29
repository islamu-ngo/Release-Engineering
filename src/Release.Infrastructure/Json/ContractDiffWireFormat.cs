using System.Text.Json;
using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal static class ContractDiffWireFormat
{
    internal static ReleaseJsonContext Reader { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new CoverageConverter(), new ContractFamilyConverter(), new ContractSeverityConverter() },
    });

    private static readonly Dictionary<string, ComparisonOrigin> Origins =
        Enum.GetValues<ComparisonOrigin>().ToDictionary(ContractDiffVocabulary.OriginName, StringComparer.Ordinal);
    private static readonly Dictionary<string, CoverageState> States =
        Enum.GetValues<CoverageState>().ToDictionary(ContractDiffVocabulary.StateName, StringComparer.Ordinal);

    internal static ComparisonOrigin ReadOrigin(string name) =>
        Origins.TryGetValue(name, out var value) ? value : throw new JsonException("Unknown comparison origin.");

    internal static CoverageState ReadState(string name) =>
        States.TryGetValue(name, out var value) ? value : throw new JsonException("Unknown comparison state.");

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
