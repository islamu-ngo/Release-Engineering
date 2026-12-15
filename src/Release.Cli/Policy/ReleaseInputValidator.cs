using System.Globalization;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Yaml;

namespace Release.Cli.Policy;

internal sealed class ReleaseInputValidator(ReleasePolicy policy)
{
    private static readonly HashSet<string> ReleaseManifestKeys =
    [
        "schemaVersion",
        "version",
        "releaseDate",
        "previousPublishedTag",
        "baseCommitOid",
        "impacts",
    ];

    private readonly ReleasePolicy _policy = policy;

    public OperationResult<ReleaseManifestInput> LoadAndValidate(string releaseDirectory)
    {
        string fullDir = Path.GetFullPath(releaseDirectory);
        string releaseYamlPath = Path.Combine(fullDir, "release.yaml");
        string summaryPath = Path.Combine(fullDir, "summary.md");

        if (!File.Exists(releaseYamlPath))
        {
            return OperationResult<ReleaseManifestInput>.Fail(
                DiagnosticCodes.ConfigNotFound,
                $"Release manifest not found at '{releaseYamlPath}'.",
                ExitCodeCategory.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(releaseYamlPath))
        {
            return OperationResult<ReleaseManifestInput>.Fail(DiagnosticCodes.PathSymlinkRejected, $"'{releaseYamlPath}' must not be a symlink.");
        }

        string summary = string.Empty;
        if (File.Exists(summaryPath))
        {
            if (PathSafety.IsSymlinkOrReparsePoint(summaryPath))
            {
                return OperationResult<ReleaseManifestInput>.Fail(DiagnosticCodes.PathSymlinkRejected, $"'{summaryPath}' must not be a symlink.");
            }

            summary = File.ReadAllText(summaryPath).Trim();
        }

        OperationResult<IReadOnlyList<ChangeFragment>> fragments = LoadFragments(Path.Combine(fullDir, "changes"));
        if (!fragments.IsSuccess)
        {
            return OperationResult<ReleaseManifestInput>.FailFrom(fragments);
        }

        return Validate(File.ReadAllText(releaseYamlPath), summary, fragments.Value!);
    }

    public OperationResult<ReleaseManifestInput> Validate(
        string releaseYamlContent,
        string maintainerSummary,
        IReadOnlyList<ChangeFragment> fragments)
    {
        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(releaseYamlContent, "release.yaml");
        if (!parsed.IsSuccess)
        {
            return OperationResult<ReleaseManifestInput>.FailFrom(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "release", ReleaseManifestKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ReleaseManifestInput>.FailFrom(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "release");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult<ReleaseManifestInput>.Fail(DiagnosticCodes.ConfigSchemaUnsupported, "release.yaml requires schemaVersion 1.");
        }

        OperationResult<SemVerVersion> version = ParseVersionField(root);
        OperationResult<DateOnly> releaseDate = ParseReleaseDate(root);
        OperationResult<SemVerVersion?> previousTag = ParseOptionalPreviousTag(root);
        OperationResult<GitOid?> baseCommit = ParseOptionalBaseCommit(root);
        OperationResult<IReadOnlyList<ChangeImpactEntry>> impacts = ChangeIdPolicy.ParseImpacts(root, "release");

        OperationResult? firstFailure = new[]
        {
            version.ToNonGeneric(),
            releaseDate.ToNonGeneric(),
            previousTag.ToNonGeneric(),
            baseCommit.ToNonGeneric(),
            impacts.ToNonGeneric(),
        }.FirstOrDefault(r => !r.IsSuccess);

        if (firstFailure is not null)
        {
            return OperationResult<ReleaseManifestInput>.FailFrom(firstFailure);
        }

        if (previousTag.Value is null && baseCommit.Value is null)
        {
            return OperationResult<ReleaseManifestInput>.Fail(
                DiagnosticCodes.ReleaseBaselineMissing,
                "Initial release (previousPublishedTag: null) requires baseCommitOid.");
        }

        ChangeImpactEntry[] publicImpacts = impacts.Value!
            .Concat(fragments.SelectMany(fragment => fragment.Impacts))
            .Select(impact => impact with
            {
                Category = impact.Category.Trim(),
                Disposition = impact.Disposition.Trim(),
                Detail = impact.Detail.Trim(),
                Reference = impact.Reference.Trim(),
            })
            .Distinct()
            .ToArray();
        OperationResult safetyCheck = ValidateContentSafety(maintainerSummary, fragments, publicImpacts);
        if (!safetyCheck.IsSuccess)
        {
            return OperationResult<ReleaseManifestInput>.FailFrom(safetyCheck);
        }

        return OperationResult<ReleaseManifestInput>.Ok(new ReleaseManifestInput(
            schema.Value,
            version.Value,
            releaseDate.Value,
            previousTag.Value,
            baseCommit.Value,
            maintainerSummary.Trim(),
            publicImpacts,
            fragments));
    }

    public static OperationResult ValidateLinks(IReadOnlyList<ChangeFragment> fragments, IReadOnlyList<CommitEvaluation> commits)
    {
        Dictionary<ChangeId, ChangeFragment> available = fragments.ToDictionary(fragment => fragment.Id);
        HashSet<ChangeId> linked = [];
        foreach (CommitEvaluation commit in commits)
        {
            if (commit.ChangeId is not { } id)
            {
                continue;
            }

            if (!available.TryGetValue(id, out ChangeFragment? fragment))
            {
                return OperationResult.Fail("change_fragment_missing", $"No fragment for {id} in this release.");
            }

            if (!linked.Add(id))
            {
                return OperationResult.Fail("change_fragment_reused", $"Multiple commits reference {id}.");
            }

            if (commit.Visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped
                || commit.Type != fragment.Type || commit.Scope != fragment.Scope)
            {
                return OperationResult.Fail("change_fragment_mismatch", $"Fragment {id} must match a visible commit type and scope.");
            }
        }

        return linked.Count == available.Count
            ? OperationResult.Ok()
            : OperationResult.Fail("change_fragment_unlinked", "Each fragment must be referenced by one visible commit in the selected range.");
    }

    private static OperationResult<IReadOnlyList<ChangeFragment>> LoadFragments(string changesDir)
    {
        if (!Directory.Exists(changesDir))
        {
            return OperationResult<IReadOnlyList<ChangeFragment>>.Ok([]);
        }

        List<ChangeFragment> fragments = [];
        Dictionary<ChangeId, string> sources = [];
        foreach (string file in Directory.GetFiles(changesDir, "CHG-*.yaml").OrderBy(f => f, StringComparer.Ordinal))
        {
            if (PathSafety.IsSymlinkOrReparsePoint(file))
            {
                return OperationResult<IReadOnlyList<ChangeFragment>>.Fail(DiagnosticCodes.PathSymlinkRejected, $"Fragment '{file}' must not be a symlink.");
            }

            OperationResult<ChangeFragment> parsed = ChangeIdPolicy.ParseFragment(File.ReadAllText(file), file);
            if (!parsed.IsSuccess)
            {
                return OperationResult<IReadOnlyList<ChangeFragment>>.FailFrom(parsed);
            }

            ChangeFragment fragment = parsed.Value!;
            if (!sources.TryAdd(fragment.Id, file))
            {
                return OperationResult<IReadOnlyList<ChangeFragment>>.Fail("change_fragment_duplicate",
                    $"Duplicate {fragment.Id} in {Path.GetFileName(sources[fragment.Id])} and {Path.GetFileName(file)}.");
            }

            fragments.Add(fragment);
        }

        if (sources.Any(pair => Path.GetFileNameWithoutExtension(pair.Value) != pair.Key.Value))
        {
            return OperationResult<IReadOnlyList<ChangeFragment>>.Fail(
                DiagnosticCodes.ChangeIdInvalid, "Change fragment filename must match its declared ID.");
        }

        return OperationResult<IReadOnlyList<ChangeFragment>>.Ok(fragments);
    }

    private OperationResult ValidateContentSafety(
        string maintainerSummary,
        IReadOnlyList<ChangeFragment> fragments,
        IReadOnlyList<ChangeImpactEntry> impacts)
    {
        OperationResult summaryCheck = ScanPublicProse(maintainerSummary, "maintainer summary");
        if (!summaryCheck.IsSuccess)
        {
            return summaryCheck;
        }

        foreach (ChangeImpactEntry impact in impacts)
        {
            OperationResult impactCheck = ScanPublicProse(
                $"{impact.Category}\n{impact.Disposition}\n{impact.Detail}\n{impact.Reference}", "impact guidance");
            if (!impactCheck.IsSuccess)
            {
                return impactCheck;
            }
        }

        foreach (ChangeFragment fragment in fragments)
        {
            OperationResult fragCheck = ScanPublicProse(
                $"{fragment.Group}\n{fragment.Title}\n{fragment.Summary}", "change fragment");
            if (!fragCheck.IsSuccess)
            {
                return fragCheck;
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult ScanPublicProse(string text, string surface) =>
        ContentSafetyScanner.CheckPublicText(text, _policy.EmbargoKeywords, surface);

    private static OperationResult<SemVerVersion> ParseVersionField(StrictYamlMapping root)
    {
        OperationResult<string> raw = StrictYamlParser.GetRequiredString(root, "version", "release");
        return raw.IsSuccess ? SemVerVersion.Parse(raw.Value) : OperationResult<SemVerVersion>.FailFrom(raw);
    }

    private static OperationResult<DateOnly> ParseReleaseDate(StrictYamlMapping root)
    {
        OperationResult<string> raw = StrictYamlParser.GetRequiredString(root, "releaseDate", "release");
        if (!raw.IsSuccess)
        {
            return OperationResult<DateOnly>.FailFrom(raw);
        }

        return DateOnly.TryParseExact(raw.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed)
            ? OperationResult<DateOnly>.Ok(parsed)
            : OperationResult<DateOnly>.Fail(DiagnosticCodes.ReleaseDateInvalid, $"releaseDate '{raw.Value}' must use YYYY-MM-DD format.");
    }

    private static OperationResult<SemVerVersion?> ParseOptionalPreviousTag(StrictYamlMapping root)
    {
        OperationResult<string?> raw = StrictYamlParser.GetOptionalString(root, "previousPublishedTag", "release");
        if (!raw.IsSuccess)
        {
            return OperationResult<SemVerVersion?>.FailFrom(raw);
        }

        if (raw.Value is null)
        {
            return OperationResult<SemVerVersion?>.Ok(null);
        }

        OperationResult<SemVerVersion> parsed = raw.Value.StartsWith('v')
            ? SemVerVersion.ParseTag(raw.Value)
            : SemVerVersion.Parse(raw.Value);

        return parsed.IsSuccess
            ? OperationResult<SemVerVersion?>.Ok(parsed.Value)
            : OperationResult<SemVerVersion?>.FailFrom(parsed);
    }

    private static OperationResult<GitOid?> ParseOptionalBaseCommit(StrictYamlMapping root)
    {
        OperationResult<string?> raw = StrictYamlParser.GetOptionalString(root, "baseCommitOid", "release");
        if (!raw.IsSuccess)
        {
            return OperationResult<GitOid?>.FailFrom(raw);
        }

        if (raw.Value is null)
        {
            return OperationResult<GitOid?>.Ok(null);
        }

        OperationResult<GitOid> parsed = GitOid.Parse(raw.Value);
        return parsed.IsSuccess
            ? OperationResult<GitOid?>.Ok(parsed.Value)
            : OperationResult<GitOid?>.FailFrom(parsed);
    }
}
