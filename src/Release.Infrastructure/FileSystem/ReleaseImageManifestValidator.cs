using System.Text.RegularExpressions;

namespace Release.Infrastructure.FileSystem;

internal sealed partial class ReleaseImageManifestValidator(DeliverablesConfig deliverables)
{
    private const int RegexTimeoutMs = 100;
    private readonly DeliverablesConfig _deliverables = deliverables;

    public OperationResult<ReleaseImageManifestDocument> ParseAndValidate(
        string jsonContent,
        SemVerVersion expectedVersion,
        GitOid expectedCommitOid)
    {
        var catalog = ImageCatalogReader.Read(jsonContent);
        if (!catalog.IsSuccess)
        {
            return catalog;
        }

        ReleaseImageManifestDocument document = catalog.Value!;
        if (!string.Equals(document.Version, expectedVersion.Value, StringComparison.Ordinal)
            || !string.Equals(document.CommitOid, expectedCommitOid.Value, StringComparison.Ordinal))
        {
            return OperationResult.Fail<ReleaseImageManifestDocument>(
                DiagnosticCodes.ImageManifestInvalid,
                "release-images.v1.json version or commitOid does not match the release target.");
        }

        OperationResult catalogValidation = ValidateConfiguredImages(document.Images);
        if (!catalogValidation.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseImageManifestDocument>(catalogValidation);
        }

        return OperationResult.Ok<ReleaseImageManifestDocument>(document with
        {
            Images = document.Images.OrderBy(i => i.ImageName, StringComparer.Ordinal).ToList(),
        });
    }

    private OperationResult ValidateConfiguredImages(IReadOnlyList<ReleaseImageEntry> images)
    {
        HashSet<string> expectedNames = _deliverables.Images.ToHashSet(StringComparer.Ordinal);
        HashSet<string> seenNames = new(StringComparer.Ordinal);
        HashSet<string>? baselineRegistries = null;

        foreach (ReleaseImageEntry entry in images)
        {
            if (string.IsNullOrWhiteSpace(entry.ImageName) || !expectedNames.Contains(entry.ImageName))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    "The catalog contains an undeclared image.");
            }

            if (!seenNames.Add(entry.ImageName))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    "The catalog contains a duplicate image.");
            }

            if (!OciDigestRegex().IsMatch(entry.Digest))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    "Each image needs a lowercase SHA-256 digest.");
            }

            OperationResult<HashSet<string>> registriesResult = ValidateImageReferences(entry);
            if (!registriesResult.IsSuccess)
            {
                return registriesResult;
            }

            if (baselineRegistries is null)
            {
                baselineRegistries = registriesResult.Value!;
            }
            else if (!baselineRegistries.SetEquals(registriesResult.Value!))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    "All configured images must cover the same registries.");
            }
        }

        return seenNames.Count != expectedNames.Count
            ? OperationResult.Fail(DiagnosticCodes.ImageManifestInvalid, "A configured image is missing from the catalog.")
            : OperationResult.Ok();
    }

    private static OperationResult<HashSet<string>> ValidateImageReferences(ReleaseImageEntry entry)
    {
        if (entry.CanonicalReferences.Count == 0)
        {
            return OperationResult.Fail<HashSet<string>>(
                DiagnosticCodes.ImageManifestInvalid,
                "Each image must list at least one canonical @sha256: reference.");
        }

        HashSet<string> registries = new(StringComparer.Ordinal);
        string requiredSuffix = "@" + entry.Digest;

        foreach (string reference in entry.CanonicalReferences)
        {
            if (!reference.EndsWith(requiredSuffix, StringComparison.Ordinal))
            {
                return OperationResult.Fail<HashSet<string>>(
                    DiagnosticCodes.ImageManifestInvalid,
                    "Each image reference must match the declared digest.");
            }

            string repositoryPart = reference[..^requiredSuffix.Length];
            int slashIndex = repositoryPart.IndexOf('/', StringComparison.Ordinal);
            if (slashIndex <= 0 || repositoryPart.Contains(':', StringComparison.Ordinal))
            {
                return OperationResult.Fail<HashSet<string>>(
                    DiagnosticCodes.ImageManifestInvalid,
                    "Image references must include a registry host and no mutable tags.");
            }

            string registryHost = repositoryPart[..slashIndex];
            if (!registries.Add(registryHost))
            {
                return OperationResult.Fail<HashSet<string>>(
                    DiagnosticCodes.ImageManifestInvalid,
                    "An image cannot repeat a registry.");
            }
        }

        return OperationResult.Ok<HashSet<string>>(registries);
    }

    [GeneratedRegex(@"\Asha256:[0-9a-f]{64}\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex OciDigestRegex();
}
