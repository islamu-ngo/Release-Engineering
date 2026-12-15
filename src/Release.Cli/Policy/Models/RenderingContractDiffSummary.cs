using Release.Cli.Abstractions;
using Release.Cli.Differs.Models;

namespace Release.Cli.Policy.Models;

internal sealed record RenderingContractDiffSummary(
    string BaselineStatus,
    string? BaseCommitOid,
    string HeadCommitOid,
    IReadOnlyList<ComparisonCoverage> Coverage,
    IReadOnlyList<ContractDiffEntry> Changes);
