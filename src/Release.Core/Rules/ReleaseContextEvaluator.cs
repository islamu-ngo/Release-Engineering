using Release.Core.Values;
using Release.Core.Diagnostics;
using Release.Core.Models;

namespace Release.Core.Rules;

public sealed class ReleaseContextEvaluator(ReleaseConfig releaseConfig, ReleasePolicy? policy = null)
{
    private readonly ReleaseConfig _releaseConfig = releaseConfig;
    private readonly IReadOnlyList<string> _requiredBreakingImpacts =
        policy?.RequiredBreakingImpacts.Select(category => category.Trim()).Distinct(StringComparer.Ordinal).ToArray() ?? [];

    public OperationResult<ReleaseContextDocument> Evaluate(
        ReleaseBaseline baseline,
        IReadOnlyList<CommitEvaluation> evaluatedCommits,
        IReadOnlyList<ContractDiffEntry> contractDiffEntries)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ReleaseManifestInput manifest = baseline.Manifest;
        int publicCount = evaluatedCommits.Count(c => c.Visibility == CommitVisibility.Public);
        int breakingCount = evaluatedCommits.Count(c => c.Visibility == CommitVisibility.Breaking);
        int omittedCount = evaluatedCommits.Count(c => c.Visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped);

        bool hasBreaking = breakingCount > 0 || contractDiffEntries.Any(entry => entry.IsBreaking());
        bool hasFeatures = evaluatedCommits.Any(c =>
            c.Visibility is CommitVisibility.Public or CommitVisibility.Breaking
            && string.Equals(c.Type, "feat", StringComparison.Ordinal));

        if (manifest.PreviousPublishedTag is { } previous)
        {
            OperationResult bumpCheck = ValidateVersionProgression(previous, manifest.Version, hasBreaking, hasFeatures);
            if (!bumpCheck.IsSuccess)
            {
                return OperationResult.FailFrom<ReleaseContextDocument>(bumpCheck);
            }
        }

        if (hasBreaking && _requiredBreakingImpacts.Count > 0)
        {
            OperationResult impactCheck = ValidateRequiredBreakingImpacts(manifest);
            if (!impactCheck.IsSuccess)
            {
                return OperationResult.FailFrom<ReleaseContextDocument>(impactCheck);
            }
        }

        var rangeCommits = evaluatedCommits
            .Where(c => c.Oid.HasValue)
            .Select(c => c.Oid.GetValueOrDefault())
            .ToList().AsReadOnly();

        return OperationResult.Ok(new ReleaseContextDocument(_releaseConfig.Repository, baseline,
            hasBreaking, hasFeatures, publicCount, breakingCount, omittedCount, rangeCommits));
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
                "The target version must be strictly greater than the previous published version.");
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
                    $"Breaking changes require a {(target.Major == 0 ? "minor" : "major")} version bump.");
            }
        }

        if (hasFeatures && !hasBreaking && !target.IsPreRelease
            && target.Major == previous.Major && target.Minor == previous.Minor)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ReleaseSemVerBumpMismatch,
                "New features require at least a minor version bump.");
        }

        return OperationResult.Ok();
    }

    private OperationResult ValidateRequiredBreakingImpacts(ReleaseManifestInput manifest)
    {
        HashSet<string> presentCategories = manifest.PublicImpacts
            .Select(i => i.Category)
            .ToHashSet(StringComparer.Ordinal);

        return _requiredBreakingImpacts.Any(req => !presentCategories.Contains(req))
            ? OperationResult.Fail(
                DiagnosticCodes.ReleaseRequiredImpactMissing,
                "A breaking release must include every category in requiredBreakingImpacts.")
            : OperationResult.Ok();
    }
}
