using System.Text.Json;
using System.Text.RegularExpressions;
using Release.Cli.Abstractions;

namespace Release.Cli.Policy;

internal static partial class ContentSafetyScanner
{
    private const int RegexTimeoutMs = 100;

    public static OperationResult CheckContent(string text, IReadOnlyList<string> embargoKeywords, string surface)
    {
        OperationResult embargo = CheckEmbargo(text, embargoKeywords, surface);
        return embargo.IsSuccess ? CheckSecrets(text, surface) : embargo;
    }

    private static OperationResult CheckEmbargo(string content, IReadOnlyList<string> embargoKeywords, string surface)
    {
        if (string.IsNullOrEmpty(content) || embargoKeywords.Count == 0)
        {
            return OperationResult.Ok();
        }

        bool matched = embargoKeywords.Any(keyword =>
            !string.IsNullOrWhiteSpace(keyword)
            && content.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        return matched
            ? OperationResult.Fail(
                DiagnosticCodes.ReleaseEmbargoViolation,
                $"Embargo marker detected in {surface}; release preparation blocked.")
            : OperationResult.Ok();
    }

    public static OperationResult CheckPublicText(string text, IReadOnlyList<string> embargoKeywords, string surface)
    {
        OperationResult safety = CheckContent(text, embargoKeywords, surface);
        if (!safety.IsSuccess)
        {
            return safety;
        }

        return ContainsEmail(text)
            ? OperationResult.Fail(DiagnosticCodes.ReleasePiiEmailDetected, $"Email address detected in {surface}.")
            : OperationResult.Ok();
    }

    public static OperationResult CheckPublicJson(ReadOnlySpan<byte> json, IReadOnlyList<string> embargoKeywords)
    {
        // Inspect decoded values: the serializer may escape characters in a restricted string.
        Utf8JsonReader reader = new(json);
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
            {
                OperationResult check = CheckPublicText(reader.GetString()!, embargoKeywords, "public JSON");
                if (!check.IsSuccess)
                {
                    return check;
                }
            }
        }

        return OperationResult.Ok();
    }

    private static OperationResult CheckSecrets(string content, string surface)
    {
        if (string.IsNullOrEmpty(content))
        {
            return OperationResult.Ok();
        }

        if (SecretTokenRegex().IsMatch(content))
        {
            return OperationResult.Fail(
                DiagnosticCodes.ReleaseSecretDetected,
                $"High-confidence secret or private key material detected in {surface}; release preparation blocked.");
        }

        return OperationResult.Ok();
    }

    public static bool ContainsEmail(string content) =>
        !string.IsNullOrEmpty(content) && EmailRegex().IsMatch(content);

    public static string StripEmails(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return string.Empty;
        }

        string withoutCoAuthors = CoAuthorEmailRegex().Replace(content, string.Empty);
        string withoutAngleEmails = AngleBracketEmailRegex().Replace(withoutCoAuthors, string.Empty);
        string withoutBareEmails = EmailRegex().Replace(withoutAngleEmails, string.Empty);
        return CollapseWhitespaceRegex().Replace(withoutBareEmails, " ").Trim();
    }

    [GeneratedRegex(
        @"(?:ghp_[A-Za-z0-9]{20,}|gho_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AKIA[0-9A-Z]{16}|sk_live_[A-Za-z0-9]{16,}|oy2[a-z0-9]{43}|-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----)",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex SecretTokenRegex();

    [GeneratedRegex(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(
        @"Co-authored-by:\s*[^\r\n]+",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        RegexTimeoutMs)]
    private static partial Regex CoAuthorEmailRegex();

    [GeneratedRegex(
        @"<[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}>",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex AngleBracketEmailRegex();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex CollapseWhitespaceRegex();
}
