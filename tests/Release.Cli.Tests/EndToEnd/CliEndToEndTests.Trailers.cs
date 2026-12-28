using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed partial class CliEndToEndTests
{
    [Test]
    [Arguments("Changelog: skip\nChangelog-Reason: internal", null)]
    [Arguments("Changelog: skip\nChangelog: include", "commit_skip_reason_missing")]
    [Arguments("Changelog: include\nChangelog: include", "commit_trailer_duplicate")]
    [Arguments("Changelog-Reason: one\nChangelog-Reason: two", "commit_trailer_duplicate")]
    public async Task SingleRangeAndPrepare_ApplySameInstructions(string instructions, string? failure)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        await steward.RunGitAsync(repo, "commit", "-S", "--allow-empty", "-m", "fix(cli): visible companion");
        string baseline = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        string message = $"fix(cli): internal marker\n\n{instructions}";
        await steward.RunGitAsync(repo, "commit", "-S", "--allow-empty", "-m", message);
        string head = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        string path = Path.Combine(repo, "message.txt");
        await File.WriteAllTextAsync(path, message);
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            "schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: v0.1.0\n");
        string prepared = Path.Combine(steward.RootDirectory, "prepared");
        string[][] commands =
        [
            ["preflight-commit", path],
            ["preflight-range", "--target", baseline, "--head", head],
            ["prepare", "--release-dir", repo, "--version", "0.1.1", "--output-dir", prepared],
        ];
        foreach (var command in commands)
        {
            using BufferedCommandOutput output = new();
            int exit = await CreateApp(output).RunAsync(["--repo", repo, .. command]);
            await Assert.That((command[0], exit)).IsEqualTo((command[0], failure is null ? 0 : 2));
            if (failure is not null)
            {
                await Assert.That(output.ErrorText).Contains($"[{failure}]");
                await Assert.That(output.OutText).IsEmpty();
                await Assert.That(Directory.Exists(prepared)).IsFalse();
            }
        }

        if (failure is null)
        {
            string notes = await File.ReadAllTextAsync(Path.Combine(prepared, "release-notes.md"));
            await Assert.That(notes).Contains("visible companion");
            await Assert.That(notes).DoesNotContain("internal marker");
        }

        await Assert.That(await steward.RunGitAsync(repo, "rev-parse", "HEAD")).IsEqualTo(head);
    }
}
