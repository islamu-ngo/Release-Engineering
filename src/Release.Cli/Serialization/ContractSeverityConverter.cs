using System.Text.Json;
using System.Text.Json.Serialization;
using Release.Cli.Abstractions;

namespace Release.Cli.Serialization;

internal sealed class ContractSeverityConverter : JsonConverter<ContractDiffSeverity>
{
    public override ContractDiffSeverity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        foreach (var value in Enum.GetValues<ContractDiffSeverity>())
        {
            if (reader.ValueTextEquals(ContractDiffWireFormat.ToWireValue(value)))
            {
                return value;
            }
        }

        throw new JsonException("Unknown ContractDiffSeverity value.");
    }

    public override void Write(Utf8JsonWriter writer, ContractDiffSeverity value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ContractDiffWireFormat.ToWireValue(value));
}
