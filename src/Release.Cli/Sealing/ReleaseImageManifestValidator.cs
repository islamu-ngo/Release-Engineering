using System.Text.Json;
using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing.Models;
using Release.Cli.Serialization;

namespace Release.Cli.Sealing;

internal sealed partial class ReleaseImageManifestValidator(DeliverablesConfig deliverables)
{
    private const int RegexTimeoutMs = 100;
    private readonly DeliverablesConfig _deliverables = deliverables;

    public OperationResult<ReleaseImageManifestDocument> ParseAndValidate(
        string jsonContent,
        SemVerVersion expectedVersion,
        GitOid expectedCommitOid)
    {
        ReleaseImageManifestDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(jsonContent, ReleaseJsonContext.Default.ReleaseImageManifestDocument);
        }
        catch (JsonException ex)
        {
            return OperationResult<ReleaseImageManifestDocument>.Fail(
                DiagnosticCodes.ImageManifestInvalid,
                $"Failed to parse release-images.v1.json: {ex.Message}");
        }

        if (document is null || document.SchemaVersion != 1 || document.Images is null)
        {
            return OperationResult<ReleaseImageManifestDocument>.Fail(
                DiagnosticCodes.ImageManifestInvalid,
                "release-images.v1.json must declare schemaVersion 1 and a non-null images array.");
        }

        if (!string.Equals(document.Version, expectedVersion.Value, StringComparison.Ordinal)
            || !string.Equals(document.CommitOid, expectedCommitOid.Value, StringComparison.Ordinal))
        {
            return OperationResult<ReleaseImageManifestDocument>.Fail(
                DiagnosticCodes.ImageManifestInvalid,
                "release-images.v1.json version or commitOid does not match the release target.");
        }

        OperationResult catalogValidation = ValidateConfiguredImages(document.Images);
        if (!catalogValidation.IsSuccess)
        {
            return OperationResult<ReleaseImageManifestDocument>.FailFrom(catalogValidation);
        }

        return OperationResult<ReleaseImageManifestDocument>.Ok(document with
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
                    $"Undeclared container image '{entry.ImageName}' in release-images.v1.json.");
            }

            if (!seenNames.Add(entry.ImageName))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    $"Duplicate container image '{entry.ImageName}' in release-images.v1.json.");
            }

            if (!OciDigestRegex().IsMatch(entry.Digest))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    $"Container image '{entry.ImageName}' has invalid OCI digest '{entry.Digest}'.");
            }

            OperationResult<HashSet<string>> registriesResult = ValidateImageReferences(entry);
            if (!registriesResult.IsSuccess)
            {
                return registriesResult.ToNonGeneric();
            }

            if (baselineRegistries is null)
            {
                baselineRegistries = registriesResult.Value!;
            }
            else if (!baselineRegistries.SetEquals(registriesResult.Value!))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    $"Container image '{entry.ImageName}' does not have uniform multi-registry coverage.");
            }
        }

        string? missing = expectedNames.FirstOrDefault(name => !seenNames.Contains(name));
        return missing is not null
            ? OperationResult.Fail(DiagnosticCodes.ImageManifestInvalid, $"Configured container image '{missing}' is missing from release-images.v1.json.")
            : OperationResult.Ok();
    }

    private static OperationResult<HashSet<string>> ValidateImageReferences(ReleaseImageEntry entry)
    {
        if (entry.CanonicalReferences is null || entry.CanonicalReferences.Count == 0)
        {
            return OperationResult<HashSet<string>>.Fail(
                DiagnosticCodes.ImageManifestInvalid,
                $"Container image '{entry.ImageName}' must list at least one canonical @sha256: reference.");
        }

        HashSet<string> registries = new(StringComparer.Ordinal);
        string requiredSuffix = "@" + entry.Digest;

        foreach (string reference in entry.CanonicalReferences)
        {
            if (!reference.EndsWith(requiredSuffix, StringComparison.Ordinal))
            {
                return OperationResult<HashSet<string>>.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    $"Reference '{reference}' for image '{entry.ImageName}' must be digest-pinned with '{requiredSuffix}'.");
            }

            string repositoryPart = reference[..^requiredSuffix.Length];
            int slashIndex = repositoryPart.IndexOf('/', StringComparison.Ordinal);
            if (slashIndex <= 0 || repositoryPart.Contains(':', StringComparison.Ordinal))
            {
                return OperationResult<HashSet<string>>.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    $"Reference '{reference}' must include a registry host and zero mutable tags.");
            }

            string registryHost = repositoryPart[..slashIndex];
            if (!registries.Add(registryHost))
            {
                return OperationResult<HashSet<string>>.Fail(
                    DiagnosticCodes.ImageManifestInvalid,
                    $"Duplicate registry '{registryHost}' for image '{entry.ImageName}'.");
            }
        }

        return OperationResult<HashSet<string>>.Ok(registries);
    }

    [GeneratedRegex(@"\Asha256:[0-9a-f]{64}\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex OciDigestRegex();
}
