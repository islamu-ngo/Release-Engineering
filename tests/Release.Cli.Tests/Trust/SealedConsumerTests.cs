using System.Security.Cryptography;
using Release.Cli.Abstractions;
using Release.Cli.Commands;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using Release.Cli.Trust;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Trust;

public sealed class SealedConsumerTests
{
    private const string Commit = "9d1588801234567890abcdef1234567890abcdef";
    private const string ChecksumNamespace = "islamu.sample.release-checksums";
    private static readonly ReleaseConfig Config = PolicyTestFixtures.CreateSampleReleaseConfig(
        slug: "islamu-ngo/sample", displayName: "Sample", checksumNamespace: ChecksumNamespace);

    [Test]
    [Arguments("unsigned", false, "signer=unsigned")]
    [Arguments("unsigned", true, "checksum_signature_missing")]
    [Arguments("invalid", false, "checksum_signature_invalid")]
    [Arguments("foreign", true, "checksum_signature_invalid")]
    [Arguments("altered", true, "artifact_digest_mismatch")]
    [Arguments("bom", true, "artifact_digest_mismatch")]
    [Arguments("signed", true, "signer=steward@openislamu.invalid")]
    public async Task VerifyChecksums_ReportsOnlyTheVerifiedMode(string mode, bool required, string expected)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync("steward@openislamu.invalid");
        string root = steward.RootDirectory;
        string config = Path.Combine(root, "sample.yaml");
        await File.WriteAllTextAsync(config, """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample
              displayName: Sample
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images: []
              packages: []
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """);
        string signers = await steward.WriteAllowedSignersAsync("allowed-signers", ChecksumNamespace + ",islamu.other.release-checksums");
        string archive = Path.Combine(root, "archive");
        string sums = await SealAsync(archive, "original");
        if (mode == "invalid")
        {
            await File.WriteAllTextAsync(sums + ".sig", "invalid");
        }
        else if (mode != "unsigned")
        {
            await steward.SignBlobAsync(sums, mode == "foreign" ? "islamu.other.release-checksums" : ChecksumNamespace);
        }

        if (mode == "altered")
        {
            await File.WriteAllTextAsync(Path.Combine(archive, "release-notes.md"), "Original");
        }
        else if (mode == "bom")
        {
            byte[] bytes = await File.ReadAllBytesAsync(sums);
            await File.WriteAllBytesAsync(sums, [0xef, 0xbb, 0xbf, .. bytes]);
        }

        using BufferedCommandOutput output = new();
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store));
        string[] options = required ? ["--require-signature"] : [];
        int exit = await app.RunAsync(["--repo", root, "--config", config, "verify-checksums",
            "--directory", archive, "--version", "0.1.0", "--tag", "v0.1.0", "--commit", Commit,
            "--allowed-signers", signers, .. options]);

        if (expected.StartsWith("signer=", StringComparison.Ordinal))
        {
            await Assert.That(exit).IsEqualTo(ExitCodes.Success);
            await Assert.That(output.OutText).Contains(expected);
        }
        else
        {
            await Assert.That(exit).IsEqualTo(ExitCodes.Rejected);
            await Assert.That(output.ErrorText).Contains(expected);
            await Assert.That(output.OutText).DoesNotContain("verified_checksums:");
        }
    }

    [Test]
    public async Task Synchronize_ProjectsTheSignedSnapshotEvenIfTheArchiveIsReplaced()
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string root = steward.RootDirectory;
        string signers = await steward.WriteAllowedSignersAsync("allowed-signers", ChecksumNamespace);
        string archive = Path.Combine(root, "docs/internal/releases/0.1.0");
        string sums = await SealAsync(archive, "signed");
        string signedDigest = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(sums)));
        await steward.SignBlobAsync(sums, ChecksumNamespace);
        string replacement = Path.Combine(root, "replacement");
        await SealAsync(replacement, "not countersigned");
        ReplaceAfterVerification runner = new(archive, replacement);
        PublicChangelogSynchronizer sync = new(Config, new ReleaseArtifactSealer(Config), new SshBlobSignatureVerifier(runner));

        var result = await sync.SynchronizeAsync(root, allowedSignersOverridePath: signers);
        await Assert.That(runner.Replaced).IsTrue();
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(result.Value!.ManifestPath)).Contains(signedDigest);
        var fresh = await sync.SynchronizeAsync(root, allowedSignersOverridePath: signers, checkOnly: true);
        await Assert.That(fresh.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChecksumSignatureInvalid);
    }

    private static async Task<string> SealAsync(string destination, string notes)
    {
        string stage = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(destination)!, "stage-" + Path.GetFileName(destination))).FullName;
        await File.WriteAllTextAsync(Path.Combine(stage, "release-notes.md"), notes);
        await File.WriteAllTextAsync(Path.Combine(stage, "release-context.v1.json"), "{}");
        await File.WriteAllTextAsync(Path.Combine(stage, "release-rendering-context.v1.json"), "[]");
        await File.WriteAllTextAsync(Path.Combine(stage, "contract-diff.v1.json"), "{}");
        var result = await new ReleaseArtifactSealer(Config).SealAsync(
            stage, SemVerVersion.Parse("0.1.0").Value, new GitOid(Commit), outputDirectory: destination);
        await Assert.That(result.IsSuccess).IsTrue();
        return result.Value!.Sha256SumsPath;
    }

    private sealed class ReplaceAfterVerification(string archive, string replacement) : IProcessRunner
    {
        public bool Replaced { get; private set; }

        public async Task<OperationResult<ProcessExecutionResult>> RunAsync(
            ProcessExecutionRequest request, CancellationToken cancellationToken = default)
        {
            var result = await new ProcessRunner().RunAsync(request, cancellationToken);
            if (!Replaced && request.Arguments.Contains("verify") && result.Value?.ExitCode == 0)
            {
                foreach (string file in Directory.GetFiles(replacement))
                {
                    File.Copy(file, Path.Combine(archive, Path.GetFileName(file)), overwrite: true);
                }

                Replaced = true;
            }

            return result;
        }
    }
}
