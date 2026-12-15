namespace Release.Infrastructure.Json;

internal sealed record RenderingPackageEntry(
    string Id,
    string Surface,
    string Rid,
    string Format,
    string FileName,
    string Sha256,
    long SizeBytes,
    string? SbomFileName = null);
