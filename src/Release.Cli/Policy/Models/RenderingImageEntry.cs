namespace Release.Cli.Policy.Models;

internal sealed record RenderingImageEntry(
    string ImageName,
    string Digest,
    IReadOnlyList<string> CanonicalReferences);
