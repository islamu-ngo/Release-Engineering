namespace Release.Cli.Abstractions;

internal interface IProcessRunner
{
    Task<OperationResult<ProcessExecutionResult>> RunAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken = default);
}
