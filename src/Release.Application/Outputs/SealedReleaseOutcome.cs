namespace Release.Application.Outputs;

public sealed record SealedReleaseOutcome(
    ReleaseArtifactManifestDocument Manifest,
    string Sha256SumsContent,
    string ManifestPath,
    string Sha256SumsPath);
