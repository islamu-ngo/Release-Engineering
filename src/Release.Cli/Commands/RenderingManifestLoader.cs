using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy.Models;
using Release.Core.Values;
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
            ? OperationResult.Fail<CapturedMetadata>("manifest_unreadable", "Cannot read the selected manifest.", FailureKind.NotConfigured)
            : result;
    }

    public async Task<OperationResult<IReadOnlyList<RenderingImageEntry>>> LoadImagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult.Ok<IReadOnlyList<RenderingImageEntry>>([]);
        }

        var json = await LoadManifestAsync(path, cancellationToken);
        if (!json.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<RenderingImageEntry>>(json);
        }

        ReleaseImageManifestValidator validator = new(deliverables);
        OperationResult<ReleaseImageManifestDocument> validated = validator.ParseAndValidate(json.Value!.Text, version, head);
        return validated.IsSuccess
            ? OperationResult.Ok<IReadOnlyList<RenderingImageEntry>>(validated.Value!.Images
                .Select(i => new RenderingImageEntry(i.ImageName, i.Digest, i.CanonicalReferences)).ToList())
            : OperationResult.FailFrom<IReadOnlyList<RenderingImageEntry>>(validated);
    }

    public async Task<OperationResult<IReadOnlyList<RenderingPackageEntry>>> LoadPackagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult.Ok<IReadOnlyList<RenderingPackageEntry>>([]);
        }

        var json = await LoadManifestAsync(path, cancellationToken);
        if (!json.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<RenderingPackageEntry>>(json);
        }

        ReleasePackageManifestBuilder builder = new(deliverables);
        OperationResult<ArtifactInventory> validated = builder.ParseAndValidateSchema(json.Value!.Text, version, head);
        return validated.IsSuccess
            ? OperationResult.Ok<IReadOnlyList<RenderingPackageEntry>>(validated.Value!.Packages
                .Select(p => new RenderingPackageEntry(p.Id, p.Surface, p.Rid, p.Format, p.FileName, p.Sha256, p.SizeBytes, p.SbomFileName))
                .ToList())
            : OperationResult.FailFrom<IReadOnlyList<RenderingPackageEntry>>(validated);
    }
}
