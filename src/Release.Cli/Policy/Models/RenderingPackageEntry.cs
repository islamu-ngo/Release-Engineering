namespace Release.Cli.Policy.Models;

internal sealed record RenderingPackageEntry(
    string Id,
    string Surface,
    string Rid,
    string Format,
    string FileName,
    string Sha256,
    long SizeBytes,
    string? SbomFileName = null);
