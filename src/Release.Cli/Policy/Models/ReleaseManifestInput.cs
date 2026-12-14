using Release.Cli.Primitives;

namespace Release.Cli.Policy.Models;

internal sealed record ReleaseManifestInput(
    int SchemaVersion,
    SemVerVersion Version,
    DateOnly ReleaseDate,
    SemVerVersion? PreviousPublishedTag,
    GitOid? BaseCommitOid,
    string MaintainerSummary,
    IReadOnlyList<ChangeImpactEntry> Impacts,
    IReadOnlyList<ChangeFragment> Fragments)
{
    public BaselineStatus BaselineStatus =>
        PreviousPublishedTag is null ? BaselineStatus.InitialRelease : BaselineStatus.TagAnchored;
}
