namespace Release.Infrastructure.FileSystem;

internal sealed record DeclaredArtifactDescriptor(
    string FileName,
    ArtifactTier Tier,
    Sha256Digest? ExpectedDigest = null,
    long? ExpectedSizeBytes = null,
    CapturedMetadata? Capture = null,
    ValidatedPackage? PredicateOwner = null);
