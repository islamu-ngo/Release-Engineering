namespace Release.Infrastructure.Yaml;

public sealed class ReleasePolicyLoader(long maximumPolicyBytes = 512 * 1024)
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
            return OperationResult.Fail<ReleasePolicy>(DiagnosticCodes.ConfigTooLarge, $"Policy '{sourceName}' exceeds size ceiling.");
        }

        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!parsed.IsSuccess)
        {
            return OperationResult.FailFrom<ReleasePolicy>(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "policy", PolicyKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.FailFrom<ReleasePolicy>(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "policy");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult.Fail<ReleasePolicy>(DiagnosticCodes.ConfigSchemaUnsupported, $"Policy '{sourceName}' requires schemaVersion 1.");
        }

        OperationResult<int?> maxBytes = StrictYamlParser.GetOptionalInt(root, "maximumCommitMessageBytes", "policy");
        OperationResult<IReadOnlyList<string>> visibleTypes = StrictYamlParser.GetStringList(root, "releaseVisibleTypes", "policy", required: true);
        OperationResult<IReadOnlyList<string>> internalTypes = StrictYamlParser.GetStringList(root, "internalTypes", "policy", required: true);
        OperationResult<BreakingSignalsPolicy> breakingSignals = ParseBreakingSignals(root);
        OperationResult<string> skipTrailer = TrailerField(root, "skipTrailer");
        OperationResult<string> skipValue = TrailerField(root, "skipValue");
        OperationResult<string> skipReasonTrailer = TrailerField(root, "skipReasonTrailer");
        OperationResult<IReadOnlyList<string>> embargoKeywords = StrictYamlParser.GetStringList(root, "embargoKeywords", "policy", required: false);
        OperationResult<IReadOnlyList<string>> requiredImpacts = StrictYamlParser.GetStringList(root, "requiredBreakingImpacts", "policy", required: false);

        OperationResult? firstFailure = FirstFailed(
            maxBytes,
            visibleTypes,
            internalTypes,
            breakingSignals,
            skipTrailer,
            skipValue,
            skipReasonTrailer,
            embargoKeywords,
            requiredImpacts);

        if (firstFailure is not null)
        {
            return OperationResult.FailFrom<ReleasePolicy>(firstFailure);
        }

        OperationResult typeCheck = ValidateDisjointIdentifiers(visibleTypes.Value!, internalTypes.Value!, "commit type", DiagnosticCodes.PolicyInvalid);
        if (!typeCheck.IsSuccess)
        {
            return OperationResult.FailFrom<ReleasePolicy>(typeCheck);
        }

        int effectiveMaxBytes = maxBytes.Value ?? DefaultMaxCommitBytes;
        if (effectiveMaxBytes < 256)
        {
            return OperationResult.Fail<ReleasePolicy>(DiagnosticCodes.PolicyInvalid, "maximumCommitMessageBytes must be at least 256.");
        }

        IReadOnlyList<string> effectiveEmbargo = embargoKeywords.Value!.Count > 0
            ? embargoKeywords.Value
            : DefaultEmbargoKeywords;

        ReleasePolicy policy = new(
            schema.Value,
            effectiveMaxBytes,
            visibleTypes.Value!,
            internalTypes.Value!,
            breakingSignals.Value!,
            skipTrailer.Value!,
            skipValue.Value!,
            skipReasonTrailer.Value!,
            effectiveEmbargo,
            requiredImpacts.Value!);
        var vocabulary = TrailerVocabulary.Create(policy);
        return vocabulary.IsSuccess ? OperationResult.Ok(policy) : OperationResult.FailFrom<ReleasePolicy>(vocabulary);
    }

    private static OperationResult<string> TrailerField(StrictYamlMapping mapping, string key) =>
        mapping.Entries.TryGetValue(key, out var node) && node is StrictYamlScalar { IsNullLiteral: false, Value: { } value }
            ? OperationResult.Ok(value)
            : OperationResult.Fail<string>(DiagnosticCodes.PolicyInvalid, "A required trailer policy field is missing or invalid.");

    public OperationResult<ScopeRegistry> ParseScopeRegistry(string yamlContent, string sourceName = "scope-registry.yaml")
    {
        if (yamlContent.Length > _maximumPolicyBytes)
        {
            return OperationResult.Fail<ScopeRegistry>(DiagnosticCodes.ConfigTooLarge, $"Scope registry '{sourceName}' exceeds size ceiling.");
        }

        OperationResult<StrictYamlMapping> parsed = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!parsed.IsSuccess)
        {
            return OperationResult.FailFrom<ScopeRegistry>(parsed);
        }

        StrictYamlMapping root = parsed.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(root, "scopeRegistry", ScopeRegistryKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.FailFrom<ScopeRegistry>(keyCheck);
        }

        OperationResult<int> schema = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "scopeRegistry");
        if (!schema.IsSuccess || schema.Value != 1)
        {
            return OperationResult.Fail<ScopeRegistry>(DiagnosticCodes.ConfigSchemaUnsupported, $"Scope registry '{sourceName}' requires schemaVersion 1.");
        }

        OperationResult<IReadOnlyList<string>> publicScopes = StrictYamlParser.GetStringList(root, "publicScopes", "scopeRegistry", required: true);
        OperationResult<IReadOnlyList<string>> engineeringScopes = StrictYamlParser.GetStringList(root, "engineeringScopes", "scopeRegistry", required: true);
        if (!publicScopes.IsSuccess)
        {
            return OperationResult.FailFrom<ScopeRegistry>(publicScopes);
        }

        if (!engineeringScopes.IsSuccess)
        {
            return OperationResult.FailFrom<ScopeRegistry>(engineeringScopes);
        }

        OperationResult disjoint = ValidateDisjointIdentifiers(publicScopes.Value!, engineeringScopes.Value!, "scope", DiagnosticCodes.ScopeOverlap);
        if (!disjoint.IsSuccess)
        {
            return OperationResult.FailFrom<ScopeRegistry>(disjoint);
        }

        return OperationResult.Ok<ScopeRegistry>(new ScopeRegistry(schema.Value, publicScopes.Value!, engineeringScopes.Value!));
    }

    private OperationResult<T> ReadBoundedFile<T>(string path, Func<string, string, OperationResult<T>> parser)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult.Fail<T>(DiagnosticCodes.ConfigNotFound, $"Policy file not found at '{fullPath}'.", FailureKind.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullPath))
        {
            return OperationResult.Fail<T>(DiagnosticCodes.PathSymlinkRejected, $"Policy file '{fullPath}' must not be a symlink.");
        }

        if (new FileInfo(fullPath).Length > _maximumPolicyBytes)
        {
            return OperationResult.Fail<T>(DiagnosticCodes.ConfigTooLarge, $"Policy file '{fullPath}' exceeds size ceiling.");
        }

        return parser(File.ReadAllText(fullPath), fullPath);
    }

    private static OperationResult<BreakingSignalsPolicy> ParseBreakingSignals(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> section = StrictYamlParser.GetRequiredMapping(root, "requiredBreakingSignals", "policy");
        if (!section.IsSuccess)
        {
            return OperationResult.FailFrom<BreakingSignalsPolicy>(section);
        }

        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section.Value!, "requiredBreakingSignals", BreakingSignalKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.FailFrom<BreakingSignalsPolicy>(keyCheck);
        }

        OperationResult<bool> bang = StrictYamlParser.GetRequiredBool(section.Value!, "bang", "requiredBreakingSignals");
        OperationResult<string> footer = TrailerField(section.Value!, "footer");
        if (!bang.IsSuccess)
        {
            return OperationResult.FailFrom<BreakingSignalsPolicy>(bang);
        }

        if (!footer.IsSuccess)
        {
            return OperationResult.FailFrom<BreakingSignalsPolicy>(footer);
        }

        return OperationResult.Ok<BreakingSignalsPolicy>(new BreakingSignalsPolicy(bang.Value, footer.Value!));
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
