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
        ReleaseManifestInput manifest = new(1, SemVerVersion.Parse("0.1.0").Value, new DateOnly(2026, 12, 15),
            PreviousPublishedTag: null, BaseCommitOid: new GitOid(SampleOid), MaintainerSummary: "Release", PublicImpacts: [], Fragments: []);
        ReleaseContextEvaluator context = new(PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"), policy);
        var projection = new GitCliffContextEnricher(policy).BuildRenderingContext(
            context.Evaluate(manifest, commits, []).Value!, manifest, commits, contractDiff: null, images: [], packages: []);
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
        GitCliffContextEnricher enricher = new(policy);

        ReleaseContextDocument releaseContext = new(
            SchemaVersion: 1,
            RepositorySlug: "islamu-ngo/sample-tool",
            RepositoryDisplayName: "Sample Tool",
            Version: "0.1.0",
            TagName: "v0.1.0",
            ReleaseLine: "0.1.x",
            Channel: "stable",
            ReleaseDate: "2026-12-14",
            BaselineStatus: BaselineStatus.InitialRelease,
            PreviousPublishedTag: null,
            BaseCommitOid: SampleOid,
            HasBreakingChanges: false,
            HasFeatures: true,
            PublicCommitCount: 1,
            BreakingCommitCount: 0,
            OmittedCommitCount: 0,
            RangeDisplayIds: ["9d1588801234"]);

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("0.1.0").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: null,
            BaseCommitOid: new GitOid(SampleOid),
            MaintainerSummary: "Clean summary without emails.",
            PublicImpacts: [],
            Fragments: []);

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

        OperationResult<PublicationProjection> contextResult = enricher.BuildRenderingContext(
            releaseContext,
            manifest,
            commits,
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

        GitCliffContextEnricher enricher = new(policy);
        ReleaseContextDocument releaseContext = new(
            SchemaVersion: 1,
            RepositorySlug: "islamu-ngo/sample-hybrid",
            RepositoryDisplayName: "Sample Hybrid Tool",
            Version: "0.1.0",
            TagName: "v0.1.0",
            ReleaseLine: "0.1.x",
            Channel: "stable",
            ReleaseDate: "2026-12-14",
            BaselineStatus: BaselineStatus.InitialRelease,
            PreviousPublishedTag: null,
            BaseCommitOid: SampleOid,
            HasBreakingChanges: false,
            HasFeatures: true,
            PublicCommitCount: 1,
            BreakingCommitCount: 0,
            OmittedCommitCount: 1,
            RangeDisplayIds: ["9d1588801234"]);

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("0.1.0").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: null,
            BaseCommitOid: new GitOid(SampleOid),
            MaintainerSummary: "First offline-verifiable release.",
            PublicImpacts: [],
            Fragments: []);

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

        OperationResult<PublicationProjection> contextResult = enricher.BuildRenderingContext(
            releaseContext,
            manifest,
            commits,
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

        GitCliffContextEnricher enricher = new(policy);
        ReleaseContextDocument releaseContext = new(
            SchemaVersion: 1,
            RepositorySlug: "islamu-ngo/sample-platform",
            RepositoryDisplayName: "Sample Community Platform",
            Version: "1.2.0",
            TagName: "v1.2.0",
            ReleaseLine: "1.2.x",
            Channel: "stable",
            ReleaseDate: "2026-12-14",
            BaselineStatus: BaselineStatus.TagAnchored,
            PreviousPublishedTag: "v1.1.0",
            BaseCommitOid: SampleOid,
            HasBreakingChanges: false,
            HasFeatures: true,
            PublicCommitCount: 1,
            BreakingCommitCount: 0,
            OmittedCommitCount: 0,
            RangeDisplayIds: ["9d1588801234"]);

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("1.2.0").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: SemVerVersion.Parse("1.1.0").Value,
            BaseCommitOid: new GitOid(SampleOid),
            MaintainerSummary: "Additive platform capabilities and verified container images.",
            PublicImpacts: [],
            Fragments: []);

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

        OperationResult<PublicationProjection> contextResult = enricher.BuildRenderingContext(
            releaseContext,
            manifest,
            commits,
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

        GitCliffContextEnricher enricher = new(policy);
        ReleaseContextDocument releaseContext = new(
            SchemaVersion: 1,
            RepositorySlug: "islamu-ngo/sample-cli",
            RepositoryDisplayName: "Sample CLI",
            Version: "0.1.0",
            TagName: "v0.1.0",
            ReleaseLine: "0.1.x",
            Channel: "stable",
            ReleaseDate: "2026-12-14",
            BaselineStatus: BaselineStatus.InitialRelease,
            PreviousPublishedTag: null,
            BaseCommitOid: SampleOid,
            HasBreakingChanges: false,
            HasFeatures: true,
            PublicCommitCount: 1,
            BreakingCommitCount: 0,
            OmittedCommitCount: 0,
            RangeDisplayIds: ["9d1588801234"]);

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("0.1.0").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: null,
            BaseCommitOid: new GitOid(SampleOid),
            MaintainerSummary: "Package-only CLI distribution.",
            PublicImpacts: [],
            Fragments: []);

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

        OperationResult<PublicationProjection> contextResult = enricher.BuildRenderingContext(
            releaseContext,
            manifest,
            commits,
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
