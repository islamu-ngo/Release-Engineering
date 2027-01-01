namespace Release.Application.Outputs;

public sealed record PreparationOutcome(ReleaseContextDocument Context, ContractDiffDocument Comparison, string? RetainedDirectory);
