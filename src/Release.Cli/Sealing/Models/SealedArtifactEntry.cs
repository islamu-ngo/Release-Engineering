namespace Release.Cli.Sealing.Models;

internal sealed record SealedArtifactEntry(
    string FileName,
    string Tier,
    string Sha256,
    long SizeBytes);
