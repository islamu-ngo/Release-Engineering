using Release.Cli.Commands;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed class ReleaseAuthoringTests
{
    [Test]
    [Arguments("cli", "Settings\n\nChange-Id: invalid", "Changes", "Read the guide", "change_fragment_invalid")]
    [Arguments("cli", "Settings", "Changes\u007Fheading", "Read the guide", "change_fragment_invalid")]
    [Arguments("build", "Settings", "Changes", "Read the guide", "change_fragment_invalid")]
    [Arguments("cli", "Settings", "Changes", "Contact private@example.invalid", "release_pii_email_detected")]
    public async Task CreateChange_RejectsInvalidDraftBeforeAllocating(
        string scope, string title, string group, string summary, string diagnostic)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        var result = await InvokeAsync(repo, ["create-change", "--version", "0.1.0", "--type", "fix",
            "--scope", scope, "--title", title, "--summary", summary, "--group", group]);
        await Assert.That(result.Error).Contains($"[{diagnostic}]");
        await Assert.That(result.Error).DoesNotContain("private@example.invalid");
        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(Directory.Exists(Path.Combine(repo, "eng/release/inputs"))).IsFalse();
    }

    [Test]
    [Arguments("releaseDate: private-marker", "release_date_invalid")]
    [Arguments("version: private-marker", "semver_invalid")]
    [Arguments("previousPublishedTag: vprivate-marker", "tag_invalid")]
    [Arguments("baseCommitOid: private-marker", "git_oid_invalid")]
    [Arguments("private-marker: 1", "config_unknown_key")]
    [Arguments("private-marker: 1\nprivate-marker: 2", "config_duplicate_key")]
    public async Task Prepare_RejectsMalformedManifestWithoutEchoingAuthoredText(string field, string diagnostic)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string input = Directory.CreateDirectory(Path.Combine(repo, "eng/release/inputs/0.1.0")).FullName;
        string version = field.StartsWith("version:", StringComparison.Ordinal) ? "" : "version: 0.1.0\n";
        string date = field.StartsWith("releaseDate:", StringComparison.Ordinal) ? "" : "releaseDate: 2026-12-15\n";
        await File.WriteAllTextAsync(Path.Combine(input, "release.yaml"), $"schemaVersion: 1\n{version}{date}{field}\n");

        var result = await InvokeAsync(repo, ["prepare", "--version", "0.1.0", "--dry-run"]);

        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Error).Contains($"[{diagnostic}]");
        await Assert.That(result.Error).DoesNotContain("private-marker");
        await Assert.That(result.Output).IsEqualTo(string.Empty);
    }

    [Test]
    [Arguments("null", "cli")]
    [Arguments("fix", "null")]
    public async Task CreateAndPrepare_PreservePolicyIdentifiersThatLookLikeYamlNull(string type, string scope)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        string policy = Path.Combine(repo, "eng/release/policy/release-policy.yaml");
        await File.WriteAllTextAsync(policy, (await File.ReadAllTextAsync(policy))
            .Replace("releaseVisibleTypes:", "releaseVisibleTypes:\n  - \"null\"", StringComparison.Ordinal));
        await File.WriteAllTextAsync(Path.Combine(repo, "eng/release/policy/scope-registry.yaml"),
            "schemaVersion: 1\npublicScopes: [cli, \"null\"]\nengineeringScopes: [build]\n");
        await WriteManifestAsync(repo, "0.1.0", baseline);
        var created = await InvokeAsync(repo, ["create-change", "--version", "0.1.0", "--type", type,
            "--scope", scope, "--title", "Settings revised", "--summary", "Use the migration guide"]);
        await Assert.That(created.Exit).IsEqualTo(0);
        await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", $"{type}({scope}): settings",
            "-m", "Change-Id: CHG-2026-0001");

        string destination = Path.Combine(repo, "prepared");
        var result = await InvokeAsync(repo, ["prepare", "--version", "0.1.0", "--output-dir", destination]);

        await Assert.That(result.Exit).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(destination, "release-notes.md")))
            .Contains("Use the migration guide");
    }

    [Test]
    public async Task CreateChange_PublishesReadableEscapedDraft()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        const string title = "Settings: \"quoted\"";
        const string group = "Updates #1";
        const string summary = "Read C:\\guide\nThen select \"apply\".";
        var created = await InvokeAsync(repo, ["create-change", "--version", "0.1.0", "--type", "fix",
            "--scope", "cli", "--title", title, "--summary", summary, "--group", group]);
        await Assert.That(created.Exit).IsEqualTo(0);
        const string name = "CHG-2026-0001.yaml";
        var draft = ChangeIdPolicy.ParseFragment(await File.ReadAllTextAsync(
            Path.Combine(repo, "eng/release/inputs/0.1.0/changes", name)), name);
        await Assert.That(draft.IsSuccess).IsTrue();
        await Assert.That(draft.Value!.Title).IsEqualTo(title);
        await Assert.That(draft.Value.Group).IsEqualTo(group);
        await Assert.That(draft.Value.Summary).IsEqualTo(summary);
        await Assert.That(draft.Value.Impacts).IsEmpty();
    }

    [Test]
    public async Task ExhaustedYear_RefusesWithoutClobberAndNextYearStartsAtOne()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string tree = Path.Combine(repo, "eng/release/inputs");
        string changes = Directory.CreateDirectory(Path.Combine(tree, "0.1.0/changes")).FullName;
        string last = Path.Combine(changes, "CHG-2026-9999.yaml");
        await File.WriteAllTextAsync(last, "previous author's bytes");
        var exhausted = await CreateAsync(repo, "0.2.0");
        await Assert.That(exhausted.Error).Contains("[commit_change_id_invalid]");
        await Assert.That(exhausted.Exit).IsEqualTo(2);
        await Assert.That(exhausted.Output).IsEqualTo(string.Empty);
        await Assert.That(Directory.Exists(Path.Combine(tree, "0.2.0"))).IsFalse();
        using var held = (ChangeReservation.Acquired)ChangeReservation.TryAcquire(tree, year: 2026);
        var next = await CreateAsync(repo, "0.2.0", new AllocationClock(year: 2027));
        await Assert.That(next.Exit).IsEqualTo(0);
        await Assert.That(next.Output).Contains("created_change: CHG-2027-0001");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(tree, "0.2.0/changes/CHG-2027-0001.yaml")))
            .Contains("id: CHG-2027-0001");
        await Assert.That(await File.ReadAllTextAsync(last)).IsEqualTo("previous author's bytes");
    }

    [Test]
    public async Task OccupiedPublicationPath_PreservesOwnerAndReleasesReservationForRetry()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string changes = Path.Combine(repo, "eng/release/inputs/0.1.0/changes");
        string occupied = Directory.CreateDirectory(Path.Combine(changes, "CHG-2026-0001.yaml")).FullName;
        string marker = Path.Combine(occupied, "owner.txt");
        await File.WriteAllTextAsync(marker, "keep this");
        var refused = await CreateAsync(repo, "0.1.0");
        await Assert.That(refused.Error).Contains("[output_exists_no_clobber]");
        await Assert.That(refused.Exit).IsEqualTo(2);
        await Assert.That(refused.Output).IsEqualTo(string.Empty);
        await Assert.That(await File.ReadAllTextAsync(marker)).IsEqualTo("keep this");
        var retry = await CreateAsync(repo, "0.2.0");
        await Assert.That(retry.Exit).IsEqualTo(0);
        await Assert.That(retry.Output).Contains("created_change: CHG-2026-0001");
    }

    [Test]
    public async Task HeldReservation_RejectsOnlySameYearAndReleasesAfterDisposal()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string tree = Path.Combine(repo, "eng/release/inputs");
        using (var held = (ChangeReservation.Acquired)ChangeReservation.TryAcquire(tree, year: 2026))
        {
            using var other = (ChangeReservation.Acquired)ChangeReservation.TryAcquire(tree, year: 2027);
            var rejected = await CreateAsync(repo, "0.1.0");
            await Assert.That(rejected.Exit).IsEqualTo(2);
            await Assert.That(rejected.Error).Contains("[change_allocation_busy]");
            await Assert.That(rejected.Output).IsEqualTo(string.Empty);
            await Assert.That(Directory.Exists(Path.Combine(tree, "0.1.0"))).IsFalse();
        }

        var retry = await CreateAsync(repo, "0.1.0");
        await Assert.That(retry.Exit).IsEqualTo(0);
        await Assert.That(retry.Output).Contains("CHG-2026-0001");
    }

    [Test]
    public async Task CancellationAfterAllocation_ReleasesReservationWithoutPublishing()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string tree = Path.Combine(repo, "eng/release/inputs");
        using CancellationTokenSource cancellation = new();
        var draft = ChangeDraft.Create(PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry(),
            "fix", "cli", "Sample", "Guidance", group: null);
        ChangeFragmentStore store = new(new AllocationClock(), async (destination, bytes, overwrite, token) =>
        {
            await Assert.That(Path.GetFileName(destination)).IsEqualTo("CHG-2026-0001.yaml");
            var competitor = await CreateAsync(repo, "0.2.0");
            await Assert.That(competitor.Error).Contains("[change_allocation_busy]");
            await Assert.That(competitor.Output).IsEqualTo(string.Empty);
            await cancellation.CancelAsync();
            return await PathSafety.WriteFileAtomicallyAsync(destination, bytes, overwrite, token);
        });
        var write = store.CreateAsync(tree, Path.Combine(tree, "0.1.0"), draft.Value!, cancellation.Token);
        await Assert.That(async () => await write).Throws<OperationCanceledException>();
        await Assert.That(Directory.GetFiles(tree, "*", SearchOption.AllDirectories)).IsEmpty();
        var retry = await CreateAsync(repo, "0.1.0");
        await Assert.That(retry.Exit).IsEqualTo(0);
        await Assert.That(retry.Output).Contains("CHG-2026-0001");
    }

    [Test]
    public async Task UnownedReservationPath_IsAnOperationalFailureAndMustNotBeRemoved()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string tree = Directory.CreateDirectory(Path.Combine(repo, "eng/release/inputs")).FullName;
        string obstruction = Path.Combine(tree, ".allocate-2026.lock");
        await File.WriteAllTextAsync(obstruction, "unowned data");

        var result = await CreateAsync(repo, "0.1.0");

        await Assert.That(result.Error).Contains("[change_allocation_failed]");
        await Assert.That(result.Error).DoesNotContain("change_allocation_busy");
        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(await File.ReadAllTextAsync(obstruction)).IsEqualTo("unowned data");
        await Assert.That(Directory.Exists(Path.Combine(tree, "0.1.0"))).IsFalse();
    }

    [Test]
    public async Task CreateAndPrepare_UseOneVersionedTreeAndNeverReuseAnEarlierId()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        var first = await CreateAsync(repo, "0.1.0");
        await Assert.That(first.Exit).IsEqualTo(0);
        await Assert.That(first.Output).Contains("created_change: CHG-2026-0001");
        string fragment = Path.Combine(repo, "eng/release/inputs/0.1.0/changes/CHG-2026-0001.yaml");
        string content = await File.ReadAllTextAsync(fragment);
        await File.WriteAllTextAsync(fragment, content.Replace("impacts: []", """
            impacts:
              - category: configuration
                disposition: required
                detail: Restart workers
                reference: handbook
            """, StringComparison.Ordinal));
        await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", "fix(cli): refresh settings",
            "-m", "Change-Id: CHG-2026-0001");
        await WriteManifestAsync(repo, "0.1.0", baseline);
        string output = Path.Combine(repo, "prepared");
        var prepared = await InvokeAsync(repo, ["prepare", "--version", "0.1.0", "--output-dir", output]);
        await Assert.That(prepared.Exit).IsEqualTo(0);
        string notes = await File.ReadAllTextAsync(Path.Combine(output, "release-notes.md"));
        foreach (string marker in new[] { "Settings revised", "Read the migration guide", "Restart workers" })
        {
            await Assert.That(notes.Split(marker).Length).IsEqualTo(2);
        }

        var second = await CreateAsync(repo, "0.2.0");
        await Assert.That(second.Exit).IsEqualTo(0);
        await Assert.That(second.Output).Contains("created_change: CHG-2026-0002");
        await Assert.That(File.Exists(fragment)).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(repo, "docs/internal/releases"))).IsFalse();
    }

    [Test]
    public async Task ExplicitInputOverride_IsSharedAndCannotUseTheArchive()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        string[] create = ["create-change", "--version", "0.1.0", "--type", "fix", "--scope", "cli",
            "--title", "Explicit guidance", "--summary", "Run upgrade", "--release-dir"];
        string archive = Path.Combine(repo, "docs/internal/releases/0.1.0");
        await Assert.That((await InvokeAsync(repo, [.. create, archive])).Exit).IsEqualTo(2);
        await Assert.That(Directory.Exists(archive)).IsFalse();
        string author = Path.Combine(repo, "custom-input");
        var created = await InvokeAsync(repo, [.. create, author]);
        await Assert.That(created.Exit).IsEqualTo(0);
        await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", "fix(cli): settings", "-m", "Change-Id: CHG-2026-0001");
        await File.WriteAllTextAsync(Path.Combine(author, "release.yaml"),
            $"schemaVersion: 1\nversion: 0.1.0\nreleaseDate: 2026-12-15\nbaseCommitOid: {baseline}\n");
        string output = Path.Combine(repo, "prepared");
        var result = await InvokeAsync(repo, ["prepare", "--version", "0.1.0", "--release-dir", author, "--output-dir", output]);
        await Assert.That(result.Exit).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(output, "release-notes.md"))).Contains("Explicit guidance");
    }

    [Test]
    [Arguments("missing", "change_fragment_missing")]
    [Arguments("orphan", "change_fragment_unlinked")]
    [Arguments("duplicate", "change_fragment_duplicate")]
    [Arguments("reuse", "change_fragment_reused")]
    [Arguments("type", "change_fragment_mismatch")]
    [Arguments("scope", "change_fragment_mismatch")]
    [Arguments("omitted", "change_fragment_mismatch")]
    public async Task Prepare_RejectsAmbiguousGuidanceBeforeWriting(string scenario, string diagnostic)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        await WriteManifestAsync(repo, "0.1.0", baseline);
        string input = Path.Combine(repo, "eng/release/inputs/0.1.0");
        string changes = Directory.CreateDirectory(Path.Combine(input, "changes")).FullName;
        const string fragment = """
            schemaVersion: 1
            id: CHG-2026-0001
            type: fix
            scope: cli
            group: Bug Fixes
            title: Settings
            summary: Use new defaults
            """;
        if (scenario != "missing")
        {
            await File.WriteAllTextAsync(Path.Combine(changes, "CHG-2026-0001.yaml"), fragment);
        }

        if (scenario == "duplicate")
        {
            await File.WriteAllTextAsync(Path.Combine(changes, "CHG-2026-0002.yaml"), fragment);
        }

        if (scenario != "orphan")
        {
            string header = scenario switch
            {
                "type" => "feat(cli): first",
                "scope" => "fix(trust): first",
                _ => "fix(cli): first",
            };
            string trailers = scenario == "omitted"
                ? "Change-Id: CHG-2026-0001\nChangelog: skip\nChangelog-Reason: internal"
                : "Change-Id: CHG-2026-0001";
            await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", header, "-m", trailers);
        }

        if (scenario == "reuse")
        {
            await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", "fix(cli): second", "-m", "Change-Id: CHG-2026-0001");
        }

        string destination = Path.Combine(repo, "prepared");
        var result = await InvokeAsync(repo, ["prepare", "--version", "0.1.0", "--release-dir", input, "--output-dir", destination]);
        await Assert.That(result.Error).Contains($"[{diagnostic}]");
        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(Path.Exists(destination)).IsFalse();
    }

    [Test]
    public async Task ConcurrentVersionWriters_NeverPublishTheSameIdOrAnEmptyFragment()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        using Barrier barrier = new(participantCount: 2);
        var clock = new AllocationClock(barrier);
        var results = await Task.WhenAll(Task.Run(() => CreateAsync(repo, "0.1.0", clock)),
            Task.Run(() => CreateAsync(repo, "0.2.0", clock)));
        int successes = results.Count(result => result.Exit == 0);
        await Assert.That(successes is 1 or 2).IsTrue();
        foreach (var rejected in results.Where(result => result.Exit != 0))
        {
            await Assert.That(rejected.Error).Contains("[change_allocation_busy]");
        }

        string[] files = Directory.GetFiles(Path.Combine(repo, "eng/release/inputs"), "CHG-*.yaml", SearchOption.AllDirectories);
        await Assert.That(files.Length).IsEqualTo(successes);
        await Assert.That(files.Select(Path.GetFileName).Distinct(StringComparer.Ordinal).Count()).IsEqualTo(successes);
        foreach (string file in files)
        {
            await Assert.That(await File.ReadAllTextAsync(file)).Contains($"id: {Path.GetFileNameWithoutExtension(file)}");
        }
    }

    [Test]
    public async Task ObsoleteTargetAndUnversionedCreation_AreUsageErrors()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = await InitializeAsync(fixture);
        string[] options = ["create-change", "--type", "fix", "--scope", "cli", "--title", "Fix", "--summary", "Notes"];
        var missingScope = await InvokeAsync(repo, ["create-change", "--version", "0.1.0", "--type", "fix",
            "--title", "Fix", "--summary", "Notes"]);
        await Assert.That(missingScope.Exit).IsEqualTo(64);
        await Assert.That(missingScope.Error).Contains("--scope");
        await Assert.That(missingScope.Output).IsEqualTo(string.Empty);
        await Assert.That(Directory.Exists(Path.Combine(repo, "eng/release/inputs"))).IsFalse();
        await Assert.That((await InvokeAsync(repo, options)).Exit).IsEqualTo(64);
        await Assert.That((await InvokeAsync(repo, [.. options, "--version", "0.1.0", "--target", "HEAD"])).Exit).IsEqualTo(64);
        await Assert.That((await InvokeAsync(repo, ["preflight-commit", "unused", "--target", "HEAD"])).Exit).IsEqualTo(64);
    }

    private static async Task<string> InitializeAsync(EphemeralSshTrustFixture fixture)
    {
        string source = await fixture.RunGitAsync(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        string repo = Directory.CreateDirectory(Path.Combine(fixture.RootDirectory, "repo")).FullName;
        Directory.CreateDirectory(Path.Combine(repo, "eng/release/policy"));
        foreach (string relative in new[] { "release.config.yaml", "toolchain.lock.json", "policy/release-policy.yaml", "policy/scope-registry.yaml" })
        {
            File.Copy(Path.Combine(source, "eng/release", relative), Path.Combine(repo, "eng/release", relative));
        }

        await fixture.RunGitAsync(repo, "init", "--quiet");
        await fixture.RunGitAsync(repo, "config", "user.name", "Sample");
        await fixture.RunGitAsync(repo, "config", "user.email", "sample@example.invalid");
        await fixture.RunGitAsync(repo, "config", "commit.gpgSign", "false");
        await fixture.RunGitAsync(repo, "commit", "--allow-empty", "-m", "chore(build): baseline");
        return repo;
    }

    private static Task WriteManifestAsync(string repo, string version, string baseline)
    {
        string directory = Directory.CreateDirectory(Path.Combine(repo, "eng/release/inputs", version)).FullName;
        return File.WriteAllTextAsync(Path.Combine(directory, "release.yaml"),
            $"schemaVersion: 1\nversion: {version}\nreleaseDate: 2026-12-15\nbaseCommitOid: {baseline}\n");
    }

    private static Task<(int Exit, string Output, string Error)> CreateAsync(string repo, string version, TimeProvider? clock = null) =>
        InvokeAsync(repo, ["create-change", "--version", version, "--type", "fix", "--scope", "cli",
            "--title", "Settings revised", "--summary", "Read the migration guide"], clock);

    private static async Task<(int Exit, string Output, string Error)> InvokeAsync(string repo, string[] arguments, TimeProvider? clock = null)
    {
        using BufferedCommandOutput output = new();
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store), clock ?? new AllocationClock());
        int exit = await app.RunAsync(["--repo", repo, .. arguments]);
        return (exit, output.OutText, output.ErrorText);
    }

    private sealed class AllocationClock(Barrier? barrier = null, int year = 2026) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            if (barrier?.SignalAndWait(TimeSpan.FromSeconds(10)) == false)
            {
                throw new TimeoutException("Both writers must reach allocation.");
            }

            return new DateTimeOffset(year, 12, 15, 0, 0, 0, TimeSpan.Zero);
        }
    }
}
