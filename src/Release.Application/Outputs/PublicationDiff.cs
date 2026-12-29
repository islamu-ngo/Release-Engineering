namespace Release.Application.Outputs;

public sealed class PublicationDiff
{
    internal PublicationDiff(ComparisonOrigin origin, GitOid? baseline, GitOid head,
        IReadOnlyList<ComparisonCoverage> coverage, IReadOnlyList<ContractDiffEntry> changes)
    {
        Origin = origin;
        BaseCommitOid = baseline;
        HeadCommitOid = head;
        Coverage = Array.AsReadOnly(coverage.ToArray());
        Changes = Array.AsReadOnly(changes.ToArray());
    }

    public ComparisonOrigin Origin { get; }
    public GitOid? BaseCommitOid { get; }
    public GitOid HeadCommitOid { get; }
    public IReadOnlyList<ComparisonCoverage> Coverage { get; }
    public IReadOnlyList<ContractDiffEntry> Changes { get; }
}
