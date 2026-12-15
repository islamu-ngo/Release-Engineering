using System.Text.RegularExpressions;
using Release.Core.Diagnostics;

namespace Release.Core.Values;

public readonly partial record struct OpenSshNamespace
{
    private const int RegexTimeoutMs = 100;

    internal OpenSshNamespace(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static OperationResult<OpenSshNamespace> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || !NamespaceRegex().IsMatch(raw))
        {
            return OperationResult.Fail<OpenSshNamespace>(
                "config_namespace_invalid",
                $"OpenSSH checksum namespace '{raw ?? "<null>"}' must match 'islamu.<repo-slug>.release-checksums' with lowercase ASCII characters and no trailing newline.");
        }

        return OperationResult.Ok<OpenSshNamespace>(new OpenSshNamespace(raw));
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(
        @"\Aislamu\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.release-checksums\z",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex NamespaceRegex();
}
