using System.Globalization;
using System.Text;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Yaml;

namespace Release.Cli.Policy;

internal sealed class ChangeIdPolicy(TimeProvider? timeProvider = null)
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

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<OperationResult<(ChangeId Id, string Path)>> CreateAsync(
        string versionTree, string releaseDirectory, Func<ChangeId, ChangeFragment> createFragment, CancellationToken cancellationToken)
    {
        int year = _timeProvider.GetUtcNow().Year;
        string reservation = Path.Combine(versionTree, $".allocate-{year:D4}.lock");
        try
        {
            Directory.CreateDirectory(versionTree);
            await using FileStream? lease = Reserve(reservation);
            if (lease is null)
            {
                return OperationResult<(ChangeId, string)>.Fail(
                    "change_allocation_busy", "Cannot acquire the change ID reservation for this year.");
            }

            string changes = Path.Combine(releaseDirectory, "changes");
            var allocation = AllocateNextId(versionTree, changes, year);
            if (!allocation.IsSuccess)
            {
                return OperationResult<(ChangeId, string)>.FailFrom(allocation);
            }

            ChangeFragment fragment = createFragment(allocation.Value);
            string path = Path.Combine(changes, $"{fragment.Id.Value}.yaml");
            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                path, Encoding.UTF8.GetBytes(FormatFragmentYaml(fragment)), overwrite: false, cancellationToken: cancellationToken);
            return write.IsSuccess
                ? OperationResult<(ChangeId, string)>.Ok((fragment.Id, path))
                : OperationResult<(ChangeId, string)>.FailFrom(write);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<(ChangeId, string)>.Fail("change_allocation_failed", "Cannot reserve or write the change fragment.");
        }
    }

    private static FileStream? Reserve(string path)
    {
        try
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1, options: FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            // The winning writer may already have released its lease by the time we observe the failed create.
            return null;
        }
    }

    private static OperationResult<ChangeId> AllocateNextId(string versionTree, string changesDirectory, int year)
    {
        int maxSequence = 0;
        IEnumerable<string> directories = Directory.EnumerateDirectories(versionTree)
            .Select(directory => Path.Combine(directory, "changes")).Append(changesDirectory).Distinct(StringComparer.Ordinal);
        foreach (string directory in directories)
        {
            if (PathSafety.IsSymlinkOrReparsePoint(Path.GetDirectoryName(directory)!) || PathSafety.IsSymlinkOrReparsePoint(directory))
            {
                return OperationResult<ChangeId>.Fail(DiagnosticCodes.PathSymlinkRejected, "Linked author input directories are not supported.");
            }

            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(directory, $"CHG-{year:D4}-*.yaml"))
            {
                string stem = Path.GetFileNameWithoutExtension(file);
                OperationResult<ChangeId> parsed = ChangeId.Parse(stem);
                if (!parsed.IsSuccess)
                {
                    return OperationResult<ChangeId>.FailFrom(parsed);
                }

                if (int.TryParse(stem.AsSpan(9, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int seq)
                    && seq > maxSequence)
                {
                    maxSequence = seq;
                }
            }
        }

        string next = string.Create(CultureInfo.InvariantCulture, $"CHG-{year:D4}-{maxSequence + 1:D4}");
        return ChangeId.Parse(next);
    }

    public static OperationResult<ChangeFragment> ParseFragment(string yamlContent, string sourceName)
    {
        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!parsed.IsSuccess)
        {
            return OperationResult<ChangeFragment>.FailFrom(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "fragment", FragmentKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ChangeFragment>.FailFrom(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "fragment");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult<ChangeFragment>.Fail(DiagnosticCodes.ConfigSchemaUnsupported, $"Fragment '{sourceName}' requires schemaVersion 1.");
        }

        OperationResult<string> rawId = StrictYamlParser.GetRequiredString(root, "id", "fragment");
        OperationResult<string> type = StrictYamlParser.GetRequiredString(root, "type", "fragment");
        OperationResult<string> scope = StrictYamlParser.GetRequiredString(root, "scope", "fragment");
        OperationResult<string> group = StrictYamlParser.GetRequiredString(root, "group", "fragment");
        OperationResult<string> title = StrictYamlParser.GetRequiredString(root, "title", "fragment");
        OperationResult<string> summary = StrictYamlParser.GetRequiredString(root, "summary", "fragment");
        OperationResult<bool?> backport = StrictYamlParser.GetOptionalBool(root, "backport", "fragment");

        OperationResult? failure = new[]
        {
            rawId.ToNonGeneric(),
            type.ToNonGeneric(),
            scope.ToNonGeneric(),
            group.ToNonGeneric(),
            title.ToNonGeneric(),
            summary.ToNonGeneric(),
            backport.ToNonGeneric(),
        }.FirstOrDefault(r => !r.IsSuccess);

        if (failure is not null)
        {
            return OperationResult<ChangeFragment>.FailFrom(failure);
        }

        OperationResult<ChangeId> changeId = ChangeId.Parse(rawId.Value);
        if (!changeId.IsSuccess)
        {
            return OperationResult<ChangeFragment>.FailFrom(changeId);
        }

        OperationResult<IReadOnlyList<ChangeImpactEntry>> impacts = ParseImpacts(root, changeId.Value.Value);
        if (!impacts.IsSuccess)
        {
            return OperationResult<ChangeFragment>.FailFrom(impacts);
        }

        return OperationResult<ChangeFragment>.Ok(new ChangeFragment(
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
            return OperationResult<IReadOnlyList<ChangeImpactEntry>>.Ok([]);
        }

        if (node is not StrictYamlSequence sequence)
        {
            return OperationResult<IReadOnlyList<ChangeImpactEntry>>.Fail(DiagnosticCodes.ConfigInvalidType, "impacts must be a YAML sequence.");
        }

        List<ChangeImpactEntry> entries = new(sequence.Items.Count);
        foreach (IStrictYamlNode item in sequence.Items)
        {
            if (item is not StrictYamlMapping impactMap)
            {
                return OperationResult<IReadOnlyList<ChangeImpactEntry>>.Fail(DiagnosticCodes.ConfigInvalidType, "Each impact entry must be a mapping.");
            }

            OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(impactMap, "impacts[]", ImpactKeys);
            if (!keyCheck.IsSuccess)
            {
                return OperationResult<IReadOnlyList<ChangeImpactEntry>>.FailFrom(keyCheck);
            }

            OperationResult<string> category = StrictYamlParser.GetRequiredString(impactMap, "category", "impacts[]");
            OperationResult<string> disposition = StrictYamlParser.GetRequiredString(impactMap, "disposition", "impacts[]");
            OperationResult<string> detail = StrictYamlParser.GetRequiredString(impactMap, "detail", "impacts[]");
            OperationResult<string> reference = StrictYamlParser.GetRequiredString(impactMap, "reference", "impacts[]");

            OperationResult? fail = new[]
            {
                category.ToNonGeneric(),
                disposition.ToNonGeneric(),
                detail.ToNonGeneric(),
                reference.ToNonGeneric(),
            }.FirstOrDefault(r => !r.IsSuccess);

            if (fail is not null)
            {
                return OperationResult<IReadOnlyList<ChangeImpactEntry>>.FailFrom(fail);
            }

            entries.Add(new ChangeImpactEntry(
                category.Value!,
                disposition.Value!,
                detail.Value!,
                reference.Value!,
                defaultChangeId));
        }

        return OperationResult<IReadOnlyList<ChangeImpactEntry>>.Ok(entries);
    }

    private static string EscapeYamlScalar(string value)
    {
        string escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }
}
