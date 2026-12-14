namespace Release.Cli.Abstractions;

internal sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOut,
    string StandardError,
    bool TimedOut,
    bool OutputLimitExceeded);
