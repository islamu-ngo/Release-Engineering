using System.Text;
using Release.Cli.Abstractions;

namespace Release.Cli.Primitives;

internal readonly record struct SafeRelativePath
{
    public SafeRelativePath(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static OperationResult<SafeRelativePath> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return OperationResult<SafeRelativePath>.Fail("config_path_invalid", "Relative path must be non-empty.");
        }

        if (raw.StartsWith('/') || raw.EndsWith('/') || raw.Contains('\\', StringComparison.Ordinal))
        {
            return OperationResult<SafeRelativePath>.Fail(
                "config_path_invalid",
                $"Relative path '{raw}' must use forward slashes without leading or trailing slashes.");
        }

        if (raw.Contains(':', StringComparison.Ordinal))
        {
            return OperationResult<SafeRelativePath>.Fail(
                "config_path_invalid",
                $"Relative path '{raw}' must not contain drive or stream separator characters (':').");
        }

        if (raw.Any(c => c < 0x20 || c == 0x7F))
        {
            return OperationResult<SafeRelativePath>.Fail(
                "config_path_invalid",
                "Relative path contains disallowed ASCII control characters.");
        }

        if (!raw.IsNormalized(NormalizationForm.FormC))
        {
            return OperationResult<SafeRelativePath>.Fail(
                "config_path_invalid",
                $"Relative path '{raw}' must be Unicode NFC-normalized.");
        }

        string[] segments = raw.Split('/');
        if (segments.Any(segment =>
            string.IsNullOrEmpty(segment)
            || string.Equals(segment, ".", StringComparison.Ordinal)
            || string.Equals(segment, "..", StringComparison.Ordinal)))
        {
            return OperationResult<SafeRelativePath>.Fail(
                "config_path_invalid",
                $"Relative path '{raw}' contains empty or traversal path segments.");
        }

        return OperationResult<SafeRelativePath>.Ok(new SafeRelativePath(raw));
    }

    public override string ToString() => Value ?? string.Empty;
}
