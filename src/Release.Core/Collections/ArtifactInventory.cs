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

    public static IReadOnlyList<string> CoreRequiredMetadataFiles { get; } =
    [
        "contract-diff.v1.json",
        "release-context.v1.json",
        "release-notes.md",
        "release-rendering-context.v1.json",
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

    private ArtifactInventory()
    {
    }

    private readonly Dictionary<string, ArtifactFile> _claims = new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<ArtifactFile> Claims => _claims.Values;
    public IReadOnlyList<ArtifactClaim> Packages { get; private set; } = [];

    public static OperationResult<ArtifactInventory> Create(
        DeliverablesConfig config,
        IReadOnlyList<ArtifactClaim> packages,
        long maximumPackageBytes,
        long maximumSbomBytes)
    {
        ArtifactInventory inventory = new();
        Dictionary<string, PackageDeliverableConfig> expected = config.Packages.ToDictionary(package => package.Id, StringComparer.Ordinal);
        foreach (ArtifactClaim package in packages)
        {
            if (package is null || string.IsNullOrEmpty(package.Id) || !expected.Remove(package.Id, out var declaration))
            {
                return OperationResult.Fail<ArtifactInventory>(DiagnosticCodes.PackageManifestInvalid, "Unknown, missing or duplicate package id.");
            }

            OperationResult result = inventory.Register(package, declaration, maximumPackageBytes, maximumSbomBytes);
            if (!result.IsSuccess)
            {
                return OperationResult.FailFrom<ArtifactInventory>(result);
            }
        }

        if (expected.Count != 0)
        {
            return OperationResult.Fail<ArtifactInventory>(
                DiagnosticCodes.PackageManifestInvalid, $"Configured package '{expected.Keys.First()}' missing from manifest.");
        }

        foreach (PackageDeliverableConfig declaration in config.Packages)
        {
            ArtifactClaim? ambiguous = packages.FirstOrDefault(package =>
                package.Id != declaration.Id && MatchesPackage(package.FileName, declaration));
            if (ambiguous is not null)
            {
                return OperationResult.Fail<ArtifactInventory>(DiagnosticCodes.PackageManifestInvalid,
                    $"Package '{ambiguous.FileName}' also matches declaration '{declaration.Id}'; expected exactly one owner.");
            }
        }

        inventory.Packages = [.. packages.OrderBy(package => package.Id, StringComparer.Ordinal)];
        return OperationResult.Ok<ArtifactInventory>(inventory);
    }

    private OperationResult Register(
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

        var claim = Claim(package.FileName, isSbom: false, package.Sha256, package.SizeBytes);
        if (!claim.IsSuccess)
        {
            return claim;
        }

        if (declaration.Sbom == "none")
        {
            return package.SbomFileName is null && package.SbomSha256 is null && package.SbomSizeBytes is null
                ? OperationResult.Ok()
                : Invalid($"Package '{package.Id}' has unexpected SBOM metadata.");
        }

        if (declaration.Sbom != "cyclonedx-json" || package.SbomFileName != package.FileName + ".cdx.json"
            || !ArtifactName.IsPortable(package.SbomFileName))
        {
            return Invalid($"Invalid SBOM pair for '{package.Id}'.");
        }

        return package.SbomSizeBytes is > 0 && package.SbomSizeBytes <= maximumSbomBytes
            ? Claim(package.SbomFileName, isSbom: true, package.SbomSha256, package.SbomSizeBytes.Value)
            : Invalid($"Invalid SBOM size for '{package.Id}'.");
    }

    private OperationResult Claim(string name, bool isSbom, string? digest, long size)
    {
        var parsed = Sha256Digest.Parse(digest);
        if (!parsed.IsSuccess)
        {
            return Invalid($"Invalid digest for '{name}'.");
        }

        return _claims.TryAdd(name, new ArtifactFile(name, isSbom, parsed.Value, size))
            ? OperationResult.Ok()
            : Invalid($"Artifact '{name}' must have exactly one owner.");
    }

    private static OperationResult Invalid(string message) => OperationResult.Fail(DiagnosticCodes.PackageManifestInvalid, message);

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
