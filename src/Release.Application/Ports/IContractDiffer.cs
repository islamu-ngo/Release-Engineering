namespace Release.Application.Ports;

public interface IContractDiffer
{
    string Kind { get; }

    Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default);
}
