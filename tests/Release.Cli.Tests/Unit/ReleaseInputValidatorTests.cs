using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class ReleaseInputValidatorTests
{
    private const string SampleBaseOid = "5250ba301234567890abcdef1234567890abcdef";

    [Test]
    public async Task Validate_TagOnlyPreservesExactAuthoredIdentityWithoutInventingACommit()
    {
        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());
        var result = validator.Validate("""
            schemaVersion: 1
            version: 1.2.0-rc.2+linux
            releaseDate: 2028-02-29
            previousPublishedTag: v1.2.0-rc.1+mac
            """, "Candidate", []);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Version).IsEqualTo(SemVerVersion.Parse("1.2.0-rc.2+linux").Value);
        await Assert.That(result.Value.ReleaseDate).IsEqualTo(new DateOnly(2028, 2, 29));
        await Assert.That(result.Value.PreviousPublishedTag).IsEqualTo(SemVerVersion.ParseTag("v1.2.0-rc.1+mac").Value);
        await Assert.That(result.Value.DeclaredBase).IsNull();
        await Assert.That(ReleaseBaseline.Resolve(result.Value, null).DiagnosticCode)
            .IsEqualTo(DiagnosticCodes.ReleaseBaselineMissing);
    }

    [Test]
    public async Task Validate_InitialReleaseRequiresAnExplicitCommit()
    {
        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());
        var result = validator.Validate("schemaVersion: 1\nversion: 0.1.0\nreleaseDate: 2026-12-14\n", "Initial", []);

        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseBaselineMissing);
    }

    [Test]
    public async Task Validate_WhenInitialReleaseHasNullPreviousTagAndBaseOid_SucceedsCleanlyAsync()
    {
        const string initialReleaseYaml = """
            schemaVersion: 1
            version: 0.1.0
            releaseDate: 2026-12-14
            previousPublishedTag: null
            baseCommitOid: 5250ba301234567890abcdef1234567890abcdef
            """;

        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());

        OperationResult<ReleaseManifestInput> result = validator.Validate(
            initialReleaseYaml,
            "Initial v0.1.0 release of the ISLAMU shared release platform.",
            []);

        await Assert.That(result.IsSuccess).IsTrue();
        var baseline = ReleaseBaseline.Resolve(result.Value!, null).Value!;
        await Assert.That(baseline.Status).IsEqualTo(BaselineStatus.InitialRelease);
        await Assert.That(baseline.Manifest.PreviousPublishedTag).IsNull();
        await Assert.That(baseline.BaseCommitOid.Value).IsEqualTo(SampleBaseOid);
    }

    [Test]
    public async Task Validate_WhenCommitOrSummaryContainsEmbargoMarker_FailsClosedAsync()
    {
        const string releaseYaml = """
            schemaVersion: 1
            version: 0.1.0
            releaseDate: 2026-12-14
            previousPublishedTag: null
            baseCommitOid: 5250ba301234567890abcdef1234567890abcdef
            """;

        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());
        CommitPolicyEvaluator evaluator = new(PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry());
        GitCommitRecord[] embargoCommits = [new(new GitOid(SampleBaseOid), "fix(security): patch CVE DO-NOT-PUBLISH")];

        OperationResult<ReleaseManifestInput> summaryEmbargo = validator.Validate(
            releaseYaml,
            "This summary contains an EMBARGOED advisory.",
            []);

        OperationResult<IReadOnlyList<CommitEvaluation>> commitEmbargo = evaluator.EvaluateRange(embargoCommits);

        await Assert.That(summaryEmbargo.IsSuccess).IsFalse();
        await Assert.That(summaryEmbargo.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseEmbargoViolation);
        await Assert.That(summaryEmbargo.Message!).DoesNotContain("EMBARGOED");

        await Assert.That(commitEmbargo.IsSuccess).IsFalse();
        await Assert.That(commitEmbargo.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseEmbargoViolation);
        await Assert.That(commitEmbargo.Message!).DoesNotContain("DO-NOT-PUBLISH");
    }

    [Test]
    public async Task Validate_RejectsPersonalAddressesInNestedGuidanceInsteadOfSilentlyStrippingThem()
    {
        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());
        ChangeFragment fragment = new(1, ChangeId.Parse("CHG-2026-0001").Value, "fix", "cli", "Changes",
            "Update", "Summary", Backport: false, Impacts: [new("operator", "required", "Read", "sample@example.invalid")]);
        var result = validator.Validate(
            $"schemaVersion: 1\nversion: 0.1.0\nreleaseDate: 2026-12-15\nbaseCommitOid: {SampleBaseOid}\n",
            maintainerSummary: "Public", fragments: [fragment]);
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleasePiiEmailDetected);
        await Assert.That(result.Message!).DoesNotContain("sample@example.invalid");
    }

    [Test]
    public async Task Validate_WhenSummaryContainsSecretTokenOrEmailAddress_FailsClosedAsync()
    {
        const string releaseYaml = """
            schemaVersion: 1
            version: 0.1.0
            releaseDate: 2026-12-14
            previousPublishedTag: null
            baseCommitOid: 5250ba301234567890abcdef1234567890abcdef
            """;

        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());

        string syntheticToken = string.Concat("ghp_", "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");
        OperationResult<ReleaseManifestInput> secretResult = validator.Validate(
            releaseYaml,
            $"Leaked credential {syntheticToken} in notes.",
            []);

        OperationResult<ReleaseManifestInput> emailResult = validator.Validate(
            releaseYaml,
            "Contact alice@example.org for deployment credentials.",
            []);

        await Assert.That(secretResult.IsSuccess).IsFalse();
        await Assert.That(secretResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleaseSecretDetected);

        await Assert.That(emailResult.IsSuccess).IsFalse();
        await Assert.That(emailResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ReleasePiiEmailDetected);
    }
}
