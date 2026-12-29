using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MachineResultWriter.ToolsReceipt), TypeInfoPropertyName = "ToolsReceipt")]
internal sealed partial class MachineJsonContext : JsonSerializerContext;
