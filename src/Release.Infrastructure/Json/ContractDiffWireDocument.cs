using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record ContractDiffWireDocument(
    [property: JsonPropertyOrder(-3)] int SchemaVersion,
    [property: JsonPropertyOrder(-2)] string BaselineStatus,
    string HeadCommitOid,
    IReadOnlyList<ComparisonCoverage> Coverage,
    bool HasBreakingChanges,
    IReadOnlyList<ContractDiffEntry> Changes,
    [property: JsonPropertyOrder(-1)] string? BaseCommitOid = null);
