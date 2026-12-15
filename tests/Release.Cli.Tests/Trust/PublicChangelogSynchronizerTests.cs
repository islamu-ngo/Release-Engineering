using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using Release.Cli.Trust;
using Release.Cli.Trust.Models;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Trust;

public sealed class PublicChangelogSynchronizerTests
{
    private const string SampleCommit = "9d1588801234567890abcdef1234567890abcdef";

    [Test]
    public async Task SynchronizeAsync_WhenArchiveSignedUnderConfiguredNamespace_SyncsAndPassesCheckModeAndRejectsCrossRepoReplayAsync()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync("steward@openislamu.invalid");

        string repoRoot = Path.Combine(steward.RootDirectory, "repo");
        string archiveVersionDir = Path.Combine(repoRoot, "docs", "internal", "releases", "0.1.0");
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
            new GitOid(SampleCommit));
        await Assert.That(sealedOutcome.IsSuccess).IsTrue();

        await steward.SignBlobAsync(sealedOutcome.Value!.Sha256SumsPath, config.Trust.ChecksumNamespace.Value);

        SshBlobSignatureVerifier sigVerifier = new(new ProcessRunner());
        PublicChangelogSynchronizer syncer = new(config, sealer, sigVerifier);

        // --check fails before sync
        OperationResult<PublicChangelogSyncResult> beforeSync = await syncer.SynchronizeAsync(repoRoot, checkOnly: true);
        await Assert.That(beforeSync.IsSuccess).IsFalse();
        await Assert.That(beforeSync.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChangelogOutOfSync);

        // Apply sync
        OperationResult<PublicChangelogSyncResult> synced = await syncer.SynchronizeAsync(repoRoot, checkOnly: false);
        await Assert.That(synced.IsSuccess).IsTrue();
        await Assert.That(synced.Value!.ReleaseCount).IsEqualTo(1);

        string page = await File.ReadAllTextAsync(synced.Value.PublicPagePath);
        string manifest = await File.ReadAllTextAsync(synced.Value.ManifestPath);
        await Assert.That(page).Contains("https://github.com/islamu-ngo/sample-sync/blob/develop/docs/internal/releases/0.1.0/release-notes.md");
        await Assert.That(page).DoesNotContain(steward.Principal);
        await Assert.That(manifest).DoesNotContain(steward.Principal);

        // --check passes cleanly after sync
        OperationResult<PublicChangelogSyncResult> afterSync = await syncer.SynchronizeAsync(repoRoot, checkOnly: true);
        await Assert.That(afterSync.IsSuccess).IsTrue();

        // Cross-repo replay: re-sign SHA256SUMS under a foreign namespace -> sync fails closed!
        File.Delete(sealedOutcome.Value.Sha256SumsPath + ".sig");
        await steward.SignBlobAsync(sealedOutcome.Value.Sha256SumsPath, "islamu.foreign-repo.release-checksums");
        OperationResult<PublicChangelogSyncResult> replayAttempt = await syncer.SynchronizeAsync(repoRoot, checkOnly: true);
        await Assert.That(replayAttempt.IsSuccess).IsFalse();
        await Assert.That(replayAttempt.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChecksumSignatureInvalid);
    }
}
