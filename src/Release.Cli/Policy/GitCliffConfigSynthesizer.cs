using System.Text;
using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;

namespace Release.Cli.Policy;

internal sealed partial class GitCliffConfigSynthesizer(ReleasePolicy policy, ScopeRegistry scopeRegistry)
{
    public const string EmbeddedBaseTemplateResource = "Release.Cli.Resources.cliff.base.toml";
    private const string ParsersPlaceholder = "# __ISLAMU_COMMIT_PARSERS__";
    private const int RegexTimeoutMs = 100;

    private readonly ReleasePolicy _policy = policy;
    private readonly ScopeRegistry _scopeRegistry = scopeRegistry;

    public OperationResult<string> SynthesizeDefaultConfig()
    {
        using Stream? stream = typeof(GitCliffConfigSynthesizer).Assembly.GetManifestResourceStream(EmbeddedBaseTemplateResource);
        if (stream is null)
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.ConfigNotFound,
                $"Embedded base template '{EmbeddedBaseTemplateResource}' was not found.",
                ExitCodeCategory.NotConfigured);
        }

        using StreamReader reader = new(stream);
        string baseToml = reader.ReadToEnd();
        if (!baseToml.Contains(ParsersPlaceholder, StringComparison.Ordinal))
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.PolicyInvalid,
                "Embedded cliff.base.toml is missing the dynamic commit_parsers placeholder.");
        }

        string generatedParsers = BuildCommitParsersBlock();
        return OperationResult<string>.Ok(baseToml.Replace(ParsersPlaceholder, generatedParsers, StringComparison.Ordinal));
    }

    public OperationResult<string> ValidateCustomConfig(string customTomlContent, string sourceName = "cliff.toml")
    {
        if (string.IsNullOrWhiteSpace(customTomlContent))
        {
            return OperationResult<string>.Fail(DiagnosticCodes.ConfigEmpty, $"Custom cliff config '{sourceName}' is empty.");
        }

        if (UnsafeCommandPreprocessorRegex().IsMatch(customTomlContent))
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.CliffConfigUnsafePreprocessor,
                $"Custom cliff config '{sourceName}' contains forbidden shell preprocessor commands.");
        }

        if (!OfflineRemoteTrueRegex().IsMatch(customTomlContent) || OfflineRemoteFalseRegex().IsMatch(customTomlContent))
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.CliffConfigNotOffline,
                $"Custom cliff config '{sourceName}' must explicitly configure '[remote]' with 'offline = true'.");
        }

        _ = _policy;
        return OperationResult<string>.Ok(customTomlContent);
    }

    private string BuildCommitParsersBlock()
    {
        string allTypes = BuildAlternation(_policy.ReleaseVisibleTypes.Concat(_policy.InternalTypes));
        string internalTypes = BuildAlternation(_policy.InternalTypes);
        string allScopes = BuildAlternation(_scopeRegistry.PublicScopes.Concat(_scopeRegistry.EngineeringScopes));
        string publicScopes = BuildAlternation(_scopeRegistry.PublicScopes);
        string engineeringScopes = BuildAlternation(_scopeRegistry.EngineeringScopes);

        string skipTrailerEscaped = EscapeTomlRegex(_policy.SkipTrailer);
        string skipValueEscaped = EscapeTomlRegex(_policy.SkipValue);

        StringBuilder sb = new();
        sb.Append("  { message = \"^Merge \", skip = true },\n");
        sb.Append($"  {{ message = \"^({allTypes})\\\\(({allScopes})\\\\):\", footer = \"^{skipTrailerEscaped}:\\\\s*{skipValueEscaped}$\", skip = true }},\n");

        if (_scopeRegistry.EngineeringScopes.Count > 0)
        {
            sb.Append($"  {{ message = \"^({allTypes})\\\\(({engineeringScopes})\\\\)!:\", group = \"Breaking Changes\" }},\n");
        }

        if (_policy.InternalTypes.Count > 0 && _scopeRegistry.PublicScopes.Count > 0)
        {
            sb.Append($"  {{ message = \"^({internalTypes})\\\\(({publicScopes})\\\\)!:\", group = \"Breaking Changes\" }},\n");
        }

        if (_scopeRegistry.EngineeringScopes.Count > 0)
        {
            sb.Append($"  {{ message = \"^({allTypes})\\\\(({engineeringScopes})\\\\):\", skip = true }},\n");
        }

        if (_policy.InternalTypes.Count > 0 && _scopeRegistry.PublicScopes.Count > 0)
        {
            sb.Append($"  {{ message = \"^({internalTypes})\\\\(({publicScopes})\\\\):\", skip = true }},\n");
        }

        foreach (string type in _policy.ReleaseVisibleTypes)
        {
            string escapedType = EscapeTomlRegex(type);
            string groupName = MapGroupTitle(type);
            sb.Append($"  {{ message = \"^{escapedType}\\\\(({publicScopes})\\\\)!?:\", group = \"{groupName}\" }},\n");
        }

        return sb.ToString().TrimEnd('\n');
    }

    private static string BuildAlternation(IEnumerable<string> values) =>
        string.Join('|', values.Select(EscapeTomlRegex));

    private static string EscapeTomlRegex(string value) =>
        Regex.Escape(value).Replace("\\", "\\\\", StringComparison.Ordinal);

    private static string MapGroupTitle(string type) =>
        type switch
        {
            "feat" => "Features",
            "fix" => "Bug Fixes",
            "perf" => "Performance",
            "revert" => "Reverts",
            "docs" => "Documentation",
            _ => "Changes",
        };

    [GeneratedRegex(@"\b(?:replace_command|command)\s*=", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, RegexTimeoutMs)]
    private static partial Regex UnsafeCommandPreprocessorRegex();

    [GeneratedRegex(@"(?ms)^\[remote\]\s*[^\[]*\boffline\s*=\s*true\b", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex OfflineRemoteTrueRegex();

    [GeneratedRegex(@"\boffline\s*=\s*false\b", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex OfflineRemoteFalseRegex();
}
