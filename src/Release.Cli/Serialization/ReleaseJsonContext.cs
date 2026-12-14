using System.Text.Json.Serialization;
using Release.Cli.Policy.Models;
using Release.Cli.Toolchain.Models;

namespace Release.Cli.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ToolchainLockDocument))]
[JsonSerializable(typeof(ReleaseContextDocument))]
[JsonSerializable(typeof(ReleaseRenderingContextEntry[]))]
[JsonSerializable(typeof(IReadOnlyList<ReleaseRenderingContextEntry>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
