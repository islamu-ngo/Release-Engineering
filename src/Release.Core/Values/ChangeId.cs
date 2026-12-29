using System.Globalization;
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

    public static OperationResult<ChangeId> AllocateNext(int year, IEnumerable<string> existingIds)
    {
        int maximum = 0;
        foreach (string candidate in existingIds)
        {
            var parsed = Parse(candidate);
            if (!parsed.IsSuccess)
            {
                return parsed;
            }

            if (int.Parse(candidate.AsSpan(4, 4), CultureInfo.InvariantCulture) == year)
            {
                maximum = Math.Max(maximum, int.Parse(candidate.AsSpan(9), CultureInfo.InvariantCulture));
            }
        }

        return maximum == 9999
            ? OperationResult.Fail<ChangeId>(DiagnosticCodes.ChangeIdInvalid, "No change identifiers remain for this year.")
            : Parse(string.Create(CultureInfo.InvariantCulture, $"CHG-{year:D4}-{maximum + 1:D4}"));
    }

    [GeneratedRegex(@"\ACHG-[0-9]{4}-[0-9]{4}\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ChangeIdRegex();
}
