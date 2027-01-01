using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class ReleaseContextEvaluatorTests
{
    [Test]
    [Arguments("Version", typeof(SemVerVersion))]
    [Arguments("ReleaseDate", typeof(DateOnly))]
    [Arguments("PreviousPublishedTag", typeof(SemVerVersion?))]
    [Arguments("BaseCommitOid", typeof(GitOid))]
    [Arguments("RangeCommits", typeof(IReadOnlyList<GitOid>))]
    public async Task Decisions_KeepResolvedIdentityTypedUntilSerialization(string field, Type expected)
    {
        await Assert.That(typeof(ReleaseContextDocument).GetProperty(field)?.PropertyType).IsEqualTo(expected);
    }

    [Test]
    public async Task Evaluate_RequiresMoreThanUnresolvedAuthorInputs()
    {
        var authoredOnly = typeof(ReleaseContextEvaluator).GetMethod(nameof(ReleaseContextEvaluator.Evaluate),
            [typeof(ReleaseManifestInput), typeof(IReadOnlyList<CommitEvaluation>), typeof(IReadOnlyList<ContractDiffEntry>)]);
        await Assert.That(authoredOnly).IsNull();
    }

    [Test]
    public async Task Evaluate_BuildMetadataAloneDoesNotAdvanceThePreviousTag()
    {
        var evaluator = new ReleaseContextEvaluator(
            PolicyTestFixtures.CreateSampleReleaseConfig("islamu-ngo/sample", "Sample", "islamu.sample.release-checksums"));
        var baseline = Resolved("1.1.0+second", "v1.1.0+first");

        var result = evaluator.Evaluate(baseline, [], []);

        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseVersionNotMonotonic);
        await Assert.That(result.Message!).DoesNotContain("1.1.0+first");
        await Assert.That(result.Message!).DoesNotContain("1.1.0+second");
    }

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
        var baseline = Resolved("1.1.1", "v1.1.0");
        var widening = new ContractDiffEntry(ContractDiffFamily.JsonSchemas, ContractDiffSeverity.Info, "schema-enum-widened", "mode", "All strings accepted");
        var narrowing = new ContractDiffEntry(ContractDiffFamily.JsonSchemas, ContractDiffSeverity.Breaking, "schema-enum-narrowed", "mode", "Production only");
        await Assert.That(evaluator.Evaluate(baseline, [], [widening]).IsSuccess).IsTrue();
        await Assert.That(evaluator.Evaluate(baseline, [], [narrowing]).DiagnosticCode).IsEqualTo("release_semver_bump_mismatch");
        var major = Resolved("2.0.0", "v1.1.0");
        await Assert.That(evaluator.Evaluate(major, [], [narrowing]).DiagnosticCode).IsEqualTo("release_required_impact_missing");
    }

    private const string SampleOid = "9d1588801234567890abcdef1234567890abcdef";

    private static ReleaseBaseline Resolved(string version, string? previous = null)
    {
        var manifest = ReleaseManifestInput.Create(SemVerVersion.Parse(version).Value, new DateOnly(2026, 12, 14),
            previous is null ? null : SemVerVersion.ParseTag(previous).Value, new GitOid(SampleOid), "Release", [], []).Value!;
        return ReleaseBaseline.Resolve(manifest, previous is null ? null : new GitOid(SampleOid)).Value!;
    }

    [Test]
    public async Task Resolve_DeclaredCommitCannotStandInForATagLookup()
    {
        var manifest = ReleaseManifestInput.Create(SemVerVersion.Parse("1.1.1").Value, new DateOnly(2026, 12, 14),
            SemVerVersion.ParseTag("v1.1.0").Value, new GitOid(SampleOid), "Release", [], []).Value!;

        await Assert.That(ReleaseBaseline.Resolve(manifest, null).DiagnosticCode)
            .IsEqualTo(DiagnosticCodes.ReleaseBaselineMissing);
    }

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
        await Assert.That(evaluator.Evaluate(ReleaseBaseline.Resolve(missing.Value!, null).Value!, commits, []).DiagnosticCode)
            .IsEqualTo(DiagnosticCodes.ReleaseRequiredImpactMissing);
        await Assert.That(evaluator.Evaluate(ReleaseBaseline.Resolve(complete.Value!, null).Value!, commits, []).IsSuccess).IsTrue();
    }

    [Test]
    public async Task Evaluate_WhenInitialReleaseZeroPointOne_SucceedsWithInitialReleaseBaselineAsync()
    {
        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-tool",
            "Sample Tool",
            "islamu.sample-tool.release-checksums");

        var baseline = Resolved("0.1.0");

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "add verify command", false, null, null, false, null, "Features", CommitVisibility.Public),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(baseline, commits, []);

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

        var baseline = Resolved("1.2.0", "v1.1.0");

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "remove old flag", true, "removed --old", null, false, null, "Features", CommitVisibility.Breaking),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(baseline, commits, []);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseSemVerBumpMismatch);
        await Assert.That(result.Message!).DoesNotContain("1.1.0");
        await Assert.That(result.Message!).DoesNotContain("1.2.0");
    }

    [Test]
    public async Task Evaluate_WhenFeatureAddedWithOnlyPatchBump_FailsClosedAsync()
    {
        ReleaseConfig config = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-tool",
            "Sample Tool",
            "islamu.sample-tool.release-checksums");

        var baseline = Resolved("1.1.1", "v1.1.0");

        CommitEvaluation[] commits =
        [
            new(new GitOid(SampleOid), "feat", "cli", "add new output mode", false, null, null, false, null, "Features", CommitVisibility.Public),
        ];

        ReleaseContextEvaluator evaluator = new(config);
        OperationResult<ReleaseContextDocument> result = evaluator.Evaluate(baseline, commits, []);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseSemVerBumpMismatch);
        await Assert.That(result.Message!).DoesNotContain("1.1.0");
        await Assert.That(result.Message!).DoesNotContain("1.1.1");
    }
}
