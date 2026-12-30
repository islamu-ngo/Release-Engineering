using System.Text;
using System.Text.Json;

namespace Release.Infrastructure.FileSystem;

internal sealed class ReleaseArtifactSealer(
    ReleaseConfig releaseConfig,
    long maximumMetadataFileBytes = ArtifactLimits.MetadataFileBytes,
    long maximumBinaryFileBytes = ArtifactLimits.BinaryFileBytes)
{
    public const string ArtifactManifestFileName = ArtifactInventory.ArtifactManifestFileName;
    public const string Sha256SumsFileName = ArtifactInventory.Sha256SumsFileName;
    public const string ImageManifestFileName = ArtifactInventory.ImageManifestFileName;
    public const string PackageManifestFileName = ArtifactInventory.PackageManifestFileName;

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

            OperationResult clean = PathSafety.EnsureCleanFlatDirectory(source);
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
        string sha256Sums = ChecksumList.Format(sealedEntries, manifestDigest);
        byte[] sha256SumsBytes = Encoding.UTF8.GetBytes(sha256Sums);
        long generatedLimit = ArtifactLimits.ForNewMember(_maximumMetadataFileBytes);
        if (manifestBytes.LongLength > generatedLimit || sha256SumsBytes.LongLength > generatedLimit)
        {
            return OperationResult.Fail<SealedReleaseOutcome>(
                DiagnosticCodes.ArtifactSizeCeilingExceeded,
                $"Generated manifest or checksums exceed the per-file limit of {generatedLimit} bytes.");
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
            if (capture.SizeBytes > ArtifactLimits.ForNewMember(_maximumMetadataFileBytes))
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
            maximumBytes: ArtifactLimits.ForNewMember(tierLimit),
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
}
