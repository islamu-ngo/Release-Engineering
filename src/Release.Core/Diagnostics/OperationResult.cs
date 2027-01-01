namespace Release.Core.Diagnostics;

public class OperationResult
{
    private readonly Diagnostic? _error;

    private protected OperationResult(Diagnostic? error) => _error = error;

    public bool IsSuccess => _error is null;
    public string? DiagnosticCode => _error?.Code;
    public string? Message => _error?.Message;
    public Diagnostic Failure => _error ?? throw new InvalidOperationException("Success has no failure.");

    public static OperationResult Ok() => new(error: null);

    public static OperationResult<T> Ok<T>(T value) => new(value, error: null);

    public static OperationResult Fail(string diagnosticCode, string message, FailureKind kind = FailureKind.Rejected) =>
        new(new Diagnostic(diagnosticCode, message, kind));

    public static OperationResult<T> Fail<T>(string diagnosticCode, string message, FailureKind kind = FailureKind.Rejected) =>
        new(default, new Diagnostic(diagnosticCode, message, kind));

    public static OperationResult<T> FailFrom<T>(OperationResult failed, string? context = null)
    {
        ArgumentNullException.ThrowIfNull(failed);
        Diagnostic error = failed.Failure;
        return new(default, context is null ? error : new Diagnostic(error.Code, $"{context}: {error.Message}", error.Kind));
    }
}
