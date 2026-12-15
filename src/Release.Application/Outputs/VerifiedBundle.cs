namespace Release.Application.Outputs;

public sealed record VerifiedBundle(ReleaseArtifactManifestDocument Manifest, IChecksumEvidence Checksums, bool HasSignature);
