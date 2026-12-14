using System.Text.RegularExpressions;
using Release.Cli.Abstractions;

namespace Release.Cli.Primitives;

internal readonly partial record struct OpenSshNamespace
{
    private const int RegexTimeoutMs = 100;

    public OpenSshNamespace(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static OperationResult<OpenSshNamespace> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || !NamespaceRegex().IsMatch(raw))
        {
            return OperationResult<OpenSshNamespace>.Fail(
                "config_namespace_invalid",
                $"OpenSSH checksum namespace '{raw ?? "<null>"}' must match 'islamu.<repo-slug>.release-checksums' with lowercase ASCII characters and no trailing newline.");
        }

        return OperationResult<OpenSshNamespace>.Ok(new OpenSshNamespace(raw));
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(
        @"\Aislamu\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.release-checksums\z",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex NamespaceRegex();
}
