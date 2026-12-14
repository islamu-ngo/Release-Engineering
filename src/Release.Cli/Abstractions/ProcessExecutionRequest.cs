namespace Release.Cli.Abstractions;

internal sealed record ProcessExecutionRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string?>? EnvironmentVariables = null,
    string? StandardInput = null,
    TimeSpan? Timeout = null,
    int MaximumOutputBytes = 8 * 1024 * 1024);
