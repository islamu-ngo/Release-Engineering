namespace Release.Cli.Abstractions;

internal enum ExitCodeCategory
{
    Success = 0,
    NotConfigured = 1,
    Rejected = 2,
    Usage = 64,
}

internal readonly record struct Unit;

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

internal sealed record OperationResult<T>(
    bool IsSuccess,
    T? Value,
    string? DiagnosticCode,
    string? Message,
    int ExitCode)
{
    public static OperationResult<T> Ok(T value) =>
        new(true, value, null, null, (int)ExitCodeCategory.Success);

    public static OperationResult<T> Fail(
        string diagnosticCode,
        string message,
        ExitCodeCategory category = ExitCodeCategory.Rejected) =>
        new(false, default, diagnosticCode, message, (int)category);

    public OperationResult ToNonGeneric() =>
        IsSuccess
            ? OperationResult.Ok()
            : new OperationResult(false, DiagnosticCode, Message, ExitCode);
}
