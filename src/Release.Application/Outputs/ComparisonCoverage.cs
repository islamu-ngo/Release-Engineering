namespace Release.Application.Outputs;

public sealed class ComparisonCoverage
{
    public ComparisonCoverage(ContractDiffFamily family, CoverageState state, int targetCount)
    {
        if (!Enum.IsDefined(family))
        {
            throw new ArgumentOutOfRangeException(nameof(family));
        }

        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }

        if (state == CoverageState.Compared ? targetCount <= 0 : targetCount != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetCount));
        }

        Family = family;
        State = state;
        TargetCount = targetCount;
    }

    public ContractDiffFamily Family { get; }
    public CoverageState State { get; }
    public int TargetCount { get; }
}
