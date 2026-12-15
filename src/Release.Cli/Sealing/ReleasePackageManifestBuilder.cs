using System.Text.Json;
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

        foreach (PackageDeliverableConfig pkgConfig in _deliverables.Packages.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            OperationResult<ReleasePackageEntry> built = await BuildSinglePackageEntryAsync(
                fullStaging,
                allFiles,
                pkgConfig,
                cancellationToken);

            if (!built.IsSuccess)
            {
                return OperationResult<ReleasePackageManifestDocument>.FailFrom(built);
            }

            entries.Add(built.Value!);
        }

        var inventory = ValidateInventory(entries);
        if (!inventory.IsSuccess)
        {
            return OperationResult<ReleasePackageManifestDocument>.FailFrom(inventory);
        }

        return OperationResult<ReleasePackageManifestDocument>.Ok(new ReleasePackageManifestDocument(
            SchemaVersion: 1,
            Version: version.Value,
            CommitOid: commitOid.Value,
            Packages: inventory.Value!.Packages));
    }

    public OperationResult<ArtifactInventory> ParseAndValidateSchema(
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
            return OperationResult<ArtifactInventory>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Failed to parse release-packages.v1.json: {ex.Message}");
        }

        if (document is null || document.SchemaVersion != 1 || document.Packages is null)
        {
            return OperationResult<ArtifactInventory>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                "release-packages.v1.json must declare schemaVersion 1 and a non-null packages array.");
        }

        if (!string.Equals(document.Version, expectedVersion.Value, StringComparison.Ordinal)
            || !string.Equals(document.CommitOid, expectedCommitOid.Value, StringComparison.Ordinal))
        {
            return OperationResult<ArtifactInventory>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                "release-packages.v1.json version or commitOid does not match the release target.");
        }

        return ValidateInventory(document.Packages);
    }

    private OperationResult<ArtifactInventory> ValidateInventory(IReadOnlyList<ReleasePackageEntry> entries) =>
        ArtifactInventory.Create(_deliverables, entries, maximumPackageBytes: _maximumPackageBytes, maximumSbomBytes: _maximumSbomBytes);

    private async Task<OperationResult<ReleasePackageEntry>> BuildSinglePackageEntryAsync(
        string fullStaging,
        string[] allFiles,
        PackageDeliverableConfig pkgConfig,
        CancellationToken cancellationToken)
    {
        List<string> matches = allFiles
            .Where(path => ArtifactInventory.MatchesPackage(Path.GetFileName(path), pkgConfig))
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
        if (!ArtifactName.IsPortable(fileName))
        {
            return OperationResult<ReleasePackageEntry>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Non-portable package filename for '{pkgConfig.Id}'.");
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
            ArtifactInventory.MediaType(pkgConfig.Format),
            sbomFileName,
            sbomSha256,
            sbomSize));
    }
}
