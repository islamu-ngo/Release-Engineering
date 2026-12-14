using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;

namespace Release.Cli.Commands;

internal sealed class RenderingManifestLoader(DeliverablesConfig deliverables, SemVerVersion version, GitOid head)
{
    public async Task<OperationResult<IReadOnlyList<RenderingImageEntry>>> LoadImagesAsync(
        string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.Ok([]);
        }

        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.Fail(
                DiagnosticCodes.ImageManifestInvalid, $"Image manifest not found at '{fullPath}'.");
        }

        string json = await File.ReadAllTextAsync(fullPath, cancellationToken);
        ReleaseImageManifestValidator validator = new(deliverables);
        OperationResult<ReleaseImageManifestDocument> validated = validator.ParseAndValidate(json, version, head);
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

        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult<IReadOnlyList<RenderingPackageEntry>>.Fail(
                DiagnosticCodes.PackageManifestInvalid, $"Package manifest not found at '{fullPath}'.");
        }

        string json = await File.ReadAllTextAsync(fullPath, cancellationToken);
        ReleasePackageManifestBuilder builder = new(deliverables);
        OperationResult<ReleasePackageManifestDocument> validated = builder.ParseAndValidateSchema(json, version, head);
        return validated.IsSuccess
            ? OperationResult<IReadOnlyList<RenderingPackageEntry>>.Ok(validated.Value!.Packages
                .Select(p => new RenderingPackageEntry(p.Id, p.Surface, p.Rid, p.Format, p.FileName, p.Sha256, p.SizeBytes, p.SbomFileName))
                .ToList())
            : OperationResult<IReadOnlyList<RenderingPackageEntry>>.FailFrom(validated);
    }
}
