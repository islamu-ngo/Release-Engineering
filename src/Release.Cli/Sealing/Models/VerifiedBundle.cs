namespace Release.Cli.Sealing.Models;

internal sealed record VerifiedBundle(ReleaseArtifactManifestDocument Manifest, CapturedMetadata Checksums);
