namespace Release.Infrastructure.Json;

internal sealed record RenderingImageEntry(
    string ImageName,
    string Digest,
    IReadOnlyList<string> CanonicalReferences);
