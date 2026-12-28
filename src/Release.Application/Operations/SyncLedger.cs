namespace Release.Application.Operations;

public sealed class SyncLedger(IArchiveReader archives, VerifyRelease verify, ILedgerWriter ledger)
{
    public async Task<OperationResult<PublicChangelogSyncResult>> SynchronizeAsync(
        ReleaseConfig config, string repositoryRoot, string? sealedArtifactsRoot = null,
        string? allowedSignersOverridePath = null, bool checkOnly = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var resolved = await ledger.ResolveAsync(config, repositoryRoot, sealedArtifactsRoot, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(resolved);
        }

        LedgerLayout layout = resolved.Value!;
        var directories = layout.VerificationRoot is { } root
            ? archives.ListVersionDirectories(root)
            : OperationResult.Ok<IReadOnlyList<string>>([]);
        if (!directories.IsSuccess)
        {
            return OperationResult.FailFrom<PublicChangelogSyncResult>(directories);
        }

        List<(SemVerVersion Version, PublicationReleaseRecord Record)> releases = [];
        foreach (string directory in directories.Value!)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parsed = SemVerVersion.Parse(Path.GetFileName(directory));
            if (!parsed.IsSuccess)
            {
                continue;
            }

            var release = await verify.ExecuteAsync(config, repositoryRoot, directory, parsed.Value,
                expectedCommit: null, allowedSignersOverridePath, requireSignature: true, cancellationToken);
            if (!release.IsSuccess)
            {
                return OperationResult.FailFrom<PublicChangelogSyncResult>(release);
            }

            var evidence = release.Value!;
            releases.Add((parsed.Value, new PublicationReleaseRecord(
                parsed.Value.Value, parsed.Value.TagName, evidence.Manifest.CommitOid, evidence.ChecksumsDigest.Value,
                $"{layout.PublicArchiveRoot.Value}/{parsed.Value.Value}/release-notes.md")));
        }

        var ordered = releases.OrderByDescending(item => item.Version)
            .ThenBy(item => item.Version.Value, StringComparer.Ordinal).Select(item => item.Record).ToArray();
        PublicationManifestDocument manifest = new(SchemaVersion: 1, config.Repository.Slug, config.Trust.ChecksumNamespace.Value, ordered);
        return await ledger.WriteAsync(layout, manifest, checkOnly, cancellationToken);
    }
}
