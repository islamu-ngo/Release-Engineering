using System.Globalization;

namespace Release.Infrastructure.Yaml;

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

        var manifest = BoundedText.ReadFile(releaseYamlPath);
        if (!manifest.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseManifestInput>(manifest);
        }

        var summary = BoundedText.ReadFile(summaryPath);
        if (!summary.IsSuccess && summary.DiagnosticCode != DiagnosticCodes.ConfigNotFound)
        {
            return OperationResult.FailFrom<ReleaseManifestInput>(summary);
        }

        summary.TryGetValue(out var optional);
        int remaining = 16 * BoundedText.MaximumBytes - manifest.Value!.SizeBytes - (optional?.SizeBytes ?? 0);
        var fragments = LoadFragments(Path.Combine(fullDir, "changes"), remaining);
        return fragments.IsSuccess
            ? Validate(manifest.Value.Text, optional?.Text ?? string.Empty, fragments.Value!)
            : OperationResult.FailFrom<ReleaseManifestInput>(fragments);
    }

    public OperationResult<ReleaseManifestInput> Validate(
        string releaseYamlContent,
        string maintainerSummary,
        IReadOnlyList<ChangeFragment> fragments)
    {
        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(releaseYamlContent, "release.yaml");
        if (!parsed.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseManifestInput>(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "release", ReleaseManifestKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseManifestInput>(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "release");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult.Fail<ReleaseManifestInput>(DiagnosticCodes.ConfigSchemaUnsupported, "release.yaml requires schemaVersion 1.");
        }

        OperationResult<SemVerVersion> version = ParseVersionField(root);
        OperationResult<DateOnly> releaseDate = ParseReleaseDate(root);
        OperationResult<SemVerVersion?> previousTag = ParseOptionalPreviousTag(root);
        OperationResult<GitOid?> baseCommit = ParseOptionalBaseCommit(root);
        OperationResult<IReadOnlyList<ChangeImpactEntry>> impacts = ChangeIdPolicy.ParseImpacts(root, "release");

        OperationResult? firstFailure = new OperationResult[]
        {
            version,
            releaseDate,
            previousTag,
            baseCommit,
            impacts,
        }.FirstOrDefault(r => !r.IsSuccess);

        if (firstFailure is not null)
        {
            return OperationResult.FailFrom<ReleaseManifestInput>(firstFailure);
        }

        if (previousTag.Value is null && baseCommit.Value is null)
        {
            return OperationResult.Fail<ReleaseManifestInput>(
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
            return OperationResult.FailFrom<ReleaseManifestInput>(safetyCheck);
        }

        return OperationResult.Ok<ReleaseManifestInput>(new ReleaseManifestInput(
            schema.Value,
            version.Value,
            releaseDate.Value,
            previousTag.Value,
            baseCommit.Value,
            maintainerSummary.Trim(),
            publicImpacts,
            fragments));
    }

    private static OperationResult<IReadOnlyList<ChangeFragment>> LoadFragments(string changesDir, int remaining)
    {
        const int maximumFragments = 4096;
        string[] files;
        try
        {
            if (PathSafety.IsSymlinkOrReparsePoint(changesDir))
            {
                return OperationResult.Fail<IReadOnlyList<ChangeFragment>>(DiagnosticCodes.PathSymlinkRejected,
                    "A linked fragment directory is forbidden.");
            }

            files = [.. Directory.EnumerateFiles(changesDir, "CHG-*.yaml").Take(maximumFragments + 1)];
        }
        catch (DirectoryNotFoundException)
        {
            return OperationResult.Ok<IReadOnlyList<ChangeFragment>>([]);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<IReadOnlyList<ChangeFragment>>("config_unreadable",
                "Cannot enumerate change fragments.", FailureKind.NotConfigured);
        }

        if (files.Length > maximumFragments)
        {
            return OperationResult.Fail<IReadOnlyList<ChangeFragment>>(DiagnosticCodes.ConfigTooLarge,
                "At most 4096 change fragments are allowed.");
        }

        List<ChangeFragment> fragments = [];
        Dictionary<ChangeId, string> sources = [];
        foreach (string file in files.Order(StringComparer.Ordinal))
        {
            var input = BoundedText.ReadFile(file, Math.Min(remaining, BoundedText.MaximumBytes));
            if (!input.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ChangeFragment>>(input);
            }

            remaining -= input.Value!.SizeBytes;
            var parsed = ChangeIdPolicy.ParseFragment(input.Value.Text, Path.GetFileName(file));
            if (!parsed.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ChangeFragment>>(parsed);
            }

            ChangeFragment fragment = parsed.Value!;
            if (!sources.TryAdd(fragment.Id, file))
            {
                return OperationResult.Fail<IReadOnlyList<ChangeFragment>>("change_fragment_duplicate",
                    $"Duplicate {fragment.Id} in {Path.GetFileName(sources[fragment.Id])} and {Path.GetFileName(file)}.");
            }

            fragments.Add(fragment);
        }

        if (sources.Any(pair => Path.GetFileNameWithoutExtension(pair.Value) != pair.Key.Value))
        {
            return OperationResult.Fail<IReadOnlyList<ChangeFragment>>(
                DiagnosticCodes.ChangeIdInvalid, "Change fragment filename must match its declared ID.");
        }

        return OperationResult.Ok<IReadOnlyList<ChangeFragment>>(fragments);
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
        return raw.IsSuccess ? SemVerVersion.Parse(raw.Value) : OperationResult.FailFrom<SemVerVersion>(raw);
    }

    private static OperationResult<DateOnly> ParseReleaseDate(StrictYamlMapping root)
    {
        OperationResult<string> raw = StrictYamlParser.GetRequiredString(root, "releaseDate", "release");
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<DateOnly>(raw);
        }

        return DateOnly.TryParseExact(raw.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed)
            ? OperationResult.Ok<DateOnly>(parsed)
            : OperationResult.Fail<DateOnly>(DiagnosticCodes.ReleaseDateInvalid, $"releaseDate '{raw.Value}' must use YYYY-MM-DD format.");
    }

    private static OperationResult<SemVerVersion?> ParseOptionalPreviousTag(StrictYamlMapping root)
    {
        OperationResult<string?> raw = StrictYamlParser.GetOptionalString(root, "previousPublishedTag", "release");
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<SemVerVersion?>(raw);
        }

        if (raw.Value is null)
        {
            return OperationResult.Ok<SemVerVersion?>(null);
        }

        OperationResult<SemVerVersion> parsed = raw.Value.StartsWith('v')
            ? SemVerVersion.ParseTag(raw.Value)
            : SemVerVersion.Parse(raw.Value);

        return parsed.IsSuccess
            ? OperationResult.Ok<SemVerVersion?>(parsed.Value)
            : OperationResult.FailFrom<SemVerVersion?>(parsed);
    }

    private static OperationResult<GitOid?> ParseOptionalBaseCommit(StrictYamlMapping root)
    {
        OperationResult<string?> raw = StrictYamlParser.GetOptionalString(root, "baseCommitOid", "release");
        if (!raw.IsSuccess)
        {
            return OperationResult.FailFrom<GitOid?>(raw);
        }

        if (raw.Value is null)
        {
            return OperationResult.Ok<GitOid?>(null);
        }

        OperationResult<GitOid> parsed = GitOid.Parse(raw.Value);
        return parsed.IsSuccess
            ? OperationResult.Ok<GitOid?>(parsed.Value)
            : OperationResult.FailFrom<GitOid?>(parsed);
    }
}
