using System.Text.Json;
using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal static class ImageCatalogReader
{
    private static readonly ReleaseJsonContext Context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    });

    public static OperationResult<ReleaseImageManifestDocument> Read(string json)
    {
        try
        {
            var document = JsonSerializer.Deserialize(json, Context.ReleaseImageManifestDocument);
            // Nullable annotations do not describe individual elements at runtime.
            if (document is { SchemaVersion: 1, Images: not null } &&
                document.Images.All(image => image is { ImageName: not null, Digest: not null, CanonicalReferences: not null }
                    && image.CanonicalReferences.All(reference => reference is not null)))
            {
                return OperationResult.Ok(document);
            }
        }
        catch (JsonException)
        {
            // The parser's path and message can contain rejected input.
        }

        return OperationResult.Fail<ReleaseImageManifestDocument>(DiagnosticCodes.ImageManifestInvalid,
            "Expected a v1 image catalog with unique, required fields and non-null images and references.");
    }
}
