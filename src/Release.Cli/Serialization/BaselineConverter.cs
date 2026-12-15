using System.Text.Json;
using System.Text.Json.Serialization;
using Release.Cli.Policy;

namespace Release.Cli.Serialization;

internal sealed class BaselineConverter : JsonConverter<BaselineStatus>
{
    public override BaselineStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        foreach (var value in Enum.GetValues<BaselineStatus>())
        {
            if (reader.ValueTextEquals(BaselineStatusFormat.ToWireValue(value)))
            {
                return value;
            }
        }

        throw new JsonException("Unknown BaselineStatus value.");
    }

    public override void Write(Utf8JsonWriter writer, BaselineStatus value, JsonSerializerOptions options) =>
        writer.WriteStringValue(BaselineStatusFormat.ToWireValue(value));
}
