using System.Text.RegularExpressions;
using Release.Core.Diagnostics;

namespace Release.Core.Values;

public readonly partial record struct ChangeId
{
    private const int RegexTimeoutMs = 100;

    internal ChangeId(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static OperationResult<ChangeId> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || !ChangeIdRegex().IsMatch(raw))
        {
            return OperationResult.Fail<ChangeId>(
                DiagnosticCodes.ChangeIdInvalid,
                $"Change identifier '{raw ?? "<null>"}' must match 'CHG-YYYY-NNNN'.");
        }

        return OperationResult.Ok<ChangeId>(new ChangeId(raw));
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(@"\ACHG-[0-9]{4}-[0-9]{4}\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ChangeIdRegex();
}
