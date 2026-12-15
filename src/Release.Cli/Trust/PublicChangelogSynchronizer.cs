using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;
using Release.Cli.Serialization;
using Release.Cli.Trust.Models;

namespace Release.Cli.Trust;

internal sealed class PublicChangelogSynchronizer(
    ReleaseConfig releaseConfig,
    ReleaseArtifactSealer sealer,
    SshBlobSignatureVerifier signatureVerifier)
{
    private const string BeginMarker = "<!-- BEGIN GENERATED RELEASES -->";
    private const string EndMarker = "<!-- END GENERATED RELEASES -->";

    private readonly ReleaseConfig _releaseConfig = releaseConfig;
    private readonly ReleaseArtifactSealer _sealer = sealer;
    private readonly SshBlobSignatureVerifier _signatureVerifier = signatureVerifier;

    public async Task<OperationResult<PublicChangelogSyncResult>> SynchronizeAsync(
        string repositoryRoot,
        string? sealedArtifactsRoot = null,
        string? allowedSignersOverridePath = null,
        bool checkOnly = false,
        CancellationToken cancellationToken = default)
    {
        OperationResult<string> archiveRootResult = string.IsNullOrWhiteSpace(sealedArtifactsRoot)
            ? PathSafety.ResolveContainedPath(repositoryRoot, _releaseConfig.Changelog.ArchiveRoot)
            : OperationResult<string>.Ok(Path.GetFullPath(sealedArtifactsRoot));

        OperationResult<string> publicPageResult = PathSafety.ResolveContainedPath(repositoryRoot, _releaseConfig.Changelog.PublicPage);
        OperationResult<string> manifestPathResult = PathSafety.ResolveContainedPath(repositoryRoot, _releaseConfig.Changelog.ManifestPath);
        OperationResult<string> signersPathResult = string.IsNullOrWhiteSpace(allowedSignersOverridePath)
            ? PathSafety.ResolveContainedPath(repositoryRoot, _releaseConfig.Trust.AllowedSignersPath)
            : OperationResult<string>.Ok(Path.GetFullPath(allowedSignersOverridePath));

        OperationResult? pathFailure = new[]
        {
            archiveRootResult.ToNonGeneric(),
            publicPageResult.ToNonGeneric(),
            manifestPathResult.ToNonGeneric(),
            signersPathResult.ToNonGeneric(),
        }.FirstOrDefault(r => !r.IsSuccess);

        if (pathFailure is not null)
        {
            return OperationResult<PublicChangelogSyncResult>.FailFrom(pathFailure);
        }

        OperationResult<IReadOnlyList<(SemVerVersion Version, PublicationReleaseRecord Record)>> verifiedReleases =
            await VerifyArchivedReleasesAsync(archiveRootResult.Value!, signersPathResult.Value!, cancellationToken);
        if (!verifiedReleases.IsSuccess)
        {
            return OperationResult<PublicChangelogSyncResult>.FailFrom(verifiedReleases);
        }

        IReadOnlyList<PublicationReleaseRecord> orderedRecords = verifiedReleases.Value!
            .OrderByDescending(pair => pair.Version)
            .Select(pair => pair.Record)
            .ToList();

        PublicationManifestDocument publicationManifest = new(
            SchemaVersion: 1,
            RepositorySlug: _releaseConfig.Repository.Slug,
            ChecksumNamespace: _releaseConfig.Trust.ChecksumNamespace.Value,
            Releases: orderedRecords);

        string expectedManifestJson = JsonSerializer.Serialize(
            publicationManifest,
            ReleaseJsonContext.Default.PublicationManifestDocument)
            .Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";

        OperationResult<string> updatedPageResult = BuildUpdatedPublicChangelogPage(publicPageResult.Value!, orderedRecords);
        if (!updatedPageResult.IsSuccess)
        {
            return OperationResult<PublicChangelogSyncResult>.FailFrom(updatedPageResult);
        }

        string expectedPage = updatedPageResult.Value!;
        string publicPageFullPath = publicPageResult.Value!;
        string manifestFullPath = manifestPathResult.Value!;

        bool pageMatches = File.Exists(publicPageFullPath)
            && string.Equals(
                (await File.ReadAllTextAsync(publicPageFullPath, cancellationToken)).Replace("\r\n", "\n", StringComparison.Ordinal),
                expectedPage,
                StringComparison.Ordinal);

        bool manifestMatches = File.Exists(manifestFullPath)
            && string.Equals(
                (await File.ReadAllTextAsync(manifestFullPath, cancellationToken)).Replace("\r\n", "\n", StringComparison.Ordinal),
                expectedManifestJson,
                StringComparison.Ordinal);

        if (checkOnly)
        {
            if (!pageMatches || !manifestMatches)
            {
                return OperationResult<PublicChangelogSyncResult>.Fail(
                    DiagnosticCodes.ChangelogOutOfSync,
                    "Public changelog page or publication-manifest.v1.json is out of sync with verified release archives.");
            }

            return OperationResult<PublicChangelogSyncResult>.Ok(new PublicChangelogSyncResult(
                true, orderedRecords.Count, manifestFullPath, publicPageFullPath));
        }

        UTF8Encoding utf8 = new(false);
        OperationResult writeManifest = await PathSafety.WriteFileAtomicallyAsync(
            manifestFullPath, utf8.GetBytes(expectedManifestJson), overwrite: true, cancellationToken);
        if (!writeManifest.IsSuccess)
        {
            return OperationResult<PublicChangelogSyncResult>.FailFrom(writeManifest);
        }

        OperationResult writePage = await PathSafety.WriteFileAtomicallyAsync(
            publicPageFullPath, utf8.GetBytes(expectedPage), overwrite: true, cancellationToken);
        if (!writePage.IsSuccess)
        {
            return OperationResult<PublicChangelogSyncResult>.FailFrom(writePage);
        }

        return OperationResult<PublicChangelogSyncResult>.Ok(new PublicChangelogSyncResult(
            true, orderedRecords.Count, manifestFullPath, publicPageFullPath));
    }

    private async Task<OperationResult<IReadOnlyList<(SemVerVersion Version, PublicationReleaseRecord Record)>>> VerifyArchivedReleasesAsync(
        string archiveRoot,
        string allowedSignersPath,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(archiveRoot))
        {
            return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.Ok([]);
        }

        List<(SemVerVersion, PublicationReleaseRecord)> verified = [];
        foreach (string versionDir in Directory.GetDirectories(archiveRoot, "*", SearchOption.TopDirectoryOnly)
            .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal))
        {
            string dirName = Path.GetFileName(versionDir);
            OperationResult<SemVerVersion> parsedVersion = SemVerVersion.Parse(dirName);
            if (!parsedVersion.IsSuccess)
            {
                continue;
            }

            string manifestPath = Path.Combine(versionDir, ReleaseArtifactSealer.ArtifactManifestFileName);
            string sumsPath = Path.Combine(versionDir, ReleaseArtifactSealer.Sha256SumsFileName);
            string sigPath = sumsPath + ".sig";

            if (!File.Exists(manifestPath) || !File.Exists(sumsPath))
            {
                return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.Fail(
                    DiagnosticCodes.ArtifactMissing,
                    $"Archived release '{dirName}' is missing sealed manifest or SHA256SUMS.");
            }

            OperationResult<VerifiedBlobSignatureInfo> sigResult = await _signatureVerifier.VerifyAsync(
                sumsPath,
                sigPath,
                allowedSignersPath,
                _releaseConfig.Trust.ChecksumNamespace,
                cancellationToken);
            if (!sigResult.IsSuccess)
            {
                return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.FailFrom(sigResult);
            }

            ReleaseArtifactManifestDocument? rawManifest = JsonSerializer.Deserialize(
                await File.ReadAllTextAsync(manifestPath, cancellationToken),
                ReleaseJsonContext.Default.ReleaseArtifactManifestDocument);

            if (rawManifest is null)
            {
                return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.Fail(
                    DiagnosticCodes.ArtifactDigestMismatch,
                    $"Failed deserializing archived manifest for '{dirName}'.");
            }

            OperationResult<GitOid> commitOid = GitOid.Parse(rawManifest.CommitOid);
            if (!commitOid.IsSuccess)
            {
                return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.FailFrom(commitOid);
            }

            OperationResult<ReleaseArtifactManifestDocument> verifiedSeal = await _sealer.VerifySealedDirectoryAsync(
                versionDir,
                parsedVersion.Value,
                commitOid.Value,
                cancellationToken);
            if (!verifiedSeal.IsSuccess)
            {
                return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.FailFrom(verifiedSeal);
            }

            Sha256Digest sumsDigest = Sha256Digest.Compute(await File.ReadAllBytesAsync(sumsPath, cancellationToken));
            string notesRel = $"{_releaseConfig.Changelog.ArchiveRoot.Value}/{dirName}/release-notes.md";
            verified.Add((parsedVersion.Value, new PublicationReleaseRecord(
                parsedVersion.Value.Value,
                parsedVersion.Value.TagName,
                commitOid.Value.Value,
                sumsDigest.Value,
                notesRel)));
        }

        return OperationResult<IReadOnlyList<(SemVerVersion, PublicationReleaseRecord)>>.Ok(verified);
    }

    private OperationResult<string> BuildUpdatedPublicChangelogPage(
        string publicPagePath,
        IReadOnlyList<PublicationReleaseRecord> records)
    {
        string existing = File.Exists(publicPagePath)
            ? File.ReadAllText(publicPagePath).Replace("\r\n", "\n", StringComparison.Ordinal)
            : $"# {_releaseConfig.Repository.DisplayName} — Public Changelog\n\n{BeginMarker}\n{EndMarker}\n";

        int beginIdx = existing.IndexOf(BeginMarker, StringComparison.Ordinal);
        int endIdx = existing.IndexOf(EndMarker, StringComparison.Ordinal);
        if (beginIdx < 0 || endIdx < 0 || endIdx < beginIdx)
        {
            return OperationResult<string>.Fail(
                DiagnosticCodes.ChangelogOutOfSync,
                $"Public changelog page '{publicPagePath}' is missing '{BeginMarker}' / '{EndMarker}' markers.");
        }

        StringBuilder section = new();
        section.Append(BeginMarker).Append('\n');
        if (records.Count == 0)
        {
            section.Append("No verified releases published yet.\n");
        }
        else
        {
            // The archive is committed after publication, so it is absent from the signed tag.
            string archiveBase = $"{_releaseConfig.Repository.PublicationBase.TrimEnd('/')}/{EscapePath(_releaseConfig.Repository.DefaultBranch)}";
            foreach (PublicationReleaseRecord record in records)
            {
                string notesUrl = $"{archiveBase}/{EscapePath(record.NotesRelativePath)}";
                section.Append($"- **[{record.TagName}]({notesUrl})** — commit `{record.CommitOid[..12]}`, `SHA256SUMS` `{record.Sha256SumsDigest[..12]}`\n");
            }
        }

        section.Append(EndMarker);
        string updated = existing[..beginIdx] + section + existing[(endIdx + EndMarker.Length)..];
        return OperationResult<string>.Ok(updated);
    }

    private static string EscapePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
