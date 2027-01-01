namespace Release.Application.Outputs;

public sealed class ContractDiffDocument
{
    private ContractDiffDocument(ComparisonOrigin origin, GitOid? baseline, GitOid head,
        ComparisonCoverage[] rows, ContractDiffEntry[] findings)
    {
        Origin = origin;
        BaseCommitOid = baseline;
        HeadCommitOid = head;
        Coverage = Array.AsReadOnly(rows);
        Changes = ContractDiffVocabulary.SortDeterministically(findings);
        HasBreakingChanges = ContractDiffVocabulary.ContainsBreaking(Changes);
    }

    public ComparisonOrigin Origin { get; }
    public GitOid? BaseCommitOid { get; }
    public GitOid HeadCommitOid { get; }
    public IReadOnlyList<ComparisonCoverage> Coverage { get; }
    public bool HasBreakingChanges { get; }
    public IReadOnlyList<ContractDiffEntry> Changes { get; }

    public static OperationResult<ContractDiffDocument> Create(ComparisonOrigin origin, GitOid? baseline, GitOid head,
        IEnumerable<ComparisonCoverage> coverage, IEnumerable<ContractDiffEntry> changes)
    {
        var rows = coverage.ToArray();
        var findings = changes.ToArray();
        if (!Enum.IsDefined(origin) || head.Value is null || baseline is { Value: null }
            || (baseline is null && origin != ComparisonOrigin.InitialRelease)
            || rows.Any(row => row is null)
            || !rows.Select(row => row.Family).SequenceEqual(ContractDiffVocabulary.OrderedFamilies)
            || rows.Any(row => row.State == (baseline.HasValue ? CoverageState.NoBaseline : CoverageState.Compared))
            || findings.Any(entry => entry is null || !Enum.IsDefined(entry.Severity)
                || !rows.Any(row => row.Family == entry.Family && row.State == CoverageState.Compared)))
        {
            return OperationResult.Fail<ContractDiffDocument>(DiagnosticCodes.ContractDiffFailed,
                "Comparison coverage, endpoints and findings must agree.");
        }

        return OperationResult.Ok(new ContractDiffDocument(origin, baseline, head, rows, findings));
    }

    public string DescribeRange() =>
        $"base={BaseCommitOid?.Value ?? "none"} head={HeadCommitOid.Value} " +
        string.Join(' ', Coverage.Select(row =>
            $"{ContractDiffVocabulary.FamilyName(row.Family)}={ContractDiffVocabulary.StateName(row.State)}:{row.TargetCount}"));
}
