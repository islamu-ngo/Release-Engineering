namespace Release.Application.Outputs;

public sealed record PublicationProjection(
    ReleaseContextDocument Context,
    IReadOnlyList<PublicationCommit> Commits,
    string Summary,
    IReadOnlyList<ChangeImpactEntry> Impacts,
    PublicationDiff? ContractDiff,
    IReadOnlyList<PublicationImage> Images,
    IReadOnlyList<PublicationPackage> Packages);
