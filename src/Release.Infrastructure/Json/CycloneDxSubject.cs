using System.Text.Json;

namespace Release.Infrastructure.Json;

internal static class CycloneDxSubject
{
    public static bool Matches(string json, ArtifactFile package)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("bomFormat", out var format) && format.ValueEquals("CycloneDX")
                && root.TryGetProperty("specVersion", out var spec) && !string.IsNullOrWhiteSpace(spec.GetString())
                && root.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object
                && metadata.TryGetProperty("component", out var subject) && subject.ValueKind == JsonValueKind.Object
                && subject.TryGetProperty("type", out var type) && type.ValueEquals("file")
                && subject.TryGetProperty("name", out var name) && name.ValueEquals(package.FileName)
                && subject.TryGetProperty("version", out var digest) && digest.ValueEquals($"sha256:{package.Digest.Value}");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
