namespace Release.Application.Outputs;

public sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOut,
    string StandardError);
