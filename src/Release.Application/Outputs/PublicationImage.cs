namespace Release.Application.Outputs;

public sealed record PublicationImage(string ImageName, string Digest, IReadOnlyList<string> CanonicalReferences);
