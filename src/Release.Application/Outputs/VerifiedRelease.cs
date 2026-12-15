namespace Release.Application.Outputs;

public sealed record VerifiedRelease(ReleaseArtifactManifestDocument Manifest, Sha256Digest ChecksumsDigest, string? Signer);
