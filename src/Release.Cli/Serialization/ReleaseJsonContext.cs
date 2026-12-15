using System.Text.Json.Serialization;
using Release.Cli.Differs.Models;
using Release.Cli.Policy.Models;
using Release.Cli.Sealing.Models;
using Release.Cli.Toolchain.Models;
using Release.Cli.Trust.Models;

namespace Release.Cli.Serialization;

[JsonSourceGenerationOptions(
    Converters = [typeof(ContractFamilyConverter), typeof(ContractSeverityConverter), typeof(BaselineConverter)],
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ToolchainLockDocument))]
[JsonSerializable(typeof(ReleaseContextDocument))]
[JsonSerializable(typeof(ReleaseRenderingContextEntry[]))]
[JsonSerializable(typeof(IReadOnlyList<ReleaseRenderingContextEntry>))]
[JsonSerializable(typeof(ContractDiffDocument))]
[JsonSerializable(typeof(ComparisonCoverage))]
[JsonSerializable(typeof(OasDiffChangelogItem[]))]
[JsonSerializable(typeof(ReleaseImageManifestDocument))]
[JsonSerializable(typeof(ReleasePackageManifestDocument))]
[JsonSerializable(typeof(ReleaseArtifactManifestDocument))]
[JsonSerializable(typeof(PublicationManifestDocument))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
