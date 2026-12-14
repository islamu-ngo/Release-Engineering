using System.Text.RegularExpressions;
using Release.Cli.Abstractions;

namespace Release.Cli.Primitives;

internal readonly partial record struct ChangeId
{
    private const int RegexTimeoutMs = 100;

    public ChangeId(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static OperationResult<ChangeId> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || !ChangeIdRegex().IsMatch(raw))
        {
            return OperationResult<ChangeId>.Fail(
                DiagnosticCodes.ChangeIdInvalid,
                $"Change identifier '{raw ?? "<null>"}' must match 'CHG-YYYY-NNNN'.");
        }

        return OperationResult<ChangeId>.Ok(new ChangeId(raw));
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(@"\ACHG-[0-9]{4}-[0-9]{4}\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ChangeIdRegex();
}
