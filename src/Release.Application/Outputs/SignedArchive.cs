namespace Release.Application.Outputs;

internal sealed class SignedArchive(ReleaseArtifactManifestDocument manifest, Sha256Digest checksumsDigest)
{
    internal PublicationReleaseRecord ForPublication(SafeRelativePath publicArchiveRoot) =>
        new(manifest.Version, manifest.TagName, manifest.CommitOid, checksumsDigest.Value,
            $"{publicArchiveRoot.Value}/{manifest.Version}/release-notes.md");
}
