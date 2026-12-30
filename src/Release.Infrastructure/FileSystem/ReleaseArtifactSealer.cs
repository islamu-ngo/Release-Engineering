using System.Text;
using System.Text.Json;

namespace Release.Infrastructure.FileSystem;

internal sealed class ReleaseArtifactSealer(
    ReleaseConfig releaseConfig,
    long maximumMetadataFileBytes = 16L * 1024 * 1024,
    long maximumBinaryFileBytes = 1024L * 1024 * 1024)
{
    public const string ArtifactManifestFileName = ArtifactInventory.ArtifactManifestFileName;
    public const string Sha256SumsFileName = ArtifactInventory.Sha256SumsFileName;
    public const string ImageManifestFileName = ArtifactInventory.ImageManifestFileName;
    public const string PackageManifestFileName = ArtifactInventory.PackageManifestFileName;

    // Ordinary Git storage constrains new releases, not verification of existing archives.
    private const long MaximumArchiveMemberBytes = 100L * 1024 * 1024;

    private readonly ReleaseConfig _releaseConfig = releaseConfig;
    private readonly long _maximumMetadataFileBytes = maximumMetadataFileBytes;
    private readonly long _maximumBinaryFileBytes = maximumBinaryFileBytes;

    public async Task<OperationResult<SealedReleaseOutcome>> SealAsync(
        string stagingDirectory,
        SemVerVersion version,
        GitOid commitOid,
        string outputDirectory,
        string? preparedDirectory = null,
        CancellationToken cancellationToken = default)
    {
        string fullStaging = Path.GetFullPath(stagingDirectory);
        string? prepared = preparedDirectory is null ? null : Path.GetFullPath(preparedDirectory);
        if (prepared is not null && PathSafety.Overlap(fullStaging, prepared))
        {
            return OperationResult.Fail<SealedReleaseOutcome>(DiagnosticCodes.ConfigPathInvalid,
                "Prepared metadata and package directories must be disjoint.");
        }

        string[] sources = prepared is null ? [fullStaging] : [fullStaging, prepared];
        foreach (string source in sources)
        {
            if (!Directory.Exists(source))
            {
                return OperationResult.Fail<SealedReleaseOutcome>(DiagnosticCodes.ArtifactMissing,
                    $"Input directory '{source}' does not exist.", FailureKind.NotConfigured);
            }

            OperationResult clean = EnsureCleanFlatDirectory(source);
            if (!clean.IsSuccess)
            {
                return OperationResult.FailFrom<SealedReleaseOutcome>(clean);
            }
        }

        var staged = StagedDirectory.TryCreate(outputDirectory, out var created, sources);
        using StagedDirectory? workspace = created;
        if (workspace is null)
        {
            return OperationResult.FailFrom<SealedReleaseOutcome>(staged);
        }

        string fullOutput = workspace.Scratch;

        OperationResult<Dictionary<string, DeclaredArtifactDescriptor>> declaredResult =
            await BuildDeclaredInventoryAsync(fullStaging, version, commitOid, cancellationToken);
        if (!declaredResult.IsSuccess)
        {
            return OperationResult.FailFrom<SealedReleaseOutcome>(declaredResult);
        }

        Dictionary<string, DeclaredArtifactDescriptor> declared = declaredResult.Value!;
        var metadata = ArtifactInventory.CoreRequiredMetadataFiles;
        if (prepared is not null)
        {
            OperationResult preparedCheck = VerifyExactStagingInventory(prepared, metadata);
            if (!preparedCheck.IsSuccess)
            {
                return OperationResult.FailFrom<SealedReleaseOutcome>(preparedCheck);
            }
        }

        OperationResult extraFileCheck = VerifyExactStagingInventory(fullStaging,
            prepared is null ? declared.Keys : declared.Keys.Except(metadata, StringComparer.Ordinal));
        if (!extraFileCheck.IsSuccess)
        {
            return OperationResult.FailFrom<SealedReleaseOutcome>(extraFileCheck);
        }

        List<SealedArtifactEntry> sealedEntries = [];
        foreach (DeclaredArtifactDescriptor descriptor in declared.Values.OrderBy(d => d.FileName, StringComparer.Ordinal))
        {
            OperationResult<SealedArtifactEntry> sealedFile = await SealSingleFileAsync(
                prepared is not null && metadata.Contains(descriptor.FileName) ? prepared : fullStaging,
                fullOutput,
                descriptor,
                cancellationToken);

            if (!sealedFile.IsSuccess)
            {
                return OperationResult.FailFrom<SealedReleaseOutcome>(sealedFile);
            }

            sealedEntries.Add(sealedFile.Value!);
        }

        ReleaseArtifactManifestDocument manifest = new(
            SchemaVersion: 1,
            RepositorySlug: _releaseConfig.Repository.Slug,
            Version: version.Value,
            TagName: version.TagName,
            CommitOid: commitOid.Value,
            Artifacts: sealedEntries);

        string manifestJson = JsonSerializer.Serialize(manifest, ReleaseJsonContext.Default.ReleaseArtifactManifestDocument)
            .Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        byte[] manifestBytes = new UTF8Encoding(false).GetBytes(manifestJson);
        Sha256Digest manifestDigest = Sha256Digest.Compute(manifestBytes);
        string sha256Sums = BuildCanonicalSha256Sums(sealedEntries, manifestDigest);
        byte[] sha256SumsBytes = Encoding.UTF8.GetBytes(sha256Sums);
        if (manifestBytes.Length > MaximumArchiveMemberBytes || sha256SumsBytes.Length > MaximumArchiveMemberBytes)
        {
            return OperationResult.Fail<SealedReleaseOutcome>(
                DiagnosticCodes.ArtifactSizeCeilingExceeded,
                $"Generated manifest or checksums exceed the Git archive limit of {MaximumArchiveMemberBytes} bytes.");
        }

        string manifestPath = Path.Combine(fullOutput, ArtifactManifestFileName);
        OperationResult writeManifest = await PathSafety.WriteFileAtomicallyAsync(
            manifestPath, manifestBytes, overwrite: false, cancellationToken);
        if (!writeManifest.IsSuccess)
        {
            return OperationResult.FailFrom<SealedReleaseOutcome>(writeManifest);
        }

        string sha256SumsPath = Path.Combine(fullOutput, Sha256SumsFileName);
        OperationResult writeSums = await PathSafety.WriteFileAtomicallyAsync(
            sha256SumsPath, sha256SumsBytes, overwrite: false, cancellationToken);
        if (!writeSums.IsSuccess)
        {
            return OperationResult.FailFrom<SealedReleaseOutcome>(writeSums);
        }

        OperationResult promoted = workspace.Promote(cancellationToken);
        if (!promoted.IsSuccess)
        {
            return OperationResult.FailFrom<SealedReleaseOutcome>(promoted);
        }

        return OperationResult.Ok<SealedReleaseOutcome>(new SealedReleaseOutcome(
            manifest,
            sha256Sums,
            Path.Combine(workspace.Destination, ArtifactManifestFileName),
            Path.Combine(workspace.Destination, Sha256SumsFileName)));
    }

    public async Task<OperationResult<VerifiedBundle>> VerifySealedDirectoryAsync(
        string sealedDirectory,
        SemVerVersion expectedVersion,
        GitOid? expectedCommitOid,
        CancellationToken cancellationToken = default)
    {
        string fullDir = Path.GetFullPath(sealedDirectory);
        if (!Directory.Exists(fullDir))
        {
            return OperationResult.Fail<VerifiedBundle>(
                DiagnosticCodes.ArtifactMissing,
                $"Sealed directory '{fullDir}' does not exist.",
                FailureKind.NotConfigured);
        }

        OperationResult dirCheck = EnsureCleanFlatDirectory(fullDir);
        if (!dirCheck.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(dirCheck);
        }

        string manifestPath = Path.Combine(fullDir, ArtifactManifestFileName);
        string sumsPath = Path.Combine(fullDir, Sha256SumsFileName);
        if (!File.Exists(manifestPath) || !File.Exists(sumsPath))
        {
            return OperationResult.Fail<VerifiedBundle>(
                DiagnosticCodes.ArtifactMissing,
                $"Sealed directory '{fullDir}' is missing '{ArtifactManifestFileName}' or '{Sha256SumsFileName}'.");
        }

        OperationResult<CapturedMetadata> manifestText = await CapturedMetadata.ReadAsync(manifestPath, fullDir, _maximumMetadataFileBytes, cancellationToken);
        OperationResult<CapturedMetadata> sumsText = await CapturedMetadata.ReadAsync(sumsPath, fullDir, _maximumMetadataFileBytes, cancellationToken);
        if (!manifestText.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(manifestText);
        }

        if (!sumsText.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(sumsText);
        }

        if (sumsText.Value!.Text.Contains('\r', StringComparison.Ordinal))
        {
            return OperationResult.Fail<VerifiedBundle>(
                DiagnosticCodes.ArtifactDigestMismatch,
                "SHA256SUMS must use canonical LF line endings.");
        }

        ReleaseArtifactManifestDocument? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(manifestText.Value!.Text, ReleaseJsonContext.Default.ReleaseArtifactManifestDocument);
        }
        catch (JsonException ex)
        {
            return OperationResult.Fail<VerifiedBundle>(
                DiagnosticCodes.ArtifactDigestMismatch,
                $"Invalid {ArtifactManifestFileName}: {ex.Message}");
        }

        if (manifest is null
            || manifest.SchemaVersion != 1
            || !string.Equals(manifest.RepositorySlug, _releaseConfig.Repository.Slug, StringComparison.Ordinal)
            || !string.Equals(manifest.Version, expectedVersion.Value, StringComparison.Ordinal)
            || !string.Equals(manifest.TagName, expectedVersion.TagName, StringComparison.Ordinal)
            || !GitOid.Parse(manifest.CommitOid).IsSuccess
            || (expectedCommitOid is { } expected && manifest.CommitOid != expected.Value))
        {
            return OperationResult.Fail<VerifiedBundle>(
                DiagnosticCodes.ArtifactDigestMismatch,
                "Sealed release-artifact-manifest.v1.json identity does not match expected repository/version/tag/commit.");
        }

        OperationResult<Dictionary<string, Sha256Digest>> parsedSums = ParseSha256Sums(sumsText.Value.Text);
        if (!parsedSums.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBundle>(parsedSums);
        }

        OperationResult verifyAll = await VerifyManifestAndSumsEntriesAsync(
            fullDir, manifest, manifestText.Value.Digest, parsedSums.Value!, cancellationToken);
        if (verifyAll.IsSuccess && !string.Equals(
            sumsText.Value.Text, BuildCanonicalSha256Sums(manifest.Artifacts, manifestText.Value.Digest), StringComparison.Ordinal))
        {
            return OperationResult.Fail<VerifiedBundle>(DiagnosticCodes.ArtifactDigestMismatch, "Noncanonical SHA256SUMS.");
        }

        return verifyAll.IsSuccess
            ? OperationResult.Ok(new VerifiedBundle(manifest, sumsText.Value, File.Exists(sumsPath + ".sig")))
            : OperationResult.FailFrom<VerifiedBundle>(verifyAll);
    }

    private async Task<OperationResult<Dictionary<string, DeclaredArtifactDescriptor>>> BuildDeclaredInventoryAsync(
        string fullStaging,
        SemVerVersion version,
        GitOid commitOid,
        CancellationToken cancellationToken)
    {
        Dictionary<string, DeclaredArtifactDescriptor> declared = new(StringComparer.OrdinalIgnoreCase);
        foreach (string required in ArtifactInventory.CoreRequiredMetadataFiles)
        {
            declared[required] = new DeclaredArtifactDescriptor(required, ArtifactTier.Metadata);
        }

        OperationResult imageCheck = await ValidateOptionalImageManifestAsync(fullStaging, version, commitOid, declared, cancellationToken);
        if (!imageCheck.IsSuccess)
        {
            return OperationResult.FailFrom<Dictionary<string, DeclaredArtifactDescriptor>>(imageCheck);
        }

        OperationResult pkgCheck = await ValidateOptionalPackageManifestAsync(fullStaging, version, commitOid, declared, cancellationToken);
        if (!pkgCheck.IsSuccess)
        {
            return OperationResult.FailFrom<Dictionary<string, DeclaredArtifactDescriptor>>(pkgCheck);
        }

        return OperationResult.Ok<Dictionary<string, DeclaredArtifactDescriptor>>(declared);
    }

    private async Task<OperationResult> ValidateOptionalImageManifestAsync(
        string fullStaging,
        SemVerVersion version,
        GitOid commitOid,
        Dictionary<string, DeclaredArtifactDescriptor> declared,
        CancellationToken cancellationToken)
    {
        string imageManifestPath = Path.Combine(fullStaging, ImageManifestFileName);
        bool exists = File.Exists(imageManifestPath) || PathSafety.IsSymlinkOrReparsePoint(imageManifestPath);
        if (!exists)
        {
            return _releaseConfig.Deliverables.Images.Count > 0
                ? OperationResult.Fail(DiagnosticCodes.ImageManifestInvalid, $"Configured container images require '{ImageManifestFileName}'.")
                : OperationResult.Ok();
        }

        var json = await CapturedMetadata.ReadAsync(imageManifestPath, fullStaging, _maximumMetadataFileBytes, cancellationToken);
        if (!json.IsSuccess)
        {
            return json;
        }

        ReleaseImageManifestValidator validator = new(_releaseConfig.Deliverables);
        OperationResult<ReleaseImageManifestDocument> validated = validator.ParseAndValidate(json.Value!.Text, version, commitOid);
        if (!validated.IsSuccess)
        {
            return validated;
        }

        declared.Add(ImageManifestFileName, new DeclaredArtifactDescriptor(ImageManifestFileName, ArtifactTier.Metadata, Capture: json.Value));
        return OperationResult.Ok();
    }

    private async Task<OperationResult> ValidateOptionalPackageManifestAsync(
        string fullStaging,
        SemVerVersion version,
        GitOid commitOid,
        Dictionary<string, DeclaredArtifactDescriptor> declared,
        CancellationToken cancellationToken)
    {
        string pkgManifestPath = Path.Combine(fullStaging, PackageManifestFileName);
        bool exists = File.Exists(pkgManifestPath) || PathSafety.IsSymlinkOrReparsePoint(pkgManifestPath);
        if (!exists)
        {
            return _releaseConfig.Deliverables.Packages.Count > 0
                ? OperationResult.Fail(DiagnosticCodes.PackageManifestInvalid, $"Configured package deliverables require '{PackageManifestFileName}'.")
                : OperationResult.Ok();
        }

        var json = await CapturedMetadata.ReadAsync(pkgManifestPath, fullStaging, _maximumMetadataFileBytes, cancellationToken);
        if (!json.IsSuccess)
        {
            return json;
        }

        ReleasePackageManifestBuilder builder = new(_releaseConfig.Deliverables, _maximumBinaryFileBytes, _maximumMetadataFileBytes);
        OperationResult<ArtifactInventory> validated = builder.ParseAndValidateSchema(json.Value!.Text, version, commitOid);
        if (!validated.IsSuccess)
        {
            return validated;
        }

        declared.Add(PackageManifestFileName, new DeclaredArtifactDescriptor(PackageManifestFileName, ArtifactTier.Metadata, Capture: json.Value));
        foreach (ValidatedPackage package in validated.Value!.Packages)
        {
            var file = package.File;
            declared.Add(file.FileName, new DeclaredArtifactDescriptor(file.FileName, ArtifactTier.Binary, file.Digest, file.SizeBytes));
            if (package.Predicate is { } predicate)
            {
                declared.Add(predicate.FileName, new DeclaredArtifactDescriptor(predicate.FileName,
                    ArtifactTier.Metadata, PredicateOwner: package));
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult<SealedArtifactEntry>> SealSingleFileAsync(
        string fullStaging,
        string fullOutput,
        DeclaredArtifactDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        OperationResult<SafeRelativePath> safeName = SafeRelativePath.Parse(descriptor.FileName);
        if (!safeName.IsSuccess)
        {
            return OperationResult.FailFrom<SealedArtifactEntry>(safeName);
        }

        string sourcePath = Path.Combine(fullStaging, descriptor.FileName);
        string destPath = Path.Combine(fullOutput, descriptor.FileName);
        var capture = descriptor.Capture;
        if (descriptor.PredicateOwner is { } owner)
        {
            var report = await CapturedMetadata.ReadAsync(sourcePath, fullStaging, _maximumMetadataFileBytes, cancellationToken);
            if (!report.IsSuccess)
            {
                return OperationResult.FailFrom<SealedArtifactEntry>(report);
            }

            capture = report.Value!;
            if (owner.Predicate is not { } predicate || predicate.FileName != descriptor.FileName
                || capture.SizeBytes != predicate.SizeBytes || !capture.Digest.FixedTimeEquals(predicate.Digest))
            {
                return OperationResult.Fail<SealedArtifactEntry>(DiagnosticCodes.ArtifactDigestMismatch,
                    $"Predicate '{descriptor.FileName}' changed after catalog creation.");
            }

            if (!CycloneDxSubject.Matches(capture.Text, owner.File))
            {
                return OperationResult.Fail<SealedArtifactEntry>(DiagnosticCodes.PackageManifestInvalid,
                    $"CycloneDX subject does not match package '{owner.Id}'.");
            }
        }

        if (capture is not null)
        {
            if (capture.SizeBytes > MaximumArchiveMemberBytes)
            {
                return OperationResult.Fail<SealedArtifactEntry>(DiagnosticCodes.ArtifactSizeCeilingExceeded,
                    $"Metadata '{descriptor.FileName}' exceeds archive limit.");
            }

            var written = await PathSafety.WriteFileAtomicallyAsync(
                destPath, Encoding.UTF8.GetBytes(capture.Text), overwrite: false, cancellationToken);
            return written.IsSuccess
                ? OperationResult.Ok<SealedArtifactEntry>(new SealedArtifactEntry(
                    descriptor.FileName, "metadata", capture.Digest.Value, capture.SizeBytes))
                : OperationResult.FailFrom<SealedArtifactEntry>(written);
        }

        long tierLimit = descriptor.Tier == ArtifactTier.Binary ? _maximumBinaryFileBytes : _maximumMetadataFileBytes;

        OperationResult<(Sha256Digest Digest, long SizeBytes)> streamed = await StreamingFileHasher.HashAndOptionallyStageAsync(
            sourcePath,
            fullStaging,
            destPath,
            maximumBytes: Math.Min(tierLimit, MaximumArchiveMemberBytes),
            cancellationToken: cancellationToken);

        if (!streamed.IsSuccess)
        {
            return OperationResult.FailFrom<SealedArtifactEntry>(streamed);
        }

        if (descriptor.ExpectedDigest is { } expectedDigest && !streamed.Value.Digest.FixedTimeEquals(expectedDigest))
        {
            return OperationResult.Fail<SealedArtifactEntry>(
                DiagnosticCodes.ArtifactDigestMismatch,
                $"Artifact '{descriptor.FileName}' digest mismatch during single-read sealing: expected '{expectedDigest.Value}', got '{streamed.Value.Digest.Value}'.");
        }

        if (descriptor.ExpectedSizeBytes is { } expectedSize && streamed.Value.SizeBytes != expectedSize)
        {
            return OperationResult.Fail<SealedArtifactEntry>(
                DiagnosticCodes.ArtifactDigestMismatch,
                $"Artifact '{descriptor.FileName}' byte length mismatch: expected {expectedSize}, got {streamed.Value.SizeBytes}.");
        }

        string tierWire = descriptor.Tier == ArtifactTier.Binary ? "binary" : "metadata";
        return OperationResult.Ok<SealedArtifactEntry>(new SealedArtifactEntry(
            descriptor.FileName,
            tierWire,
            streamed.Value.Digest.Value,
            streamed.Value.SizeBytes));
    }

    private async Task<OperationResult> VerifyManifestAndSumsEntriesAsync(
        string fullDir,
        ReleaseArtifactManifestDocument manifest,
        Sha256Digest manifestDigest,
        Dictionary<string, Sha256Digest> sumsMap,
        CancellationToken cancellationToken)
    {
        HashSet<string> owners = new(ArtifactInventory.AllowedDetachedVerificationFiles, StringComparer.OrdinalIgnoreCase)
        {
            ArtifactManifestFileName,
            Sha256SumsFileName,
        };
        HashSet<string> expectedFiles = new(StringComparer.Ordinal) { ArtifactManifestFileName, Sha256SumsFileName };
        if (manifest.Artifacts is null)
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactDigestMismatch, "Missing artifact inventory.");
        }

        foreach (SealedArtifactEntry entry in manifest.Artifacts)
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

        foreach (string actualPath in Directory.GetFiles(fullDir, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(actualPath);
            if (!expectedFiles.Contains(name) && !ArtifactInventory.AllowedDetachedVerificationFiles.Contains(name))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ArtifactExtraFileRejected,
                    $"Unexpected extra file '{name}' present in sealed directory '{fullDir}'.");
            }
        }

        if (sumsMap.Count != manifest.Artifacts.Count + 1)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ArtifactDigestMismatch,
                "SHA256SUMS entry count does not match release-artifact-manifest.v1.json.");
        }

        if (!sumsMap.TryGetValue(ArtifactManifestFileName, out Sha256Digest expectedManifestDigest)
            || !manifestDigest.FixedTimeEquals(expectedManifestDigest))
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactDigestMismatch, "SHA256SUMS digest mismatch for release-artifact-manifest.v1.json.");
        }

        foreach (SealedArtifactEntry entry in manifest.Artifacts)
        {
            long ceiling = string.Equals(entry.Tier, "binary", StringComparison.Ordinal)
                ? _maximumBinaryFileBytes
                : _maximumMetadataFileBytes;

            OperationResult<(Sha256Digest Digest, long SizeBytes)> actual = await StreamingFileHasher.HashAndOptionallyStageAsync(
                Path.Combine(fullDir, entry.FileName), fullDir, null, ceiling, cancellationToken);
            if (!actual.IsSuccess)
            {
                return actual;
            }

            OperationResult<Sha256Digest> manifestEntryDigest = Sha256Digest.Parse(entry.Sha256);
            if (!manifestEntryDigest.IsSuccess
                || !actual.Value.Digest.FixedTimeEquals(manifestEntryDigest.Value)
                || actual.Value.SizeBytes != entry.SizeBytes
                || !sumsMap.TryGetValue(entry.FileName, out Sha256Digest sumsDigest)
                || !actual.Value.Digest.FixedTimeEquals(sumsDigest))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ArtifactDigestMismatch,
                    $"Sealed artifact '{entry.FileName}' failed SHA-256 or byte-length verification.");
            }
        }

        return OperationResult.Ok();
    }

    private static OperationResult EnsureCleanFlatDirectory(string directory)
    {
        OperationResult rootCheck = PathSafety.EnsureNoSymlinkOrReparsePointInChain(directory, directory);
        if (!rootCheck.IsSuccess)
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactSymlinkRejected, rootCheck.Message!);
        }

        string[] subdirs = Directory.GetDirectories(directory, "*", SearchOption.TopDirectoryOnly);
        if (subdirs.Length > 0)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ArtifactExtraFileRejected,
                $"Unexpected subdirectory '{Path.GetFileName(subdirs[0])}' inside release artifact directory.");
        }

        foreach (string entry in Directory.GetFileSystemEntries(directory, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(entry);
            OperationResult<SafeRelativePath> safe = SafeRelativePath.Parse(name);
            if (!safe.IsSuccess)
            {
                return safe;
            }

            if (PathSafety.IsSymlinkOrReparsePoint(entry))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ArtifactSymlinkRejected,
                    $"Symlink or reparse point '{name}' is forbidden inside release artifact directory.");
            }
        }

        return OperationResult.Ok();
    }

    private static OperationResult VerifyExactStagingInventory(string fullStaging, IEnumerable<string> declaredFiles)
    {
        HashSet<string> allowed = declaredFiles.ToHashSet(StringComparer.Ordinal);
        string? unexpected = Directory.GetFiles(fullStaging, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .FirstOrDefault(name => name is not null && !allowed.Contains(name));

        return unexpected is not null
            ? OperationResult.Fail(
                DiagnosticCodes.ArtifactExtraFileRejected,
                $"Undeclared extra file '{unexpected}' found in staging directory.")
            : OperationResult.Ok();
    }

    private static string BuildCanonicalSha256Sums(IReadOnlyList<SealedArtifactEntry> artifacts, Sha256Digest manifestDigest)
    {
        List<(string FileName, string Digest)> lines = artifacts
            .Select(a => (FileName: a.FileName, Digest: a.Sha256))
            .Append((FileName: ArtifactManifestFileName, Digest: manifestDigest.Value))
            .OrderBy(pair => pair.FileName, StringComparer.Ordinal)
            .ToList();

        StringBuilder sb = new();
        foreach ((string fileName, string digest) in lines)
        {
            sb.Append(digest).Append("  ").Append(fileName).Append('\n');
        }

        return sb.ToString();
    }

    private static OperationResult<Dictionary<string, Sha256Digest>> ParseSha256Sums(string content)
    {
        Dictionary<string, Sha256Digest> map = new(StringComparer.Ordinal);
        string[] lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            int sepIndex = line.IndexOf("  ", StringComparison.Ordinal);
            if (sepIndex != 64 || line.Length <= 66)
            {
                return OperationResult.Fail<Dictionary<string, Sha256Digest>>(
                    DiagnosticCodes.ArtifactDigestMismatch,
                    $"Malformed SHA256SUMS line: '{line}'.");
            }

            OperationResult<Sha256Digest> digest = Sha256Digest.Parse(line[..64]);
            string fileName = line[66..];
            OperationResult<SafeRelativePath> safeName = SafeRelativePath.Parse(fileName);
            if (!digest.IsSuccess || !safeName.IsSuccess || fileName.Contains('/', StringComparison.Ordinal))
            {
                return OperationResult.Fail<Dictionary<string, Sha256Digest>>(
                    DiagnosticCodes.ArtifactDigestMismatch,
                    $"Invalid SHA256SUMS digest or filename on line: '{line}'.");
            }

            if (!map.TryAdd(fileName, digest.Value))
            {
                return OperationResult.Fail<Dictionary<string, Sha256Digest>>(
                    DiagnosticCodes.ArtifactDigestMismatch,
                    $"Duplicate SHA256SUMS entry for '{fileName}'.");
            }
        }

        return OperationResult.Ok<Dictionary<string, Sha256Digest>>(map);
    }

}
