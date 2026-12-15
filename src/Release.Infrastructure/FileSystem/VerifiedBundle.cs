namespace Release.Infrastructure.FileSystem;

public sealed record VerifiedBundle(ReleaseArtifactManifestDocument Manifest, CapturedMetadata Checksums);
