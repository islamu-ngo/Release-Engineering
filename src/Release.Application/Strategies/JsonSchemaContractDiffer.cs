using System.Text.Json;

namespace Release.Application.Strategies;

public sealed class JsonSchemaContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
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
            SupportedSchema head = SupportedSchema.Parse(headJson);
            if (baseJson is not null)
            {
                var baseline = string.Equals(baseJson, headJson, StringComparison.Ordinal) ? head : SupportedSchema.Parse(baseJson);
                new Comparison(schemaPath, findings).Compare([], baseline, head);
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

    private sealed class Comparison(string schemaPath, List<ContractDiffEntry> findings)
    {
        public void Compare(string[] segments, SupportedSchema before, SupportedSchema after)
        {
            CompareInputs(segments, before.Domain, after.Domain);
            bool compareObjects = before.Domain.AcceptsObjects && after.Domain.AcceptsObjects;
            if (compareObjects)
            {
                foreach (string name in after.Required.Except(before.Required, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    Add([.. segments, name], ContractDiffSeverity.Breaking, "schema-required-added",
                        $"Property '{name}' became required in '{schemaPath}'.");
                }
            }

            foreach (string name in before.PropertyNames.Except(after.PropertyNames, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                Add([.. segments, name], ContractDiffSeverity.Breaking, "schema-property-removed",
                    $"Removed schema property '{name}' at '{Location(segments)}' in '{schemaPath}'.");
            }

            foreach (string name in after.PropertyNames.Except(before.PropertyNames, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                Add([.. segments, name], ContractDiffSeverity.Info, "schema-property-added",
                    $"Added schema property '{name}' at '{Location(segments)}' in '{schemaPath}'.");
            }

            if (compareObjects)
            {
                foreach (string name in after.PropertyNames.Order(StringComparer.Ordinal))
                {
                    Compare([.. segments, name], before.Property(name), after.Property(name));
                }
            }
        }

        private void CompareInputs(string[] segments, SchemaInputDomain before, SchemaInputDomain after)
        {
            if (before.Values is { } previous && after.Values is { } current)
            {
                foreach (string removed in previous.Except(current).Order(StringComparer.Ordinal))
                {
                    Add(segments, ContractDiffSeverity.Breaking, "schema-enum-removed", $"Removed allowed enum value {removed}.");
                }

                foreach (string added in current.Except(previous).Order(StringComparer.Ordinal))
                {
                    Add(segments, ContractDiffSeverity.Info, "schema-enum-added", $"Added allowed enum value {added}.");
                }

                return;
            }

            string constraint = before.Values is not null || after.Values is not null ? "enum" : "type";
            if (!before.IsSubsetOf(after))
            {
                Add(segments, ContractDiffSeverity.Breaking, $"schema-{constraint}-narrowed", "Previously accepted inputs are no longer valid.");
            }
            else if (!after.IsSubsetOf(before))
            {
                Add(segments, ContractDiffSeverity.Info, $"schema-{constraint}-widened", "Additional inputs are now valid.");
            }
        }

        private void Add(string[] segments, ContractDiffSeverity severity, string kind, string summary) =>
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.JsonSchemas, severity, kind, $"{schemaPath}#{Location(segments)}", summary, path: schemaPath));

        private static string Location(string[] segments) => "$" + string.Concat(segments.Select(FormatSegment));

        private static string FormatSegment(string name)
        {
            bool simple = name.Length != 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_')
                && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
            return simple ? "." + name : $"[\"{JsonEncodedText.Encode(name)}\"]";
        }
    }
}
