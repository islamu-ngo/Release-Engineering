namespace Release.Cli.Abstractions;

internal sealed record ContractDiffEntry(
    string Family,
    string Severity,
    string Kind,
    string Target,
    string Summary,
    string? RuleId = null,
    string? Path = null)
{
    public bool IsBreaking() => Severity == ContractDiffWireFormat.ToWireValue(ContractDiffSeverity.Breaking);
}
