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
        if (request.BaseCommitOid is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        if (request.Targets is not FileSelection files)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected schema files.");
        }

        string? prefix = files.Root?.Value;
        OperationResult<IReadOnlyList<GitTreeFile>> baseFiles = await ListSchemaFilesAsync(request.RepositoryRoot, request.BaseCommitOid.Value, prefix, files.Paths, cancellationToken);
        OperationResult<IReadOnlyList<GitTreeFile>> headFiles = await ListSchemaFilesAsync(request.RepositoryRoot, request.HeadCommitOid, prefix, files.Paths, cancellationToken);
        if (!baseFiles.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseFiles);
        }

        if (!headFiles.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headFiles);
        }

        var baseIndex = baseFiles.Value!.ToDictionary(file => file.Path.Value, StringComparer.Ordinal);
        var headIndex = headFiles.Value!.ToDictionary(file => file.Path.Value, StringComparer.Ordinal);
        var baseSet = baseIndex.Keys;
        var headSet = headIndex.Keys;
        List<ContractDiffEntry> findings = [];

        foreach (string removed in baseSet.Where(p => !headSet.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-removed",
                removed,
                $"Removed JSON Schema file '{removed}'.",
                path: removed));
        }

        foreach (string added in headSet.Where(p => !baseSet.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
        {
            var schema = await _gitObjectReader.ReadBlobTextAsync(
                request.RepositoryRoot, request.HeadCommitOid, headIndex[added].Path, cancellationToken);
            if (!schema.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(schema);
            }

            var validation = DiffSchemaDocuments(added, baseJson: null, schema.Value!, findings);
            if (!validation.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(validation);
            }

            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Info,
                "schema-added",
                added,
                $"Added JSON Schema file '{added}'.",
                path: added));
        }

        foreach (string shared in baseSet.Where(headSet.Contains).OrderBy(p => p, StringComparer.Ordinal))
        {
            SafeRelativePath relPath = baseIndex[shared].Path;
            OperationResult<string> baseText = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.BaseCommitOid.Value, relPath, cancellationToken);
            bool unchanged = baseIndex[shared].HasSameContent(headIndex[shared]);
            var headText = unchanged ? baseText : await _gitObjectReader.ReadBlobTextAsync(
                request.RepositoryRoot, request.HeadCommitOid, relPath, cancellationToken);
            if (!baseText.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseText);
            }

            if (!headText.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headText);
            }

            OperationResult diffResult = DiffSchemaDocuments(shared, unchanged ? null : baseText.Value, headText.Value!, findings);
            if (!diffResult.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(diffResult);
            }
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }

    private async Task<OperationResult<IReadOnlyList<GitTreeFile>>> ListSchemaFilesAsync(
        string repoRoot,
        GitOid oid,
        string? rootPrefix,
        IReadOnlyList<SafeRelativePath> explicitPaths,
        CancellationToken cancellationToken)
    {
        if (explicitPaths.Count > 0)
        {
            List<GitTreeFile> present = [];
            foreach (SafeRelativePath path in explicitPaths)
            {
                OperationResult<bool> exists = await _gitObjectReader.FileExistsAtCommitAsync(repoRoot, oid, path, cancellationToken);
                if (!exists.IsSuccess)
                {
                    return OperationResult.FailFrom<IReadOnlyList<GitTreeFile>>(exists);
                }

                if (exists.Value)
                {
                    present.Add(new GitTreeFile(path, BlobOid: null));
                }
            }

            return OperationResult.Ok<IReadOnlyList<GitTreeFile>>(present);
        }

        OperationResult<IReadOnlyList<GitTreeFile>> listed = await _gitObjectReader.ListTreeFilesAsync(repoRoot, oid, rootPrefix, cancellationToken);
        if (!listed.IsSuccess)
        {
            return listed;
        }

        return OperationResult.Ok<IReadOnlyList<GitTreeFile>>(
            listed.Value!.Where(p => p.Path.Value.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList());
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
