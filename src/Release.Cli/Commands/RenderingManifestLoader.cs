using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;

namespace Release.Cli.Commands;

internal sealed class RenderingManifestLoader(DeliverablesConfig deliverables, SemVerVersion version, GitOid head)
{
    private const long MaximumManifestBytes = 16L * 1024 * 1024;

    private static async Task<OperationResult<CapturedMetadata>> LoadManifestAsync(string path, CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(path);
        var result = await CapturedMetadata.ReadAsync(
            fullPath, Path.GetDirectoryName(fullPath) ?? fullPath, MaximumManifestBytes, cancellationToken);
        return result.DiagnosticCode == DiagnosticCodes.ArtifactMissing
            ? OperationResult<CapturedMetadata>.Fail("manifest_unreadable", "Cannot read the selected manifest.", ExitCodeCategory.NotConfigured)
            : result;
    }

    public async Task<OperationResult<IReadOnlyList<RenderingImageEntry>>> LoadImagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.Ok([]);
        }

        var json = await LoadManifestAsync(path, cancellationToken);
        if (!json.IsSuccess)
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.FailFrom(json);
        }

        ReleaseImageManifestValidator validator = new(deliverables);
        OperationResult<ReleaseImageManifestDocument> validated = validator.ParseAndValidate(json.Value!.Text, version, head);
        return validated.IsSuccess
            ? OperationResult<IReadOnlyList<RenderingImageEntry>>.Ok(validated.Value!.Images
                .Select(i => new RenderingImageEntry(i.ImageName, i.Digest, i.CanonicalReferences)).ToList())
            : OperationResult<IReadOnlyList<RenderingImageEntry>>.FailFrom(validated);
    }

    public async Task<OperationResult<IReadOnlyList<RenderingPackageEntry>>> LoadPackagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult<IReadOnlyList<RenderingPackageEntry>>.Ok([]);
        }

        var json = await LoadManifestAsync(path, cancellationToken);
        if (!json.IsSuccess)
        {
            return OperationResult<IReadOnlyList<RenderingPackageEntry>>.FailFrom(json);
        }

        ReleasePackageManifestBuilder builder = new(deliverables);
        OperationResult<ArtifactInventory> validated = builder.ParseAndValidateSchema(json.Value!.Text, version, head);
        return validated.IsSuccess
            ? OperationResult<IReadOnlyList<RenderingPackageEntry>>.Ok(validated.Value!.Packages
                .Select(p => new RenderingPackageEntry(p.Id, p.Surface, p.Rid, p.Format, p.FileName, p.Sha256, p.SizeBytes, p.SbomFileName))
                .ToList())
            : OperationResult<IReadOnlyList<RenderingPackageEntry>>.FailFrom(validated);
    }
}
