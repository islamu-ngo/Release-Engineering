using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

[JsonSourceGenerationOptions(
    Converters = [typeof(ContractFamilyConverter), typeof(ContractSeverityConverter), typeof(BaselineConverter),
        typeof(ContractDiffDocumentConverter), typeof(CoverageConverter), typeof(ReleaseContextConverter)],
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ToolchainLockDocument))]
[JsonSerializable(typeof(ReleaseContextDocument))]
[JsonSerializable(typeof(ReleaseRenderingContextEntry[]))]
[JsonSerializable(typeof(IReadOnlyList<ReleaseRenderingContextEntry>))]
[JsonSerializable(typeof(ContractDiffDocument))]
[JsonSerializable(typeof(ComparisonCoverage))]
[JsonSerializable(typeof(ContractDiffWireDocument))]
[JsonSerializable(typeof(CoverageRow))]
[JsonSerializable(typeof(OasDiffChangelogItem[]))]
[JsonSerializable(typeof(ReleaseImageManifestDocument))]
[JsonSerializable(typeof(ReleasePackageManifestDocument))]
[JsonSerializable(typeof(ReleaseArtifactManifestDocument))]
[JsonSerializable(typeof(PublicationManifestDocument))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
