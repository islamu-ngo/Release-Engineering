using Release.Cli.Abstractions;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using Release.Cli.Trust;
using Release.Cli.Trust.Models;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Trust;

public sealed class GitTagSignatureVerifierTests
{
    [Test]
    public async Task VerifyAsync_WorstBreak1_AcceptsValidSignedAnnotatedTagAndRejectsLightweightTrailingNewlineWrongShaAndUnenrolledKeyAsync()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync("steward@openislamu.invalid");
        using EphemeralSshTrustFixture rogue = await EphemeralSshTrustFixture.CreateAsync("rogue@attacker.invalid");

        string repoDir = Path.Combine(steward.RootDirectory, "repo");
        Directory.CreateDirectory(repoDir);

        await steward.RunGitAsync(repoDir, "init", "-q");
        await steward.RunGitAsync(repoDir, "config", "user.name", "ISLAMU Steward");
        await steward.RunGitAsync(repoDir, "config", "user.email", "steward@openislamu.invalid");
        await steward.RunGitAsync(repoDir, "config", "gpg.format", "ssh");
        await steward.RunGitAsync(repoDir, "config", "user.signingkey", steward.PrivateKeyPath);

        await File.WriteAllTextAsync(Path.Combine(repoDir, "README.md"), "hello\n");
        await steward.RunGitAsync(repoDir, "add", "README.md");
        await steward.RunGitAsync(repoDir, "commit", "-S", "-q", "-m", "feat(cli): initial signed commit");
        string commitOid = await steward.RunGitAsync(repoDir, "rev-parse", "HEAD");

        // 1. Valid signed annotated tag
        await steward.RunGitAsync(repoDir, "tag", "-s", "v0.1.0", "-m", "Release v0.1.0");
        // 2. Lightweight tag pointing to the same signed commit
        await steward.RunGitAsync(repoDir, "tag", "v0.1.1", commitOid);
        // 3. Annotated tag signed by an UNENROLLED rogue key
        await steward.RunGitAsync(repoDir, "-c", $"user.signingkey={rogue.PrivateKeyPath}", "tag", "-s", "v0.1.2", "-m", "Rogue release");

        string allowedSigners = await steward.WriteAllowedSignersAsync("allowed-signers", "git,islamu.sample.release-checksums");

        ProcessRunner runner = new();
        GitRepositoryValidator gitValidator = new(runner);
        GitTagSignatureVerifier verifier = new(runner, gitValidator);

        OperationResult<VerifiedReleaseTagInfo> valid = await verifier.VerifyAsync(repoDir, "v0.1.0", commitOid, allowedSigners);
        await Assert.That(valid.IsSuccess).IsTrue();
        await Assert.That(valid.Value!.TargetCommitOid.Value).IsEqualTo(commitOid);
        await Assert.That(valid.Value.SignerPrincipal).IsEqualTo("steward@openislamu.invalid");

        OperationResult<VerifiedReleaseTagInfo> lightweight = await verifier.VerifyAsync(repoDir, "v0.1.1", commitOid, allowedSigners);
        await Assert.That(lightweight.IsSuccess).IsFalse();
        await Assert.That(lightweight.DiagnosticCode).IsEqualTo(DiagnosticCodes.TagNotAnnotated);

        OperationResult<VerifiedReleaseTagInfo> trailingNewline = await verifier.VerifyAsync(repoDir, "v0.1.0\n", commitOid, allowedSigners);
        await Assert.That(trailingNewline.IsSuccess).IsFalse();

        OperationResult<VerifiedReleaseTagInfo> wrongSha = await verifier.VerifyAsync(
            repoDir, "v0.1.0", "0000000000000000000000000000000000000000", allowedSigners);
        await Assert.That(wrongSha.IsSuccess).IsFalse();
        await Assert.That(wrongSha.DiagnosticCode).IsEqualTo(DiagnosticCodes.TagTargetMismatch);

        OperationResult<VerifiedReleaseTagInfo> unenrolled = await verifier.VerifyAsync(repoDir, "v0.1.2", commitOid, allowedSigners);
        await Assert.That(unenrolled.IsSuccess).IsFalse();
        await Assert.That(unenrolled.DiagnosticCode).IsEqualTo(DiagnosticCodes.TagSignatureInvalid);
    }
}
