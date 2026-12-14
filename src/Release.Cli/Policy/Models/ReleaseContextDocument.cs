namespace Release.Cli.Policy.Models;

internal sealed record ReleaseContextDocument(
    int SchemaVersion,
    string RepositorySlug,
    string RepositoryDisplayName,
    string Version,
    string TagName,
    string ReleaseLine,
    string Channel,
    string ReleaseDate,
    string BaselineStatus,
    string? PreviousPublishedTag,
    string? BaseCommitOid,
    bool HasBreakingChanges,
    bool HasFeatures,
    int PublicCommitCount,
    int BreakingCommitCount,
    int OmittedCommitCount,
    IReadOnlyList<string> RangeDisplayIds);
