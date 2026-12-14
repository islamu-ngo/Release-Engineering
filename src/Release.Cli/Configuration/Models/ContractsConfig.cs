namespace Release.Cli.Configuration.Models;

internal sealed record ContractsConfig(
    IReadOnlyList<ContractDifferConfig> Differs);
