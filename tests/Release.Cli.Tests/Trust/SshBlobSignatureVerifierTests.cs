using Release.Cli.Abstractions;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using Release.Cli.Trust;
using Release.Cli.Trust.Models;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Trust;

public sealed class SshBlobSignatureVerifierTests
{
    [Test]
    public async Task Verify_WhenVerifierBecomesUnavailable_PreservesLaunchFailure()
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        var scope = OpenSshNamespace.Parse("islamu.sample.release-checksums").Value;
        string path = Path.Combine(steward.RootDirectory, "SHA256SUMS");
        await File.WriteAllTextAsync(path, "captured\n");
        string signature = await steward.SignBlobAsync(path, scope.Value);
        string signers = await steward.WriteAllowedSignersAsync("allowed-signers", scope.Value);
        var capture = await CapturedMetadata.ReadAsync(path, steward.RootDirectory, maximumBytes: 1024, CancellationToken.None);
        SshBlobSignatureVerifier verifier = new(new UnavailableVerifier());
        var result = await verifier.VerifyAsync(capture.Value!, signature, signers, scope);
        await Assert.That(result.DiagnosticCode).IsEqualTo("process_start_failed");
        await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.NotConfigured);
    }

    private sealed class UnavailableVerifier : IProcessRunner
    {
        public Task<OperationResult<ProcessExecutionResult>> RunAsync(
            ProcessExecutionRequest request, CancellationToken cancellationToken = default) =>
            new ProcessRunner().RunAsync(request.Arguments.Contains("verify")
                ? request with { FileName = "not-installed-test-verifier" }
                : request, cancellationToken);
    }

    [Test]
    public async Task VerifyAsync_WorstBreak1_RejectsCrossRepoNamespaceReplayAndUnenrolledSignerAsync()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync("steward@openislamu.invalid");
        using EphemeralSshTrustFixture rogue = await EphemeralSshTrustFixture.CreateAsync("rogue@attacker.invalid");

        string sumsPath = Path.Combine(steward.RootDirectory, "SHA256SUMS");
        await File.WriteAllTextAsync(sumsPath, "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824  release-notes.md\n");

        OpenSshNamespace repoANamespace = OpenSshNamespace.Parse("islamu.repo-alpha.release-checksums").Value;
        OpenSshNamespace repoBNamespace = OpenSshNamespace.Parse("islamu.repo-beta.release-checksums").Value;

        string repoASig = await steward.SignBlobAsync(sumsPath, repoANamespace.Value);
        string allowedSignersRepoA = await steward.WriteAllowedSignersAsync("allowed-signers-a", $"git,{repoANamespace.Value}");
        string allowedSignersRepoB = await steward.WriteAllowedSignersAsync("allowed-signers-b", $"git,{repoBNamespace.Value}");
        string allowedSignersBoth = await steward.WriteAllowedSignersAsync("allowed-signers-both", $"git,{repoANamespace.Value},{repoBNamespace.Value}");

        SshBlobSignatureVerifier verifier = new(new ProcessRunner());
        var capture = await CapturedMetadata.ReadAsync(sumsPath, steward.RootDirectory, maximumBytes: 1024, CancellationToken.None);
        await Assert.That(capture.IsSuccess).IsTrue();

        // 1. Valid verification under matching repo-alpha namespace
        OperationResult<VerifiedBlobSignatureInfo> valid = await verifier.VerifyAsync(
            capture.Value!, repoASig, allowedSignersRepoA, repoANamespace);
        await Assert.That(valid.IsSuccess).IsTrue();
        await Assert.That(valid.Value!.SignerPrincipal).IsEqualTo("steward@openislamu.invalid");

        // 2. Worst Break #1: Replay valid repo-alpha signature against repo-beta (even if key is enrolled for both!)
        OperationResult<VerifiedBlobSignatureInfo> replayB = await verifier.VerifyAsync(
            capture.Value!, repoASig, allowedSignersRepoB, repoBNamespace);
        OperationResult<VerifiedBlobSignatureInfo> replayBoth = await verifier.VerifyAsync(
            capture.Value!, repoASig, allowedSignersBoth, repoBNamespace);

        await Assert.That(replayB.IsSuccess).IsFalse();
        await Assert.That(replayB.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChecksumSignatureInvalid);
        await Assert.That(replayBoth.IsSuccess).IsFalse();
        await Assert.That(replayBoth.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChecksumSignatureInvalid);

        // 3. Unenrolled rogue key fails closed
        string rogueFile = Path.Combine(rogue.RootDirectory, "SHA256SUMS");
        await File.WriteAllTextAsync(rogueFile, "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824  release-notes.md\n");
        string rogueSig = await rogue.SignBlobAsync(rogueFile, repoANamespace.Value);

        OperationResult<VerifiedBlobSignatureInfo> unenrolled = await verifier.VerifyAsync(
            capture.Value!, rogueSig, allowedSignersRepoA, repoANamespace);
        await Assert.That(unenrolled.IsSuccess).IsFalse();
        await Assert.That(unenrolled.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChecksumSignatureInvalid);
    }
}
