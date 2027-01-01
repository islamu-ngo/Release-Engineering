namespace Release.Infrastructure.Json;

internal sealed record CoverageRow(ContractDiffFamily Family, string State, int TargetCount);
