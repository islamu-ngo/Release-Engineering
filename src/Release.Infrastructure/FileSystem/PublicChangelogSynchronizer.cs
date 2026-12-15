using System.Text;
using System.Text.Json;

namespace Release.Infrastructure.FileSystem;

public sealed class PublicChangelogSynchronizer : ILedgerWriter
{
    private const string BeginMarker = "<!-- BEGIN GENERATED RELEASES -->";
    private const string EndMarker = "<!-- END GENERATED RELEASES -->";

    public async Task<OperationResult<PublicChangelogSyncResult>> WriteAsync(
        ReleaseConfig config, string repositoryRoot, PublicationManifestDocument publicationManifest,
        bool checkOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(publicationManifest);
        var publicPageResult = PathSafety.ResolveContainedPath(repositoryRoot, config.Changelog.PublicPage);
        if (!publicPageResult.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(publicPageResult);
        }

        var manifestPathResult = PathSafety.ResolveContainedPath(repositoryRoot, config.Changelog.ManifestPath);
        if (!manifestPathResult.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(manifestPathResult);
        }

        var orderedRecords = publicationManifest.Releases;
        string expectedManifestJson = JsonSerializer.Serialize(
            publicationManifest,
            ReleaseJsonContext.Default.PublicationManifestDocument)
            .Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";

        OperationResult<string> updatedPageResult = BuildUpdatedPublicChangelogPage(config, publicPageResult.Value!, orderedRecords);
        if (!updatedPageResult.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(updatedPageResult);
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
                return OperationResult.Fail<PublicChangelogSyncResult>(
                    DiagnosticCodes.ChangelogOutOfSync,
                    "Public changelog page or publication-manifest.v1.json is out of sync with verified release archives.");
            }

            return OperationResult.Ok<PublicChangelogSyncResult>(new PublicChangelogSyncResult(
                true, orderedRecords.Count, manifestFullPath, publicPageFullPath));
        }

        UTF8Encoding utf8 = new(false);
        OperationResult writeManifest = await PathSafety.WriteFileAtomicallyAsync(
            manifestFullPath, utf8.GetBytes(expectedManifestJson), overwrite: true, cancellationToken);
        if (!writeManifest.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(writeManifest);
        }

        OperationResult writePage = await PathSafety.WriteFileAtomicallyAsync(
            publicPageFullPath, utf8.GetBytes(expectedPage), overwrite: true, cancellationToken);
        if (!writePage.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(writePage);
        }

        return OperationResult.Ok<PublicChangelogSyncResult>(new PublicChangelogSyncResult(
            true, orderedRecords.Count, manifestFullPath, publicPageFullPath));
    }

    private static OperationResult<string> BuildUpdatedPublicChangelogPage(
        ReleaseConfig config, string publicPagePath,
        IReadOnlyList<PublicationReleaseRecord> records)
    {
        string existing = File.Exists(publicPagePath)
            ? File.ReadAllText(publicPagePath).Replace("\r\n", "\n", StringComparison.Ordinal)
            : $"# {config.Repository.DisplayName} — Public Changelog\n\n{BeginMarker}\n{EndMarker}\n";

        int beginIdx = existing.IndexOf(BeginMarker, StringComparison.Ordinal);
        int endIdx = existing.IndexOf(EndMarker, StringComparison.Ordinal);
        if (beginIdx < 0 || endIdx < 0 || endIdx < beginIdx)
        {
            return OperationResult.Fail<string>(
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
            string archiveBase = $"{config.Repository.PublicationBase.TrimEnd('/')}/{EscapePath(config.Repository.DefaultBranch)}";
            foreach (PublicationReleaseRecord record in records)
            {
                string notesUrl = $"{archiveBase}/{EscapePath(record.NotesRelativePath)}";
                section.Append(System.Globalization.CultureInfo.InvariantCulture, $"- **[{record.TagName}]({notesUrl})** — commit `{record.CommitOid[..12]}`, `SHA256SUMS` `{record.Sha256SumsDigest[..12]}`\n");
            }
        }

        section.Append(EndMarker);
        string updated = existing[..beginIdx] + section + existing[(endIdx + EndMarker.Length)..];
        return OperationResult.Ok<string>(updated);
    }

    private static string EscapePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
