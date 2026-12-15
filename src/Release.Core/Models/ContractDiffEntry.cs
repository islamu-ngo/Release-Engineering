namespace Release.Core.Models;

public sealed record ContractDiffEntry(
    ContractDiffFamily Family,
    ContractDiffSeverity Severity,
    string Kind,
    string Target,
    string Summary,
    string? RuleId = null,
    string? Path = null)
{
    public static ContractDiffEntry Create(
        ContractDiffFamily family,
        ContractDiffSeverity severity,
        string kind,
        string target,
        string summary,
        string? ruleId = null,
        string? path = null) =>
        new(
            family,
            severity,
            kind,
            target,
            summary,
            ruleId,
            path);

    public bool IsBreaking() => Severity == ContractDiffSeverity.Breaking;
}
