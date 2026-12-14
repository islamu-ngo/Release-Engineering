namespace Release.Cli.Sealing.Models;

internal sealed record SealedReleaseOutcome(
    ReleaseArtifactManifestDocument Manifest,
    string Sha256SumsContent,
    string ManifestPath,
    string Sha256SumsPath);
