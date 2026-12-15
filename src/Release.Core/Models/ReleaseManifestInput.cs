using Release.Core.Values;

namespace Release.Core.Models;

public sealed record ReleaseManifestInput(
    int SchemaVersion,
    SemVerVersion Version,
    DateOnly ReleaseDate,
    SemVerVersion? PreviousPublishedTag,
    GitOid? BaseCommitOid,
    string MaintainerSummary,
    IReadOnlyList<ChangeImpactEntry> PublicImpacts,
    IReadOnlyList<ChangeFragment> Fragments)
{
    public BaselineStatus BaselineStatus =>
        PreviousPublishedTag is null ? BaselineStatus.InitialRelease : BaselineStatus.TagAnchored;
}
