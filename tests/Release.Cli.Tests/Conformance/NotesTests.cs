using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;
using TUnit.Core;

namespace Release.Cli.Tests.Conformance;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class NotesTests
{
    [Test]
    public async Task DiscardedPreview_LeavesNoTemporaryOutputOrCheckoutChanges()
    {
        using ActionWorkspace work = new();
        using var signer = await EphemeralSshTrustFixture.CreateAsync();
        FixtureRepository repo = new(work, "Notes");
        await repo.InitializeAsync(signer);
        await repo.TagAsync(FixtureRepository.First, "feat(cli): add local verification", signer);
        string scratch = Directory.CreateDirectory(Path.Combine(work.Path, "scratch")).FullName;
        work.Env["TMPDIR"] = scratch;

        var result = await work.RunAsync(repo.Cli, ["prepare", "--version", repo.Version, "--dry-run"], repo.Root);

        await Assert.That(result.StandardOut).Contains("baseline=initial-release dry_run=True");
        await Assert.That(result.StandardOut).DoesNotContain("output_dir=");
        await Assert.That(result.StandardOut + result.StandardError).DoesNotContain(scratch);
        await Assert.That(Directory.GetFileSystemEntries(scratch)).IsEmpty();
        await Assert.That(await repo.GitAsync("status", "--porcelain", "--ignored")).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task EngineeringAndSkippedChanges_PreviewOnlyTheBreakingChangeButRetainTheRange()
    {
        using ActionWorkspace work = new();
        using var signer = await EphemeralSshTrustFixture.CreateAsync();
        FixtureRepository repo = new(work, "Notes");
        await repo.InitializeAsync(signer);
        string baseline = await repo.GitAsync("rev-parse", "HEAD");
        string input = Directory.CreateDirectory(Path.Combine(repo.Root, "eng/release/inputs/0.1.0")).FullName;
        var yaml = await File.ReadAllTextAsync(Path.Combine(repo.Data, "../initial.yaml"));
        await File.WriteAllTextAsync(Path.Combine(input, "release.yaml"), yaml.Replace("{base}", baseline, StringComparison.Ordinal));
        File.Copy(Path.Combine(repo.Data, "inputs/0.1.0/summary.md"), Path.Combine(input, "summary.md"));
        await repo.GitAsync("add", ".");
        List<string> ids = [];
        foreach (var (message, visibility) in new[]
        {
            ("fix(ci): repair cache", "Omitted"),
            ("fix(ci)!: remove legacy runner\n\nBREAKING CHANGE: Switch to the new runner.", "Breaking"),
            ("fix(cli): correct example\n\nChangelog: skip\nChangelog-Reason: Duplicate of earlier guidance", "Omitted"),
        })
        {
            string file = Path.Combine(work.Path, "message");
            await File.WriteAllTextAsync(file, message);
            var result = await work.RunAsync(repo.Cli, ["preflight-commit", file], repo.Root);
            await Assert.That(result.StandardOut).Contains($"visibility={visibility}");
            await repo.GitAsync("commit", "--allow-empty", "-F", file);
            ids.Insert(0, await repo.GitAsync("rev-parse", "HEAD"));
        }

        string preview = Path.Combine(work.Path, "preview");
        var retained = await work.RunAsync(repo.Cli, ["prepare", "--version", "0.1.0", "--output-dir", preview], repo.Root);
        await Assert.That(retained.StandardOut).Contains($"output_dir={preview}");
        await Assert.That(string.Join('\n', Directory.GetFileSystemEntries(preview).Select(Path.GetFileName).Order(StringComparer.Ordinal)))
            .IsEqualTo("contract-diff.v1.json\nrelease-context.v1.json\nrelease-notes.md\nrelease-rendering-context.v1.json");
        var context = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(preview, "release-context.v1.json")))!;
        await Assert.That((int)context["publicCommitCount"]!).IsEqualTo(0);
        await Assert.That((int)context["breakingCommitCount"]!).IsEqualTo(1);
        await Assert.That((int)context["omittedCommitCount"]!).IsEqualTo(2);
        string rendered = await File.ReadAllTextAsync(Path.Combine(preview, "release-rendering-context.v1.json"));
        var change = JsonNode.Parse(rendered)![0]!["commits"]!.AsArray().Single()!;
        await Assert.That((string?)change["id"]).IsEqualTo(ids[1]);
        await Assert.That((string?)change["group"]).IsEqualTo("Breaking Changes");
        await Assert.That((bool)change["breaking"]!).IsTrue();
        string notes = await File.ReadAllTextAsync(Path.Combine(preview, "release-notes.md"));
        await Assert.That(notes).Contains("remove legacy runner");
        await Assert.That((string?)change["extra"]!["breakingDescription"]).IsEqualTo("Switch to the new runner.");
        await Assert.That(notes.Split("Switch to the new runner.").Length).IsEqualTo(3);
        await Assert.That(notes).Contains(string.Join('\n', ids.Select(id => $"- `{id[..12]}`")));
        foreach (string omitted in new[] { "repair cache", "correct example", "Duplicate of earlier guidance" })
        {
            await Assert.That(rendered + notes).DoesNotContain(omitted);
        }
    }

    [Test]
    public async Task CountersignedNotes_SurviveStagingAndRejectTamperingOutsideTheRepository()
    {
        using ActionWorkspace work = new();
        using var signer = await EphemeralSshTrustFixture.CreateAsync();
        FixtureRepository repo = new(work, "Notes");
        await repo.InitializeAsync(signer);
        await repo.TagAsync(FixtureRepository.First, "feat(cli): add local verification", signer);
        Directory.CreateDirectory(repo.Stage);
        string prepared = Path.Combine(repo.Output, "prepared");
        string seal = Path.Combine(repo.Output, "sealed");
        await work.RunAsync(repo.Cli, ["prepare", "--version", repo.Version, "--output-dir", prepared], repo.Root);
        await work.RunAsync(repo.Cli, ["seal-artifacts", "--directory", repo.Stage, "--prepared-dir", prepared,
            .. repo.Identity, "--output-dir", seal], repo.Root);
        await new ArchiveReplay(work, repo).VerifyAsync(seal, signer);
    }
}
