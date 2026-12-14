using System.Text.Json.Serialization;

namespace Release.Cli.Policy.Models;

internal sealed record RenderingReleaseRemote(
    [property: JsonPropertyName("contributors")] IReadOnlyList<string> Contributors)
{
    public static RenderingReleaseRemote Empty { get; } = new([]);
}
