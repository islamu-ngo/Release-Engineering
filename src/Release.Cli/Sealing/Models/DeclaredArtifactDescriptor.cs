using Release.Cli.Primitives;

namespace Release.Cli.Sealing.Models;

internal sealed record DeclaredArtifactDescriptor(
    string FileName,
    ArtifactTier Tier,
    Sha256Digest? ExpectedDigest = null,
    long? ExpectedSizeBytes = null,
    CapturedMetadata? Capture = null);
