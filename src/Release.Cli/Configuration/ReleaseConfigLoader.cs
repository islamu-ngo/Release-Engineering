using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Core.Values;
using Release.Cli.Yaml;

namespace Release.Cli.Configuration;

internal sealed partial class ReleaseConfigLoader(long maximumConfigBytes = 1024 * 1024)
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

    private static readonly HashSet<string> DeliverablesKeys =
    [
        "images",
        "packages",
    ];

    private static readonly HashSet<string> PackageKeys =
    [
        "id",
        "surface",
        "rid",
        "format",
        "sbom",
        "filePattern",
    ];

    private static readonly HashSet<string> ContractsKeys =
    [
        "differs",
    ];

    private static readonly HashSet<string> DifferKeys =
    [
        "kind",
        "paths",
        "path",
        "root",
    ];

    private static readonly HashSet<string> ChangelogKeys =
    [
        "publicPage",
        "manifestPath",
        "archiveRoot",
    ];

    private static readonly HashSet<string> AllowedSbomFormats =
    [
        "cyclonedx-json",
        "none",
    ];

    private static readonly HashSet<string> AllowedDifferKinds =
    [
        "oasdiff",
        "configuration",
        "json-schemas",
        "ef-migrations",
        "definition-store",
    ];

    private readonly long _maximumConfigBytes = maximumConfigBytes;

    public OperationResult<ReleaseConfig> LoadFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult.Fail<ReleaseConfig>("config_path_invalid", "Configuration file path must be non-empty.");
        }

        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult.Fail<ReleaseConfig>(
                "config_not_found",
                $"Release configuration file not found at '{fullPath}'.",
                FailureKind.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullPath))
        {
            return OperationResult.Fail<ReleaseConfig>("path_symlink_rejected", $"Configuration file '{fullPath}' must not be a symlink.");
        }

        FileInfo info = new(fullPath);
        if (info.Length > _maximumConfigBytes)
        {
            return OperationResult.Fail<ReleaseConfig>(
                "config_too_large",
                $"Configuration file '{fullPath}' exceeds maximum allowed size ({_maximumConfigBytes} bytes).");
        }

        string content = File.ReadAllText(fullPath);
        return Parse(content, fullPath);
    }

    public OperationResult<ReleaseConfig> Parse(string yamlContent, string sourceName = "release.config.yaml")
    {
        if (yamlContent.Length > _maximumConfigBytes)
        {
            return OperationResult.Fail<ReleaseConfig>(
                "config_too_large",
                $"Configuration '{sourceName}' exceeds maximum allowed size ({_maximumConfigBytes} bytes).");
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

        OperationResult<DeliverablesConfig> deliverables = ParseDeliverables(root);
        if (!deliverables.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(deliverables.DiagnosticCode!, deliverables.Message!);
        }

        OperationResult<ContractsConfig> contracts = ParseContracts(root);
        if (!contracts.IsSuccess)
        {
            return OperationResult.Fail<ReleaseConfig>(contracts.DiagnosticCode!, contracts.Message!);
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

    private static OperationResult<DeliverablesConfig> ParseDeliverables(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "deliverables", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult.Fail<DeliverablesConfig>(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "deliverables", DeliverablesKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<DeliverablesConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<IReadOnlyList<string>> images = StrictYamlParser.GetStringList(section, "images", "deliverables", required: false);
        if (!images.IsSuccess)
        {
            return OperationResult.Fail<DeliverablesConfig>(images.DiagnosticCode!, images.Message!);
        }

        HashSet<string> seenImages = new(StringComparer.Ordinal);
        foreach (string image in images.Value!)
        {
            if (!IdentifierRegex().IsMatch(image))
            {
                return OperationResult.Fail<DeliverablesConfig>("config_identifier_invalid", $"Deliverable image id '{image}' is invalid.");
            }

            if (!seenImages.Add(image))
            {
                return OperationResult.Fail<DeliverablesConfig>("config_duplicate_value", $"Duplicate deliverable image id '{image}'.");
            }
        }

        List<PackageDeliverableConfig> packages = [];
        if (section.Entries.TryGetValue("packages", out IStrictYamlNode? packagesNode))
        {
            if (packagesNode is not StrictYamlSequence packageSeq)
            {
                return OperationResult.Fail<DeliverablesConfig>("config_invalid_type", "deliverables.packages must be a sequence.");
            }

            HashSet<string> seenPackageIds = new(StringComparer.Ordinal);
            foreach (IStrictYamlNode item in packageSeq.Items)
            {
                if (item is not StrictYamlMapping pkgMap)
                {
                    return OperationResult.Fail<DeliverablesConfig>("config_invalid_type", "Each deliverables.packages item must be a mapping.");
                }

                OperationResult<PackageDeliverableConfig> pkgResult = ParsePackageItem(pkgMap, seenPackageIds);
                if (!pkgResult.IsSuccess)
                {
                    return OperationResult.Fail<DeliverablesConfig>(pkgResult.DiagnosticCode!, pkgResult.Message!);
                }

                packages.Add(pkgResult.Value!);
            }
        }

        return OperationResult.Ok<DeliverablesConfig>(new DeliverablesConfig(images.Value, packages));
    }

    private static OperationResult<PackageDeliverableConfig> ParsePackageItem(
        StrictYamlMapping pkgMap,
        HashSet<string> seenPackageIds)
    {
        OperationResult pkgKeyCheck = StrictYamlParser.ValidateAllowedKeys(pkgMap, "deliverables.packages[]", PackageKeys);
        if (!pkgKeyCheck.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(pkgKeyCheck.DiagnosticCode!, pkgKeyCheck.Message!);
        }

        OperationResult<string> id = StrictYamlParser.GetRequiredString(pkgMap, "id", "deliverables.packages[]");
        OperationResult<string> surface = StrictYamlParser.GetRequiredString(pkgMap, "surface", "deliverables.packages[]");
        OperationResult<string> rid = StrictYamlParser.GetRequiredString(pkgMap, "rid", "deliverables.packages[]");
        OperationResult<string> format = StrictYamlParser.GetRequiredString(pkgMap, "format", "deliverables.packages[]");
        OperationResult<string> sbom = StrictYamlParser.GetRequiredString(pkgMap, "sbom", "deliverables.packages[]");
        OperationResult<string?> filePattern = StrictYamlParser.GetOptionalString(pkgMap, "filePattern", "deliverables.packages[]");

        if (!id.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(id.DiagnosticCode!, id.Message!);
        }

        if (!IdentifierRegex().IsMatch(id.Value!))
        {
            return OperationResult.Fail<PackageDeliverableConfig>("config_identifier_invalid", $"Package id '{id.Value}' is invalid.");
        }

        if (!seenPackageIds.Add(id.Value!))
        {
            return OperationResult.Fail<PackageDeliverableConfig>("config_duplicate_value", $"Duplicate package id '{id.Value}'.");
        }

        if (!surface.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(surface.DiagnosticCode!, surface.Message!);
        }

        if (!rid.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(rid.DiagnosticCode!, rid.Message!);
        }

        if (!format.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(format.DiagnosticCode!, format.Message!);
        }

        if (!sbom.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(sbom.DiagnosticCode!, sbom.Message!);
        }

        if (!AllowedSbomFormats.Contains(sbom.Value!))
        {
            return OperationResult.Fail<PackageDeliverableConfig>(
                "config_value_invalid",
                $"Package '{id.Value}' has unsupported sbom value '{sbom.Value}'. Allowed: cyclonedx-json, none.");
        }

        if (!filePattern.IsSuccess)
        {
            return OperationResult.Fail<PackageDeliverableConfig>(filePattern.DiagnosticCode!, filePattern.Message!);
        }

        return OperationResult.Ok<PackageDeliverableConfig>(new PackageDeliverableConfig(
            id.Value!,
            surface.Value!,
            rid.Value!,
            format.Value!,
            sbom.Value!,
            filePattern.Value));
    }

    private static OperationResult<ContractsConfig> ParseContracts(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "contracts", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult.Fail<ContractsConfig>(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "contracts", ContractsKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<ContractsConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        List<ContractDifferConfig> differs = [];
        if (section.Entries.TryGetValue("differs", out IStrictYamlNode? differsNode))
        {
            if (differsNode is not StrictYamlSequence differSeq)
            {
                return OperationResult.Fail<ContractsConfig>("config_invalid_type", "contracts.differs must be a sequence.");
            }

            foreach (IStrictYamlNode item in differSeq.Items)
            {
                OperationResult<ContractDifferConfig> differResult = ParseDifferEntry(item);
                if (!differResult.IsSuccess)
                {
                    return OperationResult.Fail<ContractsConfig>(differResult.DiagnosticCode!, differResult.Message!);
                }

                if (differs.Any(existing => existing.Kind == differResult.Value!.Kind))
                {
                    return OperationResult.Fail<ContractsConfig>(DiagnosticCodes.ConfigDifferInvalid, "Specify each differ kind only once.");
                }

                differs.Add(differResult.Value!);
            }
        }

        return OperationResult.Ok<ContractsConfig>(new ContractsConfig(differs));
    }

    private static OperationResult<ContractDifferConfig> ParseDifferEntry(IStrictYamlNode item)
    {
        if (item is not StrictYamlMapping map)
        {
            return OperationResult.Fail<ContractDifferConfig>(DiagnosticCodes.ConfigDifferInvalid, "Each contracts.differs entry must be a mapping.");
        }

        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(map, "contracts.differs[]", DifferKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult.Fail<ContractDifferConfig>(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<string> kind = StrictYamlParser.GetRequiredString(map, "kind", "contracts.differs[]");
        if (!kind.IsSuccess)
        {
            return OperationResult.Fail<ContractDifferConfig>(kind.DiagnosticCode!, kind.Message!);
        }

        if (!AllowedDifferKinds.Contains(kind.Value!))
        {
            return OperationResult.Fail<ContractDifferConfig>("config_differ_invalid", $"Unknown contract differ kind '{kind.Value}'.");
        }

        List<SafeRelativePath> paths = [];
        OperationResult<IReadOnlyList<string>> rawPaths = StrictYamlParser.GetStringList(map, "paths", "contracts.differs[]", required: false);
        if (!rawPaths.IsSuccess)
        {
            return OperationResult.Fail<ContractDifferConfig>(rawPaths.DiagnosticCode!, rawPaths.Message!);
        }

        foreach (string rawPath in rawPaths.Value!)
        {
            OperationResult<SafeRelativePath> parsedPath = SafeRelativePath.Parse(rawPath);
            if (!parsedPath.IsSuccess)
            {
                return OperationResult.Fail<ContractDifferConfig>(parsedPath.DiagnosticCode!, parsedPath.Message!);
            }

            paths.Add(parsedPath.Value);
        }

        OperationResult<SafeRelativePath?> singlePath = ParseOptionalRelativePath(map, "path", "contracts.differs[]");
        if (!singlePath.IsSuccess)
        {
            return OperationResult.Fail<ContractDifferConfig>(singlePath.DiagnosticCode!, singlePath.Message!);
        }

        if (singlePath.Value is { } sp)
        {
            paths.Add(sp);
        }

        OperationResult<SafeRelativePath?> rootPath = ParseOptionalRelativePath(map, "root", "contracts.differs[]");
        if (!rootPath.IsSuccess)
        {
            return OperationResult.Fail<ContractDifferConfig>(rootPath.DiagnosticCode!, rootPath.Message!);
        }

        bool hasRoot = rootPath.Value.HasValue;
        bool hasPaths = paths.Count > 0;
        bool validShape = kind.Value switch
        {
            "configuration" => !hasRoot,
            "oasdiff" => hasPaths && !hasRoot,
            "definition-store" => hasRoot && !hasPaths,
            "ef-migrations" or "json-schemas" => hasRoot != hasPaths,
            _ => false,
        };
        if (!validShape || paths.Distinct().Count() != paths.Count
            || map.Entries.ContainsKey("root") != hasRoot
            || map.Entries.ContainsKey("path") != singlePath.Value.HasValue
            || map.Entries.ContainsKey("paths") != (rawPaths.Value.Count > 0)
            || (singlePath.Value.HasValue && rawPaths.Value.Count > 0))
        {
            return OperationResult.Fail<ContractDifferConfig>(
                DiagnosticCodes.ConfigDifferInvalid, $"Invalid or ambiguous targets for '{kind.Value}'.");
        }

        if (kind.Value == "configuration" && !hasPaths)
        {
            paths.Add(SafeRelativePath.Parse(".env.example").Value);
        }

        return OperationResult.Ok<ContractDifferConfig>(new ContractDifferConfig(kind.Value!, paths, rootPath.Value));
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

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]*\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex IdentifierRegex();
}
