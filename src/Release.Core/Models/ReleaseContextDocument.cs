namespace Release.Core.Models;

public sealed record ReleaseContextDocument(
    int SchemaVersion,
    string RepositorySlug,
    string RepositoryDisplayName,
    string Version,
    string TagName,
    string ReleaseLine,
    string Channel,
    string ReleaseDate,
    BaselineStatus BaselineStatus,
    string? PreviousPublishedTag,
    string? BaseCommitOid,
    bool HasBreakingChanges,
    bool HasFeatures,
    int PublicCommitCount,
    int BreakingCommitCount,
    int OmittedCommitCount,
    IReadOnlyList<string> RangeDisplayIds);
