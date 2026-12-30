using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MachineResultWriter.ToolsReceipt), TypeInfoPropertyName = "ToolsReceipt")]
[JsonSerializable(typeof(MachineResultWriter.LedgerReceipt), TypeInfoPropertyName = "LedgerReceipt")]
internal sealed partial class MachineJsonContext : JsonSerializerContext;
