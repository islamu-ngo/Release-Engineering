using System.Text.Json;
using Release.Cli.Commands;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed class ComparisonCoverageTests
{
    [Test]
    public async Task Diff_ProductionCompositionResolvesAllFiveKindsWithoutABaseline()
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        const string differs = """

                - { kind: oasdiff, paths: [docs/api.json] }
                - { kind: configuration }
                - { kind: ef-migrations, root: db }
                - { kind: json-schemas, paths: [docs/schema.json] }
                - { kind: definition-store, root: store }
            """;
        var (repo, _, _) = await InitializeAsync(fixture, differs);
        Directory.CreateDirectory(Path.Combine(repo, "db"));
        Directory.CreateDirectory(Path.Combine(repo, "store/catalog"));
        await File.WriteAllTextAsync(Path.Combine(repo, "docs/api.json"), "{}");
        await File.WriteAllTextAsync(Path.Combine(repo, "docs/schema.json"), "{}");
        await File.WriteAllTextAsync(Path.Combine(repo, "db/20261215000000_Init.cs"), "class Init {}");
        await File.WriteAllTextAsync(Path.Combine(repo, "store/catalog/item.json"), "{}");
        await fixture.RunGitAsync(repo, "add", "docs", "db", "store");
        await fixture.RunGitAsync(repo, "commit", "-m", "feat(cli): add contract inputs");
        string head = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        string output = Path.Combine(repo, "contracts.json");

        var result = await InvokeAsync(repo, ["diff-contracts", "--initial-release", "--head", head, "--output", output]);

        await Assert.That(result.Exit).IsEqualTo(0);
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(output));
        var rows = document.RootElement.GetProperty("coverage").EnumerateArray()
            .ToDictionary(row => row.GetProperty("family").GetString()!);
        await Assert.That(rows.Count).IsEqualTo(5);
        foreach (string family in new[] { "configuration", "openapi", "migrations", "json-schemas", "definition-store" })
        {
            await Assert.That(rows[family].GetProperty("state").GetString()).IsEqualTo("no-baseline");
            await Assert.That(rows[family].GetProperty("targetCount").GetInt32()).IsEqualTo(0);
        }

        await Assert.That(document.RootElement.GetProperty("changes").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    [Arguments("privateGuidance")]
    [Arguments("export PRIVATE_KEY=privateReplacement")]
    public async Task Diff_IdenticalInvalidConfigurationRefusesWithoutDisclosingOrWritingEvidence(string activeLine)
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, _, _) = await InitializeAsync(fixture, "\n    - kind: configuration");
        await File.WriteAllTextAsync(Path.Combine(repo, ".env.example"), $"PRIVATE_KEY=privateDefault\n# guidance\n{activeLine}\n");
        await fixture.RunGitAsync(repo, "commit", "-am", "fix(cli): edit configuration example");
        string head = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        string destination = Path.Combine(repo, "comparison.json");

        var result = await InvokeAsync(repo, ["diff-contracts", "--base", head, "--head", head, "--output", destination]);

        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(result.Error).Contains("[contract_diff_failed]");
        await Assert.That(result.Error).Contains("line 3");
        await Assert.That(result.Error.ToLowerInvariant()).DoesNotContain("private");
        await Assert.That(File.Exists(destination)).IsFalse();
    }

    [Test]
    public async Task Diff_ConfigurationWarningKeepsLiteralValuesOutOfConsoleAndDocument()
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, _, _) = await InitializeAsync(fixture, "\n    - kind: configuration");
        string path = Path.Combine(repo, ".env.example");
        await File.WriteAllTextAsync(path, "KEY=value=privateBefore#privateTail\n");
        await fixture.RunGitAsync(repo, "commit", "-am", "fix(cli): set configuration default");
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        await File.WriteAllTextAsync(path, "KEY=value=privateAfter#privateTail\n");
        await fixture.RunGitAsync(repo, "commit", "-am", "fix(cli): change configuration default");
        string head = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        string destination = Path.Combine(repo, "comparison.json");

        var result = await InvokeAsync(repo, ["diff-contracts", "--base", baseline, "--head", head, "--output", destination]);

        await Assert.That(result.Exit).IsEqualTo(0);
        string json = await File.ReadAllTextAsync(destination);
        using var document = JsonDocument.Parse(json);
        var change = document.RootElement.GetProperty("changes").EnumerateArray().Single();
        await Assert.That(change.GetProperty("target").GetString()).IsEqualTo("KEY");
        await Assert.That(change.GetProperty("severity").GetString()).IsEqualTo("warning");
        string published = result.Output + result.Error + json;
        await Assert.That(published).DoesNotContain("privateBefore");
        await Assert.That(published).DoesNotContain("privateAfter");
        await Assert.That(published).DoesNotContain("privateTail");
    }

    [Test]
    [Arguments("paths: [db, db/Migrations]")]
    [Arguments("paths: [db/Migrations, db]")]
    [Arguments("root: db")]
    public async Task Diff_OneRealMigrationHasOneFindingAndOneComparedPath(string selector)
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, _, baseline) = await InitializeAsync(fixture, $"\n    - kind: ef-migrations\n      {selector}");
        const string migration = "db/Migrations/20261215000000_Index.cs";
        Directory.CreateDirectory(Path.Combine(repo, "db/Migrations"));
        await File.WriteAllTextAsync(Path.Combine(repo, migration), "class Index {}\n");
        await fixture.RunGitAsync(repo, "add", migration);
        await fixture.RunGitAsync(repo, "commit", "-m", "fix(cli): index the selected table");
        string head = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        string destination = Path.Combine(repo, "migrations.json");
        var result = await InvokeAsync(repo, ["diff-contracts", "--base", baseline, "--head", head, "--output", destination]);
        await Assert.That(result.Exit).IsEqualTo(0);
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(destination));
        var row = document.RootElement.GetProperty("coverage").EnumerateArray().Single(
            item => item.GetProperty("family").GetString() == "migrations");
        await Assert.That(row.GetProperty("state").GetString()).IsEqualTo("compared");
        await Assert.That(row.GetProperty("targetCount").GetInt32()).IsEqualTo(1);
        var changes = document.RootElement.GetProperty("changes");
        await Assert.That(changes.GetArrayLength()).IsEqualTo(1);
        await Assert.That(changes[0].GetProperty("kind").GetString()).IsEqualTo("migration-added");
        await Assert.That(changes[0].GetProperty("path").GetString()).IsEqualTo(migration);
        await Assert.That(changes[0].GetProperty("target").GetString()).IsEqualTo("20261215000000_Index");
    }

    [Test]
    public async Task Diff_IdenticalSelectedFileReportsOneComparedTargetAndNoFindings()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, _, head) = await InitializeAsync(fixture, "\n    - kind: configuration");
        string destination = Path.Combine(repo, "identical.json");
        var result = await InvokeAsync(repo, ["diff-contracts", "--base", head, "--head", head, "--output", destination]);
        await Assert.That(result.Exit).IsEqualTo(0);
        await Assert.That(result.Output).Contains("configuration=compared:1");
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(destination));
        await AssertCoverageAsync(document.RootElement, "compared", 1);
        await Assert.That(document.RootElement.GetProperty("changes").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Diff_SeparatesExplicitOidsFromAnInitialInvocationWithoutBase(bool initial)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, baseline, head) = await InitializeAsync(fixture, "\n    - kind: configuration");
        string destination = Path.Combine(repo, "comparison.json");
        string[] range = initial ? ["--initial-release"] : ["--base", baseline];
        var result = await InvokeAsync(repo, ["diff-contracts", .. range, "--head", head, "--output", destination]);
        await Assert.That(result.Exit).IsEqualTo(0);
        string origin = initial ? "initial-release" : "explicit-oids";
        await Assert.That(result.Output).Contains($"baseline={origin}");
        await Assert.That(result.Output).Contains($"head={head}");
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(destination));
        JsonElement diff = document.RootElement;
        await Assert.That(diff.GetProperty("baselineStatus").GetString()).IsEqualTo(origin);
        await Assert.That(diff.GetProperty("headCommitOid").GetString()).IsEqualTo(head);
        await Assert.That(diff.TryGetProperty("baseCommitOid", out _)).IsEqualTo(!initial);
        await Assert.That(diff.GetProperty("changes").GetArrayLength()).IsEqualTo(initial ? 0 : 1);
        await AssertCoverageAsync(diff, initial ? "no-baseline" : "compared", initial ? 0 : 1);
    }

    [Test]
    [Arguments("initial-release", true)]
    [Arguments("tag-anchored", true)]
    [Arguments("initial-release", false)]
    public async Task Prepare_ProjectsExactRangeAndCoverageAcrossAllSurfaces(string origin, bool enabled)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, baseline, first) = await InitializeAsync(fixture, enabled ? "\n    - kind: configuration" : " []");
        const string previous = "v1.0.9+published";
        await fixture.RunGitAsync(repo, "tag", "v1.0.9", first);
        await fixture.RunGitAsync(repo, "tag", "-a", previous, baseline, "-m", "Published baseline");
        await File.AppendAllTextAsync(Path.Combine(repo, ".env.example"), "SECOND=2\n");
        await fixture.RunGitAsync(repo, "commit", "-am", "fix(cli): extend settings");
        string head = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        await File.AppendAllTextAsync(Path.Combine(repo, ".env.example"), "UNCOMMITTED=3\n");
        bool initial = origin == "initial-release";
        string range = initial ? $"baseCommitOid: {baseline}" : $"previousPublishedTag: {previous}";
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            $"schemaVersion: 1\nversion: 1.1.1+linux\nreleaseDate: 2026-12-15\n{range}\n");
        string output = Path.Combine(fixture.RootDirectory, "prepared");
        var result = await InvokeAsync(repo, ["prepare", "--release-dir", repo, "--version", "1.1.1+linux", "--output-dir", output]);
        await Assert.That(result.Exit).IsEqualTo(0);
        using JsonDocument diff = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, "contract-diff.v1.json")));
        using JsonDocument context = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, "release-rendering-context.v1.json")));
        using JsonDocument release = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, "release-context.v1.json")));
        var entry = context.RootElement.EnumerateArray().Single();
        var extra = entry.GetProperty("extra");
        await Assert.That(entry.GetProperty("version").GetString()).IsEqualTo("v1.1.1+linux");
        await Assert.That(extra.GetProperty("previousPublishedTag").GetString()).IsEqualTo(initial ? "initial release" : previous);
        var commits = entry.GetProperty("commits").EnumerateArray().Select(commit => commit.GetProperty("id").GetString());
        await Assert.That(commits.SequenceEqual([head, first])).IsTrue();
        var document = release.RootElement;
        await Assert.That(document.GetProperty("baseCommitOid").GetString()).IsEqualTo(baseline);
        await Assert.That(document.GetProperty("baselineStatus").GetString()).IsEqualTo(origin);
        await Assert.That(document.TryGetProperty("previousPublishedTag", out var tag)).IsEqualTo(!initial);
        if (!initial)
        {
            await Assert.That(tag.GetString()).IsEqualTo(previous);
        }

        foreach (var surface in new[] { document, extra })
        {
            var ids = surface.GetProperty("rangeDisplayIds").EnumerateArray().Select(id => id.GetString());
            await Assert.That(ids.SequenceEqual([head[..12], first[..12]])).IsTrue();
        }

        string notes = await File.ReadAllTextAsync(Path.Combine(output, "release-notes.md"));
        string state = enabled ? "compared" : "disabled";
        foreach (var projection in new[] { diff.RootElement, extra.GetProperty("contractDiff") })
        {
            await Assert.That(projection.GetProperty("baselineStatus").GetString()).IsEqualTo(origin);
            await Assert.That(projection.GetProperty("baseCommitOid").GetString()).IsEqualTo(baseline);
            await Assert.That(projection.GetProperty("headCommitOid").GetString()).IsEqualTo(head);
            await AssertCoverageAsync(projection, state, enabled ? 1 : 0);
            var changes = projection.GetProperty("changes");
            await Assert.That(changes.GetArrayLength()).IsEqualTo(enabled ? 2 : 0);
            if (enabled)
            {
                var targets = changes.EnumerateArray().Select(change => (
                    change.GetProperty("path").GetString(), change.GetProperty("target").GetString()));
                await Assert.That(targets.SequenceEqual([(".env.example", "KEY"), (".env.example", "SECOND")])).IsTrue();
            }
        }

        string[] markers = [$"configuration={state}:{(enabled ? 1 : 0)}", "definition-store=disabled:0",
            "json-schemas=disabled:0", "migrations=disabled:0", "openapi=disabled:0"];
        await Assert.That(result.Output).Contains(string.Join(' ', markers));
        int previousPosition = -1;
        foreach (string marker in markers)
        {
            int position = notes.IndexOf(marker, StringComparison.Ordinal);
            await Assert.That(position).IsGreaterThan(previousPosition);
            previousPosition = position;
        }

        foreach (string marker in new[] { baseline, head, origin })
        {
            await Assert.That(result.Output).Contains(marker);
            await Assert.That(notes).Contains(marker);
        }

        await Assert.That(notes).DoesNotContain("No OpenAPI or JSON Schema contract changes");
    }

    [Test]
    [Arguments("1.1.1+linux", "git_tag_target_mismatch")]
    [Arguments("1.1.1+mac", "release_version_mismatch")]
    public async Task Prepare_RejectsConflictingTagTargetOrBuildIdentity(string requested, string diagnostic)
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        var (repo, baseline, head) = await InitializeAsync(fixture, " []");
        string declared = requested == "1.1.1+linux" ? head : baseline;
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            $"schemaVersion: 1\nversion: 1.1.1+linux\nreleaseDate: 2026-12-15\npreviousPublishedTag: v1.1.0\nbaseCommitOid: {declared}\n");
        string output = Path.Combine(fixture.RootDirectory, "prepared");

        var result = await InvokeAsync(repo, ["prepare", "--release-dir", repo, "--version", requested, "--output-dir", output]);

        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Error).Contains($"[{diagnostic}]");
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(Path.Exists(output)).IsFalse();
    }

    private static async Task AssertCoverageAsync(JsonElement document, string state, int count)
    {
        var coverage = document.GetProperty("coverage");
        string[] families = ["configuration", "definition-store", "json-schemas", "migrations", "openapi"];
        await Assert.That(coverage.GetArrayLength()).IsEqualTo(5);
        for (int index = 0; index < families.Length; index++)
        {
            var row = coverage[index];
            await Assert.That(row.GetProperty("family").GetString()).IsEqualTo(families[index]);
            await Assert.That(row.GetProperty("state").GetString()).IsEqualTo(index == 0 ? state : "disabled");
            await Assert.That(row.GetProperty("targetCount").GetInt32()).IsEqualTo(index == 0 ? count : 0);
        }
    }

    [Test]
    [Arguments("absent", "contract_target_missing")]
    [Arguments("empty-root", "contract_target_missing")]
    [Arguments("unknown-base", "contract_diff_failed")]
    [Arguments("unknown-head", "contract_diff_failed")]
    [Arguments("wrong-type", "contract_diff_failed")]
    public async Task Diff_RejectsUnusableInputsWithoutEvidence(string scenario, string diagnostic)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string config = scenario switch
        {
            "absent" => "\n    - kind: configuration\n      paths: [missing.env]",
            "empty-root" => "\n    - kind: json-schemas\n      root: docs",
            "wrong-type" => "\n    - kind: configuration\n      paths: [docs]",
            _ => " []",
        };
        var (repo, baseline, head) = await InitializeAsync(fixture, config);
        string output = Path.Combine(repo, "evidence.json");
        string unknown = new('f', 40);
        var result = await InvokeAsync(repo, ["diff-contracts", "--base", scenario == "unknown-base" ? unknown : baseline,
            "--head", scenario == "unknown-head" ? unknown : head, "--output", output]);
        await Assert.That(result.Error).Contains($"[{diagnostic}]");
        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(File.Exists(output)).IsFalse();
    }

    internal static async Task<(string Repo, string Baseline, string Head)> InitializeAsync(
        EphemeralSshTrustFixture fixture, string differs)
    {
        string source = await fixture.RunGitAsync(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        string repo = Directory.CreateDirectory(Path.Combine(fixture.RootDirectory, "repo")).FullName;
        Directory.CreateDirectory(Path.Combine(repo, "eng/release/policy"));
        foreach (string name in new[] { "policy/release-policy.yaml", "policy/scope-registry.yaml", "toolchain.lock.json" })
        {
            File.Copy(Path.Combine(source, "eng/release", name), Path.Combine(repo, "eng/release", name));
        }

        string config = await File.ReadAllTextAsync(Path.Combine(source, "eng/release/release.config.yaml"));
        await File.WriteAllTextAsync(Path.Combine(repo, "eng/release/release.config.yaml"),
            config.Replace("differs: []", $"differs:{differs}", StringComparison.Ordinal));
        await fixture.RunGitAsync(repo, "init", "--quiet");
        await fixture.RunGitAsync(repo, "config", "user.name", "Sample");
        await fixture.RunGitAsync(repo, "config", "user.email", "sample@example.invalid");
        await fixture.RunGitAsync(repo, "config", "commit.gpgSign", "false");
        Directory.CreateDirectory(Path.Combine(repo, "docs"));
        await File.WriteAllTextAsync(Path.Combine(repo, "docs/readme.md"), "No schemas");
        await File.WriteAllTextAsync(Path.Combine(repo, ".env.example"), "PORT=8080\n");
        await fixture.RunGitAsync(repo, "add", ".");
        await fixture.RunGitAsync(repo, "commit", "-m", "chore(build): baseline");
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        await fixture.RunGitAsync(repo, "tag", "v1.1.0");
        await File.WriteAllTextAsync(Path.Combine(repo, ".env.example"), "PORT=8080\nKEY=value\n");
        await fixture.RunGitAsync(repo, "commit", "-am", "fix(cli): settings");
        return (repo, baseline, await fixture.RunGitAsync(repo, "rev-parse", "HEAD"));
    }

    internal static async Task<(int Exit, string Output, string Error)> InvokeAsync(string repo, string[] arguments)
    {
        using BufferedCommandOutput output = new();
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store));
        int exit = await app.RunAsync(["--repo", repo, .. arguments]);
        return (exit, output.OutText, output.ErrorText);
    }
}
