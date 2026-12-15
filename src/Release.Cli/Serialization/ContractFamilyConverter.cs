using System.Text.Json;
using System.Text.Json.Serialization;
using Release.Cli.Abstractions;

namespace Release.Cli.Serialization;

internal sealed class ContractFamilyConverter : JsonConverter<ContractDiffFamily>
{
    public override ContractDiffFamily Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        foreach (var value in Enum.GetValues<ContractDiffFamily>())
        {
            if (reader.ValueTextEquals(ContractDiffWireFormat.ToWireValue(value)))
            {
                return value;
            }
        }

        throw new JsonException("Unknown ContractDiffFamily value.");
    }

    public override void Write(Utf8JsonWriter writer, ContractDiffFamily value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ContractDiffWireFormat.ToWireValue(value));
}
