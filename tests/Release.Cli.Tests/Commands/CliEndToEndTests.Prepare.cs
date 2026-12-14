using System.Text.Json;
using Release.Cli.Commands;
using Release.Cli.Tests.Infrastructure;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Commands;

public sealed partial class CliEndToEndTests
{
    [Test]
    public async Task Prepare_UsesPreviousTagForBothDiffAndNotes()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        string baseline = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        await steward.RunGitAsync(repo, "commit", "-S", "--allow-empty", "-m", "fix(cli): handle missing inputs");
        string head = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            "schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: v0.1.0\n");
        string output = Path.Combine(repo, "prepared");

        await AssertCommandOkAsync(
            ["--repo", repo, "prepare", "--release-dir", repo, "--version", "0.1.1", "--output-dir", output],
            "baseline=tag-anchored");

        using JsonDocument diff = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "contract-diff.v1.json")));
        using JsonDocument context = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "release-context.v1.json")));
        await Assert.That(diff.RootElement.GetProperty("baseCommitOid").GetString()).IsEqualTo(baseline);
        await Assert.That(diff.RootElement.GetProperty("headCommitOid").GetString()).IsEqualTo(head);
        await Assert.That(context.RootElement.GetProperty("baseCommitOid").GetString()).IsEqualTo(baseline);
        await Assert.That(context.RootElement.GetProperty("publicCommitCount").GetInt32()).IsEqualTo(1);
    }

    [Test]
    [Arguments("0.2.0", "null", "release_version_mismatch")]
    [Arguments("0.1.1", "v0.1.0", "git_tag_target_mismatch")]
    public async Task Prepare_RejectsConflictingIdentityBeforeWriting(string version, string previous, string diagnostic)
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        string earlier = await steward.RunGitAsync(repo, "rev-parse", "HEAD~1");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            $"schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: {previous}\nbaseCommitOid: {earlier}\n");
        string output = Path.Combine(repo, "prepared");
        using BufferedCommandOutput console = new();

        int exit = await CreateApp(console).RunAsync(
            ["--repo", repo, "prepare", "--release-dir", repo, "--version", version, "--output-dir", output]);

        await Assert.That(exit).IsEqualTo(ExitCodes.Rejected);
        await Assert.That(console.ErrorText).Contains($"[{diagnostic}]");
        await Assert.That(Directory.Exists(output)).IsFalse();
    }
}
