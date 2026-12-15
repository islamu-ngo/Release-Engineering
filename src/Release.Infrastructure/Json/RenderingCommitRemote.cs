using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record RenderingCommitRemote(
    [property: JsonPropertyName("pr_labels")] IReadOnlyList<string> PrLabels,
    [property: JsonPropertyName("is_first_time")] bool IsFirstTime)
{
    public static RenderingCommitRemote Empty { get; } = new([], false);
}
