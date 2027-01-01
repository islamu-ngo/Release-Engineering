using System.Text.RegularExpressions;

namespace Release.Infrastructure.Yaml;

public sealed partial class ReleaseConfigLoader(long maximumConfigBytes = 1024 * 1024)
{
    private const int RegexTimeoutMs = 100;

    private static readonly HashSet<string> RootKeys =
    [
        "schemaVersion",
        "repository",
        "trust",
        "policy",
        "deliverables",
        "contracts",
        "changelog",
    ];

    private static readonly HashSet<string> RepositoryKeys =
    [
        "slug",
        "displayName",
        "defaultBranch",
        "publicationBase",
    ];

    private static readonly HashSet<string> TrustKeys =
    [
        "allowedSignersPath",
        "checksumNamespace",
    ];

    private static readonly HashSet<string> PolicyKeys =
    [
        "releasePolicyPath",
        "scopeRegistryPath",
        "toolchainLockPath",
        "cliffConfigPath",
    ];

    private static readonly HashSet<string> ChangelogKeys =
    [
        "publicPage",
        "manifestPath",
        "archiveRoot",
    ];

    private readonly long _maximumConfigBytes = maximumConfigBytes;

    public OperationResult<ReleaseConfig> LoadFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult.Fail<ReleaseConfig>("config_path_invalid", "Configuration file path must be non-empty.");
        }

        var input = BoundedText.ReadFile(path, _maximumConfigBytes);
        return input.IsSuccess ? Parse(input.Value!.Text, path) : OperationResult.FailFrom<ReleaseConfig>(input);
    }

    public OperationResult<ReleaseConfig> Parse(string yamlContent, string sourceName = "release.config.yaml")
    {
        var limit = BoundedText.Check(yamlContent, _maximumConfigBytes);
        if (!limit.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseConfig>(limit);
        }

        OperationResult<StrictYamlMapping> rootResult = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!rootResult.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(rootResult.DiagnosticCode!, rootResult.Message!);
        }

        StrictYamlMapping root = rootResult.Value!;
        OperationResult rootKeyCheck = StrictYamlParser.ValidateAllowedKeys(root, "root", RootKeys);
        if (!rootKeyCheck.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(rootKeyCheck.DiagnosticCode!, rootKeyCheck.Message!);
        }

        OperationResult<int> schemaVersion = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "root");
        if (!schemaVersion.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(schemaVersion.DiagnosticCode!, schemaVersion.Message!);
        }

        if (schemaVersion.Value != 1)
        {
            return OperationResult.Fail<ReleaseConfig>(
                "config_schema_unsupported",
                $"Unsupported release.config.yaml schemaVersion '{schemaVersion.Value}'. Expected 1.");
        }

        OperationResult<RepositoryConfig> repository = ParseRepository(root);
        if (!repository.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(repository.DiagnosticCode!, repository.Message!);
        }

        OperationResult<TrustConfig> trust = ParseTrust(root);
        if (!trust.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(trust.DiagnosticCode!, trust.Message!);
        }

        OperationResult<PolicyPathsConfig> policy = ParsePolicy(root);
        if (!policy.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(policy.DiagnosticCode!, policy.Message!);
        }

        OperationResult<DeliverablesConfig> deliverables = DeliverableSectionReader.Read(root);
        if (!deliverables.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseConfig>(deliverables);
        }

        OperationResult<ContractsConfig> contracts = ContractSectionReader.Read(root);
        if (!contracts.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseConfig>(contracts);
        }

        OperationResult<ChangelogConfig> changelog = ParseChangelog(root);
        if (!changelog.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(changelog.DiagnosticCode!, changelog.Message!);
        }

        return OperationResult.Ok<ReleaseConfig>(new ReleaseConfig(
            schemaVersion.Value,
            repository.Value!,
            trust.Value!,
            policy.Value!,
            deliverables.Value!,
            contracts.Value!,
            changelog.Value!));
    }

    private static OperationResult<RepositoryConfig> ParseRepository(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "repository", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult.Fail<RepositoryConfig>(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "repository", RepositoryKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<RepositoryConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<string> slug = StrictYamlParser.GetRequiredString(section, "slug", "repository");
        OperationResult<string> displayName = StrictYamlParser.GetRequiredString(section, "displayName", "repository");
        OperationResult<string> defaultBranch = StrictYamlParser.GetRequiredString(section, "defaultBranch", "repository");
        OperationResult<string> publicationBase = StrictYamlParser.GetRequiredString(section, "publicationBase", "repository");

        if (!slug.IsSuccess)
        {
            return OperationResult.Fail<RepositoryConfig>(slug.DiagnosticCode!, slug.Message!);
        }

        if (!RepoSlugRegex().IsMatch(slug.Value!))
        {
            return OperationResult.Fail<RepositoryConfig>("config_slug_invalid", $"Repository slug '{slug.Value}' must match '<owner>/<repo>'.");
        }

        if (!displayName.IsSuccess)
        {
            return OperationResult.Fail<RepositoryConfig>(displayName.DiagnosticCode!, displayName.Message!);
        }

        if (!defaultBranch.IsSuccess)
        {
            return OperationResult.Fail<RepositoryConfig>(defaultBranch.DiagnosticCode!, defaultBranch.Message!);
        }

        if (!publicationBase.IsSuccess)
        {
            return OperationResult.Fail<RepositoryConfig>(publicationBase.DiagnosticCode!, publicationBase.Message!);
        }

        if (!Uri.TryCreate(publicationBase.Value, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, "https", StringComparison.Ordinal))
        {
            return OperationResult.Fail<RepositoryConfig>(
                "config_url_invalid",
                $"repository.publicationBase '{publicationBase.Value}' must be a valid HTTPS URL.");
        }

        return OperationResult.Ok<RepositoryConfig>(new RepositoryConfig(
            slug.Value!,
            displayName.Value!,
            defaultBranch.Value!,
            publicationBase.Value));
    }

    private static OperationResult<TrustConfig> ParseTrust(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "trust", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult.Fail<TrustConfig>(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "trust", TrustKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<TrustConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<string> signersRaw = StrictYamlParser.GetRequiredString(section, "allowedSignersPath", "trust");
        if (!signersRaw.IsSuccess)
        {
            return OperationResult.Fail<TrustConfig>(signersRaw.DiagnosticCode!, signersRaw.Message!);
        }

        OperationResult<SafeRelativePath> signersPath = SafeRelativePath.Parse(signersRaw.Value);
        if (!signersPath.IsSuccess)
        {
            return OperationResult.Fail<TrustConfig>(signersPath.DiagnosticCode!, signersPath.Message!);
        }

        OperationResult<string> nsRaw = StrictYamlParser.GetRequiredString(section, "checksumNamespace", "trust");
        if (!nsRaw.IsSuccess)
        {
            return OperationResult.Fail<TrustConfig>(nsRaw.DiagnosticCode!, nsRaw.Message!);
        }

        OperationResult<OpenSshNamespace> ns = OpenSshNamespace.Parse(nsRaw.Value);
        if (!ns.IsSuccess)
        {
            return OperationResult.Fail<TrustConfig>(ns.DiagnosticCode!, ns.Message!);
        }

        return OperationResult.Ok<TrustConfig>(new TrustConfig(signersPath.Value, ns.Value));
    }

    private static OperationResult<PolicyPathsConfig> ParsePolicy(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "policy", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult.Fail<PolicyPathsConfig>(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "policy", PolicyKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<PolicyPathsConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<SafeRelativePath> releasePolicy = ParseRequiredRelativePath(section, "releasePolicyPath", "policy");
        if (!releasePolicy.IsSuccess)
        {
            return OperationResult.Fail<PolicyPathsConfig>(releasePolicy.DiagnosticCode!, releasePolicy.Message!);
        }

        OperationResult<SafeRelativePath> scopeRegistry = ParseRequiredRelativePath(section, "scopeRegistryPath", "policy");
        if (!scopeRegistry.IsSuccess)
        {
            return OperationResult.Fail<PolicyPathsConfig>(scopeRegistry.DiagnosticCode!, scopeRegistry.Message!);
        }

        OperationResult<SafeRelativePath?> toolchainLock = ParseOptionalRelativePath(section, "toolchainLockPath", "policy");
        if (!toolchainLock.IsSuccess)
        {
            return OperationResult.Fail<PolicyPathsConfig>(toolchainLock.DiagnosticCode!, toolchainLock.Message!);
        }

        OperationResult<SafeRelativePath?> cliffConfig = ParseOptionalRelativePath(section, "cliffConfigPath", "policy");
        if (!cliffConfig.IsSuccess)
        {
            return OperationResult.Fail<PolicyPathsConfig>(cliffConfig.DiagnosticCode!, cliffConfig.Message!);
        }

        return OperationResult.Ok<PolicyPathsConfig>(new PolicyPathsConfig(
            releasePolicy.Value,
            scopeRegistry.Value,
            toolchainLock.Value,
            cliffConfig.Value));
    }

    private static OperationResult<ChangelogConfig> ParseChangelog(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "changelog", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult.Fail<ChangelogConfig>(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "changelog", ChangelogKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<ChangelogConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<SafeRelativePath> publicPage = ParseRequiredRelativePath(section, "publicPage", "changelog");
        if (!publicPage.IsSuccess)
        {
            return OperationResult.Fail<ChangelogConfig>(publicPage.DiagnosticCode!, publicPage.Message!);
        }

        OperationResult<SafeRelativePath> manifestPath = ParseRequiredRelativePath(section, "manifestPath", "changelog");
        if (!manifestPath.IsSuccess)
        {
            return OperationResult.Fail<ChangelogConfig>(manifestPath.DiagnosticCode!, manifestPath.Message!);
        }

        OperationResult<SafeRelativePath> archiveRoot = ParseRequiredRelativePath(section, "archiveRoot", "changelog");
        if (!archiveRoot.IsSuccess)
        {
            return OperationResult.Fail<ChangelogConfig>(archiveRoot.DiagnosticCode!, archiveRoot.Message!);
        }

        return OperationResult.Ok<ChangelogConfig>(new ChangelogConfig(
            publicPage.Value,
            manifestPath.Value,
            archiveRoot.Value));
    }

    private static OperationResult<SafeRelativePath> ParseRequiredRelativePath(
        StrictYamlMapping mapping,
        string key,
        string sectionName)
    {
        OperationResult<string> raw = StrictYamlParser.GetRequiredString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult.Fail<SafeRelativePath>(raw.DiagnosticCode!, raw.Message!);
        }

        return SafeRelativePath.Parse(raw.Value);
    }

    private static OperationResult<SafeRelativePath?> ParseOptionalRelativePath(
        StrictYamlMapping mapping,
        string key,
        string sectionName)
    {
        OperationResult<string?> raw = StrictYamlParser.GetOptionalString(mapping, key, sectionName);
        if (!raw.IsSuccess)
        {
            return OperationResult.Fail<SafeRelativePath?>(raw.DiagnosticCode!, raw.Message!);
        }

        if (raw.Value is not { } pathText)
        {
            return OperationResult.Ok<SafeRelativePath?>(null);
        }

        OperationResult<SafeRelativePath> parsed = SafeRelativePath.Parse(pathText);
        return parsed.IsSuccess
            ? OperationResult.Ok<SafeRelativePath?>(parsed.Value)
            : OperationResult.Fail<SafeRelativePath?>(parsed.DiagnosticCode!, parsed.Message!);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex RepoSlugRegex();
}
