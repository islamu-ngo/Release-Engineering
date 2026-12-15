namespace Release.Application.Operations;

public sealed class GitCliffContextEnricher(ReleasePolicy policy)
{
    private readonly ReleasePolicy _policy = policy;

    public OperationResult<PublicationProjection> BuildRenderingContext(
        ReleaseContextDocument releaseContext,
        ReleaseManifestInput manifest,
        IReadOnlyList<CommitEvaluation> evaluatedCommits,
        PublicationDiff? contractDiff,
        IReadOnlyList<PublicationImage> images,
        IReadOnlyList<PublicationPackage> packages)
    {
        Dictionary<ChangeId, ChangeFragment> fragmentsById = manifest.Fragments.ToDictionary(f => f.Id);

        List<PublicationCommit> commits = [];
        foreach (CommitEvaluation commit in evaluatedCommits)
        {
            if (commit.Visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped)
            {
                continue;
            }

            ChangeFragment? fragment = null;
            if (commit.ChangeId is { } id && !fragmentsById.TryGetValue(id, out fragment))
            {
                return OperationResult.Fail<PublicationProjection>(
                    "change_fragment_missing", $"No fragment for {id} in this release.");
            }

            string safeMessage = ContentSafetyScanner.StripEmails(commit.Subject);
            string? safeBreaking = commit.BreakingDescription is not null
                ? ContentSafetyScanner.StripEmails(commit.BreakingDescription)
                : null;

            string displayId = commit.ChangeId?.Value
                ?? commit.Oid?.ShortValue
                ?? "uncommitted";

            commits.Add(new PublicationCommit(
                Id: commit.Oid?.Value ?? displayId,
                DisplayId: displayId,
                Message: safeMessage,
                Header: $"{commit.Type}({commit.Scope}){(commit.IsBreaking ? "!" : string.Empty)}: {safeMessage}",
                Group: fragment?.Group ?? commit.Group ?? "Changes",
                Scope: commit.Scope,
                Breaking: commit.IsBreaking,
                BreakingDescription: safeBreaking,
                Title: fragment is null ? null : ContentSafetyScanner.StripEmails(fragment.Title),
                Summary: fragment is null ? null : ContentSafetyScanner.StripEmails(fragment.Summary),
                Backport: fragment?.Backport ?? false));
        }

        OperationResult heading = ContentSafetyScanner.CheckPublicText(
            releaseContext.RepositoryDisplayName, _policy.EmbargoKeywords, "repository heading");
        if (!heading.IsSuccess)
        {
            return OperationResult.FailFrom<PublicationProjection>(heading);
        }

        return OperationResult.Ok(new PublicationProjection(
            releaseContext, commits, ContentSafetyScanner.StripEmails(manifest.MaintainerSummary),
            manifest.PublicImpacts, contractDiff,
            images.OrderBy(image => image.ImageName, StringComparer.Ordinal).ToArray(),
            packages.OrderBy(package => package.Id, StringComparer.Ordinal).ToArray()));
    }
}
