namespace Release.Core.Diagnostics;

public sealed class Diagnostic
{
    internal Diagnostic(string code, string message, FailureKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Code = code;
        Message = message;
        Kind = kind;
    }

    public string Code { get; }
    public string Message { get; }
    public FailureKind Kind { get; }
}
