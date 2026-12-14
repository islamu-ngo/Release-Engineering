using System.Text.RegularExpressions;
using Release.Cli.Abstractions;

namespace Release.Cli.Primitives;

internal readonly partial record struct GitOid
{
    private const int RegexTimeoutMs = 100;

    public GitOid(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public string ShortValue => Value is { Length: >= 12 } ? Value[..12] : Value ?? string.Empty;

    public static OperationResult<GitOid> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || !GitOidRegex().IsMatch(raw))
        {
            return OperationResult<GitOid>.Fail(
                "git_oid_invalid",
                $"Git object identifier '{raw ?? "<null>"}' must be 40 or 64 lowercase hexadecimal characters.");
        }

        return OperationResult<GitOid>.Ok(new GitOid(raw));
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex GitOidRegex();
}
