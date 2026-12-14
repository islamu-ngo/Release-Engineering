using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Tests.Infrastructure;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Policy;

public sealed class ReleaseContextEvaluatorTests
{
    private const string SampleOid = "9d1588801234567890abcdef1234567890abcdef";

    [Test]
    public async Task Evaluate_WhenInitialReleaseZeroPointOne_SucceedsWithInitialReleaseBaselineAsync()
    {
        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-tool",
            "Sample Tool",
            "islamu.sample-tool.release-checksums");

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("0.1.0").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: null,
            BaseCommitOid: new GitOid(SampleOid),
            MaintainerSummary: "Initial release.",
            Impacts: [],
            Fragments: []);

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "add verify command", false, null, null, false, null, "Features", CommitVisibility.Public),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(manifest, commits, []);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.BaselineStatus).IsEqualTo("initial-release");
        await Assert.That(result.Value.PublicCommitCount).IsEqualTo(1);
    }

    [Test]
    public async Task Evaluate_WhenMajorReleaseContainsBreakingChangeWithOnlyMinorBump_FailsClosedAsync()
    {
        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-tool",
            "Sample Tool",
            "islamu.sample-tool.release-checksums");

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("1.2.0").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: SemVerVersion.Parse("1.1.0").Value,
            BaseCommitOid: null,
            MaintainerSummary: "Attempted minor bump with breaking change.",
            Impacts: [],
            Fragments: []);

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "remove old flag", true, "removed --old", null, false, null, "Features", CommitVisibility.Breaking),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(manifest, commits, []);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseSemVerBumpMismatch);
    }

    [Test]
    public async Task Evaluate_WhenFeatureAddedWithOnlyPatchBump_FailsClosedAsync()
    {
        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-tool",
            "Sample Tool",
            "islamu.sample-tool.release-checksums");

        ReleaseManifestInput manifest = new(
            SchemaVersion: 1,
            Version: SemVerVersion.Parse("1.1.1").Value,
            ReleaseDate: new DateOnly(2026, 12, 14),
            PreviousPublishedTag: SemVerVersion.Parse("1.1.0").Value,
            BaseCommitOid: null,
            MaintainerSummary: "Feature under patch bump.",
            Impacts: [],
            Fragments: []);

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "add new output mode", false, null, null, false, null, "Features", CommitVisibility.Public),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(manifest, commits, []);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseSemVerBumpMismatch);
    }
}
