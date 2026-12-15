namespace Release.Cli.Sealing.Models;

internal sealed record ReleasePackageEntry(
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
    long? SbomSizeBytes = null)
{
    public ArtifactClaim ToClaim() =>
        new(Id, Surface, Rid, Format, FileName, Sha256, SizeBytes, MediaType, SbomFileName, SbomSha256, SbomSizeBytes);
}
