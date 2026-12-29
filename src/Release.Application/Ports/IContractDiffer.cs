namespace Release.Application.Ports;

public interface IContractDiffer
{
    DifferKind Kind { get; }

    Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default);
}
