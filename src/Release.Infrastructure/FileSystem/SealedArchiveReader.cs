using System.Text.Json;

namespace Release.Infrastructure.FileSystem;

internal sealed class SealedArchiveReader(string repositorySlug, SemVerVersion version, GitOid? expectedCommit)
{
    internal async Task<OperationResult<VerifiedBundle>> ReadAsync(string directory, CancellationToken cancellationToken)
    {
        string root = Path.GetFullPath(directory);
        if (!Directory.Exists(root))
        {
            return OperationResult.Fail<VerifiedBundle>(DiagnosticCodes.ArtifactMissing,
                $"Sealed directory '{root}' does not exist.", FailureKind.NotConfigured);
        }

        var clean = PathSafety.EnsureCleanFlatDirectory(root);
        if (!clean.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(clean);
        }

        string manifestPath = Path.Combine(root, ArtifactInventory.ArtifactManifestFileName);
        string sumsPath = Path.Combine(root, ArtifactInventory.Sha256SumsFileName);
        if (!File.Exists(manifestPath) || !File.Exists(sumsPath))
        {
            return OperationResult.Fail<VerifiedBundle>(DiagnosticCodes.ArtifactMissing,
                $"Sealed directory '{root}' is missing '{ArtifactInventory.ArtifactManifestFileName}' or '{ArtifactInventory.Sha256SumsFileName}'.");
        }

        var manifestText = await CapturedMetadata.ReadAsync(manifestPath, root, ArtifactLimits.MetadataFileBytes, cancellationToken);
        if (!manifestText.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(manifestText);
        }

        var sums = await CapturedMetadata.ReadAsync(sumsPath, root, ArtifactLimits.MetadataFileBytes, cancellationToken);
        if (!sums.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(sums);
        }

        var manifest = ReadManifest(manifestText.Value!.Text);
        if (!manifest.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(manifest);
        }

        var checksums = ChecksumList.Parse(sums.Value!.Text);
        if (!checksums.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(checksums);
        }

        var artifacts = manifest.Value!.Artifacts;
        var inventory = VerifyInventory(root, artifacts);
        if (!inventory.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(inventory);
        }

        var entries = checksums.Value!;
        if (entries.Count != artifacts.Count + 1
            || !entries.TryGetValue(ArtifactInventory.ArtifactManifestFileName, out var digest)
            || !manifestText.Value.Digest.FixedTimeEquals(digest))
        {
            return OperationResult.Fail<VerifiedBundle>(DiagnosticCodes.ArtifactDigestMismatch,
                "SHA256SUMS does not match the sealed manifest.");
        }

        foreach (var artifact in artifacts)
        {
            var verified = await VerifyMemberAsync(root, artifact, entries, cancellationToken);
            if (!verified.IsSuccess)
            {
                return OperationResult.FailFrom<VerifiedBundle>(verified);
            }
        }

        return OperationResult.Ok(new VerifiedBundle(manifest.Value, sums.Value, File.Exists(sumsPath + ".sig")));
    }

    private OperationResult<ReleaseArtifactManifestDocument> ReadManifest(string text)
    {
        ReleaseArtifactManifestDocument? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(text, ReleaseJsonContext.Default.ReleaseArtifactManifestDocument);
        }
        catch (JsonException)
        {
            return OperationResult.Fail<ReleaseArtifactManifestDocument>(DiagnosticCodes.ArtifactDigestMismatch,
                "Invalid sealed artifact manifest.");
        }

        if (manifest is null || manifest.SchemaVersion != 1
            || !string.Equals(manifest.RepositorySlug, repositorySlug, StringComparison.Ordinal)
            || !string.Equals(manifest.Version, version.Value, StringComparison.Ordinal)
            || !string.Equals(manifest.TagName, version.TagName, StringComparison.Ordinal)
            || !GitOid.Parse(manifest.CommitOid).IsSuccess
            || (expectedCommit is { } expected && manifest.CommitOid != expected.Value))
        {
            return OperationResult.Fail<ReleaseArtifactManifestDocument>(DiagnosticCodes.ArtifactDigestMismatch,
                "Sealed release-artifact-manifest.v1.json identity does not match expected repository/version/tag/commit.");
        }

        return OperationResult.Ok(manifest);
    }

    private static OperationResult VerifyInventory(string root, IReadOnlyList<SealedArtifactEntry>? artifacts)
    {
        if (artifacts is null)
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactDigestMismatch, "Missing artifact inventory.");
        }

        HashSet<string> owners = new(ArtifactInventory.AllowedDetachedVerificationFiles, StringComparer.OrdinalIgnoreCase)
        {
            ArtifactInventory.ArtifactManifestFileName,
            ArtifactInventory.Sha256SumsFileName,
        };
        HashSet<string> expectedFiles = new(StringComparer.Ordinal)
        {
            ArtifactInventory.ArtifactManifestFileName,
            ArtifactInventory.Sha256SumsFileName,
        };
        foreach (var entry in artifacts)
        {
            if (entry is null || !ArtifactName.IsPortable(entry.FileName) || !owners.Add(entry.FileName)
                || entry.Tier is not ("metadata" or "binary") || entry.SizeBytes < 0)
            {
                return OperationResult.Fail(DiagnosticCodes.ArtifactDigestMismatch, "Invalid or duplicate artifact claim.");
            }

            expectedFiles.Add(entry.FileName);
        }

        if (!ArtifactInventory.CoreRequiredMetadataFiles.All(expectedFiles.Contains))
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactMissing, "Sealed manifest omits required metadata.");
        }

        foreach (string actualPath in Directory.GetFiles(root))
        {
            string name = Path.GetFileName(actualPath);
            if (!expectedFiles.Contains(name) && !ArtifactInventory.AllowedDetachedVerificationFiles.Contains(name))
            {
                return OperationResult.Fail(DiagnosticCodes.ArtifactExtraFileRejected,
                    $"Unexpected extra file '{name}' present in sealed directory '{root}'.");
            }
        }

        return OperationResult.Ok();
    }

    private static async Task<OperationResult> VerifyMemberAsync(
        string root, SealedArtifactEntry entry, Dictionary<string, Sha256Digest> entries, CancellationToken cancellationToken)
    {
        long ceiling = entry.Tier == "binary" ? ArtifactLimits.BinaryFileBytes : ArtifactLimits.MetadataFileBytes;
        var actual = await StreamingFileHasher.HashAndOptionallyStageAsync(
            Path.Combine(root, entry.FileName), root, null, ceiling, cancellationToken);
        if (!actual.IsSuccess)
        {
            return actual;
        }

        var manifestDigest = Sha256Digest.Parse(entry.Sha256);
        if (!manifestDigest.IsSuccess
            || !actual.Value.Digest.FixedTimeEquals(manifestDigest.Value)
            || actual.Value.SizeBytes != entry.SizeBytes
            || !entries.TryGetValue(entry.FileName, out var sumsDigest)
            || !actual.Value.Digest.FixedTimeEquals(sumsDigest))
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactDigestMismatch,
                $"Sealed artifact '{entry.FileName}' failed SHA-256 or byte-length verification.");
        }

        return OperationResult.Ok();
    }
}
