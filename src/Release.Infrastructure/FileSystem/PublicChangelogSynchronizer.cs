using System.Text;

namespace Release.Infrastructure.FileSystem;

public sealed class PublicChangelogSynchronizer : ILedgerWriter
{
    private readonly Action<string, string, bool> _move;

    public PublicChangelogSynchronizer() : this(File.Move) { }

    internal PublicChangelogSynchronizer(Action<string, string, bool> move) => _move = move;

    public async Task<OperationResult<LedgerLayout>> ResolveAsync(
        ReleaseConfig config, string repositoryRoot, string? archiveOverride, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var paths = LedgerPaths.Resolve(config.Changelog, repositoryRoot, archiveOverride);
            return paths.IsSuccess
                ? await LedgerSnapshot.CaptureAsync(config, paths.Value!, cancellationToken)
                : OperationResult.FailFrom<LedgerLayout>(paths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<LedgerLayout>(DiagnosticCodes.ChangelogUnavailable,
                "Cannot inspect ledger or archive storage.", FailureKind.NotConfigured);
        }
    }

    public async Task<OperationResult<PublicChangelogSyncResult>> WriteAsync(
        LedgerLayout layout, PublicationManifestDocument publicationManifest,
        bool checkOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publicationManifest);
        cancellationToken.ThrowIfCancellationRequested();
        if (layout is not LedgerSnapshot snapshot)
        {
            return OperationResult.Fail<PublicChangelogSyncResult>(DiagnosticCodes.ChangelogLayoutInvalid,
                "Resolve the ledger layout before writing.");
        }

        var records = publicationManifest.Releases;
        byte[] manifestBytes = CanonicalDocument.Serialize(publicationManifest, ReleaseJsonContext.Default.PublicationManifestDocument);
        string manifest = Encoding.UTF8.GetString(manifestBytes);
        string page = snapshot.Render(RenderEntries(snapshot.Repository, records));
        if (!LedgerSnapshot.Fits(page) || !LedgerSnapshot.Fits(manifest))
        {
            return OperationResult.Fail<PublicChangelogSyncResult>(DiagnosticCodes.ArtifactSizeCeilingExceeded,
                "Generated ledger exceeds the metadata limit.");
        }

        bool replaceManifest = manifest != snapshot.Manifest;
        bool replacePage = page != snapshot.Page;
        if (checkOnly && (replaceManifest || replacePage))
        {
            return OperationResult.Fail<PublicChangelogSyncResult>(DiagnosticCodes.ChangelogOutOfSync,
                "Public changelog page or publication manifest is out of sync with verified release archives.");
        }

        if (records.Count == 0 && !snapshot.AllowsEmptyHistory())
        {
            return OperationResult.Fail<PublicChangelogSyncResult>(DiagnosticCodes.ChangelogLayoutInvalid,
                "Cannot clear prior ledger evidence. Recover the reviewed archives before syncing.");
        }

        bool manifestWritten = false;
        try
        {
            var current = await snapshot.CheckCurrentAsync(snapshot.Manifest, cancellationToken);
            if (!current.IsSuccess)
            {
                return OperationResult.FailFrom<PublicChangelogSyncResult>(current);
            }

            Sha256Digest digest;
            if (replaceManifest)
            {
                digest = Sha256Digest.Compute(manifestBytes);
                var written = await ReplaceAsync(snapshot.Paths.Manifest, manifestBytes, snapshot.Manifest is not null);
                if (!written.IsSuccess)
                {
                    return Failed(written);
                }

                manifestWritten = true;
            }
            else
            {
                digest = snapshot.CapturedManifest!.Digest;
            }

            if (replacePage)
            {
                var written = await ReplaceAsync(snapshot.Paths.Page, Encoding.UTF8.GetBytes(page), snapshot.Page is not null);
                if (!written.IsSuccess)
                {
                    return Failed(written);
                }
            }

            return OperationResult.Ok(new PublicChangelogSyncResult(
                checkOnly, records.Count, snapshot.Paths.Manifest, digest, snapshot.Paths.Page));
        }
        catch (OperationCanceledException ex) when (manifestWritten)
        {
            throw new OperationCanceledException($"{DiagnosticCodes.ChangelogPartial}: {Recovery}", ex, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed(OperationResult.Fail(DiagnosticCodes.ChangelogUnavailable,
                "Cannot update ledger storage.", FailureKind.NotConfigured));
        }

        Task<OperationResult> ReplaceAsync(string destination, ReadOnlyMemory<byte> content, bool exists) =>
            PathSafety.StageFileAsync(destination, content, async temporary =>
            {
                var unchanged = await snapshot.CheckCurrentAsync(manifestWritten ? manifest : snapshot.Manifest, cancellationToken);
                if (!unchanged.IsSuccess)
                {
                    return unchanged;
                }

                cancellationToken.ThrowIfCancellationRequested();
                _move(temporary, destination, exists);
                return OperationResult.Ok();
            }, cancellationToken);

        OperationResult<PublicChangelogSyncResult> Failed(OperationResult cause) =>
            manifestWritten
                ? OperationResult.Fail<PublicChangelogSyncResult>(DiagnosticCodes.ChangelogPartial,
                    $"{Recovery} Cause: {cause.DiagnosticCode}.", cause.Failure.Kind)
                : OperationResult.FailFrom<PublicChangelogSyncResult>(cause);
    }

    private const string Recovery = "Manifest replaced, page not replaced. Restore the reviewed pair or regenerate from unchanged trusted archives, then run --check.";

    private static string RenderEntries(RepositoryConfig repository, IReadOnlyList<PublicationReleaseRecord> records)
    {
        if (records.Count == 0)
        {
            return LedgerSnapshot.Empty + "\n";
        }

        StringBuilder section = new();
        // The archive is committed after publication, so it is absent from the signed tag.
        string archiveBase = $"{repository.PublicationBase.TrimEnd('/')}/{EscapePath(repository.DefaultBranch)}";
        foreach (PublicationReleaseRecord record in records)
        {
            string notesUrl = $"{archiveBase}/{EscapePath(record.NotesRelativePath)}";
            section.Append(System.Globalization.CultureInfo.InvariantCulture, $"- **[{record.TagName}]({notesUrl})** — commit `{record.CommitOid[..12]}`, `SHA256SUMS` `{record.Sha256SumsDigest[..12]}`\n");
        }

        return section.ToString();
    }

    private static string EscapePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
