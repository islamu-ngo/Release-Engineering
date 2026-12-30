namespace Release.Cli.Tests.Fixtures;

internal sealed class ExitExpectation
{
    private readonly int? _code;

    private ExitExpectation(int? code) => _code = code;

    internal static ExitExpectation NonZero { get; } = new(null);

    internal static ExitExpectation Exact(int code)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(code);
        return new(code);
    }

    internal void Require(int actual)
    {
        if (_code is int expected)
        {
            if (actual != expected)
            {
                throw new InvalidOperationException($"Action fixture child exited {actual}; expected {expected}.");
            }
        }
        else if (actual == 0)
        {
            throw new InvalidOperationException("Action fixture child succeeded; expected a nonzero exit.");
        }
    }
}
