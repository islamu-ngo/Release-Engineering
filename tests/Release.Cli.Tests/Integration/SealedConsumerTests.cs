using System.Security.Cryptography;
using System.Text.Json;
using Release.Cli.Commands;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed class SealedConsumerTests
{
    private const string Commit = "9d1588801234567890abcdef1234567890abcdef";
    private const string ChecksumNamespace = "islamu.sample.release-checksums";
    private static readonly ReleaseConfig Config = PolicyTestFixtures.CreateSampleReleaseConfig(
        slug: "islamu-ngo/sample", displayName: "Sample", checksumNamespace: ChecksumNamespace);

    [Test]
    [Arguments("unsigned", "signer=unsigned", "checksum_signature_missing")]
    [Arguments("invalid", "checksum_signature_invalid", "checksum_signature_invalid")]
    [Arguments("foreign", "checksum_signature_invalid", "checksum_signature_invalid")]
    [Arguments("altered", "artifact_digest_mismatch", "artifact_digest_mismatch")]
    [Arguments("bom", "artifact_digest_mismatch", "artifact_digest_mismatch")]
    [Arguments("missing-lf", "artifact_digest_mismatch", "artifact_digest_mismatch")]
    [Arguments("reordered", "artifact_digest_mismatch", "artifact_digest_mismatch")]
    [Arguments("signed", "signer=steward@openislamu.invalid", "signer=steward@openislamu.invalid")]
    public async Task OnlyVerifiedSignaturesAuthorizeLedgerPublication(string mode, string optional, string required)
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
        string archive = Path.Combine(root, "docs/internal/releases/0.1.0");
        string sums = await SealAsync(archive, "original");
        if (mode == "missing-lf")
        {
            string content = await File.ReadAllTextAsync(sums);
            await File.WriteAllTextAsync(sums, content.TrimEnd('\n'));
        }
        else if (mode == "reordered")
        {
            string[] lines = await File.ReadAllLinesAsync(sums);
            (lines[0], lines[1]) = (lines[1], lines[0]);
            await File.WriteAllTextAsync(sums, string.Join('\n', lines) + "\n");
        }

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

        ToolchainStore store = new();
        foreach (var (options, expected) in new[] { (Array.Empty<string>(), optional), (new[] { "--require-signature" }, required) })
        {
            using BufferedCommandOutput output = new();
            CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store));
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

        using BufferedCommandOutput ledger = new();
        CliApplication publisher = new(ledger, new ProcessRunner(), store, new ToolchainDownloader(store));
        int published = await publisher.RunAsync(["--repo", root, "--config", config, "sync-public-changelog",
            "--allowed-signers", signers]);
        string page = Path.Combine(root, "docs/public/changelog/README.md");
        string manifest = Path.Combine(root, "docs/public/changelog/publication-manifest.v1.json");
        if (mode == "signed")
        {
            await Assert.That(published).IsEqualTo(ExitCodes.Success);
            await Assert.That(ledger.OutText).Contains("releases=1");
            await Assert.That(ledger.OutText).DoesNotContain(steward.Principal);
            await Assert.That(await File.ReadAllTextAsync(page)).DoesNotContain(steward.Principal);
            await Assert.That(await File.ReadAllTextAsync(manifest)).DoesNotContain(steward.Principal);
        }
        else
        {
            await Assert.That(published).IsEqualTo(ExitCodes.Rejected);
            await Assert.That(ledger.ErrorText).Contains(required);
            await Assert.That(File.Exists(page)).IsFalse();
            await Assert.That(File.Exists(manifest)).IsFalse();
        }
    }

    [Test]
    [Arguments("retired.md", "artifact_missing")]
    [Arguments("release-Notes.md", "artifact_digest_mismatch")]
    [Arguments("SHA256SUMS.sigstore.json", "artifact_digest_mismatch")]
    public async Task Read_RejectsConflictingOwnersBeforeCheckingMissingContent(string claim, string expected)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string archive = Path.Combine(steward.RootDirectory, "archive");
        string sums = await SealAsync(archive, "original");
        const string manifestName = "release-artifact-manifest.v1.json";
        string path = Path.Combine(archive, manifestName);
        var schema = ReleaseJsonContext.Default.ReleaseArtifactManifestDocument;
        var manifest = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(path), schema)
            ?? throw new InvalidDataException("Missing sealed manifest.");
        var notes = manifest.Artifacts.Single(entry => entry.FileName == "release-notes.md");
        var amended = manifest with { Artifacts = [.. manifest.Artifacts, notes with { FileName = claim }] };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(amended, schema);
        await File.WriteAllBytesAsync(path, bytes);

        // Keep the manifest digest and checksum count valid so neither can mask a missed collision.
        string[] lines = await File.ReadAllLinesAsync(sums);
        int index = Array.FindIndex(lines, line => line.EndsWith("  " + manifestName, StringComparison.Ordinal));
        lines[index] = $"{Convert.ToHexStringLower(SHA256.HashData(bytes))}  {manifestName}";
        var entries = lines.Append($"{notes.Sha256}  {claim}").OrderBy(line => line[66..], StringComparer.Ordinal);
        await File.WriteAllTextAsync(sums, string.Join('\n', entries) + "\n");
        File.Delete(Path.Combine(archive, "contract-diff.v1.json"));

        var result = await new ReleaseWorkspace().ReadAsync(Config, archive, SemVerVersion.Parse("0.1.0").Value,
            new GitOid(Commit), CancellationToken.None);
        await Assert.That(result.DiagnosticCode).IsEqualTo(expected);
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
        ReleaseWorkspace workspace = new();
        RepositoryFiles files = new();
        SyncLedger sync = new(workspace, new VerifyRelease(workspace, new SshBlobSignatureVerifier(runner), files), new PublicChangelogSynchronizer());

        var result = await sync.SynchronizeAsync(Config, root, allowedSignersOverridePath: signers);
        await Assert.That(runner.Replaced).IsTrue();
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(result.Value!.ManifestPath)).Contains(signedDigest);
        var fresh = await sync.SynchronizeAsync(Config, root, allowedSignersOverridePath: signers, checkOnly: true);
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
            if (!Replaced && request.Arguments.Contains("verify") && result.IsSuccess && result.Value!.ExitCode == 0)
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
