using Release.Cli.Abstractions;

namespace Release.Cli.Differs.Models;

internal sealed record ContractDiffDocument(
    int SchemaVersion,
    string BaselineStatus,
    string? BaseCommitOid,
    string HeadCommitOid,
    IReadOnlyList<ComparisonCoverage> Coverage,
    bool HasBreakingChanges,
    IReadOnlyList<ContractDiffEntry> Changes)
{
    public string DescribeRange() =>
        $"base={BaseCommitOid ?? "none"} head={HeadCommitOid} " +
        string.Join(' ', Coverage.Select(row => $"{row.Family}={row.State}:{row.TargetCount}"));
}
