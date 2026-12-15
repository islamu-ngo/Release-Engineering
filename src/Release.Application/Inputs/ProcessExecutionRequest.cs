namespace Release.Application.Inputs;

public sealed record ProcessExecutionRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string?>? EnvironmentVariables = null,
    string? StandardInput = null,
    TimeSpan? Timeout = null,
    int MaximumStandardOutputBytes = 8 * 1024 * 1024,
    int MaximumStandardErrorBytes = 8 * 1024 * 1024,
    IProcessOutput? Output = null);
