namespace Release.Infrastructure.Json;

internal sealed record RenderingContractDiffSummary(
    string BaselineStatus,
    string? BaseCommitOid,
    string HeadCommitOid,
    IReadOnlyList<ComparisonCoverage> Coverage,
    IReadOnlyList<ContractDiffEntry> Changes);
