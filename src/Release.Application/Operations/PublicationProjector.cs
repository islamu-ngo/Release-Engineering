namespace Release.Application.Operations;

internal sealed class PublicationProjector
{
    private readonly IReadOnlyList<string> _embargoKeywords;
    private readonly string _summary;
    private readonly IReadOnlyList<ChangeImpactEntry> _impacts;
    private readonly IReadOnlyList<LinkedCommit> _links;

    private PublicationProjector(ReleasePolicy policy, ReleaseManifestInput manifest, IReadOnlyList<LinkedCommit> links)
    {
        _embargoKeywords = policy.EmbargoKeywords.ToArray();
        _summary = manifest.MaintainerSummary;
        _impacts = Array.AsReadOnly(manifest.PublicImpacts.ToArray());
        _links = links;
    }

    internal static OperationResult<PublicationProjector> Bind(
        ReleasePolicy policy, ReleaseManifestInput manifest, IReadOnlyList<CommitEvaluation> commits)
    {
        var links = LinkedCommit.BindVisible(manifest.Fragments, commits);
        return links.IsSuccess
            ? OperationResult.Ok(new PublicationProjector(policy, manifest, links.Value!))
            : OperationResult.FailFrom<PublicationProjector>(links);
    }

    internal OperationResult<PublicationProjection> Project(
        ReleaseContextDocument releaseContext,
        PublicationDiff? contractDiff,
        IReadOnlyList<PublicationImage> images,
        IReadOnlyList<PublicationPackage> packages)
    {
        List<PublicationCommit> commits = new(_links.Count);
        foreach (LinkedCommit link in _links)
        {
            CommitEvaluation commit = link.Commit;
            ChangeFragment? fragment = link.Fragment;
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
            releaseContext.RepositoryDisplayName, _embargoKeywords, "repository heading");
        if (!heading.IsSuccess)
        {
            return OperationResult.FailFrom<PublicationProjection>(heading);
        }

        return OperationResult.Ok(new PublicationProjection(
            releaseContext, commits.AsReadOnly(), ContentSafetyScanner.StripEmails(_summary),
            _impacts, contractDiff,
            images.OrderBy(image => image.ImageName, StringComparer.Ordinal).ToArray(),
            packages.OrderBy(package => package.Id, StringComparer.Ordinal).ToArray()));
    }
}
