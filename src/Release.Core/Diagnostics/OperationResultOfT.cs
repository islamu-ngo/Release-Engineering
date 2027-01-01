namespace Release.Core.Diagnostics;

public sealed class OperationResult<T> : OperationResult
{
    private readonly T? _value;

    internal OperationResult(T? value, Diagnostic? error) : base(error) => _value = value;

    public T? Value => IsSuccess ? _value : throw new InvalidOperationException("Failure has no value.");

    public bool TryGetValue(out T? value)
    {
        value = _value;
        return IsSuccess;
    }
}
