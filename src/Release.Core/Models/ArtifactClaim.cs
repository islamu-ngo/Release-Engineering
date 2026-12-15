namespace Release.Core.Models;

public sealed record ArtifactClaim(
    string Id,
    string Surface,
    string Rid,
    string Format,
    string FileName,
    string Sha256,
    long SizeBytes,
    string MediaType,
    string? SbomFileName = null,
    string? SbomSha256 = null,
    long? SbomSizeBytes = null);
