using System.Text.Json;

namespace Release.Application.Strategies;

public sealed class JsonSchemaContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private static readonly JsonElement UnrestrictedProperty = JsonElement.Parse("{}");
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public DifferKind Kind => DifferKind.JsonSchemas;

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Targets.Kind != Kind)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected schema files.");
        }

        List<ContractDiffEntry> findings = [];
        foreach (var entry in request.Targets.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.After is null)
            {
                findings.Add(ContractDiffEntry.Create(ContractDiffFamily.JsonSchemas, ContractDiffSeverity.Breaking,
                    "schema-removed", entry.Path, $"Removed JSON Schema file '{entry.Path}'.", path: entry.Path));
                continue;
            }

            string? previous = null;
            if (entry.Before is { } before && !before.HasSameContent(entry.After))
            {
                var baseText = await _gitObjectReader.ReadBlobTextAsync(
                    request.RepositoryRoot, request.BaseCommitOid, before.Path, cancellationToken);
                if (!baseText.IsSuccess)
                {
                    return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseText);
                }

                previous = baseText.Value;
            }

            var headText = await _gitObjectReader.ReadBlobTextAsync(
                request.RepositoryRoot, request.HeadCommitOid, entry.After.Path, cancellationToken);
            if (!headText.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headText);
            }

            OperationResult diffResult = DiffSchemaDocuments(entry.Path, previous, headText.Value!, findings);
            if (!diffResult.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(diffResult);
            }

            if (entry.Before is null)
            {
                findings.Add(ContractDiffEntry.Create(ContractDiffFamily.JsonSchemas, ContractDiffSeverity.Info,
                    "schema-added", entry.Path, $"Added JSON Schema file '{entry.Path}'.", path: entry.Path));
            }
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }

    private static OperationResult DiffSchemaDocuments(
        string schemaPath,
        string? baseJson,
        string headJson,
        List<ContractDiffEntry> findings)
    {
        try
        {
            using JsonDocument headDoc = JsonDocument.Parse(headJson);
            ValidateSchema(headDoc.RootElement);
            if (baseJson is not null)
            {
                using JsonDocument baseDoc = JsonDocument.Parse(baseJson);
                ValidateSchema(baseDoc.RootElement);
                CompareSchemaObject(schemaPath, "$", baseDoc.RootElement, headDoc.RootElement, findings);
            }

            return OperationResult.Ok();
        }
        catch (JsonException)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ContractDiffFailed,
                $"Invalid or unsupported input schema '{schemaPath}'.");
        }
    }

    private static void ValidateSchema(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException();
        }

        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (JsonProperty member in node.EnumerateObject())
        {
            if (!keys.Add(member.Name))
            {
                throw new JsonException();
            }

            switch (member.Name)
            {
                case "properties" when member.Value.ValueKind == JsonValueKind.Object:
                    ValidateProperties(member.Value);
                    break;
                case "required" when member.Value.ValueKind == JsonValueKind.Array:
                    if (member.Value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
                    {
                        throw new JsonException();
                    }

                    break;
                case "type" or "enum" or "$schema" or "$id" or "$comment" or "title" or "description" or "default" or "examples":
                    break;
                default:
                    throw new JsonException();
            }
        }

        _ = new SchemaInputDomain(node);
    }

    private static void ValidateProperties(JsonElement properties)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonProperty property in properties.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw new JsonException();
            }

            ValidateSchema(property.Value);
        }
    }

    private static void CompareSchemaObject(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings)
    {
        SchemaInputDomain before = new(baseNode);
        SchemaInputDomain after = new(headNode);
        CompareInputs(schemaPath, pointer, before, after, findings);
        bool compareObjectInputs = before.AcceptsObjects && after.AcceptsObjects;
        if (compareObjectInputs)
        {
            CompareRequiredArrays(schemaPath, pointer, baseNode, headNode, findings);
        }

        CompareProperties(schemaPath, pointer, baseNode, headNode, findings, compareObjectInputs);
    }

    private static void CompareRequiredArrays(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings)
    {
        HashSet<string> baseReq = ExtractStringArray(baseNode, "required");
        HashSet<string> headReq = ExtractStringArray(headNode, "required");

        foreach (string newlyRequired in headReq.Where(r => !baseReq.Contains(r)).OrderBy(r => r, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-required-added",
                $"{schemaPath}#{pointer}.{newlyRequired}",
                $"Property '{newlyRequired}' became required in '{schemaPath}'.",
                path: schemaPath));
        }
    }

    private static void CompareInputs(
        string schemaPath,
        string pointer,
        SchemaInputDomain before,
        SchemaInputDomain after,
        List<ContractDiffEntry> findings)
    {
        if (before.Values is { } previous && after.Values is { } current)
        {
            foreach (string removed in previous.Except(current).Order(StringComparer.Ordinal))
            {
                Add(ContractDiffSeverity.Breaking, "schema-enum-removed", $"Removed allowed enum value {removed}.");
            }

            foreach (string added in current.Except(previous).Order(StringComparer.Ordinal))
            {
                Add(ContractDiffSeverity.Info, "schema-enum-added", $"Added allowed enum value {added}.");
            }

            return;
        }

        string constraint = before.Values is not null || after.Values is not null ? "enum" : "type";
        if (!before.IsSubsetOf(after))
        {
            Add(ContractDiffSeverity.Breaking, $"schema-{constraint}-narrowed", "Previously accepted inputs are no longer valid.");
        }
        else if (!after.IsSubsetOf(before))
        {
            Add(ContractDiffSeverity.Info, $"schema-{constraint}-widened", "Additional inputs are now valid.");
        }

        void Add(ContractDiffSeverity severity, string kind, string summary) =>
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas, severity, kind, $"{schemaPath}#{pointer}", summary, path: schemaPath));
    }

    private static void CompareProperties(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings,
        bool compareObjectInputs)
    {
        Dictionary<string, JsonElement> baseProps = ExtractObjectProperties(baseNode, "properties");
        Dictionary<string, JsonElement> headProps = ExtractObjectProperties(headNode, "properties");

        foreach (string removed in baseProps.Keys.Where(k => !headProps.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-property-removed",
                $"{schemaPath}#{pointer}.{removed}",
                $"Removed schema property '{removed}' at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }

        foreach (string added in headProps.Keys.Where(k => !baseProps.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Info,
                "schema-property-added",
                $"{schemaPath}#{pointer}.{added}",
                $"Added schema property '{added}' at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }

        if (!compareObjectInputs)
        {
            return;
        }

        // Without a declaration, even a required property previously accepted any value.
        foreach (string name in headProps.Keys.Order(StringComparer.Ordinal))
        {
            JsonElement previous = baseProps.GetValueOrDefault(name, UnrestrictedProperty);
            CompareSchemaObject(schemaPath, $"{pointer}.{name}", previous, headProps[name], findings);
        }
    }

    private static HashSet<string> ExtractStringArray(JsonElement obj, string propertyName)
    {
        HashSet<string> values = new(StringComparer.Ordinal);
        if (!obj.TryGetProperty(propertyName, out JsonElement prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return values;
        }

        foreach (JsonElement item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
            {
                values.Add(text);
            }
        }

        return values;
    }

    private static Dictionary<string, JsonElement> ExtractObjectProperties(JsonElement obj, string propertyName)
    {
        Dictionary<string, JsonElement> map = new(StringComparer.Ordinal);
        if (!obj.TryGetProperty(propertyName, out JsonElement prop) || prop.ValueKind != JsonValueKind.Object)
        {
            return map;
        }

        foreach (JsonProperty entry in prop.EnumerateObject())
        {
            map[entry.Name] = entry.Value;
        }

        return map;
    }
}
