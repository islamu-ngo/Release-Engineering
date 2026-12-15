using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Policy.Models;
using Release.Cli.Yaml;

namespace Release.Cli.Policy;

internal sealed class ReleasePolicyLoader(long maximumPolicyBytes = 512 * 1024)
{
    private const int DefaultMaxCommitBytes = 8192;

    private static readonly IReadOnlyList<string> DefaultEmbargoKeywords =
    [
        "EMBARGOED",
        "DO-NOT-PUBLISH",
        "CONFIDENTIAL-ADVISORY",
    ];

    private static readonly HashSet<string> PolicyKeys =
    [
        "schemaVersion",
        "maximumCommitMessageBytes",
        "releaseVisibleTypes",
        "internalTypes",
        "requiredBreakingSignals",
        "skipTrailer",
        "skipValue",
        "skipReasonTrailer",
        "embargoKeywords",
        "requiredBreakingImpacts",
    ];

    private static readonly HashSet<string> BreakingSignalKeys = ["bang", "footer"];
    private static readonly HashSet<string> ScopeRegistryKeys = ["schemaVersion", "publicScopes", "engineeringScopes"];

    private readonly long _maximumPolicyBytes = maximumPolicyBytes;

    public OperationResult<ReleasePolicy> LoadPolicyFromFile(string path) =>
        ReadBoundedFile(path, ParsePolicy);

    public OperationResult<ScopeRegistry> LoadScopeRegistryFromFile(string path) =>
        ReadBoundedFile(path, ParseScopeRegistry);

    public OperationResult<ReleasePolicy> ParsePolicy(string yamlContent, string sourceName = "release-policy.yaml")
    {
        if (yamlContent.Length > _maximumPolicyBytes)
        {
            return OperationResult<ReleasePolicy>.Fail(DiagnosticCodes.ConfigTooLarge, $"Policy '{sourceName}' exceeds size ceiling.");
        }

        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!parsed.IsSuccess)
        {
            return OperationResult<ReleasePolicy>.FailFrom(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "policy", PolicyKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ReleasePolicy>.FailFrom(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "policy");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult<ReleasePolicy>.Fail(DiagnosticCodes.ConfigSchemaUnsupported, $"Policy '{sourceName}' requires schemaVersion 1.");
        }

        OperationResult<int?> maxBytes = StrictYamlParser.GetOptionalInt(root, "maximumCommitMessageBytes", "policy");
        OperationResult<IReadOnlyList<string>> visibleTypes = StrictYamlParser.GetStringList(root, "releaseVisibleTypes", "policy", required: true);
        OperationResult<IReadOnlyList<string>> internalTypes = StrictYamlParser.GetStringList(root, "internalTypes", "policy", required: true);
        OperationResult<BreakingSignalsPolicy> breakingSignals = ParseBreakingSignals(root);
        OperationResult<string> skipTrailer = StrictYamlParser.GetRequiredString(root, "skipTrailer", "policy");
        OperationResult<string> skipValue = StrictYamlParser.GetRequiredString(root, "skipValue", "policy");
        OperationResult<string> skipReasonTrailer = StrictYamlParser.GetRequiredString(root, "skipReasonTrailer", "policy");
        OperationResult<IReadOnlyList<string>> embargoKeywords = StrictYamlParser.GetStringList(root, "embargoKeywords", "policy", required: false);
        OperationResult<IReadOnlyList<string>> requiredImpacts = StrictYamlParser.GetStringList(root, "requiredBreakingImpacts", "policy", required: false);

        OperationResult? firstFailure = FirstFailed(
            maxBytes.ToNonGeneric(),
            visibleTypes.ToNonGeneric(),
            internalTypes.ToNonGeneric(),
            breakingSignals.ToNonGeneric(),
            skipTrailer.ToNonGeneric(),
            skipValue.ToNonGeneric(),
            skipReasonTrailer.ToNonGeneric(),
            embargoKeywords.ToNonGeneric(),
            requiredImpacts.ToNonGeneric());

        if (firstFailure is not null)
        {
            return OperationResult<ReleasePolicy>.FailFrom(firstFailure);
        }

        OperationResult typeCheck = ValidateDisjointIdentifiers(visibleTypes.Value!, internalTypes.Value!, "commit type", DiagnosticCodes.PolicyInvalid);
        if (!typeCheck.IsSuccess)
        {
            return OperationResult<ReleasePolicy>.FailFrom(typeCheck);
        }

        string[] trailers = [skipTrailer.Value!, skipReasonTrailer.Value!, "Change-Id"];
        if (trailers.Any(name => !CommitVocabulary.TrailerPattern().IsMatch(name))
            || trailers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != trailers.Length
            || !CommitVocabulary.TrailerPattern().IsMatch(skipValue.Value!))
        {
            return OperationResult<ReleasePolicy>.Fail(
                DiagnosticCodes.PolicyInvalid, "Use distinct trailer keys and a nonempty skip token made of letters, digits or hyphens.");
        }

        int effectiveMaxBytes = maxBytes.Value ?? DefaultMaxCommitBytes;
        if (effectiveMaxBytes < 256)
        {
            return OperationResult<ReleasePolicy>.Fail(DiagnosticCodes.PolicyInvalid, "maximumCommitMessageBytes must be at least 256.");
        }

        IReadOnlyList<string> effectiveEmbargo = embargoKeywords.Value!.Count > 0
            ? embargoKeywords.Value
            : DefaultEmbargoKeywords;

        return OperationResult<ReleasePolicy>.Ok(new ReleasePolicy(
            schema.Value,
            effectiveMaxBytes,
            visibleTypes.Value!,
            internalTypes.Value!,
            breakingSignals.Value!,
            skipTrailer.Value!,
            skipValue.Value!,
            skipReasonTrailer.Value!,
            effectiveEmbargo,
            requiredImpacts.Value!));
    }

    public OperationResult<ScopeRegistry> ParseScopeRegistry(string yamlContent, string sourceName = "scope-registry.yaml")
    {
        if (yamlContent.Length > _maximumPolicyBytes)
        {
            return OperationResult<ScopeRegistry>.Fail(DiagnosticCodes.ConfigTooLarge, $"Scope registry '{sourceName}' exceeds size ceiling.");
        }

        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!parsed.IsSuccess)
        {
            return OperationResult<ScopeRegistry>.FailFrom(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "scopeRegistry", ScopeRegistryKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ScopeRegistry>.FailFrom(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "scopeRegistry");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult<ScopeRegistry>.Fail(DiagnosticCodes.ConfigSchemaUnsupported, $"Scope registry '{sourceName}' requires schemaVersion 1.");
        }

        OperationResult<IReadOnlyList<string>> publicScopes = StrictYamlParser.GetStringList(root, "publicScopes", "scopeRegistry", required: true);
        OperationResult<IReadOnlyList<string>> engineeringScopes = StrictYamlParser.GetStringList(root, "engineeringScopes", "scopeRegistry", required: true);
        if (!publicScopes.IsSuccess)
        {
            return OperationResult<ScopeRegistry>.FailFrom(publicScopes);
        }

        if (!engineeringScopes.IsSuccess)
        {
            return OperationResult<ScopeRegistry>.FailFrom(engineeringScopes);
        }

        OperationResult disjoint = ValidateDisjointIdentifiers(publicScopes.Value!, engineeringScopes.Value!, "scope", DiagnosticCodes.ScopeOverlap);
        if (!disjoint.IsSuccess)
        {
            return OperationResult<ScopeRegistry>.FailFrom(disjoint);
        }

        return OperationResult<ScopeRegistry>.Ok(new ScopeRegistry(schema.Value, publicScopes.Value!, engineeringScopes.Value!));
    }

    private OperationResult<T> ReadBoundedFile<T>(string path, Func<string, string, OperationResult<T>> parser)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult<T>.Fail(DiagnosticCodes.ConfigNotFound, $"Policy file not found at '{fullPath}'.", ExitCodeCategory.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullPath))
        {
            return OperationResult<T>.Fail(DiagnosticCodes.PathSymlinkRejected, $"Policy file '{fullPath}' must not be a symlink.");
        }

        if (new FileInfo(fullPath).Length > _maximumPolicyBytes)
        {
            return OperationResult<T>.Fail(DiagnosticCodes.ConfigTooLarge, $"Policy file '{fullPath}' exceeds size ceiling.");
        }

        return parser(File.ReadAllText(fullPath), fullPath);
    }

    private static OperationResult<BreakingSignalsPolicy> ParseBreakingSignals(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> section = StrictYamlParser.GetRequiredMapping(root, "requiredBreakingSignals", "policy");
        if (!section.IsSuccess)
        {
            return OperationResult<BreakingSignalsPolicy>.FailFrom(section);
        }

        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section.Value!, "requiredBreakingSignals", BreakingSignalKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<BreakingSignalsPolicy>.FailFrom(keyCheck);
        }

        OperationResult<bool> bang = StrictYamlParser.GetRequiredBool(section.Value!, "bang", "requiredBreakingSignals");
        OperationResult<string> footer = StrictYamlParser.GetRequiredString(section.Value!, "footer", "requiredBreakingSignals");
        if (!bang.IsSuccess)
        {
            return OperationResult<BreakingSignalsPolicy>.FailFrom(bang);
        }

        if (!footer.IsSuccess)
        {
            return OperationResult<BreakingSignalsPolicy>.FailFrom(footer);
        }

        return OperationResult<BreakingSignalsPolicy>.Ok(new BreakingSignalsPolicy(bang.Value, footer.Value!));
    }

    private static OperationResult ValidateDisjointIdentifiers(
        IReadOnlyList<string> first,
        IReadOnlyList<string> second,
        string label,
        string overlapCode)
    {
        HashSet<string> firstSet = new(StringComparer.Ordinal);
        foreach (string item in first)
        {
            if (!CommitVocabulary.IdentifierPattern().IsMatch(item))
            {
                return OperationResult.Fail(DiagnosticCodes.PolicyInvalid, $"Invalid {label} '{item}'.");
            }

            if (!firstSet.Add(item))
            {
                return OperationResult.Fail(DiagnosticCodes.PolicyInvalid, $"Duplicate {label} '{item}'.");
            }
        }

        HashSet<string> secondSet = new(StringComparer.Ordinal);
        foreach (string item in second)
        {
            if (!CommitVocabulary.IdentifierPattern().IsMatch(item))
            {
                return OperationResult.Fail(DiagnosticCodes.PolicyInvalid, $"Invalid {label} '{item}'.");
            }

            if (!secondSet.Add(item))
            {
                return OperationResult.Fail(DiagnosticCodes.PolicyInvalid, $"Duplicate {label} '{item}'.");
            }

            if (firstSet.Contains(item))
            {
                return OperationResult.Fail(overlapCode, $"Disjoint violation: {label} '{item}' appears in both lists.");
            }
        }

        return OperationResult.Ok();
    }

    private static OperationResult? FirstFailed(params OperationResult[] results) =>
        results.FirstOrDefault(r => !r.IsSuccess);

}
