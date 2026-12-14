namespace Release.Cli.Abstractions;

internal sealed record ProcessExecutionRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string?>? EnvironmentVariables = null,
    string? StandardInput = null,
    TimeSpan? Timeout = null,
    int MaximumOutputBytes = 8 * 1024 * 1024);

internal sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOut,
    string StandardError,
    bool TimedOut,
    bool OutputLimitExceeded);

internal interface IProcessRunner
{
    Task<OperationResult<ProcessExecutionResult>> RunAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken = default);
}
