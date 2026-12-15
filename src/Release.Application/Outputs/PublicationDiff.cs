namespace Release.Application.Outputs;

public sealed record PublicationDiff(
    string BaselineStatus, string? BaseCommitOid, string HeadCommitOid,
    IReadOnlyList<ComparisonCoverage> Coverage, IReadOnlyList<ContractDiffEntry> Changes);
