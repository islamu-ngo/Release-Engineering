using Release.Cli.Abstractions;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Core.Values;
using Release.Cli.Tests.Infrastructure;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Policy;

public sealed class ReleaseContextEvaluatorTests
{
    [Test]
    public async Task Decisions_RetainTypedSeverityAndBaselineUntilSerialization()
    {
        await Assert.That(typeof(ContractDiffEntry).GetProperty(nameof(ContractDiffEntry.Severity))!.PropertyType)
            .IsEqualTo(typeof(ContractDiffSeverity));
        await Assert.That(typeof(ReleaseContextDocument).GetProperty(nameof(ReleaseContextDocument.BaselineStatus))!.PropertyType)
            .IsEqualTo(typeof(BaselineStatus));
    }

    [Test]
    public async Task Evaluate_OnlyNarrowingRequiresBreakingGuidanceWithoutBreakingCommits()
    {
        var evaluator = new ReleaseContextEvaluator(
            PolicyTestFixtures.CreateSampleReleaseConfig("islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"),
            PolicyTestFixtures.CreateStandardPolicy(requiredBreakingImpacts: ["migration"]));
        var manifest = new ReleaseManifestInput(1, SemVerVersion.Parse("1.1.1").Value, new DateOnly(2026, 12, 15),
            PreviousPublishedTag: SemVerVersion.Parse("1.1.0").Value, BaseCommitOid: new GitOid(SampleOid),
            MaintainerSummary: "Settings", PublicImpacts: [], Fragments: []);
        var widening = new ContractDiffEntry(ContractDiffFamily.JsonSchemas, ContractDiffSeverity.Info, "schema-enum-widened", "mode", "All strings accepted");
        var narrowing = new ContractDiffEntry(ContractDiffFamily.JsonSchemas, ContractDiffSeverity.Breaking, "schema-enum-narrowed", "mode", "Production only");
        await Assert.That(evaluator.Evaluate(manifest, [], [widening]).IsSuccess).IsTrue();
        await Assert.That(evaluator.Evaluate(manifest, [], [narrowing]).DiagnosticCode).IsEqualTo("release_semver_bump_mismatch");
        var major = manifest with { Version = SemVerVersion.Parse("2.0.0").Value };
        await Assert.That(evaluator.Evaluate(major, [], [narrowing]).DiagnosticCode).IsEqualTo("release_required_impact_missing");
    }

    private const string SampleOid = "9d1588801234567890abcdef1234567890abcdef";

    [Test]
    [Arguments(false, " operator ")]
    [Arguments(true, " operator ")]
    [Arguments(true, "operator")]
    public async Task Evaluate_RequiresTheValidatedCategoryFromEitherSource(bool nested, string category)
    {
        ReleasePolicy policy = PolicyTestFixtures.CreateStandardPolicy(requiredBreakingImpacts: [category]);
        ReleaseContextEvaluator evaluator = new(
            PolicyTestFixtures.CreateSampleReleaseConfig("islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"), policy);
        ReleaseInputValidator validator = new(policy);
        string input = $"schemaVersion: 1\nversion: 2.0.0\nreleaseDate: 2026-12-15\nbaseCommitOid: {SampleOid}\n";
        ChangeFragment fragment = new(1, ChangeId.Parse("CHG-2026-0001").Value, "fix", "cli", "Changes",
            "Update", "Summary", Backport: false, Impacts: [new(category, "required", "Read", "guide")]);
        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "fix", "cli", "remove option", true, "removed", fragment.Id, false, null, "Changes", CommitVisibility.Breaking),
        ];
        var missing = validator.Validate(input, "Release", []);
        var complete = nested
            ? validator.Validate(input, "Release", [fragment])
            : validator.Validate(input + "impacts:\n  - category: ' operator '\n    disposition: required\n    detail: Read\n    reference: guide\n", "Release", []);
        await Assert.That(missing.IsSuccess).IsTrue();
        await Assert.That(complete.IsSuccess).IsTrue();
        await Assert.That(evaluator.Evaluate(missing.Value!, commits, []).DiagnosticCode)
            .IsEqualTo(DiagnosticCodes.ReleaseRequiredImpactMissing);
        await Assert.That(evaluator.Evaluate(complete.Value!, commits, []).IsSuccess).IsTrue();
    }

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
            PublicImpacts: [],
            Fragments: []);

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "add verify command", false, null, null, false, null, "Features", CommitVisibility.Public),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(manifest, commits, []);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.BaselineStatus).IsEqualTo(BaselineStatus.InitialRelease);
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
            PublicImpacts: [],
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
            PublicImpacts: [],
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
