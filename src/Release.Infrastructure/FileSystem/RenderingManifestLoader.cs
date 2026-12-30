namespace Release.Infrastructure.FileSystem;

internal sealed class RenderingManifestLoader(DeliverablesConfig deliverables, SemVerVersion version, GitOid head)
{
    private const long MaximumManifestBytes = 16L * 1024 * 1024;

    private static async Task<OperationResult<CapturedMetadata>> LoadManifestAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult.Fail<CapturedMetadata>(
                "manifest_unreadable", "Provide a nonempty manifest path or omit the option.", FailureKind.NotConfigured);
        }

        string fullPath = Path.GetFullPath(path);
        var result = await CapturedMetadata.ReadAsync(
            fullPath, Path.GetDirectoryName(fullPath) ?? fullPath, MaximumManifestBytes, cancellationToken);
        return result.DiagnosticCode == DiagnosticCodes.ArtifactMissing
            ? OperationResult.Fail<CapturedMetadata>("manifest_unreadable", "Cannot read the selected manifest.", FailureKind.NotConfigured)
            : result;
    }

    public async Task<OperationResult<IReadOnlyList<PublicationImage>>> LoadImagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (path is null)
        {
            return OperationResult.Ok<IReadOnlyList<PublicationImage>>([]);
        }

        var json = await LoadManifestAsync(path, cancellationToken);
        if (!json.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<PublicationImage>>(json);
        }

        ReleaseImageManifestValidator validator = new(deliverables);
        OperationResult<ReleaseImageManifestDocument> validated = validator.ParseAndValidate(json.Value!.Text, version, head);
        return validated.IsSuccess
            ? OperationResult.Ok<IReadOnlyList<PublicationImage>>(validated.Value!.Images
                .Select(i => new PublicationImage(i.ImageName, i.Digest, i.CanonicalReferences)).ToList())
            : OperationResult.FailFrom<IReadOnlyList<PublicationImage>>(validated);
    }

    public async Task<OperationResult<IReadOnlyList<PublicationPackage>>> LoadPackagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (path is null)
        {
            return OperationResult.Ok<IReadOnlyList<PublicationPackage>>([]);
        }

        var json = await LoadManifestAsync(path, cancellationToken);
        if (!json.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<PublicationPackage>>(json);
        }

        ReleasePackageManifestBuilder builder = new(deliverables);
        OperationResult<ArtifactInventory> validated = builder.ParseAndValidateSchema(json.Value!.Text, version, head);
        return validated.IsSuccess
            ? OperationResult.Ok<IReadOnlyList<PublicationPackage>>(validated.Value!.Packages
                .Select(p => new PublicationPackage(p.Id, p.Surface, p.Rid, p.Format,
                    p.File.FileName, p.File.Digest.Value, p.File.SizeBytes, p.Predicate?.FileName))
                .ToList().AsReadOnly())
            : OperationResult.FailFrom<IReadOnlyList<PublicationPackage>>(validated);
    }
}
