using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Release.Infrastructure.Yaml;

internal static class StrictYamlParser
{
    private const int MaximumNestingDepth = 32;

    public static OperationResult<StrictYamlMapping> ParseMapping(string yamlContent, string sourceName)
    {
        if (string.IsNullOrWhiteSpace(yamlContent))
        {
            return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigEmpty, $"YAML source '{sourceName}' is empty.");
        }

        try
        {
            using StringReader reader = new(yamlContent);
            Parser parser = new(reader);

            if (!parser.MoveNext() || parser.Current is not StreamStart)
            {
                return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigYamlInvalid, $"YAML source '{sourceName}' does not begin with a valid stream.");
            }

            if (!parser.MoveNext() || parser.Current is not DocumentStart)
            {
                return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigYamlInvalid, $"YAML source '{sourceName}' contains no YAML document.");
            }

            if (!parser.MoveNext())
            {
                return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigYamlInvalid, $"YAML source '{sourceName}' ended unexpectedly.");
            }

            OperationResult<IStrictYamlNode> rootResult = ReadNode(parser, sourceName, depth: 0);
            if (!rootResult.IsSuccess)
            {
                return OperationResult.FailFrom<StrictYamlMapping>(rootResult);
            }

            if (rootResult.Value is not StrictYamlMapping rootMapping)
            {
                return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigYamlInvalid, $"YAML root of '{sourceName}' must be a mapping.");
            }

            if (parser.MoveNext() && parser.Current is DocumentEnd && parser.MoveNext() && parser.Current is not StreamEnd)
            {
                return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigYamlInvalid, $"YAML source '{sourceName}' must contain exactly one document.");
            }

            return OperationResult.Ok<StrictYamlMapping>(rootMapping);
        }
        catch (YamlException ex)
        {
            return OperationResult.Fail<StrictYamlMapping>(DiagnosticCodes.ConfigYamlInvalid, $"YAML syntax error in '{sourceName}': {ex.Message}");
        }
    }

    public static OperationResult ValidateAllowedKeys(
        StrictYamlMapping mapping,
        string sectionName,
        HashSet<string> allowedKeys)
    {
        string? unknownKey = mapping.Entries.Keys.FirstOrDefault(key => !allowedKeys.Contains(key));
        return unknownKey is not null
            ? OperationResult.Fail(DiagnosticCodes.ConfigUnknownKey, $"Unknown configuration key '{sectionName}.{unknownKey}'.")
            : OperationResult.Ok();
    }

    public static OperationResult<string> GetRequiredString(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node)
            || node is not StrictYamlScalar { IsNullLiteral: false, Value: { Length: > 0 } value })
        {
            return OperationResult.Fail<string>(
                DiagnosticCodes.ConfigMissingRequired,
                $"Required string '{sectionName}.{key}' is missing or empty.");
        }

        return OperationResult.Ok<string>(value);
    }

    public static OperationResult<string?> GetOptionalString(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node))
        {
            return OperationResult.Ok<string?>(null);
        }

        if (node is StrictYamlScalar { IsNullLiteral: true })
        {
            return OperationResult.Ok<string?>(null);
        }

        if (node is StrictYamlScalar { Value: { Length: > 0 } value })
        {
            return OperationResult.Ok<string?>(value);
        }

        return OperationResult.Fail<string?>(
            DiagnosticCodes.ConfigInvalidType,
            $"Optional field '{sectionName}.{key}' must be a non-empty string or null.");
    }

    public static OperationResult<int> GetRequiredInt(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string> raw = GetRequiredString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<int>(raw);
        }

        if (!int.TryParse(raw.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return OperationResult.Fail<int>(
                DiagnosticCodes.ConfigInvalidType,
                $"Field '{sectionName}.{key}' must be an integer, got '{raw.Value}'.");
        }

        return OperationResult.Ok<int>(parsed);
    }

    public static OperationResult<int?> GetOptionalInt(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string?> raw = GetOptionalString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<int?>(raw);
        }

        if (raw.Value is null)
        {
            return OperationResult.Ok<int?>(null);
        }

        if (!int.TryParse(raw.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return OperationResult.Fail<int?>(
                DiagnosticCodes.ConfigInvalidType,
                $"Field '{sectionName}.{key}' must be an integer, got '{raw.Value}'.");
        }

        return OperationResult.Ok<int?>(parsed);
    }

    public static OperationResult<bool> GetRequiredBool(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string> raw = GetRequiredString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<bool>(raw);
        }

        if (string.Equals(raw.Value, "true", StringComparison.Ordinal))
        {
            return OperationResult.Ok<bool>(true);
        }

        if (string.Equals(raw.Value, "false", StringComparison.Ordinal))
        {
            return OperationResult.Ok<bool>(false);
        }

        return OperationResult.Fail<bool>(
            DiagnosticCodes.ConfigInvalidType,
            $"Field '{sectionName}.{key}' must be 'true' or 'false', got '{raw.Value}'.");
    }

    public static OperationResult<bool?> GetOptionalBool(StrictYamlMapping mapping, string key, string sectionName)
    {
        OperationResult<string?> raw = GetOptionalString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<bool?>(raw);
        }

        if (raw.Value is null)
        {
            return OperationResult.Ok<bool?>(null);
        }

        if (string.Equals(raw.Value, "true", StringComparison.Ordinal))
        {
            return OperationResult.Ok<bool?>(true);
        }

        if (string.Equals(raw.Value, "false", StringComparison.Ordinal))
        {
            return OperationResult.Ok<bool?>(false);
        }

        return OperationResult.Fail<bool?>(
            DiagnosticCodes.ConfigInvalidType,
            $"Field '{sectionName}.{key}' must be 'true' or 'false', got '{raw.Value}'.");
    }

    public static OperationResult<StrictYamlMapping> GetRequiredMapping(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node) || node is not StrictYamlMapping child)
        {
            return OperationResult.Fail<StrictYamlMapping>(
                DiagnosticCodes.ConfigMissingRequired,
                $"Required mapping '{sectionName}.{key}' is missing or invalid.");
        }

        return OperationResult.Ok<StrictYamlMapping>(child);
    }

    public static OperationResult<StrictYamlMapping?> GetOptionalMapping(StrictYamlMapping mapping, string key, string sectionName)
    {
        if (!mapping.Entries.TryGetValue(key, out IStrictYamlNode? node) || node is StrictYamlScalar { IsNullLiteral: true })
        {
            return OperationResult.Ok<StrictYamlMapping?>(null);
        }

        if (node is not StrictYamlMapping child)
        {
            return OperationResult.Fail<StrictYamlMapping?>(
                DiagnosticCodes.ConfigInvalidType,
                $"Optional mapping '{sectionName}.{key}' must be a mapping or null.");
        }

        return OperationResult.Ok<StrictYamlMapping?>(child);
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
                ? OperationResult.Fail<IReadOnlyList<string>>(DiagnosticCodes.ConfigMissingRequired, $"Required sequence '{sectionName}.{key}' is missing.")
                : OperationResult.Ok<IReadOnlyList<string>>([]);
        }

        if (node is not StrictYamlSequence sequence)
        {
            return OperationResult.Fail<IReadOnlyList<string>>(DiagnosticCodes.ConfigInvalidType, $"Field '{sectionName}.{key}' must be a sequence.");
        }

        List<string> results = new(sequence.Items.Count);
        foreach (IStrictYamlNode item in sequence.Items)
        {
            if (item is not StrictYamlScalar { IsNullLiteral: false, Value: { Length: > 0 } value })
            {
                return OperationResult.Fail<IReadOnlyList<string>>(
                    DiagnosticCodes.ConfigInvalidType,
                    $"Sequence '{sectionName}.{key}' must contain only non-empty string scalars.");
            }

            results.Add(value);
        }

        return OperationResult.Ok<IReadOnlyList<string>>(results);
    }

    private static OperationResult<IStrictYamlNode> ReadNode(IParser parser, string sourceName, int depth)
    {
        if (depth > MaximumNestingDepth)
        {
            return OperationResult.Fail<IStrictYamlNode>(DiagnosticCodes.ConfigYamlInvalid, $"YAML nesting depth exceeded {MaximumNestingDepth} in '{sourceName}'.");
        }

        ParsingEvent current = parser.Current!;
        return current switch
        {
            AnchorAlias => OperationResult.Fail<IStrictYamlNode>(
                DiagnosticCodes.ConfigYamlAliasRejected,
                $"YAML aliases and anchors are forbidden in '{sourceName}'."),
            Scalar scalar => ReadScalar(scalar, sourceName),
            MappingStart mappingStart => ReadMapping(parser, mappingStart, sourceName, depth + 1),
            SequenceStart sequenceStart => ReadSequence(parser, sequenceStart, sourceName, depth + 1),
            _ => OperationResult.Fail<IStrictYamlNode>(
                DiagnosticCodes.ConfigYamlInvalid,
                $"Unexpected YAML token '{current.GetType().Name}' in '{sourceName}'."),
        };
    }

    private static OperationResult<IStrictYamlNode> ReadScalar(Scalar scalar, string sourceName)
    {
        if (!scalar.Anchor.IsEmpty)
        {
            return OperationResult.Fail<IStrictYamlNode>(DiagnosticCodes.ConfigYamlAliasRejected, $"YAML anchors are forbidden in '{sourceName}'.");
        }

        bool isNullLiteral = scalar.Style == ScalarStyle.Plain
            && (string.IsNullOrEmpty(scalar.Value)
                || string.Equals(scalar.Value, "null", StringComparison.Ordinal)
                || string.Equals(scalar.Value, "~", StringComparison.Ordinal));

        return OperationResult.Ok<IStrictYamlNode>(new StrictYamlScalar(isNullLiteral ? null : scalar.Value, isNullLiteral));
    }

    private static OperationResult<IStrictYamlNode> ReadMapping(IParser parser, MappingStart start, string sourceName, int depth)
    {
        if (!start.Anchor.IsEmpty)
        {
            return OperationResult.Fail<IStrictYamlNode>(DiagnosticCodes.ConfigYamlAliasRejected, $"YAML anchors are forbidden in '{sourceName}'.");
        }

        Dictionary<string, IStrictYamlNode> entries = new(StringComparer.Ordinal);
        while (parser.MoveNext())
        {
            if (parser.Current is MappingEnd)
            {
                return OperationResult.Ok<IStrictYamlNode>(new StrictYamlMapping(entries));
            }

            if (parser.Current is not Scalar keyScalar)
            {
                return OperationResult.Fail<IStrictYamlNode>(
                    DiagnosticCodes.ConfigYamlInvalid,
                    $"Non-scalar YAML mapping key encountered in '{sourceName}'.");
            }

            string key = keyScalar.Value;
            if (string.Equals(key, "<<", StringComparison.Ordinal))
            {
                return OperationResult.Fail<IStrictYamlNode>(
                    DiagnosticCodes.ConfigYamlAliasRejected,
                    $"YAML merge key '<<' is forbidden in '{sourceName}'.");
            }

            if (!parser.MoveNext())
            {
                return OperationResult.Fail<IStrictYamlNode>(
                    DiagnosticCodes.ConfigYamlInvalid,
                    $"Missing value for YAML key '{key}' in '{sourceName}'.");
            }

            OperationResult<IStrictYamlNode> valueResult = ReadNode(parser, sourceName, depth);
            if (!valueResult.IsSuccess)
            {
                return valueResult;
            }

            if (!entries.TryAdd(key, valueResult.Value!))
            {
                return OperationResult.Fail<IStrictYamlNode>(
                    DiagnosticCodes.ConfigDuplicateKey,
                    $"Duplicate YAML key '{key}' in '{sourceName}'.");
            }
        }

        return OperationResult.Fail<IStrictYamlNode>(DiagnosticCodes.ConfigYamlInvalid, $"Unterminated YAML mapping in '{sourceName}'.");
    }

    private static OperationResult<IStrictYamlNode> ReadSequence(IParser parser, SequenceStart start, string sourceName, int depth)
    {
        if (!start.Anchor.IsEmpty)
        {
            return OperationResult.Fail<IStrictYamlNode>(DiagnosticCodes.ConfigYamlAliasRejected, $"YAML anchors are forbidden in '{sourceName}'.");
        }

        List<IStrictYamlNode> items = [];
        while (parser.MoveNext())
        {
            if (parser.Current is SequenceEnd)
            {
                return OperationResult.Ok<IStrictYamlNode>(new StrictYamlSequence(items));
            }

            OperationResult<IStrictYamlNode> itemResult = ReadNode(parser, sourceName, depth);
            if (!itemResult.IsSuccess)
            {
                return itemResult;
            }

            items.Add(itemResult.Value!);
        }

        return OperationResult.Fail<IStrictYamlNode>(DiagnosticCodes.ConfigYamlInvalid, $"Unterminated YAML sequence in '{sourceName}'.");
    }
}
