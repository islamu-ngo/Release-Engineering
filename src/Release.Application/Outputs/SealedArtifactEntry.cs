namespace Release.Application.Outputs;

public sealed record SealedArtifactEntry(
    string FileName,
    string Tier,
    string Sha256,
    long SizeBytes);
