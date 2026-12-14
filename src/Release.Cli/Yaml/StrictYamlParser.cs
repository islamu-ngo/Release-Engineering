using System.Globalization;
using Release.Cli.Abstractions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Release.Cli.Yaml;

internal static class StrictYamlParser
{
    private const int MaximumNestingDepth = 32;

    public static OperationResult<StrictYamlMapping> ParseMapping(string yamlContent, string sourceName)
    {
        if (string.IsNullOrWhiteSpace(yamlContent))
        {
            return OperationResult<StrictYamlMapping>.Fail("config_empty", $"YAML source '{sourceName}' is empty.");
        }

        try
        {
            using StringReader reader = new(yamlContent);
            Parser parser = new(reader);

            if (!parser.MoveNext() || parser.Current is not StreamStart)
            {
                return OperationResult<StrictYamlMapping>.Fail("config_yaml_invalid", $"YAML source '{sourceName}' does not begin with a valid stream.");
            }

            if (!parser.MoveNext() || parser.Current is not DocumentStart)
            {
                return OperationResult<StrictYamlMapping>.Fail("config_yaml_invalid", $"YAML source '{sourceName}' contains no YAML document.");
            }

            if (!parser.MoveNext())
            {
                return OperationResult<StrictYamlMapping>.Fail("config_yaml_invalid", $"YAML source '{sourceName}' ended unexpectedly.");
            }

            OperationResult<IStrictYamlNode> rootResult = ReadNode(parser, sourceName, depth: 0);
            if (!rootResult.IsSuccess)
            {
                return OperationResult<StrictYamlMapping>.Fail(rootResult.DiagnosticCode!, rootResult.Message!);
            }

            if (rootResult.Value is not StrictYamlMapping rootMapping)
            {
                return OperationResult<StrictYamlMapping>.Fail("config_yaml_invalid", $"YAML root of '{sourceName}' must be a mapping.");
            }

            if (parser.MoveNext() && parser.Current is DocumentEnd && parser.MoveNext() && parser.Current is not StreamEnd)
            {
                return OperationResult<StrictYamlMapping>.Fail("config_yaml_invalid", $"YAML source '{sourceName}' must contain exactly one document.");
            }

            return OperationResult<StrictYamlMapping>.Ok(rootMapping);
        }
        catch (YamlException ex)
        {
            return OperationResult<StrictYamlMapping>.Fail("config_yaml_invalid", $"YAML syntax error in '{sourceName}': {ex.Message}");
        }
    }

    public static OperationResult ValidateAllowedKeys(
        StrictYamlMapping mapping,
        string sectionName,
        HashSet<string> allowedKeys)
    {
        string? unknownKey = mapping.Entries.Keys.FirstOrDefault(key => !allowedKeys.Contains(key));
        return unknownKey is not null
            ? OperationResult.Fail("config_unknown_key", $"Unknown configuration key '{sectionName}.{unknownKey}'.")
            : OperationResult.Ok();
    }

    public static OperationResult<string> GetRequiredString(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node)
            || node is not StrictYamlScalar { IsNullLiteral: false, Value: { Length: > 0 } value })
        {
            return OperationResult<string>.Fail(
                "config_missing_required",
                $"Required string '{sectionName}.{key}' is missing or empty.");
        }

        return OperationResult<string>.Ok(value);
    }

    public static OperationResult<string?> GetOptionalString(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node))
        {
            return OperationResult<string?>.Ok(null);
        }

        if (node is StrictYamlScalar { IsNullLiteral: true })
        {
            return OperationResult<string?>.Ok(null);
        }

        if (node is StrictYamlScalar { Value: { Length: > 0 } value })
        {
            return OperationResult<string?>.Ok(value);
        }

        return OperationResult<string?>.Fail(
            "config_invalid_type",
            $"Optional field '{sectionName}.{key}' must be a non-empty string or null.");
    }

    public static OperationResult<int> GetRequiredInt(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string> raw = GetRequiredString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult<int>.Fail(raw.DiagnosticCode!, raw.Message!);
        }

        if (!int.TryParse(raw.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return OperationResult<int>.Fail(
                "config_invalid_type",
                $"Field '{sectionName}.{key}' must be an integer, got '{raw.Value}'.");
        }

        return OperationResult<int>.Ok(parsed);
    }

    public static OperationResult<int?> GetOptionalInt(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string?> raw = GetOptionalString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult<int?>.Fail(raw.DiagnosticCode!, raw.Message!);
        }

        if (raw.Value is null)
        {
            return OperationResult<int?>.Ok(null);
        }

        if (!int.TryParse(raw.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return OperationResult<int?>.Fail(
                "config_invalid_type",
                $"Field '{sectionName}.{key}' must be an integer, got '{raw.Value}'.");
        }

        return OperationResult<int?>.Ok(parsed);
    }

    public static OperationResult<bool> GetRequiredBool(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string> raw = GetRequiredString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult<bool>.Fail(raw.DiagnosticCode!, raw.Message!);
        }

        if (string.Equals(raw.Value, "true", StringComparison.Ordinal))
        {
            return OperationResult<bool>.Ok(true);
        }

        if (string.Equals(raw.Value, "false", StringComparison.Ordinal))
        {
            return OperationResult<bool>.Ok(false);
        }

        return OperationResult<bool>.Fail(
            "config_invalid_type",
            $"Field '{sectionName}.{key}' must be 'true' or 'false', got '{raw.Value}'.");
    }

    public static OperationResult<bool?> GetOptionalBool(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string?> raw = GetOptionalString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult<bool?>.Fail(raw.DiagnosticCode!, raw.Message!);
        }

        if (raw.Value is null)
        {
            return OperationResult<bool?>.Ok(null);
        }

        if (string.Equals(raw.Value, "true", StringComparison.Ordinal))
        {
            return OperationResult<bool?>.Ok(true);
        }

        if (string.Equals(raw.Value, "false", StringComparison.Ordinal))
        {
            return OperationResult<bool?>.Ok(false);
        }

        return OperationResult<bool?>.Fail(
            "config_invalid_type",
            $"Field '{sectionName}.{key}' must be 'true' or 'false', got '{raw.Value}'.");
    }

    public static OperationResult<StrictYamlMapping> GetRequiredMapping(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node) || node is not StrictYamlMapping child)
        {
            return OperationResult<StrictYamlMapping>.Fail(
                "config_missing_required",
                $"Required mapping '{sectionName}.{key}' is missing or invalid.");
        }

        return OperationResult<StrictYamlMapping>.Ok(child);
    }

    public static OperationResult<StrictYamlMapping?> GetOptionalMapping(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node) || node is StrictYamlScalar { IsNullLiteral: true })
        {
            return OperationResult<StrictYamlMapping?>.Ok(null);
        }

        if (node is not StrictYamlMapping child)
        {
            return OperationResult<StrictYamlMapping?>.Fail(
                "config_invalid_type",
                $"Optional mapping '{sectionName}.{key}' must be a mapping or null.");
        }

        return OperationResult<StrictYamlMapping?>.Ok(child);
    }

    public static OperationResult<IReadOnlyList<string>> GetStringList(
        StrictYamlMapping mapping,
        string key,
        string sectionName,
        bool required)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node))
        {
            return required
                ? OperationResult<IReadOnlyList<string>>.Fail("config_missing_required", $"Required sequence '{sectionName}.{key}' is missing.")
                : OperationResult<IReadOnlyList<string>>.Ok([]);
        }

        if (node is not StrictYamlSequence sequence)
        {
            return OperationResult<IReadOnlyList<string>>.Fail("config_invalid_type", $"Field '{sectionName}.{key}' must be a sequence.");
        }

        List<string> results = new(sequence.Items.Count);
        foreach (IStrictYamlNode item in sequence.Items)
        {
            if (item is not StrictYamlScalar { IsNullLiteral: false, Value: { Length: > 0 } value })
            {
                return OperationResult<IReadOnlyList<string>>.Fail(
                    "config_invalid_type",
                    $"Sequence '{sectionName}.{key}' must contain only non-empty string scalars.");
            }

            results.Add(value);
        }

        return OperationResult<IReadOnlyList<string>>.Ok(results);
    }

    private static OperationResult<IStrictYamlNode> ReadNode(IParser parser, string sourceName, int depth)
    {
        if (depth > MaximumNestingDepth)
        {
            return OperationResult<IStrictYamlNode>.Fail("config_yaml_invalid", $"YAML nesting depth exceeded {MaximumNestingDepth} in '{sourceName}'.");
        }

        ParsingEvent current = parser.Current!;
        return current switch
        {
            AnchorAlias => OperationResult<IStrictYamlNode>.Fail(
                "config_yaml_alias_rejected",
                $"YAML aliases and anchors are forbidden in '{sourceName}'."),
            Scalar scalar => ReadScalar(scalar, sourceName),
            MappingStart mappingStart => ReadMapping(parser, mappingStart, sourceName, depth + 1),
            SequenceStart sequenceStart => ReadSequence(parser, sequenceStart, sourceName, depth + 1),
            _ => OperationResult<IStrictYamlNode>.Fail(
                "config_yaml_invalid",
                $"Unexpected YAML token '{current.GetType().Name}' in '{sourceName}'."),
        };
    }

    private static OperationResult<IStrictYamlNode> ReadScalar(Scalar scalar, string sourceName)
    {
        if (!scalar.Anchor.IsEmpty)
        {
            return OperationResult<IStrictYamlNode>.Fail("config_yaml_alias_rejected", $"YAML anchors are forbidden in '{sourceName}'.");
        }

        bool isNullLiteral = scalar.Style == ScalarStyle.Plain
            && (string.IsNullOrEmpty(scalar.Value)
                || string.Equals(scalar.Value, "null", StringComparison.Ordinal)
                || string.Equals(scalar.Value, "~", StringComparison.Ordinal));

        return OperationResult<IStrictYamlNode>.Ok(new StrictYamlScalar(isNullLiteral ? null : scalar.Value, isNullLiteral));
    }

    private static OperationResult<IStrictYamlNode> ReadMapping(IParser parser, MappingStart start, string sourceName, int depth)
    {
        if (!start.Anchor.IsEmpty)
        {
            return OperationResult<IStrictYamlNode>.Fail("config_yaml_alias_rejected", $"YAML anchors are forbidden in '{sourceName}'.");
        }

        Dictionary<string, IStrictYamlNode> entries = new(StringComparer.Ordinal);
        while (parser.MoveNext())
        {
            if (parser.Current is MappingEnd)
            {
                return OperationResult<IStrictYamlNode>.Ok(new StrictYamlMapping(entries));
            }

            if (parser.Current is not Scalar keyScalar)
            {
                return OperationResult<IStrictYamlNode>.Fail(
                    "config_yaml_invalid",
                    $"Non-scalar YAML mapping key encountered in '{sourceName}'.");
            }

            string key = keyScalar.Value;
            if (string.Equals(key, "<<", StringComparison.Ordinal))
            {
                return OperationResult<IStrictYamlNode>.Fail(
                    "config_yaml_alias_rejected",
                    $"YAML merge key '<<' is forbidden in '{sourceName}'.");
            }

            if (!parser.MoveNext())
            {
                return OperationResult<IStrictYamlNode>.Fail(
                    "config_yaml_invalid",
                    $"Missing value for YAML key '{key}' in '{sourceName}'.");
            }

            OperationResult<IStrictYamlNode> valueResult = ReadNode(parser, sourceName, depth);
            if (!valueResult.IsSuccess)
            {
                return valueResult;
            }

            if (!entries.TryAdd(key, valueResult.Value!))
            {
                return OperationResult<IStrictYamlNode>.Fail(
                    "config_duplicate_key",
                    $"Duplicate YAML key '{key}' in '{sourceName}'.");
            }
        }

        return OperationResult<IStrictYamlNode>.Fail("config_yaml_invalid", $"Unterminated YAML mapping in '{sourceName}'.");
    }

    private static OperationResult<IStrictYamlNode> ReadSequence(IParser parser, SequenceStart start, string sourceName, int depth)
    {
        if (!start.Anchor.IsEmpty)
        {
            return OperationResult<IStrictYamlNode>.Fail("config_yaml_alias_rejected", $"YAML anchors are forbidden in '{sourceName}'.");
        }

        List<IStrictYamlNode> items = [];
        while (parser.MoveNext())
        {
            if (parser.Current is SequenceEnd)
            {
                return OperationResult<IStrictYamlNode>.Ok(new StrictYamlSequence(items));
            }

            OperationResult<IStrictYamlNode> itemResult = ReadNode(parser, sourceName, depth);
            if (!itemResult.IsSuccess)
            {
                return itemResult;
            }

            items.Add(itemResult.Value!);
        }

        return OperationResult<IStrictYamlNode>.Fail("config_yaml_invalid", $"Unterminated YAML sequence in '{sourceName}'.");
    }
}
