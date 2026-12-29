using System.Text.Json;

namespace Release.Application.Strategies;

internal sealed class SupportedSchema
{
    private readonly Dictionary<string, SupportedSchema> _properties = new(StringComparer.Ordinal);
    private readonly HashSet<string> _required = new(StringComparer.Ordinal);

    private static readonly SupportedSchema Unrestricted = new();

    internal SchemaInputDomain Domain { get; }
    internal IEnumerable<string> PropertyNames => _properties.Keys;
    internal IEnumerable<string> Required => _required;

    private SupportedSchema()
    {
        Domain = new SchemaInputDomain(default, default);
    }

    private SupportedSchema(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException();
        }

        JsonElement type = default;
        JsonElement enumeration = default;
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (JsonProperty member in node.EnumerateObject())
        {
            if (!keys.Add(member.Name))
            {
                throw new JsonException();
            }

            switch (member.Name)
            {
                case "type":
                    type = member.Value;
                    break;
                case "enum":
                    enumeration = member.Value;
                    break;
                case "properties" when member.Value.ValueKind == JsonValueKind.Object:
                    ReadProperties(member.Value);
                    break;
                case "required" when member.Value.ValueKind == JsonValueKind.Array:
                    ReadRequired(member.Value);
                    break;
                case "$schema" or "$id" or "$comment" or "title" or "description" or "default" or "examples":
                    break;
                default:
                    throw new JsonException();
            }
        }

        Domain = new SchemaInputDomain(type, enumeration);
    }

    internal static SupportedSchema Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return new SupportedSchema(document.RootElement);
    }

    // Required controls presence, not the domain of an undeclared property's value.
    internal SupportedSchema Property(string name) => _properties.GetValueOrDefault(name, Unrestricted);

    private void ReadProperties(JsonElement properties)
    {
        foreach (JsonProperty property in properties.EnumerateObject())
        {
            var child = new SupportedSchema(property.Value);
            if (!_properties.TryAdd(property.Name, child))
            {
                throw new JsonException();
            }
        }
    }

    private void ReadRequired(JsonElement required)
    {
        foreach (JsonElement item in required.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } name)
            {
                throw new JsonException();
            }

            _required.Add(name);
        }
    }
}
