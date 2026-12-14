using Release.Cli.Abstractions;

namespace Release.Cli.Policy.Models;

internal sealed record RenderingContractDiffSummary(
    string BaselineStatus,
    IReadOnlyList<ContractDiffEntry> Changes);
