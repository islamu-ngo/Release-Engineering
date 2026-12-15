using System.Globalization;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Policy;

internal sealed class ReleaseContextEvaluator(ReleaseConfig releaseConfig, ReleasePolicy? policy = null)
{
    private readonly ReleaseConfig _releaseConfig = releaseConfig;
    private readonly IReadOnlyList<string> _requiredBreakingImpacts =
        policy?.RequiredBreakingImpacts.Select(category => category.Trim()).Distinct(StringComparer.Ordinal).ToArray() ?? [];

    public OperationResult<ReleaseContextDocument> Evaluate(
        ReleaseManifestInput manifest,
        IReadOnlyList<CommitEvaluation> evaluatedCommits,
        IReadOnlyList<ContractDiffEntry> contractDiffEntries)
    {
        int publicCount = evaluatedCommits.Count(c => c.Visibility == CommitVisibility.Public);
        int breakingCount = evaluatedCommits.Count(c => c.Visibility == CommitVisibility.Breaking);
        int omittedCount = evaluatedCommits.Count(c => c.Visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped);

        bool hasBreakingDiff = contractDiffEntries.Any(e =>
            string.Equals(e.Severity, ContractDiffWireFormat.ToWireValue(ContractDiffSeverity.Breaking), StringComparison.Ordinal));
        bool hasBreaking = breakingCount > 0 || hasBreakingDiff;
        bool hasFeatures = evaluatedCommits.Any(c =>
            c.Visibility is CommitVisibility.Public or CommitVisibility.Breaking
            && string.Equals(c.Type, "feat", StringComparison.Ordinal));

        if (manifest.PreviousPublishedTag is { } previous)
        {
            OperationResult bumpCheck = ValidateVersionProgression(previous, manifest.Version, hasBreaking, hasFeatures);
            if (!bumpCheck.IsSuccess)
            {
                return OperationResult<ReleaseContextDocument>.FailFrom(bumpCheck);
            }
        }

        if (hasBreaking && _requiredBreakingImpacts.Count > 0)
        {
            OperationResult impactCheck = ValidateRequiredBreakingImpacts(manifest);
            if (!impactCheck.IsSuccess)
            {
                return OperationResult<ReleaseContextDocument>.FailFrom(impactCheck);
            }
        }

        List<string> rangeDisplayIds = evaluatedCommits
            .Where(c => c.Oid.HasValue)
            .Select(c => c.Oid!.Value.ShortValue)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return OperationResult<ReleaseContextDocument>.Ok(new ReleaseContextDocument(
            SchemaVersion: 1,
            RepositorySlug: _releaseConfig.Repository.Slug,
            RepositoryDisplayName: _releaseConfig.Repository.DisplayName,
            Version: manifest.Version.Value,
            TagName: manifest.Version.TagName,
            ReleaseLine: manifest.Version.ReleaseLine,
            Channel: manifest.Version.Channel,
            ReleaseDate: manifest.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            BaselineStatus: BaselineStatusFormat.ToWireValue(manifest.BaselineStatus),
            PreviousPublishedTag: manifest.PreviousPublishedTag?.TagName,
            BaseCommitOid: manifest.BaseCommitOid?.Value,
            HasBreakingChanges: hasBreaking,
            HasFeatures: hasFeatures,
            PublicCommitCount: publicCount,
            BreakingCommitCount: breakingCount,
            OmittedCommitCount: omittedCount,
            RangeDisplayIds: rangeDisplayIds));
    }

    private static OperationResult ValidateVersionProgression(
        SemVerVersion previous,
        SemVerVersion target,
        bool hasBreaking,
        bool hasFeatures)
    {
        if (target <= previous)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ReleaseVersionNotMonotonic,
                $"Target version '{target.Value}' must be strictly greater than previous published version '{previous.Value}'.");
        }

        if (hasBreaking && !target.IsPreRelease)
        {
            bool validBreakingBump = target.Major == 0
                ? target.Minor > previous.Minor
                : target.Major > previous.Major;

            if (!validBreakingBump)
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ReleaseSemVerBumpMismatch,
                    $"Release '{target.Value}' includes breaking changes from '{previous.Value}' and requires a {(target.Major == 0 ? "minor" : "major")} version bump.");
            }
        }

        if (hasFeatures && !hasBreaking && !target.IsPreRelease
            && target.Major == previous.Major && target.Minor == previous.Minor)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ReleaseSemVerBumpMismatch,
                $"Release '{target.Value}' includes new features from '{previous.Value}' and requires at least a minor version bump.");
        }

        return OperationResult.Ok();
    }

    private OperationResult ValidateRequiredBreakingImpacts(ReleaseManifestInput manifest)
    {
        HashSet<string> presentCategories = manifest.PublicImpacts
            .Select(i => i.Category)
            .ToHashSet(StringComparer.Ordinal);

        string? missing = _requiredBreakingImpacts.FirstOrDefault(req => !presentCategories.Contains(req));
        return missing is not null
            ? OperationResult.Fail(
                DiagnosticCodes.ReleaseRequiredImpactMissing,
                $"Breaking release is missing required impact category '{missing}'.")
            : OperationResult.Ok();
    }
}
