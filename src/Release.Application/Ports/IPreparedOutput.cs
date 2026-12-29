namespace Release.Application.Ports;

public interface IPreparedOutput
{
    Task<OperationResult<string?>> WriteAsync(
        PreparationRequest request, string releaseDirectory, ContractDiffDocument comparison,
        ReleaseContextDocument context, RenderedPublication publication, CancellationToken cancellationToken);
}
