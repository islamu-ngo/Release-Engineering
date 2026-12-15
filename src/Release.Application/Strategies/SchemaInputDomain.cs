using System.Globalization;
using System.Text.Json;

namespace Release.Application.Strategies;

// A missing enum leaves the type domain unrestricted. A present, empty enum
// accepts nothing. Finite domains are intersected with any declared types.
internal sealed class SchemaInputDomain
{
    private readonly HashSet<string> _types;
    private readonly Dictionary<string, string>? _values;

    public IEnumerable<string>? Values => _values?.Keys;

    // Supported enums contain only scalar values, so no enum can admit an object.
    public bool AcceptsObjects => _values is null && _types.Contains("object");

    public SchemaInputDomain(JsonElement schema)
    {
        _types = ReadTypes(schema);
        if (!schema.TryGetProperty("enum", out JsonElement enumeration))
        {
            return;
        }

        if (enumeration.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException();
        }

        _values = new(StringComparer.Ordinal);
        foreach (JsonElement element in enumeration.EnumerateArray())
        {
            (string key, string kind) = Scalar(element);
            if (_types.Contains(kind))
            {
                _values[key] = kind;
            }
        }
    }

    public bool IsSubsetOf(SchemaInputDomain other)
    {
        if (_values is not null)
        {
            return _values.All(pair => other._values?.ContainsKey(pair.Key) ?? other._types.Contains(pair.Value));
        }

        if (other._values is null)
        {
            return _types.IsSubsetOf(other._types);
        }

        return _types.All(type => type switch
        {
            "boolean" => other._values.ContainsKey("true") && other._values.ContainsKey("false"),
            "null" => other._values.ContainsKey("null"),
            _ => false,
        });
    }

    private static HashSet<string> ReadTypes(JsonElement schema)
    {
        HashSet<string> all = ["string", "boolean", "null", "integer", "number", "object", "array"];
        if (!schema.TryGetProperty("type", out JsonElement value))
        {
            return all;
        }

        HashSet<string> types = new(StringComparer.Ordinal);
        IEnumerable<JsonElement> items = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];
        foreach (JsonElement item in items)
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } name || !all.Contains(name) || !types.Add(name))
            {
                throw new JsonException();
            }
        }

        if (types.Contains("number"))
        {
            types.Add("integer");
        }

        return types.Count == 0 ? throw new JsonException() : types;
    }

    private static (string Key, string Kind) Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => ("\"" + JsonEncodedText.Encode(value.GetString()!).ToString() + "\"", "string"),
        JsonValueKind.True or JsonValueKind.False => (value.GetRawText(), "boolean"),
        JsonValueKind.Null => ("null", "null"),
        JsonValueKind.Number => Number(value),
        _ => throw new JsonException(),
    };

    private static (string Key, string Kind) Number(JsonElement element)
    {
        if (!element.TryGetDecimal(out decimal value))
        {
            throw new JsonException();
        }

        string key = value.ToString("G29", CultureInfo.InvariantCulture);
        using JsonDocument canonical = JsonDocument.Parse(key);
        if (!JsonElement.DeepEquals(element, canonical.RootElement))
        {
            throw new JsonException("Unsupported numeric precision.");
        }

        return (key, value % 1 == 0 ? "integer" : "number");
    }
}
