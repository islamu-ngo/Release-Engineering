namespace Release.Cli.Sealing.Models;

internal sealed record ReleaseImageEntry(
    string ImageName,
    string Digest,
    IReadOnlyList<string> CanonicalReferences);
