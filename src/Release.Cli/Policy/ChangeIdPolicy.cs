using System.Globalization;
using System.Text;
using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Core.Values;
using Release.Cli.Yaml;

namespace Release.Cli.Policy;

internal static class ChangeIdPolicy
{
    private static readonly HashSet<string> FragmentKeys =
    [
        "schemaVersion",
        "id",
        "type",
        "scope",
        "group",
        "title",
        "summary",
        "backport",
        "impacts",
    ];

    private static readonly HashSet<string> ImpactKeys =
    [
        "category",
        "disposition",
        "detail",
        "reference",
    ];

    public static OperationResult<ChangeId> AllocateNextId(int year, IEnumerable<string> existingIds)
    {
        int maxSequence = 0;
        foreach (string candidate in existingIds)
        {
            OperationResult<ChangeId> parsed = ChangeId.Parse(candidate);
            if (!parsed.IsSuccess)
            {
                return OperationResult.FailFrom<ChangeId>(parsed);
            }

            ReadOnlySpan<char> sequence = candidate.AsSpan(candidate.LastIndexOf('-') + 1);
            maxSequence = Math.Max(maxSequence, int.Parse(sequence, NumberStyles.None, CultureInfo.InvariantCulture));
        }

        string next = string.Create(CultureInfo.InvariantCulture, $"CHG-{year:D4}-{maxSequence + 1:D4}");
        return ChangeId.Parse(next);
    }

    public static OperationResult<ChangeFragment> ParseFragment(string yamlContent, string sourceName)
    {
        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!parsed.IsSuccess)
        {
            return OperationResult.FailFrom<ChangeFragment>(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "fragment", FragmentKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.FailFrom<ChangeFragment>(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "fragment");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult.Fail<ChangeFragment>(DiagnosticCodes.ConfigSchemaUnsupported, $"Fragment '{sourceName}' requires schemaVersion 1.");
        }

        OperationResult<string> rawId = StrictYamlParser.GetRequiredString(root, "id", "fragment");
        OperationResult<string> type = StrictYamlParser.GetRequiredString(root, "type", "fragment");
        OperationResult<string> scope = StrictYamlParser.GetRequiredString(root, "scope", "fragment");
        OperationResult<string> group = StrictYamlParser.GetRequiredString(root, "group", "fragment");
        OperationResult<string> title = StrictYamlParser.GetRequiredString(root, "title", "fragment");
        OperationResult<string> summary = StrictYamlParser.GetRequiredString(root, "summary", "fragment");
        OperationResult<bool?> backport = StrictYamlParser.GetOptionalBool(root, "backport", "fragment");

        OperationResult? failure = new OperationResult[]
        {
            rawId,
            type,
            scope,
            group,
            title,
            summary,
            backport,
        }.FirstOrDefault(r => !r.IsSuccess);

        if (failure is not null)
        {
            return OperationResult.FailFrom<ChangeFragment>(failure);
        }

        OperationResult<ChangeId> changeId = ChangeId.Parse(rawId.Value);
        if (!changeId.IsSuccess)
        {
            return OperationResult.FailFrom<ChangeFragment>(changeId);
        }

        OperationResult<IReadOnlyList<ChangeImpactEntry>> impacts = ParseImpacts(root, changeId.Value.Value);
        if (!impacts.IsSuccess)
        {
            return OperationResult.FailFrom<ChangeFragment>(impacts);
        }

        return OperationResult.Ok<ChangeFragment>(new ChangeFragment(
            schema.Value,
            changeId.Value,
            type.Value!,
            scope.Value!,
            group.Value!,
            title.Value!,
            summary.Value!,
            backport.Value ?? false,
            impacts.Value!));
    }

    public static string FormatFragmentYaml(ChangeFragment fragment)
    {
        StringBuilder sb = new();
        sb.Append("schemaVersion: ").Append(fragment.SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("id: ").Append(fragment.Id.Value).Append('\n');
        sb.Append("type: ").Append(fragment.Type).Append('\n');
        sb.Append("scope: ").Append(fragment.Scope).Append('\n');
        sb.Append("group: ").Append(EscapeYamlScalar(fragment.Group)).Append('\n');
        sb.Append("title: ").Append(EscapeYamlScalar(fragment.Title)).Append('\n');
        sb.Append("summary: ").Append(EscapeYamlScalar(fragment.Summary)).Append('\n');
        sb.Append("backport: ").Append(fragment.Backport ? "true" : "false").Append('\n');
        sb.Append("impacts: []\n");
        return sb.ToString();
    }

    internal static OperationResult<IReadOnlyList<ChangeImpactEntry>> ParseImpacts(StrictYamlMapping mapping, string? defaultChangeId)
    {
        if (!mapping.Entries.TryGetValue("impacts", out IStrictYamlNode? node) || node is StrictYamlScalar { IsNullLiteral: true })
        {
            return OperationResult.Ok<IReadOnlyList<ChangeImpactEntry>>([]);
        }

        if (node is not StrictYamlSequence sequence)
        {
            return OperationResult.Fail<IReadOnlyList<ChangeImpactEntry>>(DiagnosticCodes.ConfigInvalidType, "impacts must be a YAML sequence.");
        }

        List<ChangeImpactEntry> entries = new(sequence.Items.Count);
        foreach (IStrictYamlNode item in sequence.Items)
        {
            if (item is not StrictYamlMapping impactMap)
            {
                return OperationResult.Fail<IReadOnlyList<ChangeImpactEntry>>(DiagnosticCodes.ConfigInvalidType, "Each impact entry must be a mapping.");
            }

            OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(impactMap, "impacts[]", ImpactKeys);
            if (!keyCheck.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ChangeImpactEntry>>(keyCheck);
            }

            OperationResult<string> category = StrictYamlParser.GetRequiredString(impactMap, "category", "impacts[]");
            OperationResult<string> disposition = StrictYamlParser.GetRequiredString(impactMap, "disposition", "impacts[]");
            OperationResult<string> detail = StrictYamlParser.GetRequiredString(impactMap, "detail", "impacts[]");
            OperationResult<string> reference = StrictYamlParser.GetRequiredString(impactMap, "reference", "impacts[]");

            OperationResult? fail = new[]
            {
                category,
                disposition,
                detail,
                reference,
            }.FirstOrDefault(r => !r.IsSuccess);

            if (fail is not null)
            {
                return OperationResult.FailFrom<IReadOnlyList<ChangeImpactEntry>>(fail);
            }

            entries.Add(new ChangeImpactEntry(
                category.Value!,
                disposition.Value!,
                detail.Value!,
                reference.Value!,
                defaultChangeId));
        }

        return OperationResult.Ok<IReadOnlyList<ChangeImpactEntry>>(entries);
    }

    private static string EscapeYamlScalar(string value)
    {
        string escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }
}
