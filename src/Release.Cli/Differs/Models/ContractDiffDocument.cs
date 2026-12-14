using Release.Cli.Abstractions;

namespace Release.Cli.Differs.Models;

internal sealed record ContractDiffDocument(
    int SchemaVersion,
    string BaselineStatus,
    string? BaseCommitOid,
    string HeadCommitOid,
    IReadOnlyList<string> EnabledDiffers,
    bool HasBreakingChanges,
    IReadOnlyList<ContractDiffEntry> Changes);
