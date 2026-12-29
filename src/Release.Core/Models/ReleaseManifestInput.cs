using Release.Core.Diagnostics;
using Release.Core.Values;

namespace Release.Core.Models;

public sealed class ReleaseManifestInput
{
    private ReleaseManifestInput(SemVerVersion version, DateOnly releaseDate, SemVerVersion? previousPublishedTag,
        GitOid? declaredBase, string summary, IReadOnlyList<ChangeImpactEntry> impacts, IReadOnlyList<ChangeFragment> fragments)
    {
        Version = version;
        ReleaseDate = releaseDate;
        PreviousPublishedTag = previousPublishedTag;
        DeclaredBase = declaredBase;
        MaintainerSummary = summary;
        PublicImpacts = Array.AsReadOnly(impacts.ToArray());
        Fragments = Array.AsReadOnly(fragments.ToArray());
    }

    public SemVerVersion Version { get; }
    public DateOnly ReleaseDate { get; }
    public SemVerVersion? PreviousPublishedTag { get; }
    public GitOid? DeclaredBase { get; }
    public string MaintainerSummary { get; }
    public IReadOnlyList<ChangeImpactEntry> PublicImpacts { get; }
    public IReadOnlyList<ChangeFragment> Fragments { get; }

    public static OperationResult<ReleaseManifestInput> Create(SemVerVersion version, DateOnly releaseDate,
        SemVerVersion? previousPublishedTag, GitOid? declaredBase, string summary,
        IReadOnlyList<ChangeImpactEntry> impacts, IReadOnlyList<ChangeFragment> fragments)
    {
        if (version == default || previousPublishedTag == default(SemVerVersion))
        {
            return OperationResult.Fail<ReleaseManifestInput>(DiagnosticCodes.ReleaseVersionMismatch,
                "A release requires valid version and previous tag identities.");
        }

        if (declaredBase == default(GitOid) || (previousPublishedTag is null && declaredBase is null))
        {
            return OperationResult.Fail<ReleaseManifestInput>(DiagnosticCodes.ReleaseBaselineMissing,
                "Initial release (previousPublishedTag: null) requires baseCommitOid.");
        }

        return OperationResult.Ok(new ReleaseManifestInput(version, releaseDate, previousPublishedTag,
            declaredBase, summary, impacts, fragments));
    }
}
