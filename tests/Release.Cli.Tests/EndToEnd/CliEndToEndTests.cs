using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Release.Cli.Commands;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed partial class CliEndToEndTests
{
    [Test]
    public async Task RunAsync_WhenUnknownOptionPassed_ReturnsUsageExitCode64Async()
    {
        using BufferedCommandOutput output = new();
        CliApplication app = CreateApp(output);

        int exitCode = await app.RunAsync(["preflight-commit", "--bogus-flag"]);

        await Assert.That(exitCode).IsEqualTo(ExitCodes.Usage);
        await Assert.That(output.ErrorText).Contains("--bogus-flag");
    }

    [Test]
    public async Task RunAsync_WhenVersionOrHelpRequested_ExitsZeroAndListsAllTwelveSubcommandsAsync()
    {
        using BufferedCommandOutput versionOut = new();
        CliApplication versionApp = CreateApp(versionOut);
        int versionCode = await versionApp.RunAsync(["--version"]);

        using BufferedCommandOutput helpOut = new();
        CliApplication helpApp = CreateApp(helpOut);
        int helpCode = await helpApp.RunAsync(["--help"]);

        await Assert.That(versionCode).IsEqualTo(ExitCodes.Success);
        await Assert.That(versionOut.OutText.Trim().Length).IsGreaterThan(0);

        await Assert.That(helpCode).IsEqualTo(ExitCodes.Success);
        string[] expectedCommands =
        [
            "preflight-commit",
            "preflight-range",
            "create-change",
            "ensure-tools",
            "verify-tools",
            "verify-release-tag",
            "diff-contracts",
            "build-package-manifest",
            "prepare",
            "seal-artifacts",
            "verify-checksums",
            "sync-public-changelog",
        ];

        foreach (string cmd in expectedCommands)
        {
            await Assert.That(helpOut.OutText).Contains(cmd);
        }
    }

    [Test]
    public async Task RunAsync_FullOfflineReleasePipelineEndToEnd_SucceedsWithSignedTagPreparedNotesAndSealedChecksumsAsync()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync("steward@openislamu.invalid");
        const string privateMarker = "private-signed-ledger";
        string repoRoot = Path.Combine(steward.RootDirectory, $"{privateMarker} = repo");
        Directory.CreateDirectory(repoRoot);

        await InitializeSyntheticRepoAsync(steward, repoRoot, createFragment: true);

        string baseCommit = await steward.RunGitAsync(repoRoot, "rev-parse", "HEAD~1");
        string headCommit = await steward.RunGitAsync(repoRoot, "rev-parse", "HEAD");

        // 1. preflight-commit & preflight-range
        string msgFile = Path.Combine(steward.RootDirectory, "COMMIT_EDITMSG");
        await File.WriteAllTextAsync(msgFile, "feat(cli): add deterministic release sealing\n");
        await AssertCommandOkAsync(["--repo", repoRoot, "preflight-commit", msgFile], "preflight_commit_ok");
        await AssertCommandOkAsync(["--repo", repoRoot, "preflight-range", "--target", baseCommit, "--head", headCommit], "preflight_range_ok");

        // 3. verify-tools offline
        await AssertCommandOkAsync(["--repo", repoRoot, "verify-tools", "--tools", "git-cliff,oasdiff"], "verified_tool: git-cliff");

        // 4. verify-release-tag
        await AssertCommandOkAsync(
            ["--repo", repoRoot, "verify-release-tag", "--tag", "v0.1.0", "--event-sha", headCommit],
            $"verified_release_tag: v0.1.0 target={headCommit}");

        // 5. diff-contracts --initial-release
        string stageDir = Path.Combine(steward.RootDirectory, "stage");
        Directory.CreateDirectory(stageDir);
        string diffOut = Path.Combine(steward.RootDirectory, "contract-diff.v1.json");
        await AssertCommandOkAsync(
            ["--repo", repoRoot, "diff-contracts", "--head", headCommit, "--initial-release", "--output", diffOut],
            "contract_diff_ok: baseline=initial-release");

        // 6. build-package-manifest
        await File.WriteAllTextAsync(Path.Combine(stageDir, "ISLAMU.Sample.0.1.0.nupkg"), "nupkg-bytes");
        string pkgManifestOut = Path.Combine(stageDir, "release-packages.v1.json");
        await AssertCommandOkAsync(
            ["--repo", repoRoot, "build-package-manifest", "--directory", stageDir, "--version", "0.1.0", "--commit", headCommit, "--output", pkgManifestOut],
            "package_manifest_ok: packages=1");

        string prepared = Path.Combine(steward.RootDirectory, "prepared");
        string releaseMetaDir = Path.Combine(repoRoot, "eng/release/inputs/0.1.0");
        Directory.CreateDirectory(releaseMetaDir);
        await File.WriteAllTextAsync(
            Path.Combine(releaseMetaDir, "release.yaml"),
            $"schemaVersion: 1\nversion: 0.1.0\nreleaseDate: 2026-12-14\npreviousPublishedTag: null\nbaseCommitOid: {baseCommit}\n");
        await File.WriteAllTextAsync(Path.Combine(releaseMetaDir, "summary.md"), "First verified release of Sample CLI.\n");

        await AssertCommandOkAsync(
            [
                "--repo", repoRoot, "prepare",
                "--version", "0.1.0",
                "--package-manifest", pkgManifestOut,
                "--output-dir", prepared,
            ],
            "prepare_ok: version=0.1.0 baseline=initial-release dry_run=False");
        await Assert.That(Directory.GetFiles(prepared).Length).IsEqualTo(4);
        await Assert.That(Directory.GetFiles(stageDir).Length).IsEqualTo(2);
        string preparedNotes = await File.ReadAllTextAsync(Path.Combine(prepared, "release-notes.md"));
        await Assert.That(preparedNotes).Contains("Initial CLI");
        await Assert.That(preparedNotes).Contains("Ship initial CLI.");

        // 8. seal-artifacts -> separate archive directory
        string sealedDir = Path.Combine(repoRoot, "docs", "internal", "releases", "0.1.0");
        await AssertCommandOkAsync(
            [
                "--repo", repoRoot, "seal-artifacts",
                "--directory", stageDir,
                "--prepared-dir", prepared,
                "--version", "0.1.0",
                "--tag", "v0.1.0",
                "--commit", headCommit,
                "--output-dir", sealedDir,
            ],
            "sealed_ok:");

        // 9. Offline countersign SHA256SUMS + verify-checksums --require-signature
        await steward.SignBlobAsync(Path.Combine(sealedDir, "SHA256SUMS"), "islamu.sample-e2e.release-checksums");
        await AssertCommandOkAsync(
            [
                "--repo", repoRoot, "verify-checksums",
                "--directory", sealedDir,
                "--version", "0.1.0",
                "--tag", "v0.1.0",
                "--commit", headCommit,
                "--require-signature",
            ],
            "verified_checksums: version=0.1.0");

        // 10. Compare both receipts with the exact bytes captured between update and check.
        string changelog = Path.Combine(repoRoot, "docs", "public", "changelog");
        string manifest = Path.Combine(changelog, "publication-manifest.v1.json");
        string page = Path.Combine(changelog, "README.md");
        using BufferedCommandOutput updated = new();
        int updateExit = await CreateApp(updated).RunAsync(["--repo", repoRoot, "sync-public-changelog", "--json"]);
        await Assert.That(updateExit).IsEqualTo(ExitCodes.Success);
        byte[] manifestBytes = await File.ReadAllBytesAsync(manifest);
        string pageText = await File.ReadAllTextAsync(page);
        string digest = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
        await AssertReceiptAsync(updated, check: false);

        using BufferedCommandOutput checkedOutput = new();
        int checkExit = await CreateApp(checkedOutput).RunAsync(["--repo", repoRoot, "sync-public-changelog", "--json", "--check"]);
        await Assert.That(checkExit).IsEqualTo(ExitCodes.Success);
        await AssertReceiptAsync(checkedOutput, check: true);

        byte[] checkedBytes = await File.ReadAllBytesAsync(manifest);
        string checkedPage = await File.ReadAllTextAsync(page);
        bool unchanged = manifestBytes.AsSpan().SequenceEqual(checkedBytes) && checkedPage == pageText;
        bool publishedPrivatePath = pageText.Contains(privateMarker, StringComparison.Ordinal)
            || Encoding.UTF8.GetString(manifestBytes).Contains(privateMarker, StringComparison.Ordinal);
        await Assert.That(unchanged).IsTrue();
        await Assert.That(publishedPrivatePath).IsFalse();

        async Task AssertReceiptAsync(BufferedCommandOutput output, bool check)
        {
            await Assert.That(output.ErrorText.Length).IsEqualTo(0);
            using var document = JsonDocument.Parse(output.OutText);
            JsonElement receipt = document.RootElement;
            bool exactPath = receipt.GetProperty("manifestPath").GetString() == manifest;
            bool exactDigest = receipt.GetProperty("manifestSha256").GetString() == digest;
            await Assert.That(exactPath).IsTrue();
            await Assert.That(exactDigest).IsTrue();
            await Assert.That(receipt.GetProperty("checked").GetBoolean()).IsEqualTo(check);
            await Assert.That(receipt.GetProperty("releaseCount").GetInt32()).IsEqualTo(1);
        }
    }

    internal static async Task InitializeSyntheticRepoAsync(EphemeralSshTrustFixture steward, string repoRoot, bool createFragment = false)
    {
        await steward.RunGitAsync(repoRoot, "init", "-q");
        await steward.RunGitAsync(repoRoot, "config", "user.name", "ISLAMU Steward");
        await steward.RunGitAsync(repoRoot, "config", "user.email", "steward@openislamu.invalid");
        await steward.RunGitAsync(repoRoot, "config", "gpg.format", "ssh");
        await steward.RunGitAsync(repoRoot, "config", "user.signingkey", steward.PrivateKeyPath);

        Directory.CreateDirectory(Path.Combine(repoRoot, "eng", "release", "policy"));
        Directory.CreateDirectory(Path.Combine(repoRoot, "eng", "release", "trust"));
        Directory.CreateDirectory(Path.Combine(repoRoot, "docs", "public", "changelog"));

        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "eng", "release", "trust", "allowed-signers"),
            $"{steward.Principal} namespaces=\"git,islamu.sample-e2e.release-checksums\" {steward.PublicKeyLine}\n");

        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "eng", "release", "release.config.yaml"),
            """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample-e2e
              displayName: Sample E2E CLI
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample-e2e/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample-e2e.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images: []
              packages:
                - id: nuget-tool
                  surface: nuget
                  rid: any
                  format: nupkg
                  sbom: none
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """);

        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "eng", "release", "policy", "release-policy.yaml"),
            """
            schemaVersion: 1
            maximumCommitMessageBytes: 8192
            releaseVisibleTypes:
              - feat
              - fix
              - perf
              - revert
              - docs
            internalTypes:
              - test
              - refactor
              - style
              - build
              - ci
              - chore
            requiredBreakingSignals:
              bang: true
              footer: BREAKING CHANGE
            skipTrailer: Changelog
            skipValue: skip
            skipReasonTrailer: Changelog-Reason
            """);

        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "eng", "release", "policy", "scope-registry.yaml"),
            """
            schemaVersion: 1
            publicScopes:
              - cli
            engineeringScopes:
              - build
              - ci
            """);

        await File.WriteAllTextAsync(
            Path.Combine(repoRoot, "docs", "public", "changelog", "README.md"),
            "# Public Changelog\n\n<!-- BEGIN GENERATED RELEASES -->\n<!-- END GENERATED RELEASES -->\n");

        await steward.RunGitAsync(repoRoot, "add", ".");
        await steward.RunGitAsync(repoRoot, "commit", "-S", "-q", "-m", "chore(build): initialize repository");

        await File.WriteAllTextAsync(Path.Combine(repoRoot, "README.md"), "# Sample E2E\n");
        await steward.RunGitAsync(repoRoot, "add", "README.md");
        string message = "feat(cli): add offline release verification";
        if (createFragment)
        {
            await AssertCommandOkAsync(
                ["--repo", repoRoot, "create-change", "--version", "0.1.0", "--type", "feat", "--scope", "cli",
                    "--title", "Initial CLI", "--summary", "Ship initial CLI."],
                "created_change: CHG-");
            string directory = Path.Combine(repoRoot, "eng/release/inputs/0.1.0/changes");
            string fragment = Directory.GetFiles(directory, "CHG-*.yaml").Single();
            await steward.RunGitAsync(repoRoot, "add", fragment);
            message += $"\n\nChange-Id: {Path.GetFileNameWithoutExtension(fragment)}";
        }

        await steward.RunGitAsync(repoRoot, "commit", "-S", "-q", "-m", message);
        await steward.RunGitAsync(repoRoot, "tag", "-s", "v0.1.0", "-m", "Release v0.1.0");
    }

    private static async Task AssertCommandOkAsync(string[] args, string expectedStdoutSubstring)
    {
        using BufferedCommandOutput output = new();
        CliApplication app = CreateApp(output);
        int exitCode = await app.RunAsync(args);

        await Assert.That(exitCode).IsEqualTo(ExitCodes.Success);
        await Assert.That(output.OutText).Contains(expectedStdoutSubstring);
    }

    private static CliApplication CreateApp(BufferedCommandOutput output)
    {
        ToolchainStore store = new();
        return new CliApplication(output, new ProcessRunner(), store, new ToolchainDownloader(store));
    }
}
