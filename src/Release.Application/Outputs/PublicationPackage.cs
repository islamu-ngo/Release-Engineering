namespace Release.Application.Outputs;

public sealed record PublicationPackage(
    string Id, string Surface, string Rid, string Format, string FileName, string Sha256, long SizeBytes, string? SbomFileName = null);
