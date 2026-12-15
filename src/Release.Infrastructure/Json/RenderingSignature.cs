using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record RenderingSignature(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("email")] string? Email,
    [property: JsonPropertyName("timestamp")] long Timestamp)
{
    public static RenderingSignature Neutral { get; } = new(null, null, 0);
}
