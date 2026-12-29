using System.Text.Json;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static VerifyTUnit.Verifier;

namespace Release.Cli.Tests.Integration;

public sealed class GitCliffRendererTests
{
    private const string SampleOid = "9d1588801234567890abcdef1234567890abcdef";
    private const string BaseOid = "1111111111111111111111111111111111111111";

    private static ReleaseManifestInput Initial(string summary) =>
        ReleaseManifestInput.Create(SemVerVersion.Parse("0.1.0").Value, new DateOnly(2026, 12, 14),
            null, new GitOid(BaseOid), summary, [], []).Value!;

    private static ReleaseContextDocument Evaluate((string Slug, string DisplayName) repository, ReleaseManifestInput manifest,
        IReadOnlyList<CommitEvaluation> commits)
    {
        var config = PolicyTestFixtures.CreateSampleReleaseConfig(repository.Slug, repository.DisplayName, "islamu.sample.release-checksums");
        var baseline = ReleaseBaseline.Resolve(manifest, manifest.PreviousPublishedTag is null ? null : new GitOid(BaseOid));
        return new ReleaseContextEvaluator(config).Evaluate(baseline.Value!, commits, []).Value!;
    }

    [Test]
    public async Task ResolvedTag_PreservesBothV1ContextByteFormats()
    {
        var policy = PolicyTestFixtures.CreateStandardPolicy();
        var evaluator = new ReleaseContextEvaluator(
            PolicyTestFixtures.CreateSampleReleaseConfig("islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"), policy);
        var manifest = ReleaseManifestInput.Create(SemVerVersion.Parse("1.2.0-rc.2+linux").Value, new DateOnly(2028, 2, 29),
            SemVerVersion.ParseTag("v1.2.0-rc.1+mac").Value, null, "Candidate", [], []).Value!;
        var release = evaluator.Evaluate(ReleaseBaseline.Resolve(manifest, new GitOid(SampleOid)).Value!, [], []).Value!;
        var projection = PublicationProjector.Bind(policy, manifest, []).Value!.Project(release, null, [], []).Value!;

        byte[] context = JsonSerializer.SerializeToUtf8Bytes(release, ReleaseJsonContext.Default.ReleaseContextDocument);
        byte[] rendering = JsonSerializer.SerializeToUtf8Bytes(RenderingMapper.Map(projection),
            ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray);

        // Independent v1 wire fixtures, before the file writer adds its final LF.
        await Assert.That(context.AsSpan().SequenceEqual("""
            {
              "schemaVersion": 1,
              "repositorySlug": "islamu-ngo/sample",
              "repositoryDisplayName": "Sample",
              "version": "1.2.0-rc.2\u002Blinux",
              "tagName": "v1.2.0-rc.2\u002Blinux",
              "releaseLine": "1.2.x",
              "channel": "rc",
              "releaseDate": "2028-02-29",
              "baselineStatus": "tag-anchored",
              "previousPublishedTag": "v1.2.0-rc.1\u002Bmac",
              "baseCommitOid": "9d1588801234567890abcdef1234567890abcdef",
              "hasBreakingChanges": false,
              "hasFeatures": false,
              "publicCommitCount": 0,
              "breakingCommitCount": 0,
              "omittedCommitCount": 0,
              "rangeDisplayIds": []
            }
            """u8)).IsTrue();
        await Assert.That(rendering.AsSpan().SequenceEqual("""
            [
              {
                "version": "v1.2.0-rc.2\u002Blinux",
                "commits": [],
                "extra": {
                  "repositoryDisplayName": "Sample",
                  "repositorySlug": "islamu-ngo/sample",
                  "version": "1.2.0-rc.2\u002Blinux",
                  "line": "1.2.x",
                  "releaseDate": "2028-02-29",
                  "channel": "rc",
                  "previousPublishedTag": "v1.2.0-rc.1\u002Bmac",
                  "maintainerSummary": "Candidate",
                  "impactEntries": [],
                  "images": [],
                  "packages": [],
                  "rangeDisplayIds": []
                },
                "submodule_commits": {},
                "github": {
                  "contributors": []
                },
                "gitlab": {
                  "contributors": []
                },
                "gitea": {
                  "contributors": []
                },
                "bitbucket": {
                  "contributors": []
                },
                "azure_devops": {
                  "contributors": []
                }
              }
            ]
            """u8)).IsTrue();
    }

    [Test]
    public async Task Render_CustomVisibleTypeAndSkipReason_UsesPolicyWithoutInventingBreakingChanges()
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy() with
        {
            ReleaseVisibleTypes = ["ship-v2"],
            InternalTypes = ["build-v2"],
            SkipTrailer = "Notes",
            SkipValue = "omit",
            SkipReasonTrailer = "Notes-Reason",
        };
        ScopeRegistry scopes = new(1, ["api-v2"], ["eng-v2"]);
        CommitPolicyEvaluator evaluator = new(policy, scopes);
        var visible = evaluator.EvaluateMessage("ship-v2(api-v2): ship sample", new GitOid(SampleOid));
        var skipped = evaluator.EvaluateMessage("ship-v2(api-v2): private maintenance\n\nNotes: omit\nNotes-Reason: internal");
        var internalChange = evaluator.EvaluateMessage("ship-v2(eng-v2): engineering only");
        await Assert.That(visible.IsSuccess).IsTrue();
        await Assert.That(skipped.IsSuccess).IsTrue();
        await Assert.That(internalChange.IsSuccess).IsTrue();
        CommitEvaluation[] commits = [visible.Value!, skipped.Value!, internalChange.Value!];
        var manifest = Initial("Release");
        ReleaseContextEvaluator context = new(PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"), policy);
        var projection = PublicationProjector.Bind(policy, manifest, commits).Value!.Project(
            context.Evaluate(ReleaseBaseline.Resolve(manifest, null).Value!, commits, []).Value!, contractDiff: null, images: [], packages: []);
        var config = new GitCliffConfigSynthesizer(policy, scopes).SynthesizeDefaultConfig();
        var notes = await new GitCliffRenderer(new ToolchainStore(), new ProcessRunner()).RenderReleaseNotesAsync(
            config.Value!, JsonSerializer.SerializeToUtf8Bytes(RenderingMapper.Map(projection.Value!), ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray),
            embargoKeywords: policy.EmbargoKeywords, pins: ToolchainLockLoader.LoadEmbedded().Value!);
        await Assert.That(notes.IsSuccess).IsTrue();
        await Assert.That(notes.Value!).Contains("### Changes");
        await Assert.That(notes.Value!).Contains("ship sample");
        await Assert.That(notes.Value!).DoesNotContain("private maintenance");
        await Assert.That(notes.Value!).DoesNotContain("engineering only");
        await Assert.That(notes.Value!).DoesNotContain("Breaking Changes");
    }

    [Test]
    public async Task SynthesizeDefaultConfig_WhenGivenTwoNonOverlappingScopeRegistries_GeneratesIsolatedParsersAsync()
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy();

        GitCliffConfigSynthesizer cliSynthesizer = new(policy, PolicyTestFixtures.CreateCliScopeRegistry());
        GitCliffConfigSynthesizer platformSynthesizer = new(policy, PolicyTestFixtures.CreatePlatformScopeRegistry());

        OperationResult<string> cliToml = cliSynthesizer.SynthesizeDefaultConfig();
        OperationResult<string> platformToml = platformSynthesizer.SynthesizeDefaultConfig();

        await Assert.That(cliToml.IsSuccess).IsTrue();
        await Assert.That(platformToml.IsSuccess).IsTrue();

        await Assert.That(cliToml.Value!).Contains("desktop");
        await Assert.That(cliToml.Value!).DoesNotContain("ticketing");

        await Assert.That(platformToml.Value!).Contains("ticketing");
        await Assert.That(platformToml.Value!).DoesNotContain("desktop");
    }

    [Test]
    public async Task ValidateCustomConfig_WhenContainsShellPreprocessorOrOfflineFalse_FailsClosedAsync()
    {
        GitCliffConfigSynthesizer synthesizer = new(
            PolicyTestFixtures.CreateStandardPolicy(),
            PolicyTestFixtures.CreateCliScopeRegistry());

        const string shellPreprocessorToml = """
            [git]
            commit_preprocessors = [
              { pattern = ".*", replace_command = "id" }
            ]
            [remote]
            offline = true
            """;

        const string onlineToml = """
            [git]
            conventional_commits = true
            [remote]
            offline = false
            """;

        OperationResult<string> shellResult = synthesizer.ValidateCustomConfig(shellPreprocessorToml);
        OperationResult<string> onlineResult = synthesizer.ValidateCustomConfig(onlineToml);

        await Assert.That(shellResult.IsSuccess).IsFalse();
        await Assert.That(shellResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.CliffConfigUnsafePreprocessor);

        await Assert.That(onlineResult.IsSuccess).IsFalse();
        await Assert.That(onlineResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.CliffConfigNotOffline);
    }

    [Test]
    public async Task BuildRenderingContext_WhenCommitContainsEmailAddress_StripsEmailsFromJsonContextAsync()
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy();
        var manifest = Initial("Clean summary without emails.");

        CommitEvaluation[] commits =
        [
            new(
                new GitOid(SampleOid),
                "feat",
                "cli",
                "add signing credit Co-authored-by: Alice <alice@example.org>",
                false,
                null,
                null,
                false,
                null,
                "Features",
                CommitVisibility.Public),
        ];

        OperationResult<PublicationProjection> contextResult = PublicationProjector.Bind(policy, manifest, commits).Value!.Project(
            Evaluate(("islamu-ngo/sample-tool", "Sample Tool"), manifest, commits),
            contractDiff: null,
            images: [],
            packages: []);

        await Assert.That(contextResult.IsSuccess).IsTrue();

        string json = JsonSerializer.Serialize(RenderingMapper.Map(contextResult.Value!), ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray);
        await Assert.That(json).DoesNotContain("alice@example.org");
        await Assert.That(json).DoesNotContain("@example.org");
    }

    [Test]
    public async Task RenderReleaseNotesAsync_WithRealPinnedGitCliff_RendersHybridInitialReleaseSnapshotAsync()
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy();
        GitCliffConfigSynthesizer synthesizer = new(policy, PolicyTestFixtures.CreateCliScopeRegistry());
        OperationResult<string> tomlResult = synthesizer.SynthesizeDefaultConfig();
        await Assert.That(tomlResult.IsSuccess).IsTrue();

        var manifest = Initial("First offline-verifiable release.");

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "add offline checksum verification", false, null, null, false, null, "Features", CommitVisibility.Public),
            new(new GitOid(SampleOid), "chore", "build", "internal build polish", false, null, null, false, null, null, CommitVisibility.Omitted),
        ];

        PublicationImage[] images =
        [
            new(
                "browser",
                "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                ["ghcr.io/islamu-ngo/sample-hybrid-browser@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"]),
        ];

        PublicationPackage[] packages =
        [
            new(
                "cli-linux-x64",
                "cli",
                "linux-x64",
                "tar.gz",
                "sample-hybrid-0.1.0-linux-x64.tar.gz",
                "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824",
                4096,
                "sample-hybrid-0.1.0-linux-x64.cdx.json"),
        ];

        OperationResult<PublicationProjection> contextResult = PublicationProjector.Bind(policy, manifest, commits).Value!.Project(
            Evaluate(("islamu-ngo/sample-hybrid", "Sample Hybrid Tool"), manifest, commits),
            contractDiff: new PublicationDiff(ComparisonOrigin.InitialRelease, null, new GitOid(SampleOid),
                [new(ContractDiffFamily.OpenApi, CoverageState.NoBaseline, 0),
                    new(ContractDiffFamily.JsonSchemas, CoverageState.Disabled, 0)], []),
            images,
            packages);

        await Assert.That(contextResult.IsSuccess).IsTrue();

        GitCliffRenderer renderer = new(new ToolchainStore(), new ProcessRunner());
        OperationResult<string> rendered = await renderer.RenderReleaseNotesAsync(
            tomlResult.Value!, JsonSerializer.SerializeToUtf8Bytes(RenderingMapper.Map(contextResult.Value!), ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray),
            embargoKeywords: policy.EmbargoKeywords, pins: ToolchainLockLoader.LoadEmbedded().Value!);

        await Assert.That(rendered.IsSuccess).IsTrue();
        await Assert.That(rendered.Value!).Contains("# Release 0.1.0");
        await Assert.That(rendered.Value!).Contains("### Verified Container Images");
        await Assert.That(rendered.Value!).Contains("### Verified Packages");
        await Assert.That(rendered.Value!).DoesNotContain("internal build polish");

        await Verify(rendered.Value!, extension: "md");
    }

    [Test]
    public async Task RenderReleaseNotesAsync_WithContainerOnlyPlatformScopes_MatchesSnapshotAsync()
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy();
        GitCliffConfigSynthesizer synthesizer = new(policy, PolicyTestFixtures.CreatePlatformScopeRegistry());
        OperationResult<string> tomlResult = synthesizer.SynthesizeDefaultConfig();
        await Assert.That(tomlResult.IsSuccess).IsTrue();

        var manifest = ReleaseManifestInput.Create(SemVerVersion.Parse("1.2.0").Value, new DateOnly(2026, 12, 14),
            SemVerVersion.ParseTag("v1.1.0").Value, null, "Additive platform capabilities and verified container images.", [], []).Value!;

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "ticketing", "add offline ticket verification", false, null, null, false, null, "Features", CommitVisibility.Public),
        ];

        PublicationDiff contractDiff = new(
            ComparisonOrigin.ResolvedTag,
            new GitOid("1111111111111111111111111111111111111111"),
            new GitOid(SampleOid),
            [new(ContractDiffFamily.Configuration, CoverageState.Compared, 1),
                new(ContractDiffFamily.OpenApi, CoverageState.Compared, 1),
                new(ContractDiffFamily.JsonSchemas, CoverageState.Compared, 2)],
            [
                ContractDiffEntry.Create(ContractDiffFamily.OpenApi, ContractDiffSeverity.Info, "endpoint-added", "GET /v1/tickets", "Added read-only ticket endpoint"),
                ContractDiffEntry.Create(ContractDiffFamily.Configuration, ContractDiffSeverity.Info, "key-added", "TICKET_VERIFY_MODE", "Added optional verification mode key"),
            ]);

        PublicationImage[] images =
        [
            new(
                "api",
                "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                ["ghcr.io/islamu-ngo/sample-platform-api@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"]),
        ];

        OperationResult<PublicationProjection> contextResult = PublicationProjector.Bind(policy, manifest, commits).Value!.Project(
            Evaluate(("islamu-ngo/sample-platform", "Sample Community Platform"), manifest, commits),
            contractDiff,
            images,
            packages: []);

        await Assert.That(contextResult.IsSuccess).IsTrue();

        GitCliffRenderer renderer = new(new ToolchainStore(), new ProcessRunner());
        OperationResult<string> rendered = await renderer.RenderReleaseNotesAsync(
            tomlResult.Value!, JsonSerializer.SerializeToUtf8Bytes(RenderingMapper.Map(contextResult.Value!), ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray),
            embargoKeywords: policy.EmbargoKeywords, pins: ToolchainLockLoader.LoadEmbedded().Value!);

        await Assert.That(rendered.IsSuccess).IsTrue();
        await Assert.That(rendered.Value!).Contains("### Verified Container Images");
        await Assert.That(rendered.Value!).DoesNotContain("### Verified Packages");
        await Verify(rendered.Value!, extension: "md");
    }

    [Test]
    public async Task RenderReleaseNotesAsync_WithPackageOnlyCliTopology_MatchesSnapshotAsync()
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy();
        GitCliffConfigSynthesizer synthesizer = new(policy, PolicyTestFixtures.CreateCliScopeRegistry());
        OperationResult<string> tomlResult = synthesizer.SynthesizeDefaultConfig();
        await Assert.That(tomlResult.IsSuccess).IsTrue();

        var manifest = Initial("Package-only CLI distribution.");

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "fix", "security", "reject symlink escape during sealing", false, null, null, false, null, "Bug Fixes", CommitVisibility.Public),
        ];

        PublicationPackage[] packages =
        [
            new(
                "nuget-tool",
                "nuget",
                "any",
                "nupkg",
                "ISLAMU.Sample.0.1.0.nupkg",
                "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824",
                2048),
        ];

        OperationResult<PublicationProjection> contextResult = PublicationProjector.Bind(policy, manifest, commits).Value!.Project(
            Evaluate(("islamu-ngo/sample-cli", "Sample CLI"), manifest, commits),
            contractDiff: null,
            images: [],
            packages);

        await Assert.That(contextResult.IsSuccess).IsTrue();

        GitCliffRenderer renderer = new(new ToolchainStore(), new ProcessRunner());
        OperationResult<string> rendered = await renderer.RenderReleaseNotesAsync(
            tomlResult.Value!, JsonSerializer.SerializeToUtf8Bytes(RenderingMapper.Map(contextResult.Value!), ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray),
            embargoKeywords: policy.EmbargoKeywords, pins: ToolchainLockLoader.LoadEmbedded().Value!);

        await Assert.That(rendered.IsSuccess).IsTrue();
        await Assert.That(rendered.Value!).Contains("### Verified Packages");
        await Assert.That(rendered.Value!).DoesNotContain("### Verified Container Images");
        await Verify(rendered.Value!, extension: "md");
    }
}
