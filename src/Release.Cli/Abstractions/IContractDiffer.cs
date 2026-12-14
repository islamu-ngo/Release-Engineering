namespace Release.Cli.Abstractions;

internal interface IContractDiffer
{
    string Kind { get; }

    Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default);
}
