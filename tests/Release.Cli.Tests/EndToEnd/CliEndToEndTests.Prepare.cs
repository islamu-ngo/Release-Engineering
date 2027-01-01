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
    [Arguments(false, null)]
    [Arguments(false, "")]
    [Arguments(false, "   ")]
    [Arguments(true, "prepared")]
    [Arguments(true, "")]
    [Arguments(true, "   ")]
    public async Task Prepare_RejectsInvalidDestinationBeforeRepositoryDiscovery(bool dryRun, string? directory)
    {
        DirectoryInfo outside = Directory.CreateTempSubdirectory("prepare-");
        try
        {
            List<string> args = ["--repo", outside.FullName, "prepare", "--version", "0.1.0"];
            if (dryRun)
            {
                args.Add("--dry-run");
            }

            if (directory is not null)
            {
                args.AddRange(["--output-dir", directory]);
            }

            using BufferedCommandOutput console = new();
            int exit = await CreateApp(console).RunAsync([.. args]);

            await Assert.That(exit).IsEqualTo(ExitCodes.Usage);
            await Assert.That(console.ErrorText).Contains("[config_path_invalid]");
            await Assert.That(console.OutText).IsEqualTo(string.Empty);
            await Assert.That(outside.GetFileSystemInfos()).IsEmpty();
        }
        finally
        {
            outside.Delete(recursive: true);
        }
    }

    [Test]
    [Arguments("template", null, "cliff_config_unreadable")]
    [Arguments("package", null, "manifest_unreadable")]
    [Arguments("image", null, "manifest_unreadable")]
    [Arguments("package", "", "manifest_unreadable")]
    [Arguments("image", "", "manifest_unreadable")]
    [Arguments("package", "  ", "manifest_unreadable")]
    [Arguments("image", "  ", "manifest_unreadable")]
    public async Task Prepare_UnavailableExplicitInputsDoNotFallBack(string source, string? pathOverride, string diagnostic)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        await steward.RunGitAsync(repo, "commit", "-S", "--allow-empty", "-m", "fix(cli): handle missing inputs");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            "schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: v0.1.0\n");
        string output = Path.Combine(steward.RootDirectory, "prepared");
        List<string> args = ["--repo", repo, "prepare", "--release-dir", repo, "--version", "0.1.1", "--output-dir", output];
        if (source == "template")
        {
            string path = Path.Combine(repo, "eng/release/release.config.yaml");
            string config = await File.ReadAllTextAsync(path);
            await File.WriteAllTextAsync(path, config.Replace("policy:\n", "policy:\n  cliffConfigPath: missing.toml\n", StringComparison.Ordinal));
        }
        else
        {
            args.AddRange([$"--{source}-manifest", pathOverride ?? Path.Combine(repo, "missing.json")]);
        }

        using BufferedCommandOutput console = new();
        int exit = await CreateApp(console).RunAsync([.. args]);
        await Assert.That(exit).IsEqualTo(ExitCodes.NotConfigured);
        await Assert.That(console.ErrorText).Contains($"[{diagnostic}]");
        await Assert.That(Directory.Exists(output)).IsFalse();
    }

    [Test]
    public async Task Prepare_RequiresFreshOutputUnlessPreviewing()
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        await steward.RunGitAsync(repo, "commit", "-S", "--allow-empty", "-m", "fix(cli): handle missing inputs");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            "schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: v0.1.0\n");
        string[] args = ["--repo", repo, "prepare", "--release-dir", repo, "--version", "0.1.1"];
        using BufferedCommandOutput missing = new();
        await Assert.That(await CreateApp(missing).RunAsync(args)).IsEqualTo(ExitCodes.Usage);
        await Assert.That(missing.OutText).IsEqualTo(string.Empty);
        using BufferedCommandOutput preview = new();
        await Assert.That(await CreateApp(preview).RunAsync([.. args, "--dry-run"])).IsEqualTo(ExitCodes.Success);
        await Assert.That(preview.OutText).Contains("baseline=tag-anchored dry_run=True");
        await Assert.That(preview.OutText).DoesNotContain("output_dir=");
        string existing = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "prepared")).FullName;
        using BufferedCommandOutput collision = new();
        int exit = await CreateApp(collision).RunAsync([.. args, "--output-dir", existing]);
        await Assert.That(exit).IsEqualTo(ExitCodes.Rejected);
        await Assert.That(collision.ErrorText).Contains("output_exists_no_clobber");
        await Assert.That(collision.OutText).IsEqualTo(string.Empty);
        await Assert.That(Directory.GetFileSystemEntries(existing).Length).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(repo, "release-notes.md"))).IsFalse();
    }

    [Test]
    [Arguments("1.1.1", false, "release_semver_bump_mismatch", false)]
    [Arguments("2.0.0", false, "release_required_impact_missing", false)]
    [Arguments("2.0.0", true, null, false)]
    [Arguments("1.1.1", false, "release_semver_bump_mismatch", true)]
    [Arguments("2.0.0", false, "release_required_impact_missing", true)]
    [Arguments("2.0.0", true, null, true)]
    public async Task Prepare_NarrowingAloneRequiresMajorAndGuidance(string version, bool guidance, string? error, bool requiredProperty)
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        string config = Path.Combine(repo, "eng/release/release.config.yaml");
        string original = await File.ReadAllTextAsync(config);
        await File.WriteAllTextAsync(config, original.Replace("differs: []",
            "differs:\n    - kind: json-schemas\n      paths: [input.json]", StringComparison.Ordinal));
        await File.AppendAllTextAsync(Path.Combine(repo, "eng/release/policy/release-policy.yaml"),
            "\nrequiredBreakingImpacts:\n  - migration\n");
        string schema = Path.Combine(repo, "input.json");
        await File.WriteAllTextAsync(schema, requiredProperty
            ? """{"type":"object","required":["mode"]}"""
            : """{"type":"string"}""");
        await steward.RunGitAsync(repo, "add", ".");
        await steward.RunGitAsync(repo, "commit", "-S", "-m", "chore(build): record baseline");
        await steward.RunGitAsync(repo, "tag", "-s", "v1.1.0", "-m", "Baseline");
        string baseline = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        await File.WriteAllTextAsync(schema, requiredProperty
            ? """{"type":"object","required":["mode"],"properties":{"mode":{"enum":["prod"]}}}"""
            : """{"type":"string","enum":["prod"]}""");
        await steward.RunGitAsync(repo, "commit", "-S", "-am", "fix(cli): use production mode");
        string head = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        string impacts = guidance
            ? "impacts:\n  - category: migration\n    disposition: required\n    detail: Switch to prod\n    reference: guide\n"
            : "";
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            $"schemaVersion: 1\nversion: {version}\nreleaseDate: 2026-12-15\npreviousPublishedTag: v1.1.0\n{impacts}");
        string output = Path.Combine(steward.RootDirectory, "prepared");
        using BufferedCommandOutput console = new();
        int exit = await CreateApp(console).RunAsync(["--repo", repo, "prepare", "--version", version,
            "--release-dir", repo, "--output-dir", output]);
        if (error is not null)
        {
            await Assert.That(console.ErrorText).Contains($"[{error}]");
            await Assert.That(exit).IsEqualTo(2);
            await Assert.That(Directory.Exists(output)).IsFalse();
            return;
        }

        await Assert.That(console.ErrorText).IsEqualTo(string.Empty);
        await Assert.That(exit).IsEqualTo(0);
        using JsonDocument diff = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "contract-diff.v1.json")));
        using JsonDocument context = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "release-context.v1.json")));
        await Assert.That(diff.RootElement.GetProperty("baseCommitOid").GetString()).IsEqualTo(baseline);
        await Assert.That(diff.RootElement.GetProperty("headCommitOid").GetString()).IsEqualTo(head);
        var changes = diff.RootElement.GetProperty("changes").EnumerateArray().ToArray();
        await Assert.That(changes.Length).IsEqualTo(requiredProperty ? 2 : 1);
        var change = changes[0];
        await Assert.That(change.GetProperty("severity").GetString()).IsEqualTo("breaking");
        await Assert.That(change.GetProperty("kind").GetString()).IsEqualTo("schema-enum-narrowed");
        await Assert.That(change.GetProperty("target").GetString()).IsEqualTo(requiredProperty ? "input.json#$.mode" : "input.json#$");
        if (requiredProperty)
        {
            await Assert.That(changes[1].GetProperty("kind").GetString()).IsEqualTo("schema-property-added");
            await Assert.That(changes[1].GetProperty("severity").GetString()).IsEqualTo("info");
        }

        await Assert.That(context.RootElement.GetProperty("hasBreakingChanges").GetBoolean()).IsTrue();
        await Assert.That(context.RootElement.GetProperty("breakingCommitCount").GetInt32()).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(output, "release-notes.md"))).Contains("Switch to prod");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Prepare_PreservesDistinctSchemaTargetsOrRejectsAnIdenticalUnsupportedBlob(bool unsupported)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        string config = Path.Combine(repo, "eng/release/release.config.yaml");
        string original = await File.ReadAllTextAsync(config);
        await File.WriteAllTextAsync(config, original.Replace("differs: []",
            "differs:\n    - kind: json-schemas\n      root: schemas", StringComparison.Ordinal));
        string schema = Path.Combine(Directory.CreateDirectory(Path.Combine(repo, "schemas")).FullName, "input.json");
        const string baseline = """{"properties":{"a.b":{"type":"integer"},"a":{"properties":{"b":{"type":"integer"}}}}}""";
        await File.WriteAllTextAsync(schema, unsupported
            ? """{"properties":{"mode":{"pattern":"private-schema-value"}}}"""
            : baseline);
        await steward.RunGitAsync(repo, "add", ".");
        await steward.RunGitAsync(repo, "commit", "-S", "-m", "chore(build): record baseline");
        await steward.RunGitAsync(repo, "tag", "-s", "v1.1.0", "-m", "Baseline");
        if (!unsupported)
        {
            await File.WriteAllTextAsync(schema, baseline.Replace("integer", "number", StringComparison.Ordinal));
        }

        await steward.RunGitAsync(repo, "commit", "-S", "--allow-empty", "-am", "fix(cli): handle numeric inputs");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            "schemaVersion: 1\nversion: 1.1.1\nreleaseDate: 2026-12-15\npreviousPublishedTag: v1.1.0\n");
        string output = Path.Combine(steward.RootDirectory, "prepared");
        using BufferedCommandOutput console = new();
        int exit = await CreateApp(console).RunAsync(["--repo", repo, "prepare", "--version", "1.1.1",
            "--release-dir", repo, "--output-dir", output]);

        if (unsupported)
        {
            await Assert.That(exit).IsEqualTo(ExitCodes.Rejected);
            await Assert.That(console.ErrorText).Contains("[contract_diff_failed]");
            await Assert.That(console.ErrorText + console.OutText).DoesNotContain("private-schema-value");
            await Assert.That(Directory.Exists(output)).IsFalse();
            return;
        }

        await Assert.That(exit).IsEqualTo(ExitCodes.Success);
        using var diff = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "contract-diff.v1.json")));
        using var rendering = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "release-rendering-context.v1.json")));
        foreach (var projection in new[] { diff.RootElement, rendering.RootElement[0].GetProperty("extra").GetProperty("contractDiff") })
        {
            var coverage = projection.GetProperty("coverage").EnumerateArray().Single(row => row.GetProperty("family").GetString() == "json-schemas");
            await Assert.That(coverage.GetProperty("state").GetString()).IsEqualTo("compared");
            await Assert.That(coverage.GetProperty("targetCount").GetInt32()).IsEqualTo(1);
            var changes = projection.GetProperty("changes").EnumerateArray().ToArray();
            await Assert.That(changes.Length).IsEqualTo(2);
            foreach (var change in changes)
            {
                await Assert.That(change.GetProperty("kind").GetString()).IsEqualTo("schema-type-widened");
                await Assert.That(change.GetProperty("severity").GetString()).IsEqualTo("info");
            }

            var targets = changes.Select(change => change.GetProperty("target").GetString()).ToArray();
            await Assert.That(targets).Contains("schemas/input.json#$.a.b");
            await Assert.That(targets).Contains("""schemas/input.json#$["a.b"]""");
        }
    }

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
        string output = Path.Combine(steward.RootDirectory, "prepared");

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
    [Arguments("0.1.1", "v0.1.0-private-marker", "git_tag_target_mismatch")]
    public async Task Prepare_RejectsConflictingIdentityBeforeWriting(string version, string previous, string diagnostic)
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync();
        string repo = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, repo);
        string earlier = await steward.RunGitAsync(repo, "rev-parse", "HEAD~1");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            $"schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: {previous}\nbaseCommitOid: {earlier}\n");
        string output = Path.Combine(steward.RootDirectory, "prepared");
        using BufferedCommandOutput console = new();

        int exit = await CreateApp(console).RunAsync(
            ["--repo", repo, "prepare", "--release-dir", repo, "--version", version, "--output-dir", output]);

        await Assert.That(exit).IsEqualTo(ExitCodes.Rejected);
        await Assert.That(console.ErrorText).Contains($"[{diagnostic}]");
        await Assert.That(console.ErrorText).DoesNotContain(previous);
        await Assert.That(console.ErrorText).DoesNotContain(earlier);
        await Assert.That(console.ErrorText).DoesNotContain(version);
        await Assert.That(console.OutText).IsEqualTo(string.Empty);
        await Assert.That(Directory.Exists(output)).IsFalse();
    }
}
