namespace Release.Infrastructure.Json;

internal sealed record RenderingExtraContext(
    string RepositoryDisplayName,
    string RepositorySlug,
    string Version,
    string Line,
    string ReleaseDate,
    string Channel,
    string PreviousPublishedTag,
    string MaintainerSummary,
    IReadOnlyList<ChangeImpactEntry> ImpactEntries,
    RenderingContractDiffSummary? ContractDiff,
    IReadOnlyList<RenderingImageEntry> Images,
    IReadOnlyList<RenderingPackageEntry> Packages,
    IReadOnlyList<string> RangeDisplayIds);
