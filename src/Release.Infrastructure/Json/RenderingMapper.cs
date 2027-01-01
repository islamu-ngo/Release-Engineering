namespace Release.Infrastructure.Json;

internal static class RenderingMapper
{
    internal static ReleaseRenderingContextEntry[] Map(PublicationProjection projection)
    {
        var release = projection.Context;
        var commits = projection.Commits.Select(commit => new RenderingCommit(
            Id: commit.Id,
            Message: commit.Message,
            RawMessage: commit.Header,
            Footers: [],
            Group: commit.Group,
            Scope: commit.Scope,
            Breaking: commit.Breaking,
            Conventional: true,
            MergeCommit: false,
            Extra: new RenderingCommitExtra(commit.DisplayId, commit.Title, commit.Summary, commit.Backport, commit.BreakingDescription),
            Links: [],
            Author: RenderingSignature.Neutral,
            Committer: RenderingSignature.Neutral,
            GitHub: RenderingCommitRemote.Empty,
            GitLab: RenderingCommitRemote.Empty,
            Gitea: RenderingCommitRemote.Empty,
            Bitbucket: RenderingCommitRemote.Empty,
            AzureDevOps: RenderingCommitRemote.Empty)).ToArray();
        var diff = projection.ContractDiff;
        RenderingExtraContext extra = new(
            RepositoryDisplayName: release.RepositoryDisplayName,
            RepositorySlug: release.RepositorySlug,
            Version: release.Version.Value,
            Line: release.Version.ReleaseLine,
            ReleaseDate: ReleaseContextConverter.FormatDate(release.ReleaseDate),
            Channel: release.Version.Channel,
            PreviousPublishedTag: release.PreviousPublishedTag?.TagName ?? "initial release",
            MaintainerSummary: projection.Summary,
            ImpactEntries: projection.Impacts,
            ContractDiff: diff is null ? null : new RenderingContractDiffSummary(
                ContractDiffVocabulary.OriginName(diff.Origin), diff.BaseCommitOid?.Value,
                diff.HeadCommitOid.Value, diff.Coverage, diff.Changes),
            Images: projection.Images.Select(image => new RenderingImageEntry(
                image.ImageName, image.Digest, image.CanonicalReferences)).ToArray(),
            Packages: projection.Packages.Select(package => new RenderingPackageEntry(
                package.Id, package.Surface, package.Rid, package.Format, package.FileName,
                package.Sha256, package.SizeBytes, package.SbomFileName)).ToArray(),
            RangeDisplayIds: ReleaseContextConverter.DisplayIds(release).ToArray());
        return [new ReleaseRenderingContextEntry(release.Version.TagName, commits, extra,
            new Dictionary<string, IReadOnlyList<RenderingCommit>>(StringComparer.Ordinal),
            RenderingReleaseRemote.Empty, RenderingReleaseRemote.Empty, RenderingReleaseRemote.Empty,
            RenderingReleaseRemote.Empty, RenderingReleaseRemote.Empty)];
    }
}
