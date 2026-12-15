namespace Release.Core.Diagnostics;

public sealed class OperationResult<T> : OperationResult
{
    internal OperationResult(T? value, Diagnostic? error) : base(error) => Value = value;

    public T? Value { get; }
}
