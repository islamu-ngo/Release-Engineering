using System.Text.Json;
using Release.Cli.Commands;
using Release.Cli.Tests.Fixtures;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed class PublicProjectionTests
{
    private const string Marker = "DO-NOT-PUBLISH";
    private static readonly string[] Outputs =
        ["contract-diff.v1.json", "release-context.v1.json", "release-rendering-context.v1.json", "release-notes.md"];

    [Test]
    [Arguments("release", "category")]
    [Arguments("release", "disposition")]
    [Arguments("release", "detail")]
    [Arguments("release", "reference")]
    [Arguments("fragment", "category")]
    [Arguments("fragment", "disposition")]
    [Arguments("fragment", "detail")]
    [Arguments("fragment", "reference")]
    [Arguments("fragment", "group")]
    [Arguments("fragment", "title")]
    [Arguments("fragment", "summary")]
    [Arguments("repository", "displayName")]
    [Arguments("commit", "subject")]
    [Arguments("template", "body")]
    public async Task Prepare_RejectsRestrictedTextWithoutEchoOrWrites(string source, string field)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        await ArrangeReleaseAsync(fixture, source, field);
        string destination = Path.Combine(fixture.RootDirectory, "output");
        var result = await PrepareAsync(fixture.RootDirectory, destination);
        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Error).Contains("[release_embargo_violation]");
        await Assert.That(result.Error).DoesNotContain(Marker);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(Path.Exists(destination)).IsFalse();

        Directory.CreateDirectory(destination);
        foreach (string name in Outputs)
        {
            await File.WriteAllTextAsync(Path.Combine(destination, name), $"previous {name}");
        }

        var retry = await PrepareAsync(fixture.RootDirectory, destination);
        await Assert.That(retry.Exit).IsEqualTo(2);
        await Assert.That(retry.Error).DoesNotContain(Marker);
        await Assert.That(retry.Output).IsEqualTo(string.Empty);
        foreach (string name in Outputs)
        {
            byte[] actual = await File.ReadAllBytesAsync(Path.Combine(destination, name));
            await Assert.That(actual.SequenceEqual(System.Text.Encoding.UTF8.GetBytes($"previous {name}"))).IsTrue();
        }
    }

    [Test]
    public async Task Prepare_UsesBothImpactSourcesOnceAndOmitsContributorIdentity()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        await ArrangeReleaseAsync(fixture, source: "", field: "");
        string destination = Path.Combine(fixture.RootDirectory, "output");
        var result = await PrepareAsync(fixture.RootDirectory, destination);
        await Assert.That(result.Error).IsEqualTo(string.Empty);
        await Assert.That(result.Exit).IsEqualTo(0);
        foreach (string name in Outputs)
        {
            string content = await File.ReadAllTextAsync(Path.Combine(destination, name));
            await Assert.That(content).DoesNotContain("private@example.invalid");
            await Assert.That(content).DoesNotContain("Synthetic Contributor");
        }

        using JsonDocument rendering = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(destination, "release-rendering-context.v1.json")));
        JsonElement impacts = rendering.RootElement[0].GetProperty("extra").GetProperty("impactEntries");
        await Assert.That(impacts.GetArrayLength()).IsEqualTo(2);
        await Assert.That(impacts[0].GetProperty("detail").GetString()).IsEqualTo("Renew settings");
        await Assert.That(impacts[1].GetProperty("detail").GetString()).IsEqualTo("Upgrade clients");
        string notes = await File.ReadAllTextAsync(Path.Combine(destination, "release-notes.md"));
        await Assert.That(notes.Split("Renew settings").Length).IsEqualTo(2);
        await Assert.That(notes.Split("Upgrade clients").Length).IsEqualTo(2);
    }

    [Test]
    public async Task Project_UsesBoundGuidanceAfterSourceEntriesAreReplaced()
    {
        var policy = PolicyTestFixtures.CreateStandardPolicy();
        var evaluator = new CommitPolicyEvaluator(policy, PolicyTestFixtures.CreateCliScopeRegistry());
        var commit = evaluator.EvaluateMessage("fix(cli): restore defaults\n\nChange-Id: CHG-2026-0001");
        CommitEvaluation[] commits = [commit.Value!];
        ChangeFragment[] fragments =
        [
            new(1, ChangeId.Parse("CHG-2026-0001").Value, "fix", "cli", "Changes", "Restore settings", "Restart workers", false, []),
        ];
        var manifest = ReleaseManifestInput.Create(SemVerVersion.Parse("0.1.0").Value, new DateOnly(2026, 12, 15),
            null, new GitOid("1111111111111111111111111111111111111111"), "Release", [], fragments).Value!;
        var context = new ReleaseContextEvaluator(PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"), policy).Evaluate(
                ReleaseBaseline.Resolve(manifest, null).Value!, commits, []);
        var publication = PublicationProjector.Bind(policy, manifest, commits);
        await Assert.That(publication.IsSuccess).IsTrue();

        fragments[0] = fragments[0] with { Title = "Replacement title" };
        commits[0] = commits[0] with { Subject = "replacement subject" };
        var projection = publication.Value!.Project(context.Value!, contractDiff: null, images: [], packages: []);

        await Assert.That(projection.IsSuccess).IsTrue();
        var published = projection.Value!.Commits.Single();
        await Assert.That(published.Title).IsEqualTo("Restore settings");
        await Assert.That(published.Message).IsEqualTo("restore defaults");
    }

    [Test]
    public async Task Prepare_BindsGuidanceByChangeIdAndKeepsOnlyRangeIdsForPrivateCommits()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        await ArrangeReleaseAsync(fixture, source: "", field: "");
        string repo = fixture.RootDirectory;
        string first = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        async Task<string> CommitAsync(string message)
        {
            await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", message);
            return await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        }

        string omitted = await CommitAsync("chore(build): private queue owner@example.invalid");
        string merge = await CommitAsync("Merge private branch");
        string plain = await CommitAsync("fix(cli): clarify defaults");
        // Git returns 0002 before 0001, opposite the fragment filename order.
        string second = await CommitAsync("fix(cli): adjust retries\n\nChange-Id: CHG-2026-0002");
        await File.WriteAllTextAsync(Path.Combine(repo, "inputs", "changes", "CHG-2026-0002.yaml"), """
            schemaVersion: 1
            id: CHG-2026-0002
            type: fix
            scope: cli
            group: Reliability
            title: Retry guidance
            summary: Review retry limits
            backport: true
            """);

        string destination = Path.Combine(repo, "output");
        var result = await PrepareAsync(repo, destination);
        await Assert.That(result.Error).IsEqualTo(string.Empty);
        await Assert.That(result.Exit).IsEqualTo(0);
        foreach (string name in Outputs)
        {
            string content = await File.ReadAllTextAsync(Path.Combine(destination, name));
            await Assert.That(content).DoesNotContain("private queue");
            await Assert.That(content).DoesNotContain("owner@example.invalid");
            await Assert.That(content).DoesNotContain("private branch");
        }

        using JsonDocument rendering = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(destination, "release-rendering-context.v1.json")));
        JsonElement release = rendering.RootElement[0];
        var commits = release.GetProperty("commits").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        await Assert.That(commits.Count).IsEqualTo(3);
        JsonElement original = commits[first].GetProperty("extra");
        await Assert.That(original.GetProperty("displayId").GetString()).IsEqualTo("CHG-2026-0001");
        await Assert.That(original.GetProperty("title").GetString()).IsEqualTo("Improve guidance");
        await Assert.That(original.GetProperty("summary").GetString()).IsEqualTo("Updated examples");
        await Assert.That(commits[second].GetProperty("group").GetString()).IsEqualTo("Reliability");
        JsonElement backport = commits[second].GetProperty("extra");
        await Assert.That(backport.GetProperty("displayId").GetString()).IsEqualTo("CHG-2026-0002");
        await Assert.That(backport.GetProperty("title").GetString()).IsEqualTo("Retry guidance");
        await Assert.That(backport.GetProperty("summary").GetString()).IsEqualTo("Review retry limits");
        await Assert.That(backport.GetProperty("backport").GetBoolean()).IsTrue();
        await Assert.That(commits[plain].GetProperty("extra").GetProperty("displayId").GetString()).IsEqualTo(plain[..12]);

        string notes = await File.ReadAllTextAsync(Path.Combine(destination, "release-notes.md"));
        await Assert.That(notes).Contains($"clarify defaults (`{plain[..12]}`)");
        await Assert.That(notes).Contains("Improve guidance (`CHG-2026-0001`)");
        await Assert.That(notes).Contains("### Reliability");
        await Assert.That(notes).Contains("Retry guidance (backport) (`CHG-2026-0002`)");
        await Assert.That(notes.Split("Review retry limits").Length).IsEqualTo(2);
        string[] ids = [second[..12], plain[..12], merge[..12], omitted[..12], first[..12]];
        var range = release.GetProperty("extra").GetProperty("rangeDisplayIds").EnumerateArray();
        await Assert.That(range.Select(id => id.GetString()).SequenceEqual(ids)).IsTrue();
        foreach (string id in ids)
        {
            await Assert.That(notes).Contains($"- `{id}`");
        }
    }

    private static async Task ArrangeReleaseAsync(EphemeralSshTrustFixture fixture, string source, string field)
    {
        string Value(string location, string key, string clean) => source == location && field == key ? Marker : clean;
        string repo = fixture.RootDirectory;
        string root = await fixture.RunGitAsync(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        string release = Directory.CreateDirectory(Path.Combine(repo, "eng", "release")).FullName;
        Directory.CreateDirectory(Path.Combine(release, "policy"));
        foreach (string name in new[] { "policy/release-policy.yaml", "policy/scope-registry.yaml", "toolchain.lock.json" })
        {
            File.Copy(Path.Combine(root, "eng", "release", name), Path.Combine(release, name));
        }

        string config = await File.ReadAllTextAsync(Path.Combine(root, "eng", "release", "release.config.yaml"));
        if (source == "template")
        {
            config = config.Replace("cliffConfigPath: null", "cliffConfigPath: custom.toml", StringComparison.Ordinal);
            await File.WriteAllTextAsync(Path.Combine(repo, "custom.toml"),
                $"[changelog]\nbody = \"{Marker}\"\n[remote]\noffline = true\n");
        }

        await File.WriteAllTextAsync(Path.Combine(release, "release.config.yaml"),
            config.Replace("ISLAMU Release Engineering", Value("repository", "displayName", "Sample"), StringComparison.Ordinal));
        await fixture.RunGitAsync(repo, "init", "--quiet");
        await fixture.RunGitAsync(repo, "config", "user.name", "Sample");
        await fixture.RunGitAsync(repo, "config", "user.email", "author@example.invalid");
        await fixture.RunGitAsync(repo, "config", "commit.gpgSign", "false");
        await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", "chore(build): initialize");
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", $"fix(cli): {Value("commit", "subject", "update guidance")}",
            "-m", "Change-Id: CHG-2026-0001\nCo-authored-by: Synthetic Contributor <private@example.invalid>");
        string input = Directory.CreateDirectory(Path.Combine(repo, "inputs")).FullName;
        await File.WriteAllTextAsync(Path.Combine(input, "release.yaml"), $"""
            schemaVersion: 1
            version: 0.1.0
            releaseDate: 2026-12-15
            previousPublishedTag: null
            baseCommitOid: {baseline}
            impacts:
              - category: {Value("release", "category", "configuration")}
                disposition: {Value("release", "disposition", "required")}
                detail: {Value("release", "detail", "Renew settings")}
                reference: {Value("release", "reference", "installation")}
            """);
        string changes = Directory.CreateDirectory(Path.Combine(input, "changes")).FullName;
        await File.WriteAllTextAsync(Path.Combine(changes, "CHG-2026-0001.yaml"), $"""
            schemaVersion: 1
            id: CHG-2026-0001
            type: fix
            scope: cli
            group: {Value("fragment", "group", "Bug Fixes")}
            title: {Value("fragment", "title", "Improve guidance")}
            summary: {Value("fragment", "summary", "Updated examples")}
            impacts:
              - category: {Value("fragment", "category", "openapi")}
                disposition: {Value("fragment", "disposition", "required")}
                detail: {Value("fragment", "detail", "Upgrade clients")}
                reference: {Value("fragment", "reference", "reference")}
            """);
    }

    private static async Task<(int Exit, string Output, string Error)> PrepareAsync(string repo, string destination)
    {
        using BufferedCommandOutput output = new();
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store));
        int exit = await app.RunAsync(["--repo", repo, "prepare", "--version", "0.1.0",
            "--release-dir", Path.Combine(repo, "inputs"), "--output-dir", destination]);
        return (exit, output.OutText, output.ErrorText);
    }
}
