namespace Release.Application.Outputs;

public sealed record ReleaseImageEntry(
    string ImageName,
    string Digest,
    IReadOnlyList<string> CanonicalReferences);
