using Release.Core.Values;

namespace Release.Core.Models;

public sealed class ReleaseContextDocument
{
    internal ReleaseContextDocument(RepositoryConfig repository, ReleaseBaseline baseline,
        bool hasBreakingChanges, bool hasFeatures, int publicCount, int breakingCount, int omittedCount,
        IReadOnlyList<GitOid> rangeCommits)
    {
        RepositorySlug = repository.Slug;
        RepositoryDisplayName = repository.DisplayName;
        Version = baseline.Manifest.Version;
        ReleaseDate = baseline.Manifest.ReleaseDate;
        BaselineStatus = baseline.Status;
        PreviousPublishedTag = baseline.Manifest.PreviousPublishedTag;
        BaseCommitOid = baseline.BaseCommitOid;
        HasBreakingChanges = hasBreakingChanges;
        HasFeatures = hasFeatures;
        PublicCommitCount = publicCount;
        BreakingCommitCount = breakingCount;
        OmittedCommitCount = omittedCount;
        RangeCommits = rangeCommits;
    }

    public string RepositorySlug { get; }
    public string RepositoryDisplayName { get; }
    public SemVerVersion Version { get; }
    public DateOnly ReleaseDate { get; }
    public BaselineStatus BaselineStatus { get; }
    public SemVerVersion? PreviousPublishedTag { get; }
    public GitOid BaseCommitOid { get; }
    public bool HasBreakingChanges { get; }
    public bool HasFeatures { get; }
    public int PublicCommitCount { get; }
    public int BreakingCommitCount { get; }
    public int OmittedCommitCount { get; }
    public IReadOnlyList<GitOid> RangeCommits { get; }
}
