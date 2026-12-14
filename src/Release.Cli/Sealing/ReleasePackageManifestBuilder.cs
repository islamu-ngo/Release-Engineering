using System.Text.Json;
using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing.Models;
using Release.Cli.Serialization;

namespace Release.Cli.Sealing;

internal sealed class ReleasePackageManifestBuilder(
    DeliverablesConfig deliverables,
    long maximumPackageBytes = 1024L * 1024 * 1024,
    long maximumSbomBytes = 16L * 1024 * 1024)
{
    private readonly DeliverablesConfig _deliverables = deliverables;
    private readonly long _maximumPackageBytes = maximumPackageBytes;
    private readonly long _maximumSbomBytes = maximumSbomBytes;

    public async Task<OperationResult<ReleasePackageManifestDocument>> BuildAsync(
        string stagingDirectory,
        SemVerVersion version,
        GitOid commitOid,
        CancellationToken cancellationToken = default)
    {
        string fullStaging = Path.GetFullPath(stagingDirectory);
        if (!Directory.Exists(fullStaging))
        {
            return OperationResult<ReleasePackageManifestDocument>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Staging directory '{fullStaging}' does not exist.",
                ExitCodeCategory.NotConfigured);
        }

        OperationResult rootCheck = PathSafety.EnsureNoSymlinkOrReparsePointInChain(fullStaging, fullStaging);
        if (!rootCheck.IsSuccess)
        {
            return OperationResult<ReleasePackageManifestDocument>.Fail(DiagnosticCodes.ArtifactSymlinkRejected, rootCheck.Message!);
        }

        string[] allFiles = Directory.GetFiles(fullStaging, "*", SearchOption.TopDirectoryOnly)
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .ToArray();

        List<ReleasePackageEntry> entries = [];
        HashSet<string> claimedFiles = new(StringComparer.Ordinal);

        foreach (PackageDeliverableConfig pkgConfig in _deliverables.Packages.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            OperationResult<ReleasePackageEntry> built = await BuildSinglePackageEntryAsync(
                fullStaging,
                allFiles,
                pkgConfig,
                claimedFiles,
                cancellationToken);

            if (!built.IsSuccess)
            {
                return OperationResult<ReleasePackageManifestDocument>.FailFrom(built);
            }

            entries.Add(built.Value!);
        }

        return OperationResult<ReleasePackageManifestDocument>.Ok(new ReleasePackageManifestDocument(
            SchemaVersion: 1,
            Version: version.Value,
            CommitOid: commitOid.Value,
            Packages: entries));
    }

    public OperationResult<ReleasePackageManifestDocument> ParseAndValidateSchema(
        string jsonContent,
        SemVerVersion expectedVersion,
        GitOid expectedCommitOid)
    {
        ReleasePackageManifestDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(jsonContent, ReleaseJsonContext.Default.ReleasePackageManifestDocument);
        }
        catch (JsonException ex)
        {
            return OperationResult<ReleasePackageManifestDocument>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Failed to parse release-packages.v1.json: {ex.Message}");
        }

        if (document is null || document.SchemaVersion != 1 || document.Packages is null)
        {
            return OperationResult<ReleasePackageManifestDocument>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                "release-packages.v1.json must declare schemaVersion 1 and a non-null packages array.");
        }

        if (!string.Equals(document.Version, expectedVersion.Value, StringComparison.Ordinal)
            || !string.Equals(document.CommitOid, expectedCommitOid.Value, StringComparison.Ordinal))
        {
            return OperationResult<ReleasePackageManifestDocument>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                "release-packages.v1.json version or commitOid does not match the release target.");
        }

        OperationResult validateEntries = ValidateDeclaredPackages(document.Packages);
        return validateEntries.IsSuccess
            ? OperationResult<ReleasePackageManifestDocument>.Ok(document)
            : OperationResult<ReleasePackageManifestDocument>.FailFrom(validateEntries);
    }

    private async Task<OperationResult<ReleasePackageEntry>> BuildSinglePackageEntryAsync(
        string fullStaging,
        string[] allFiles,
        PackageDeliverableConfig pkgConfig,
        HashSet<string> claimedFiles,
        CancellationToken cancellationToken)
    {
        List<string> matches = allFiles
            .Where(path => MatchesPackage(Path.GetFileName(path), pkgConfig))
            .ToList();

        if (matches.Count == 0)
        {
            return OperationResult<ReleasePackageEntry>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"No staged package file matched declared package '{pkgConfig.Id}' ({pkgConfig.Surface}/{pkgConfig.Rid}/.{pkgConfig.Format}).");
        }

        if (matches.Count > 1)
        {
            return OperationResult<ReleasePackageEntry>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Multiple staged package files matched declared package '{pkgConfig.Id}': {string.Join(", ", matches.Select(Path.GetFileName))}.");
        }

        string pkgFullPath = matches[0];
        string fileName = Path.GetFileName(pkgFullPath);
        OperationResult<SafeRelativePath> safeName = SafeRelativePath.Parse(fileName);
        if (!safeName.IsSuccess)
        {
            return OperationResult<ReleasePackageEntry>.FailFrom(safeName);
        }

        if (!claimedFiles.Add(fileName))
        {
            return OperationResult<ReleasePackageEntry>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Package file '{fileName}' was claimed by multiple deliverable declarations.");
        }

        OperationResult<(Sha256Digest Digest, long SizeBytes)> pkgHash = await StreamingFileHasher.HashAndOptionallyStageAsync(
            pkgFullPath,
            fullStaging,
            destinationPath: null,
            _maximumPackageBytes,
            cancellationToken);

        if (!pkgHash.IsSuccess)
        {
            return OperationResult<ReleasePackageEntry>.FailFrom(pkgHash);
        }

        string? sbomFileName = null;
        string? sbomSha256 = null;
        long? sbomSize = null;

        if (string.Equals(pkgConfig.Sbom, "cyclonedx-json", StringComparison.Ordinal))
        {
            string expectedSbomName = fileName + ".cdx.json";
            string expectedSbomPath = Path.Combine(fullStaging, expectedSbomName);
            if (!File.Exists(expectedSbomPath) && !PathSafety.IsSymlinkOrReparsePoint(expectedSbomPath))
            {
                return OperationResult<ReleasePackageEntry>.Fail(
                    DiagnosticCodes.PackageManifestInvalid,
                    $"Required CycloneDX SBOM '{expectedSbomName}' for package '{pkgConfig.Id}' is missing.");
            }

            OperationResult<(Sha256Digest Digest, long SizeBytes)> sbomHash = await StreamingFileHasher.HashAndOptionallyStageAsync(
                expectedSbomPath,
                fullStaging,
                destinationPath: null,
                _maximumSbomBytes,
                cancellationToken);

            if (!sbomHash.IsSuccess)
            {
                return OperationResult<ReleasePackageEntry>.FailFrom(sbomHash);
            }

            sbomFileName = expectedSbomName;
            sbomSha256 = sbomHash.Value.Digest.Value;
            sbomSize = sbomHash.Value.SizeBytes;
        }

        return OperationResult<ReleasePackageEntry>.Ok(new ReleasePackageEntry(
            pkgConfig.Id,
            pkgConfig.Surface,
            pkgConfig.Rid,
            pkgConfig.Format,
            fileName,
            pkgHash.Value.Digest.Value,
            pkgHash.Value.SizeBytes,
            ResolveMediaType(pkgConfig.Format),
            sbomFileName,
            sbomSha256,
            sbomSize));
    }

    private OperationResult ValidateDeclaredPackages(IReadOnlyList<ReleasePackageEntry> packages)
    {
        Dictionary<string, PackageDeliverableConfig> expectedById =
            _deliverables.Packages.ToDictionary(p => p.Id, StringComparer.Ordinal);
        HashSet<string> seenIds = new(StringComparer.Ordinal);

        foreach (ReleasePackageEntry entry in packages)
        {
            if (!expectedById.TryGetValue(entry.Id, out PackageDeliverableConfig? expected))
            {
                return OperationResult.Fail(DiagnosticCodes.PackageManifestInvalid, $"Undeclared package id '{entry.Id}' in release-packages.v1.json.");
            }

            if (!seenIds.Add(entry.Id))
            {
                return OperationResult.Fail(DiagnosticCodes.PackageManifestInvalid, $"Duplicate package id '{entry.Id}' in release-packages.v1.json.");
            }

            if (!SafeRelativePath.Parse(entry.FileName).IsSuccess || entry.FileName.Contains('/', StringComparison.Ordinal))
            {
                return OperationResult.Fail(DiagnosticCodes.ConfigPathInvalid, $"Invalid package filename '{entry.FileName}'.");
            }

            if (!Sha256Digest.Parse(entry.Sha256).IsSuccess || entry.SizeBytes < 0)
            {
                return OperationResult.Fail(DiagnosticCodes.PackageManifestInvalid, $"Invalid digest or size for package '{entry.Id}'.");
            }

            if (string.Equals(expected.Sbom, "cyclonedx-json", StringComparison.Ordinal)
                && (string.IsNullOrEmpty(entry.SbomFileName)
                    || !SafeRelativePath.Parse(entry.SbomFileName).IsSuccess
                    || entry.SbomFileName.Contains('/', StringComparison.Ordinal)
                    || !Sha256Digest.Parse(entry.SbomSha256).IsSuccess
                    || entry.SbomSizeBytes is null or < 0))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.PackageManifestInvalid,
                    $"Package '{entry.Id}' requires valid CycloneDX SBOM metadata in release-packages.v1.json.");
            }
        }

        string? missing = expectedById.Keys.FirstOrDefault(id => !seenIds.Contains(id));
        return missing is not null
            ? OperationResult.Fail(DiagnosticCodes.PackageManifestInvalid, $"Configured package '{missing}' is missing from release-packages.v1.json.")
            : OperationResult.Ok();
    }

    private static bool MatchesPackage(string fileName, PackageDeliverableConfig pkgConfig)
    {
        if (fileName.EndsWith(".cdx.json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(pkgConfig.FilePattern))
        {
            return MatchesWildcard(fileName, pkgConfig.FilePattern);
        }

        string requiredSuffix = "." + pkgConfig.Format;
        if (!fileName.EndsWith(requiredSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(pkgConfig.Rid, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return fileName.Contains(pkgConfig.Rid, StringComparison.OrdinalIgnoreCase)
            && fileName.Contains(pkgConfig.Surface, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesWildcard(string text, string pattern)
    {
        string regexPattern = @"\A" + Regex.Escape(pattern)
            .Replace("\\*", ".*", StringComparison.Ordinal)
            .Replace("\\?", ".", StringComparison.Ordinal) + @"\z";

        return Regex.IsMatch(text, regexPattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }

    private static string ResolveMediaType(string format) =>
        format.ToLowerInvariant() switch
        {
            "tar.gz" or "tgz" => "application/gzip",
            "zip" => "application/zip",
            "nupkg" => "application/zip",
            "deb" => "application/vnd.debian.binary-package",
            "rpm" => "application/x-rpm",
            "pkg.tar.zst" => "application/zstd",
            "apk" => "application/vnd.alpine.package",
            _ => "application/octet-stream",
        };
}
