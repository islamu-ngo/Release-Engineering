namespace Release.Cli.Abstractions;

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

    public static OperationResult<T> FailFrom(OperationResult failed) =>
        new(false, default, failed.DiagnosticCode, failed.Message, failed.ExitCode);

    public static OperationResult<T> FailFrom<TSource>(OperationResult<TSource> failed) =>
        new(false, default, failed.DiagnosticCode, failed.Message, failed.ExitCode);

    public OperationResult ToNonGeneric() =>
        IsSuccess
            ? OperationResult.Ok()
            : new OperationResult(false, DiagnosticCode, Message, ExitCode);
}
