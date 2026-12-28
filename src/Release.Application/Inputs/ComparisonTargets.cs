namespace Release.Application.Inputs;

public abstract class ComparisonTargets
{
    private protected ComparisonTargets(int count) => Count = count;

    public int Count { get; }
}
