namespace Release.Core.Models;

public sealed record ContractsConfig(
    IReadOnlyList<ContractDifferConfig> Differs);
