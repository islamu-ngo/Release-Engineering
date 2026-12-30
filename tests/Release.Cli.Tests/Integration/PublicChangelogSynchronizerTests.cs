using System.Security.Cryptography;
using System.Text.Json;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed partial class PublicChangelogSynchronizerTests
{
    private const string SampleCommit = "9d1588801234567890abcdef1234567890abcdef";

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CheckOnly_LeavesCanonicalAndStaleTreesUntouchedAsync(bool withReleases)
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync();
        string root = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repository")).FullName;
        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            slug: "islamu-ngo/sample", displayName: "Sample", checksumNamespace: "islamu.sample.release-checksums");
        string signers = await steward.WriteAllowedSignersAsync("allowed-signers", config.Trust.ChecksumNamespace.Value);
        ReleaseArtifactSealer sealer = new(config);
        SyncLedger sync = Ledger();
        if (withReleases)
        {
            foreach (string version in new[] { "0.2.0", "0.10.0" })
            {
                string archive = Path.Combine(root, "stage", version);
                Directory.CreateDirectory(archive);
                await File.WriteAllTextAsync(Path.Combine(archive, "release-notes.md"), $"# {version}\n");
                await File.WriteAllTextAsync(Path.Combine(archive, "release-context.v1.json"), "{}\n");
                await File.WriteAllTextAsync(Path.Combine(archive, "release-rendering-context.v1.json"), "[]\n");
                await File.WriteAllTextAsync(Path.Combine(archive, "contract-diff.v1.json"), "{}\n");
                var sealedRelease = await sealer.SealAsync(archive, SemVerVersion.Parse(version).Value, new GitOid(SampleCommit),
                    outputDirectory: Path.Combine(root, "docs", "internal", "releases", version));
                await Assert.That(sealedRelease.IsSuccess).IsTrue();
                await steward.SignBlobAsync(sealedRelease.Value!.Sha256SumsPath, config.Trust.ChecksumNamespace.Value);
            }
        }

        var generated = await sync.SynchronizeAsync(config, root, allowedSignersOverridePath: signers);
        await Assert.That(generated.IsSuccess).IsTrue();
        PublicChangelogSyncResult ledger = generated.Value!;
        string page = await File.ReadAllTextAsync(ledger.PublicPagePath);
        byte[] manifestBytes = await File.ReadAllBytesAsync(ledger.ManifestPath);
        using JsonDocument manifest = JsonDocument.Parse(manifestBytes);
        string versions = string.Join(',', manifest.RootElement.GetProperty("releases").EnumerateArray()
            .Select(record => record.GetProperty("version").GetString()));
        await Assert.That(versions).IsEqualTo(withReleases ? "0.10.0,0.2.0" : "");
        if (withReleases)
        {
            await Assert.That(page).Contains("[v0.10.0]");
            await Assert.That(page).Contains("[v0.2.0]");
            await Assert.That(page.IndexOf("[v0.10.0]", StringComparison.Ordinal))
                .IsLessThan(page.IndexOf("[v0.2.0]", StringComparison.Ordinal));
        }
        else
        {
            await Assert.That(page).Contains("No verified releases published yet.");
        }

        string canonical = Snapshot(root);
        var clean = await sync.SynchronizeAsync(config, root, allowedSignersOverridePath: signers, checkOnly: true);
        await Assert.That(clean.IsSuccess).IsTrue();
        await Assert.That(Snapshot(root)).IsEqualTo(canonical);

        await File.WriteAllTextAsync(ledger.PublicPagePath,
            page.Replace("<!-- END GENERATED RELEASES -->", "stale\n<!-- END GENERATED RELEASES -->", StringComparison.Ordinal));
        string stale = Snapshot(root);
        var rejected = await sync.SynchronizeAsync(config, root, allowedSignersOverridePath: signers, checkOnly: true);
        await Assert.That(rejected.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChangelogOutOfSync);
        await Assert.That(Snapshot(root)).IsEqualTo(stale);

        if (withReleases)
        {
            // A page-only repair is an update, but its receipt binds the manifest already on disk.
            File.SetLastWriteTimeUtc(ledger.ManifestPath, DateTime.UnixEpoch.AddDays(20000));
            DateTime manifestTimestamp = File.GetLastWriteTimeUtc(ledger.ManifestPath);
            var repair = await sync.SynchronizeAsync(config, root, allowedSignersOverridePath: signers);
            await Assert.That(repair.IsSuccess).IsTrue();
            await Assert.That(repair.Value!.Checked).IsFalse();
            await Assert.That(repair.Value.ManifestSha256.Value)
                .IsEqualTo(Convert.ToHexStringLower(SHA256.HashData(manifestBytes)));
            byte[] repairedManifest = await File.ReadAllBytesAsync(ledger.ManifestPath);
            bool manifestUnchanged = manifestBytes.AsSpan().SequenceEqual(repairedManifest);
            await Assert.That(manifestUnchanged).IsTrue();
            await Assert.That(File.GetLastWriteTimeUtc(ledger.ManifestPath)).IsEqualTo(manifestTimestamp);
            await Assert.That(await File.ReadAllTextAsync(ledger.PublicPagePath)).IsEqualTo(page);

            string moved = Path.Combine(root, "independent");
            Directory.Move(Path.Combine(root, "docs/internal/releases"), moved);
            string prior = Snapshot(root);
            var lost = await sync.SynchronizeAsync(config, root, allowedSignersOverridePath: signers);
            await Assert.That(lost.DiagnosticCode).IsEqualTo("public_changelog_layout_invalid");
            await Assert.That(Snapshot(root)).IsEqualTo(prior);

            var repaired = await sync.SynchronizeAsync(config, root, moved, signers);
            await Assert.That(repaired.IsSuccess).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(ledger.PublicPagePath)).IsEqualTo(page);
            await Assert.That((await sync.SynchronizeAsync(config, root, moved, signers, checkOnly: true)).IsSuccess).IsTrue();
        }
    }

    private static string Snapshot(string root) =>
        string.Join('\n', Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => Directory.Exists(path)
                ? $"{path}/"
                : $"{path} {File.GetLastWriteTimeUtc(path).Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}"));

    [Test]
    public async Task SynchronizeAsync_WhenArchiveSignedUnderConfiguredNamespace_SyncsAndPassesCheckModeAndRejectsCrossRepoReplayAsync()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync("steward@openislamu.invalid");

        string repoRoot = Path.Combine(steward.RootDirectory, "repo");
        string archiveVersionDir = Path.Combine(repoRoot, "stage", "0.1.0");
        string changelogDir = Path.Combine(repoRoot, "docs", "public", "changelog");
        string trustDir = Path.Combine(repoRoot, "eng", "release", "trust");
        Directory.CreateDirectory(archiveVersionDir);
        Directory.CreateDirectory(changelogDir);
        Directory.CreateDirectory(trustDir);

        string allowedSigners = Path.Combine(trustDir, "allowed-signers");
        await File.WriteAllTextAsync(
            allowedSigners,
            $"{steward.Principal} namespaces=\"git,islamu.sample-sync.release-checksums\" {steward.PublicKeyLine}\n");

        await File.WriteAllTextAsync(
            Path.Combine(changelogDir, "README.md"),
            "# Public Changelog\n\n<!-- BEGIN GENERATED RELEASES -->\n<!-- END GENERATED RELEASES -->\n");

        // Stage & seal v0.1.0 metadata archive
        await File.WriteAllTextAsync(Path.Combine(archiveVersionDir, "release-notes.md"), "# Release 0.1.0\n\nInitial release.\n");
        await File.WriteAllTextAsync(Path.Combine(archiveVersionDir, "release-context.v1.json"), "{\"schemaVersion\":1}\n");
        await File.WriteAllTextAsync(Path.Combine(archiveVersionDir, "release-rendering-context.v1.json"), "[]\n");
        await File.WriteAllTextAsync(Path.Combine(archiveVersionDir, "contract-diff.v1.json"), "{\"schemaVersion\":1}\n");

        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-sync",
            "Sample Sync",
            "islamu.sample-sync.release-checksums");
        config = config with { Repository = config.Repository with { DefaultBranch = "develop" } };

        ReleaseArtifactSealer sealer = new(config);
        OperationResult<SealedReleaseOutcome> sealedOutcome = await sealer.SealAsync(
            archiveVersionDir,
            SemVerVersion.Parse("0.1.0").Value,
            new GitOid(SampleCommit),
            outputDirectory: Path.Combine(repoRoot, "docs", "internal", "releases", "0.1.0"));
        await Assert.That(sealedOutcome.IsSuccess).IsTrue();

        await steward.SignBlobAsync(sealedOutcome.Value!.Sha256SumsPath, config.Trust.ChecksumNamespace.Value);

        SshBlobSignatureVerifier sigVerifier = new(new ProcessRunner());
        ReleaseWorkspace workspace = new();
        RepositoryFiles files = new();
        SyncLedger syncer = new(workspace, new VerifyRelease(workspace, sigVerifier, files), new PublicChangelogSynchronizer());

        // --check fails before sync
        OperationResult<PublicChangelogSyncResult> beforeSync = await syncer.SynchronizeAsync(config, repoRoot, checkOnly: true);
        await Assert.That(beforeSync.IsSuccess).IsFalse();
        await Assert.That(beforeSync.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChangelogOutOfSync);

        // Apply sync
        OperationResult<PublicChangelogSyncResult> synced = await syncer.SynchronizeAsync(config, repoRoot, checkOnly: false);
        await Assert.That(synced.IsSuccess).IsTrue();
        await Assert.That(synced.Value!.ReleaseCount).IsEqualTo(1);

        string page = await File.ReadAllTextAsync(synced.Value.PublicPagePath);
        string manifest = await File.ReadAllTextAsync(synced.Value.ManifestPath);
        await Assert.That(page).Contains("https://github.com/islamu-ngo/sample-sync/blob/develop/docs/internal/releases/0.1.0/release-notes.md");
        await Assert.That(page).DoesNotContain(steward.Principal);
        await Assert.That(manifest).DoesNotContain(steward.Principal);

        // --check passes cleanly after sync
        OperationResult<PublicChangelogSyncResult> afterSync = await syncer.SynchronizeAsync(config, repoRoot, checkOnly: true);
        await Assert.That(afterSync.IsSuccess).IsTrue();

        // Cross-repo replay: re-sign SHA256SUMS under a foreign namespace -> sync fails closed!
        File.Delete(sealedOutcome.Value.Sha256SumsPath + ".sig");
        await steward.SignBlobAsync(sealedOutcome.Value.Sha256SumsPath, "islamu.foreign-repo.release-checksums");
        OperationResult<PublicChangelogSyncResult> replayAttempt = await syncer.SynchronizeAsync(config, repoRoot, checkOnly: true);
        await Assert.That(replayAttempt.IsSuccess).IsFalse();
        await Assert.That(replayAttempt.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChecksumSignatureInvalid);
    }
}
