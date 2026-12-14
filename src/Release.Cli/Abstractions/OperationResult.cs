namespace Release.Cli.Abstractions;

internal sealed record OperationResult(
    bool IsSuccess,
    string? DiagnosticCode,
    string? Message,
    int ExitCode)
{
    public static OperationResult Ok() =>
        new(true, null, null, (int)ExitCodeCategory.Success);

    public static OperationResult Fail(
        string diagnosticCode,
        string message,
        ExitCodeCategory category = ExitCodeCategory.Rejected) =>
        new(false, diagnosticCode, message, (int)category);
}
