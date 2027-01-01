using System.IO.Enumeration;
using Release.Core.Diagnostics;
using Release.Core.Models;
using Release.Core.Values;

namespace Release.Core.Collections;

public sealed class ArtifactInventory
{
    public const string ArtifactManifestFileName = "release-artifact-manifest.v1.json";
    public const string Sha256SumsFileName = "SHA256SUMS";
    public const string ImageManifestFileName = "release-images.v1.json";
    public const string PackageManifestFileName = "release-packages.v1.json";
    public const string ContractDiffFileName = "contract-diff.v1.json";
    public const string ReleaseContextFileName = "release-context.v1.json";
    public const string ReleaseNotesFileName = "release-notes.md";
    public const string RenderingContextFileName = "release-rendering-context.v1.json";

    public static IReadOnlyList<string> CoreRequiredMetadataFiles { get; } =
    [
        ContractDiffFileName,
        ReleaseContextFileName,
        ReleaseNotesFileName,
        RenderingContextFileName,
    ];

    public static IReadOnlyList<string> AllowedDetachedVerificationFiles { get; } =
    [
        "SHA256SUMS.sig",
        "SHA256SUMS.sigstore.json",
    ];

    private static readonly HashSet<string> Reserved = new(
    [
        .. CoreRequiredMetadataFiles,
        .. AllowedDetachedVerificationFiles,
        PackageManifestFileName,
        ImageManifestFileName,
        ArtifactManifestFileName,
        Sha256SumsFileName,
    ], StringComparer.OrdinalIgnoreCase);

    private ArtifactInventory(List<ValidatedPackage> packages)
    {
        packages.Sort((left, right) => StringComparer.Ordinal.Compare(left.Id, right.Id));
        Packages = packages.AsReadOnly();
    }

    public IReadOnlyList<ValidatedPackage> Packages { get; }

    public static OperationResult<ArtifactInventory> Create(
        DeliverablesConfig config,
        IReadOnlyList<ArtifactClaim> packages,
        long maximumPackageBytes,
        long maximumSbomBytes)
    {
        var declarations = config.Packages.ToArray();
        Dictionary<string, PackageDeliverableConfig> expected = new(StringComparer.Ordinal);
        if (declarations.Any(declaration => !expected.TryAdd(declaration.Id, declaration)))
        {
            return OperationResult.Fail<ArtifactInventory>(DiagnosticCodes.PackageManifestInvalid, "Duplicate package declaration.");
        }

        List<ValidatedPackage> validated = [];
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        foreach (ArtifactClaim package in packages)
        {
            if (package is null || string.IsNullOrEmpty(package.Id) || !expected.Remove(package.Id, out var declaration))
            {
                return OperationResult.Fail<ArtifactInventory>(DiagnosticCodes.PackageManifestInvalid, "Unknown, missing or duplicate package id.");
            }

            var result = Validate(package, declaration, maximumPackageBytes, maximumSbomBytes);
            if (!result.IsSuccess)
            {
                return OperationResult.FailFrom<ArtifactInventory>(result);
            }

            var owner = result.Value!;
            if (!owners.Add(owner.File.FileName) || (owner.Predicate is { } predicate && !owners.Add(predicate.FileName)))
            {
                return OperationResult.Fail<ArtifactInventory>(DiagnosticCodes.PackageManifestInvalid,
                    $"Artifacts for '{owner.Id}' must have exactly one owner.");
            }

            validated.Add(owner);
        }

        if (expected.Count != 0)
        {
            return OperationResult.Fail<ArtifactInventory>(
                DiagnosticCodes.PackageManifestInvalid, $"Configured package '{expected.Keys.First()}' missing from manifest.");
        }

        foreach (PackageDeliverableConfig declaration in declarations)
        {
            var ambiguous = validated.FirstOrDefault(package =>
                package.Id != declaration.Id && MatchesPackage(package.File.FileName, declaration));
            if (ambiguous is not null)
            {
                return OperationResult.Fail<ArtifactInventory>(DiagnosticCodes.PackageManifestInvalid,
                    $"Package '{ambiguous.File.FileName}' also matches declaration '{declaration.Id}'; expected exactly one owner.");
            }
        }

        return OperationResult.Ok(new ArtifactInventory(validated));
    }

    private static OperationResult<ValidatedPackage> Validate(
        ArtifactClaim package,
        PackageDeliverableConfig declaration,
        long maximumPackageBytes,
        long maximumSbomBytes)
    {
        string? mismatch = package switch
        {
            _ when package.Surface != declaration.Surface => "surface",
            _ when package.Rid != declaration.Rid => "RID",
            _ when package.Format != declaration.Format => "format",
            _ when package.MediaType != MediaType(declaration.Format) => "media type",
            _ when !ArtifactName.IsPortable(package.FileName) => "non-portable name",
            _ when Reserved.Contains(package.FileName) => "reserved name",
            _ when !HasExtension(package.FileName, declaration) => "extension",
            _ when !MatchesPackage(package.FileName, declaration) => "filename pattern",
            _ when package.SizeBytes <= 0 || package.SizeBytes > maximumPackageBytes => "size",
            _ => null,
        };
        if (mismatch is not null)
        {
            return Invalid($"Invalid package {mismatch} for '{package.Id}'.");
        }

        var digest = Sha256Digest.Parse(package.Sha256);
        if (!digest.IsSuccess)
        {
            return Invalid($"Invalid digest for '{package.FileName}'.");
        }

        ArtifactFile file = new(package.FileName, digest.Value, package.SizeBytes);
        if (declaration.Sbom == SbomMode.None)
        {
            return package.SbomFileName is null && package.SbomSha256 is null && package.SbomSizeBytes is null
                ? OperationResult.Ok(new ValidatedPackage(declaration, file, null))
                : Invalid($"Package '{package.Id}' has unexpected SBOM metadata.");
        }

        if (declaration.Sbom != SbomMode.CycloneDxJson || package.SbomFileName != package.FileName + ".cdx.json"
            || !ArtifactName.IsPortable(package.SbomFileName))
        {
            return Invalid($"Invalid SBOM pair for '{package.Id}'.");
        }

        if (package.SbomSizeBytes is not long size || size <= 0 || size > maximumSbomBytes)
        {
            return Invalid($"Invalid SBOM size for '{package.Id}'.");
        }

        var predicateDigest = Sha256Digest.Parse(package.SbomSha256);
        return predicateDigest.IsSuccess
            ? OperationResult.Ok(new ValidatedPackage(declaration, file, new ArtifactFile(package.SbomFileName, predicateDigest.Value, size)))
            : Invalid($"Invalid digest for '{package.SbomFileName}'.");
    }

    private static OperationResult<ValidatedPackage> Invalid(string message) =>
        OperationResult.Fail<ValidatedPackage>(DiagnosticCodes.PackageManifestInvalid, message);

    private static bool HasExtension(string name, PackageDeliverableConfig declaration) =>
        !name.EndsWith(".cdx.json", StringComparison.OrdinalIgnoreCase)
        && name.EndsWith("." + declaration.Format, StringComparison.OrdinalIgnoreCase);

    public static bool MatchesPackage(string name, PackageDeliverableConfig declaration)
    {
        if (!HasExtension(name, declaration))
        {
            return false;
        }

        if (declaration.FilePattern is { Length: > 0 } pattern)
        {
            return FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: false);
        }

        return declaration.Rid == "any" || (name.Contains(declaration.Rid, StringComparison.OrdinalIgnoreCase)
            && name.Contains(declaration.Surface, StringComparison.OrdinalIgnoreCase));
    }

    public static string MediaType(string format) => format.ToLowerInvariant() switch
    {
        "tar.gz" or "tgz" => "application/gzip",
        "zip" or "nupkg" => "application/zip",
        "deb" => "application/vnd.debian.binary-package",
        "rpm" => "application/x-rpm",
        "pkg.tar.zst" => "application/zstd",
        "apk" => "application/vnd.alpine.package",
        _ => "application/octet-stream",
    };
}
