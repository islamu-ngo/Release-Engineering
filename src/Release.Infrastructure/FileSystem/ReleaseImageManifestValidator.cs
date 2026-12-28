namespace Release.Infrastructure.FileSystem;

internal sealed class ReleaseImageManifestValidator(DeliverablesConfig deliverables)
{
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
        HashSet<ImmutableImageReference> references = [];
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

            OperationResult<HashSet<string>> registriesResult = ValidateImageReferences(entry, references);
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

    private static OperationResult<HashSet<string>> ValidateImageReferences(
        ReleaseImageEntry entry, HashSet<ImmutableImageReference> references)
    {
        if (entry.CanonicalReferences.Count == 0)
        {
            return OperationResult.Fail<HashSet<string>>(
                DiagnosticCodes.ImageManifestInvalid,
                "Each image must list at least one canonical @sha256: reference.");
        }

        HashSet<string> registries = new(StringComparer.Ordinal);

        foreach (string reference in entry.CanonicalReferences)
        {
            var parsed = ImmutableImageReference.Parse(reference, entry.Digest);
            if (!parsed.IsSuccess)
            {
                return OperationResult.FailFrom<HashSet<string>>(parsed);
            }

            if (!references.Add(parsed.Value))
            {
                return OperationResult.Fail<HashSet<string>>(
                    DiagnosticCodes.ImageManifestInvalid,
                    "Each immutable reference must belong to exactly one catalog entry.");
            }

            if (!registries.Add(parsed.Value.Registry))
            {
                return OperationResult.Fail<HashSet<string>>(
                    DiagnosticCodes.ImageManifestInvalid,
                    "An image cannot repeat a registry.");
            }
        }

        return OperationResult.Ok<HashSet<string>>(registries);
    }
}
