using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Primitives;

namespace Release.Cli.Differs;

internal sealed class JsonSchemaContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public string Kind => "json-schemas";

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.BaseCommitOid is null)
        {
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.Ok([]);
        }

        string? prefix = request.DifferConfig.Root?.Value;
        OperationResult<IReadOnlyList<SafeRelativePath>> baseFiles = await ListSchemaFilesAsync(request.RepositoryRoot, request.BaseCommitOid.Value, prefix, request.DifferConfig.Paths, cancellationToken);
        OperationResult<IReadOnlyList<SafeRelativePath>> headFiles = await ListSchemaFilesAsync(request.RepositoryRoot, request.HeadCommitOid, prefix, request.DifferConfig.Paths, cancellationToken);
        if (!baseFiles.IsSuccess)
        {
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(baseFiles);
        }

        if (!headFiles.IsSuccess)
        {
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(headFiles);
        }

        HashSet<string> baseSet = baseFiles.Value!.Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        HashSet<string> headSet = headFiles.Value!.Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        List<ContractDiffEntry> findings = [];

        foreach (string removed in baseSet.Where(p => !headSet.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-removed",
                removed,
                $"Removed JSON Schema file '{removed}'.",
                path: removed));
        }

        foreach (string added in headSet.Where(p => !baseSet.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Info,
                "schema-added",
                added,
                $"Added JSON Schema file '{added}'.",
                path: added));
        }

        foreach (string shared in baseSet.Where(headSet.Contains).OrderBy(p => p, StringComparer.Ordinal))
        {
            SafeRelativePath relPath = new(shared);
            OperationResult<string> baseText = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.BaseCommitOid.Value, relPath, cancellationToken);
            OperationResult<string> headText = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.HeadCommitOid, relPath, cancellationToken);
            if (!baseText.IsSuccess)
            {
                return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(baseText);
            }

            if (!headText.IsSuccess)
            {
                return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(headText);
            }

            OperationResult diffResult = DiffSchemaDocuments(shared, baseText.Value!, headText.Value!, findings);
            if (!diffResult.IsSuccess)
            {
                return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(diffResult);
            }
        }

        return OperationResult<IReadOnlyList<ContractDiffEntry>>.Ok(findings);
    }

    private async Task<OperationResult<IReadOnlyList<SafeRelativePath>>> ListSchemaFilesAsync(
        string repoRoot,
        GitOid oid,
        string? rootPrefix,
        IReadOnlyList<SafeRelativePath> explicitPaths,
        CancellationToken cancellationToken)
    {
        if (explicitPaths.Count > 0)
        {
            List<SafeRelativePath> present = [];
            foreach (SafeRelativePath path in explicitPaths)
            {
                OperationResult<bool> exists = await _gitObjectReader.FileExistsAtCommitAsync(repoRoot, oid, path, cancellationToken);
                if (!exists.IsSuccess)
                {
                    return OperationResult<IReadOnlyList<SafeRelativePath>>.FailFrom(exists);
                }

                if (exists.Value)
                {
                    present.Add(path);
                }
            }

            return OperationResult<IReadOnlyList<SafeRelativePath>>.Ok(present);
        }

        OperationResult<IReadOnlyList<SafeRelativePath>> listed = await _gitObjectReader.ListTreeFilesAsync(repoRoot, oid, rootPrefix, cancellationToken);
        if (!listed.IsSuccess)
        {
            return listed;
        }

        return OperationResult<IReadOnlyList<SafeRelativePath>>.Ok(
            listed.Value!.Where(p => p.Value.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList());
    }

    private static OperationResult DiffSchemaDocuments(
        string schemaPath,
        string baseJson,
        string headJson,
        List<ContractDiffEntry> findings)
    {
        try
        {
            using JsonDocument baseDoc = JsonDocument.Parse(baseJson);
            using JsonDocument headDoc = JsonDocument.Parse(headJson);
            CompareSchemaObject(schemaPath, "$", baseDoc.RootElement, headDoc.RootElement, findings);
            return OperationResult.Ok();
        }
        catch (JsonException ex)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ContractDiffFailed,
                $"Invalid JSON Schema '{schemaPath}': {ex.Message}");
        }
    }

    private static void CompareSchemaObject(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings)
    {
        if (baseNode.ValueKind != JsonValueKind.Object || headNode.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        CompareRequiredArrays(schemaPath, pointer, baseNode, headNode, findings);
        CompareEnumArrays(schemaPath, pointer, baseNode, headNode, findings);
        CompareTypes(schemaPath, pointer, baseNode, headNode, findings);
        CompareProperties(schemaPath, pointer, baseNode, headNode, findings);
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
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-required-added",
                $"{schemaPath}#{pointer}.{newlyRequired}",
                $"Property '{newlyRequired}' became required in '{schemaPath}'.",
                path: schemaPath));
        }
    }

    private static void CompareEnumArrays(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings)
    {
        HashSet<string> baseEnum = ExtractRawArrayValues(baseNode, "enum");
        HashSet<string> headEnum = ExtractRawArrayValues(headNode, "enum");

        foreach (string removedVal in baseEnum.Where(v => !headEnum.Contains(v)).OrderBy(v => v, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-enum-removed",
                $"{schemaPath}#{pointer}",
                $"Removed allowed enum value {removedVal} at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }

        foreach (string addedVal in headEnum.Where(v => !baseEnum.Contains(v)).OrderBy(v => v, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Info,
                "schema-enum-added",
                $"{schemaPath}#{pointer}",
                $"Added allowed enum value {addedVal} at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }
    }

    private static void CompareTypes(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings)
    {
        HashSet<string> baseTypes = ExtractTypeSet(baseNode);
        HashSet<string> headTypes = ExtractTypeSet(headNode);
        if (baseTypes.Count == 0 || headTypes.Count == 0)
        {
            return;
        }

        foreach (string removedType in baseTypes.Where(t => !headTypes.Contains(t)).OrderBy(t => t, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-type-narrowed",
                $"{schemaPath}#{pointer}",
                $"Removed allowed JSON type '{removedType}' at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }
    }

    private static void CompareProperties(
        string schemaPath,
        string pointer,
        JsonElement baseNode,
        JsonElement headNode,
        List<ContractDiffEntry> findings)
    {
        Dictionary<string, JsonElement> baseProps = ExtractObjectProperties(baseNode, "properties");
        Dictionary<string, JsonElement> headProps = ExtractObjectProperties(headNode, "properties");

        foreach (string removed in baseProps.Keys.Where(k => !headProps.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Breaking,
                "schema-property-removed",
                $"{schemaPath}#{pointer}.{removed}",
                $"Removed schema property '{removed}' at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }

        foreach (string added in headProps.Keys.Where(k => !baseProps.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.JsonSchemas,
                ContractDiffSeverity.Info,
                "schema-property-added",
                $"{schemaPath}#{pointer}.{added}",
                $"Added schema property '{added}' at '{pointer}' in '{schemaPath}'.",
                path: schemaPath));
        }

        foreach (string shared in baseProps.Keys.Where(headProps.ContainsKey).OrderBy(k => k, StringComparer.Ordinal))
        {
            CompareSchemaObject(schemaPath, $"{pointer}.{shared}", baseProps[shared], headProps[shared], findings);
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

    private static HashSet<string> ExtractRawArrayValues(JsonElement obj, string propertyName)
    {
        HashSet<string> values = new(StringComparer.Ordinal);
        if (!obj.TryGetProperty(propertyName, out JsonElement prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return values;
        }

        foreach (JsonElement item in prop.EnumerateArray())
        {
            values.Add(item.GetRawText());
        }

        return values;
    }

    private static HashSet<string> ExtractTypeSet(JsonElement obj)
    {
        HashSet<string> types = new(StringComparer.Ordinal);
        if (!obj.TryGetProperty("type", out JsonElement typeProp))
        {
            return types;
        }

        if (typeProp.ValueKind == JsonValueKind.String && typeProp.GetString() is { } single)
        {
            types.Add(single);
        }
        else if (typeProp.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in typeProp.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
                {
                    types.Add(text);
                }
            }
        }

        return types;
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
