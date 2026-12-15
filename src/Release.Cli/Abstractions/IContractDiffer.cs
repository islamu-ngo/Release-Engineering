using Release.Application.Inputs;
using Release.Cli.Abstractions;

namespace Release.Application.Ports;

internal interface IContractDiffer
{
    string Kind { get; }

    Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default);
}
