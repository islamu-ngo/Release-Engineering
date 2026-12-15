namespace Release.Application.Ports;

public interface IProcessRunner
{
    Task<OperationResult<ProcessExecutionResult>> RunAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken = default);
}
