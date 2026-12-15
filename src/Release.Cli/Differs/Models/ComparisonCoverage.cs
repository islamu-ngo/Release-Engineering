namespace Release.Cli.Differs.Models;

internal enum ComparisonOrigin
{
    InitialRelease,
    ExplicitOids,
    ResolvedTag,
}

internal sealed record ComparisonCoverage(string Family, string State, int TargetCount);
