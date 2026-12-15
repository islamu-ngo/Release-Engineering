using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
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
            return OperationResult<ReleaseConfig>.Fail("config_path_invalid", "Configuration file path must be non-empty.");
        }

        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult<ReleaseConfig>.Fail(
                "config_not_found",
                $"Release configuration file not found at '{fullPath}'.",
                ExitCodeCategory.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullPath))
        {
            return OperationResult<ReleaseConfig>.Fail("path_symlink_rejected", $"Configuration file '{fullPath}' must not be a symlink.");
        }

        FileInfo info = new(fullPath);
        if (info.Length > _maximumConfigBytes)
        {
            return OperationResult<ReleaseConfig>.Fail(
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
            return OperationResult<ReleaseConfig>.Fail(
                "config_too_large",
                $"Configuration '{sourceName}' exceeds maximum allowed size ({_maximumConfigBytes} bytes).");
        }

        OperationResult<StrictYamlMapping> rootResult = StrictYamlParser.ParseMapping(yamlContent, sourceName);
        if (!rootResult.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(rootResult.DiagnosticCode!, rootResult.Message!);
        }

        StrictYamlMapping root = rootResult.Value!;
        OperationResult rootKeyCheck = StrictYamlParser.ValidateAllowedKeys(root, "root", RootKeys);
        if (!rootKeyCheck.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(rootKeyCheck.DiagnosticCode!, rootKeyCheck.Message!);
        }

        OperationResult<int> schemaVersion = StrictYamlParser.GetRequiredInt(root, "schemaVersion", "root");
        if (!schemaVersion.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(schemaVersion.DiagnosticCode!, schemaVersion.Message!);
        }

        if (schemaVersion.Value != 1)
        {
            return OperationResult<ReleaseConfig>.Fail(
                "config_schema_unsupported",
                $"Unsupported release.config.yaml schemaVersion '{schemaVersion.Value}'. Expected 1.");
        }

        OperationResult<RepositoryConfig> repository = ParseRepository(root);
        if (!repository.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(repository.DiagnosticCode!, repository.Message!);
        }

        OperationResult<TrustConfig> trust = ParseTrust(root);
        if (!trust.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(trust.DiagnosticCode!, trust.Message!);
        }

        OperationResult<PolicyPathsConfig> policy = ParsePolicy(root);
        if (!policy.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(policy.DiagnosticCode!, policy.Message!);
        }

        OperationResult<DeliverablesConfig> deliverables = ParseDeliverables(root);
        if (!deliverables.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(deliverables.DiagnosticCode!, deliverables.Message!);
        }

        OperationResult<ContractsConfig> contracts = ParseContracts(root);
        if (!contracts.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(contracts.DiagnosticCode!, contracts.Message!);
        }

        OperationResult<ChangelogConfig> changelog = ParseChangelog(root);
        if (!changelog.IsSuccess)
        {
            return OperationResult<ReleaseConfig>.Fail(changelog.DiagnosticCode!, changelog.Message!);
        }

        return OperationResult<ReleaseConfig>.Ok(new ReleaseConfig(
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
            return OperationResult<RepositoryConfig>.Fail(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "repository", RepositoryKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<RepositoryConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<string> slug = StrictYamlParser.GetRequiredString(section, "slug", "repository");
        OperationResult<string> displayName = StrictYamlParser.GetRequiredString(section, "displayName", "repository");
        OperationResult<string> defaultBranch = StrictYamlParser.GetRequiredString(section, "defaultBranch", "repository");
        OperationResult<string> publicationBase = StrictYamlParser.GetRequiredString(section, "publicationBase", "repository");

        if (!slug.IsSuccess)
        {
            return OperationResult<RepositoryConfig>.Fail(slug.DiagnosticCode!, slug.Message!);
        }

        if (!RepoSlugRegex().IsMatch(slug.Value!))
        {
            return OperationResult<RepositoryConfig>.Fail("config_slug_invalid", $"Repository slug '{slug.Value}' must match '<owner>/<repo>'.");
        }

        if (!displayName.IsSuccess)
        {
            return OperationResult<RepositoryConfig>.Fail(displayName.DiagnosticCode!, displayName.Message!);
        }

        if (!defaultBranch.IsSuccess)
        {
            return OperationResult<RepositoryConfig>.Fail(defaultBranch.DiagnosticCode!, defaultBranch.Message!);
        }

        if (!publicationBase.IsSuccess)
        {
            return OperationResult<RepositoryConfig>.Fail(publicationBase.DiagnosticCode!, publicationBase.Message!);
        }

        if (!Uri.TryCreate(publicationBase.Value, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, "https", StringComparison.Ordinal))
        {
            return OperationResult<RepositoryConfig>.Fail(
                "config_url_invalid",
                $"repository.publicationBase '{publicationBase.Value}' must be a valid HTTPS URL.");
        }

        return OperationResult<RepositoryConfig>.Ok(new RepositoryConfig(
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
            return OperationResult<TrustConfig>.Fail(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "trust", TrustKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<TrustConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<string> signersRaw = StrictYamlParser.GetRequiredString(section, "allowedSignersPath", "trust");
        if (!signersRaw.IsSuccess)
        {
            return OperationResult<TrustConfig>.Fail(signersRaw.DiagnosticCode!, signersRaw.Message!);
        }

        OperationResult<SafeRelativePath> signersPath = SafeRelativePath.Parse(signersRaw.Value);
        if (!signersPath.IsSuccess)
        {
            return OperationResult<TrustConfig>.Fail(signersPath.DiagnosticCode!, signersPath.Message!);
        }

        OperationResult<string> nsRaw = StrictYamlParser.GetRequiredString(section, "checksumNamespace", "trust");
        if (!nsRaw.IsSuccess)
        {
            return OperationResult<TrustConfig>.Fail(nsRaw.DiagnosticCode!, nsRaw.Message!);
        }

        OperationResult<OpenSshNamespace> ns = OpenSshNamespace.Parse(nsRaw.Value);
        if (!ns.IsSuccess)
        {
            return OperationResult<TrustConfig>.Fail(ns.DiagnosticCode!, ns.Message!);
        }

        return OperationResult<TrustConfig>.Ok(new TrustConfig(signersPath.Value, ns.Value));
    }

    private static OperationResult<PolicyPathsConfig> ParsePolicy(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "policy", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult<PolicyPathsConfig>.Fail(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "policy", PolicyKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<PolicyPathsConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<SafeRelativePath> releasePolicy = ParseRequiredRelativePath(section, "releasePolicyPath", "policy");
        if (!releasePolicy.IsSuccess)
        {
            return OperationResult<PolicyPathsConfig>.Fail(releasePolicy.DiagnosticCode!, releasePolicy.Message!);
        }

        OperationResult<SafeRelativePath> scopeRegistry = ParseRequiredRelativePath(section, "scopeRegistryPath", "policy");
        if (!scopeRegistry.IsSuccess)
        {
            return OperationResult<PolicyPathsConfig>.Fail(scopeRegistry.DiagnosticCode!, scopeRegistry.Message!);
        }

        OperationResult<SafeRelativePath?> toolchainLock = ParseOptionalRelativePath(section, "toolchainLockPath", "policy");
        if (!toolchainLock.IsSuccess)
        {
            return OperationResult<PolicyPathsConfig>.Fail(toolchainLock.DiagnosticCode!, toolchainLock.Message!);
        }

        OperationResult<SafeRelativePath?> cliffConfig = ParseOptionalRelativePath(section, "cliffConfigPath", "policy");
        if (!cliffConfig.IsSuccess)
        {
            return OperationResult<PolicyPathsConfig>.Fail(cliffConfig.DiagnosticCode!, cliffConfig.Message!);
        }

        return OperationResult<PolicyPathsConfig>.Ok(new PolicyPathsConfig(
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
            return OperationResult<DeliverablesConfig>.Fail(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "deliverables", DeliverablesKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<DeliverablesConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<IReadOnlyList<string>> images = StrictYamlParser.GetStringList(section, "images", "deliverables", required: false);
        if (!images.IsSuccess)
        {
            return OperationResult<DeliverablesConfig>.Fail(images.DiagnosticCode!, images.Message!);
        }

        HashSet<string> seenImages = new(StringComparer.Ordinal);
        foreach (string image in images.Value!)
        {
            if (!IdentifierRegex().IsMatch(image))
            {
                return OperationResult<DeliverablesConfig>.Fail("config_identifier_invalid", $"Deliverable image id '{image}' is invalid.");
            }

            if (!seenImages.Add(image))
            {
                return OperationResult<DeliverablesConfig>.Fail("config_duplicate_value", $"Duplicate deliverable image id '{image}'.");
            }
        }

        List<PackageDeliverableConfig> packages = [];
        if (section.Entries.TryGetValue("packages", out IStrictYamlNode? packagesNode))
        {
            if (packagesNode is not StrictYamlSequence packageSeq)
            {
                return OperationResult<DeliverablesConfig>.Fail("config_invalid_type", "deliverables.packages must be a sequence.");
            }

            HashSet<string> seenPackageIds = new(StringComparer.Ordinal);
            foreach (IStrictYamlNode item in packageSeq.Items)
            {
                if (item is not StrictYamlMapping pkgMap)
                {
                    return OperationResult<DeliverablesConfig>.Fail("config_invalid_type", "Each deliverables.packages item must be a mapping.");
                }

                OperationResult<PackageDeliverableConfig> pkgResult = ParsePackageItem(pkgMap, seenPackageIds);
                if (!pkgResult.IsSuccess)
                {
                    return OperationResult<DeliverablesConfig>.Fail(pkgResult.DiagnosticCode!, pkgResult.Message!);
                }

                packages.Add(pkgResult.Value!);
            }
        }

        return OperationResult<DeliverablesConfig>.Ok(new DeliverablesConfig(images.Value, packages));
    }

    private static OperationResult<PackageDeliverableConfig> ParsePackageItem(
        StrictYamlMapping pkgMap,
        HashSet<string> seenPackageIds)
    {
        OperationResult pkgKeyCheck = StrictYamlParser.ValidateAllowedKeys(pkgMap, "deliverables.packages[]", PackageKeys);
        if (!pkgKeyCheck.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(pkgKeyCheck.DiagnosticCode!, pkgKeyCheck.Message!);
        }

        OperationResult<string> id = StrictYamlParser.GetRequiredString(pkgMap, "id", "deliverables.packages[]");
        OperationResult<string> surface = StrictYamlParser.GetRequiredString(pkgMap, "surface", "deliverables.packages[]");
        OperationResult<string> rid = StrictYamlParser.GetRequiredString(pkgMap, "rid", "deliverables.packages[]");
        OperationResult<string> format = StrictYamlParser.GetRequiredString(pkgMap, "format", "deliverables.packages[]");
        OperationResult<string> sbom = StrictYamlParser.GetRequiredString(pkgMap, "sbom", "deliverables.packages[]");
        OperationResult<string?> filePattern = StrictYamlParser.GetOptionalString(pkgMap, "filePattern", "deliverables.packages[]");

        if (!id.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(id.DiagnosticCode!, id.Message!);
        }

        if (!IdentifierRegex().IsMatch(id.Value!))
        {
            return OperationResult<PackageDeliverableConfig>.Fail("config_identifier_invalid", $"Package id '{id.Value}' is invalid.");
        }

        if (!seenPackageIds.Add(id.Value!))
        {
            return OperationResult<PackageDeliverableConfig>.Fail("config_duplicate_value", $"Duplicate package id '{id.Value}'.");
        }

        if (!surface.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(surface.DiagnosticCode!, surface.Message!);
        }

        if (!rid.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(rid.DiagnosticCode!, rid.Message!);
        }

        if (!format.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(format.DiagnosticCode!, format.Message!);
        }

        if (!sbom.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(sbom.DiagnosticCode!, sbom.Message!);
        }

        if (!AllowedSbomFormats.Contains(sbom.Value!))
        {
            return OperationResult<PackageDeliverableConfig>.Fail(
                "config_value_invalid",
                $"Package '{id.Value}' has unsupported sbom value '{sbom.Value}'. Allowed: cyclonedx-json, none.");
        }

        if (!filePattern.IsSuccess)
        {
            return OperationResult<PackageDeliverableConfig>.Fail(filePattern.DiagnosticCode!, filePattern.Message!);
        }

        return OperationResult<PackageDeliverableConfig>.Ok(new PackageDeliverableConfig(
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
            return OperationResult<ContractsConfig>.Fail(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "contracts", ContractsKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ContractsConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        List<ContractDifferConfig> differs = [];
        if (section.Entries.TryGetValue("differs", out IStrictYamlNode? differsNode))
        {
            if (differsNode is not StrictYamlSequence differSeq)
            {
                return OperationResult<ContractsConfig>.Fail("config_invalid_type", "contracts.differs must be a sequence.");
            }

            foreach (IStrictYamlNode item in differSeq.Items)
            {
                OperationResult<ContractDifferConfig> differResult = ParseDifferEntry(item);
                if (!differResult.IsSuccess)
                {
                    return OperationResult<ContractsConfig>.Fail(differResult.DiagnosticCode!, differResult.Message!);
                }

                if (differs.Any(existing => existing.Kind == differResult.Value!.Kind))
                {
                    return OperationResult<ContractsConfig>.Fail(DiagnosticCodes.ConfigDifferInvalid, "Specify each differ kind only once.");
                }

                differs.Add(differResult.Value!);
            }
        }

        return OperationResult<ContractsConfig>.Ok(new ContractsConfig(differs));
    }

    private static OperationResult<ContractDifferConfig> ParseDifferEntry(IStrictYamlNode item)
    {
        if (item is not StrictYamlMapping map)
        {
            return OperationResult<ContractDifferConfig>.Fail(DiagnosticCodes.ConfigDifferInvalid, "Each contracts.differs entry must be a mapping.");
        }

        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(map, "contracts.differs[]", DifferKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ContractDifferConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<string> kind = StrictYamlParser.GetRequiredString(map, "kind", "contracts.differs[]");
        if (!kind.IsSuccess)
        {
            return OperationResult<ContractDifferConfig>.Fail(kind.DiagnosticCode!, kind.Message!);
        }

        if (!AllowedDifferKinds.Contains(kind.Value!))
        {
            return OperationResult<ContractDifferConfig>.Fail("config_differ_invalid", $"Unknown contract differ kind '{kind.Value}'.");
        }

        List<SafeRelativePath> paths = [];
        OperationResult<IReadOnlyList<string>> rawPaths = StrictYamlParser.GetStringList(map, "paths", "contracts.differs[]", required: false);
        if (!rawPaths.IsSuccess)
        {
            return OperationResult<ContractDifferConfig>.Fail(rawPaths.DiagnosticCode!, rawPaths.Message!);
        }

        foreach (string rawPath in rawPaths.Value!)
        {
            OperationResult<SafeRelativePath> parsedPath = SafeRelativePath.Parse(rawPath);
            if (!parsedPath.IsSuccess)
            {
                return OperationResult<ContractDifferConfig>.Fail(parsedPath.DiagnosticCode!, parsedPath.Message!);
            }

            paths.Add(parsedPath.Value);
        }

        OperationResult<SafeRelativePath?> singlePath = ParseOptionalRelativePath(map, "path", "contracts.differs[]");
        if (!singlePath.IsSuccess)
        {
            return OperationResult<ContractDifferConfig>.Fail(singlePath.DiagnosticCode!, singlePath.Message!);
        }

        if (singlePath.Value is { } sp)
        {
            paths.Add(sp);
        }

        OperationResult<SafeRelativePath?> rootPath = ParseOptionalRelativePath(map, "root", "contracts.differs[]");
        if (!rootPath.IsSuccess)
        {
            return OperationResult<ContractDifferConfig>.Fail(rootPath.DiagnosticCode!, rootPath.Message!);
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
            return OperationResult<ContractDifferConfig>.Fail(
                DiagnosticCodes.ConfigDifferInvalid, $"Invalid or ambiguous targets for '{kind.Value}'.");
        }

        if (kind.Value == "configuration" && !hasPaths)
        {
            paths.Add(new SafeRelativePath(".env.example"));
        }

        return OperationResult<ContractDifferConfig>.Ok(new ContractDifferConfig(kind.Value!, paths, rootPath.Value));
    }

    private static OperationResult<ChangelogConfig> ParseChangelog(StrictYamlMapping root)
    {
        OperationResult<StrictYamlMapping> sectionResult = StrictYamlParser.GetRequiredMapping(root, "changelog", "root");
        if (!sectionResult.IsSuccess)
        {
            return OperationResult<ChangelogConfig>.Fail(sectionResult.DiagnosticCode!, sectionResult.Message!);
        }

        StrictYamlMapping section = sectionResult.Value!;
        OperationResult keyCheck = StrictYamlParser.ValidateAllowedKeys(section, "changelog", ChangelogKeys);
        if (!keyCheck.IsSuccess)
        {
            return OperationResult<ChangelogConfig>.Fail(keyCheck.DiagnosticCode!, keyCheck.Message!);
        }

        OperationResult<SafeRelativePath> publicPage = ParseRequiredRelativePath(section, "publicPage", "changelog");
        if (!publicPage.IsSuccess)
        {
            return OperationResult<ChangelogConfig>.Fail(publicPage.DiagnosticCode!, publicPage.Message!);
        }

        OperationResult<SafeRelativePath> manifestPath = ParseRequiredRelativePath(section, "manifestPath", "changelog");
        if (!manifestPath.IsSuccess)
        {
            return OperationResult<ChangelogConfig>.Fail(manifestPath.DiagnosticCode!, manifestPath.Message!);
        }

        OperationResult<SafeRelativePath> archiveRoot = ParseRequiredRelativePath(section, "archiveRoot", "changelog");
        if (!archiveRoot.IsSuccess)
        {
            return OperationResult<ChangelogConfig>.Fail(archiveRoot.DiagnosticCode!, archiveRoot.Message!);
        }

        return OperationResult<ChangelogConfig>.Ok(new ChangelogConfig(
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
            return OperationResult<SafeRelativePath>.Fail(raw.DiagnosticCode!, raw.Message!);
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
            return OperationResult<SafeRelativePath?>.Fail(raw.DiagnosticCode!, raw.Message!);
        }

        if (raw.Value is not { } pathText)
        {
            return OperationResult<SafeRelativePath?>.Ok(null);
        }

        OperationResult<SafeRelativePath> parsed = SafeRelativePath.Parse(pathText);
        return parsed.IsSuccess
            ? OperationResult<SafeRelativePath?>.Ok(parsed.Value)
            : OperationResult<SafeRelativePath?>.Fail(parsed.DiagnosticCode!, parsed.Message!);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex RepoSlugRegex();

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]*\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex IdentifierRegex();
}
