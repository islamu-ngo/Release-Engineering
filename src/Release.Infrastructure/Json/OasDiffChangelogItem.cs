using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record OasDiffChangelogItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("operation")] string? Operation,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("section")] string? Section);
