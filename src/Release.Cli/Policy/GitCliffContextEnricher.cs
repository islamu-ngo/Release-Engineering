using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Policy;

internal sealed class GitCliffContextEnricher(ReleasePolicy policy)
{
    private readonly ReleasePolicy _policy = policy;

    public OperationResult<ReleaseRenderingContextEntry[]> BuildRenderingContext(
        ReleaseContextDocument releaseContext,
        ReleaseManifestInput manifest,
        IReadOnlyList<CommitEvaluation> evaluatedCommits,
        RenderingContractDiffSummary? contractDiff,
        IReadOnlyList<RenderingImageEntry> images,
        IReadOnlyList<RenderingPackageEntry> packages)
    {
        Dictionary<ChangeId, ChangeFragment> fragmentsById = manifest.Fragments.ToDictionary(f => f.Id);

        List<RenderingCommit> commits = [];
        foreach (CommitEvaluation commit in evaluatedCommits)
        {
            if (commit.Visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped)
            {
                continue;
            }

            ChangeFragment? fragment = null;
            if (commit.ChangeId is { } id && !fragmentsById.TryGetValue(id, out fragment))
            {
                return OperationResult<ReleaseRenderingContextEntry[]>.Fail(
                    "change_fragment_missing", $"No fragment for {id} in this release.");
            }

            string safeMessage = ContentSafetyScanner.StripEmails(commit.Subject);
            string? safeBreaking = commit.BreakingDescription is not null
                ? ContentSafetyScanner.StripEmails(commit.BreakingDescription)
                : null;

            string displayId = commit.ChangeId?.Value
                ?? commit.Oid?.ShortValue
                ?? "uncommitted";

            RenderingCommitExtra extra = new(
                DisplayId: displayId,
                Title: fragment is not null ? ContentSafetyScanner.StripEmails(fragment.Title) : null,
                Summary: fragment is not null ? ContentSafetyScanner.StripEmails(fragment.Summary) : null,
                Backport: fragment?.Backport ?? false);

            string sanitizedHeader = $"{commit.Type}({commit.Scope}){(commit.IsBreaking ? "!" : string.Empty)}: {safeMessage}";
            commits.Add(new RenderingCommit(
                Id: commit.Oid?.Value ?? displayId,
                Message: safeMessage,
                RawMessage: sanitizedHeader,
                Footers: [],
                Group: fragment?.Group ?? commit.Group ?? "Changes",
                Scope: commit.Scope,
                Breaking: commit.IsBreaking,
                BreakingDescription: safeBreaking,
                Conventional: true,
                MergeCommit: false,
                Extra: extra,
                Links: [],
                Author: RenderingSignature.Neutral,
                Committer: RenderingSignature.Neutral,
                GitHub: RenderingCommitRemote.Empty,
                GitLab: RenderingCommitRemote.Empty,
                Gitea: RenderingCommitRemote.Empty,
                Bitbucket: RenderingCommitRemote.Empty,
                AzureDevOps: RenderingCommitRemote.Empty));
        }

        OperationResult heading = ContentSafetyScanner.CheckPublicText(
            releaseContext.RepositoryDisplayName, _policy.EmbargoKeywords, "repository heading");
        if (!heading.IsSuccess)
        {
            return OperationResult<ReleaseRenderingContextEntry[]>.FailFrom(heading);
        }

        string previousDisplay = releaseContext.PreviousPublishedTag ?? "initial release";
        RenderingExtraContext extraContext = new(
            RepositoryDisplayName: releaseContext.RepositoryDisplayName,
            RepositorySlug: releaseContext.RepositorySlug,
            Version: releaseContext.Version,
            Line: releaseContext.ReleaseLine,
            ReleaseDate: releaseContext.ReleaseDate,
            Channel: releaseContext.Channel,
            PreviousPublishedTag: previousDisplay,
            MaintainerSummary: ContentSafetyScanner.StripEmails(manifest.MaintainerSummary),
            ImpactEntries: manifest.PublicImpacts,
            ContractDiff: contractDiff,
            Images: images.OrderBy(i => i.ImageName, StringComparer.Ordinal).ToList(),
            Packages: packages.OrderBy(p => p.Id, StringComparer.Ordinal).ToList(),
            RangeDisplayIds: releaseContext.RangeDisplayIds);

        ReleaseRenderingContextEntry entry = new(
            releaseContext.TagName,
            commits,
            extraContext,
            new Dictionary<string, IReadOnlyList<RenderingCommit>>(StringComparer.Ordinal),
            RenderingReleaseRemote.Empty,
            RenderingReleaseRemote.Empty,
            RenderingReleaseRemote.Empty,
            RenderingReleaseRemote.Empty,
            RenderingReleaseRemote.Empty);
        return OperationResult<ReleaseRenderingContextEntry[]>.Ok([entry]);
    }
}
