using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class CommitPolicyEvaluatorTests
{
    [Test]
    public async Task ConfiguredPublicScope_CannotExposeAnEmbargoMarkerThroughDraftOrCommit()
    {
        var policy = PolicyTestFixtures.CreateStandardPolicy() with { EmbargoKeywords = ["private-scope"] };
        var scopes = new ScopeRegistry(1, ["private-scope"], []);
        var commit = new CommitPolicyEvaluator(policy, scopes).EvaluateMessage("fix(private-scope): update");
        var draft = ChangeDraft.Create(policy, scopes, "fix", "private-scope", "Update", "Apply settings", group: null);
        await Assert.That(commit.DiagnosticCode).IsEqualTo("release_embargo_violation");
        await Assert.That(draft.DiagnosticCode).IsEqualTo("release_embargo_violation");
    }

    [Test]
    [Arguments("Changelog", "Changelog", "Reason", "skip")]
    [Arguments("chAnGelOg", "Changelog", "Reason", "skip")]
    [Arguments("Reason", "Changelog", "reason", "skip")]
    [Arguments("Change-ID", "Changelog", "Reason", "skip")]
    [Arguments("Breaking", "Reason", "reason", "skip")]
    [Arguments("Breaking", "change-id", "Reason", "skip")]
    [Arguments("Breaking", "Changelog", "CHANGE-ID", "skip")]
    [Arguments("Breaking:Key", "Changelog", "Reason", "skip")]
    [Arguments("breaking change", "Changelog", "Reason", "skip")]
    [Arguments("Breaking", "BREAKING CHANGE", "Reason", "skip")]
    [Arguments("Breaking", "Changelog", "Reason", "skip value")]
    [Arguments("Breaking", "Changelog", "Reason", "skip\n")]
    [Arguments(" ", "Changelog", "Reason", "skip")]
    [Arguments("", "Changelog", "Reason", "skip")]
    [Arguments("Breaking", "", "Reason", "skip")]
    public async Task InvalidVocabulary_RejectsYamlDirectMessagesAndEmptyRanges(
        string footer, string skip, string reason, string token)
    {
        var parsed = new ReleasePolicyLoader().ParsePolicy($"""
            schemaVersion: 1
            releaseVisibleTypes: [fix]
            internalTypes: [test]
            requiredBreakingSignals:
              bang: true
              footer: "{footer}"
            skipTrailer: "{skip}"
            skipValue: "{token.Replace("\n", "\\n", StringComparison.Ordinal)}"
            skipReasonTrailer: "{reason}"
            """);
        await Assert.That(parsed.DiagnosticCode).IsEqualTo("policy_invalid");
        var policy = PolicyTestFixtures.CreateStandardPolicy() with
        {
            RequiredBreakingSignals = new(true, footer),
            SkipTrailer = skip,
            SkipReasonTrailer = reason,
            SkipValue = token,
        };
        var evaluator = new CommitPolicyEvaluator(policy, PolicyTestFixtures.CreateCliScopeRegistry());
        await Assert.That(evaluator.EvaluateMessage("not a commit").DiagnosticCode).IsEqualTo("policy_invalid");
        await Assert.That(evaluator.EvaluateRange([]).DiagnosticCode).IsEqualTo("policy_invalid");
    }

    [Test]
    [Arguments("BREAKING CHANGE: first\nBREAKING CHANGE: second", "commit_trailer_duplicate")]
    [Arguments("Changelog: skip\nChangelog: include\nChangelog-Reason: audit", "commit_trailer_duplicate")]
    [Arguments("Changelog: skip\nChangelog-Reason: one\nChangelog-Reason: two", "commit_trailer_duplicate")]
    [Arguments("Changelog: skip\nChangelog: skip", "commit_skip_reason_missing")]
    [Arguments("Changelog: skip\nChangelog: skip\nBREAKING CHANGE: never omit", "commit_breaking_cannot_skip")]
    [Arguments("Changelog: skip\nChange-Id: CHG-2026-0001\nChange-Id: CHG-2026-0002", "commit_change_id_invalid")]
    public async Task RepeatedInstructions_PreserveSpecificFailurePrecedence(string instructions, string code)
    {
        var evaluator = new CommitPolicyEvaluator(PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry());
        var result = evaluator.EvaluateMessage($"fix(cli): settings\n\n{instructions}");
        await Assert.That(result.DiagnosticCode).IsEqualTo(code);
    }

    [Test]
    [Arguments("ship-v2(api-v2): update", "Public", "Changes")]
    [Arguments("feature2(api-v2): update", "Public", "Changes")]
    [Arguments("ship-v2(eng-v2): update", "Omitted", null)]
    [Arguments("ship-v2(api-v2): update\n\nNotes: omit\nNotes-Reason: infrastructure", "Omitted", null)]
    [Arguments("build-v2(eng-v2)!: remove\n\nBREAKING CHANGE: remove", "Breaking", "Breaking Changes")]
    public async Task ConfiguredVocabulary_UsesTheSameGrammarForHeadersAndRouting(
        string message, string visibility, string? group)
    {
        ReleasePolicyLoader loader = new();
        var policy = loader.ParsePolicy("""
            schemaVersion: 1
            releaseVisibleTypes:
              - ship-v2
              - feature2
            internalTypes:
              - build-v2
            requiredBreakingSignals:
              bang: true
              footer: "BREAKING CHANGE"
            skipTrailer: Notes
            skipValue: omit
            skipReasonTrailer: Notes-Reason
            """);
        var registry = loader.ParseScopeRegistry("""
            schemaVersion: 1
            publicScopes:
              - api-v2
            engineeringScopes:
              - eng-v2
            """);
        await Assert.That(policy.IsSuccess).IsTrue();
        await Assert.That(registry.IsSuccess).IsTrue();
        var result = new CommitPolicyEvaluator(policy.Value!, registry.Value!).EvaluateMessage(message);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Visibility.ToString()).IsEqualTo(visibility);
        await Assert.That(result.Value.Group).IsEqualTo(group);
    }

    [Test]
    public async Task CustomFooter_MatchesOrdinallyWithoutChangingMergeTreatment()
    {
        var policy = PolicyTestFixtures.CreateStandardPolicy() with { RequiredBreakingSignals = new(true, "Migration-Note") };
        var evaluator = new CommitPolicyEvaluator(policy, PolicyTestFixtures.CreateCliScopeRegistry());
        var breaking = evaluator.EvaluateMessage("fix(cli)!: settings\n\nMigration-Note: update keys");
        var wrongCase = evaluator.EvaluateMessage("fix(cli)!: settings\n\nmigration-note: update keys");
        var merge = evaluator.EvaluateMessage("Merge branch 'settings'\n\nMigration-Note: one\nMigration-Note: two");
        await Assert.That(breaking.Value!.Visibility).IsEqualTo(CommitVisibility.Breaking);
        await Assert.That(wrongCase.DiagnosticCode).IsEqualTo("commit_breaking_mismatch");
        await Assert.That(merge.Value!.Visibility).IsEqualTo(CommitVisibility.MergeSkipped);
    }

    [Test]
    public async Task MultipleChangeIds_CannotSilentlyReplaceTheFirst()
    {
        CommitPolicyEvaluator evaluator = new(PolicyTestFixtures.CreateStandardPolicy(), new ScopeRegistry(1, ["cli"], []));
        var result = evaluator.EvaluateMessage("fix(cli): settings\n\nChange-Id: CHG-2026-0001\nChange-Id: CHG-2026-0002");
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChangeIdInvalid);
    }

    [Test]
    [Arguments("Changelog: skip", "commit_skip_reason_missing")]
    [Arguments("Changelog: skip\nChangelog: include", "commit_skip_reason_missing")]
    [Arguments("Changelog: skip\nChangelog-Reason:  ", "commit_skip_reason_missing")]
    [Arguments("DO-NOT-PUBLISH", "release_embargo_violation")]
    [Arguments("Contact alice@example.org", "release_pii_email_detected")]
    public async Task EvaluateMessage_RejectsInvalidCommitBody(string body, string diagnostic)
    {
        CommitPolicyEvaluator evaluator = new(PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry());

        OperationResult<CommitEvaluation> result = evaluator.EvaluateMessage($"fix(cli): handle missing inputs\n\n{body}");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo(diagnostic);
    }

    [Test]
    public async Task EvaluateMessage_RequiresReasonEvenOnMerge()
    {
        CommitPolicyEvaluator evaluator = new(PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry());

        OperationResult<CommitEvaluation> result = evaluator.EvaluateMessage("Merge branch 'feature'\n\nChangelog: skip");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo("commit_skip_reason_missing");
    }

    [Test]
    [Arguments("fix(cli): update example\n\nChangelog: skip\nChangelog-Reason: duplicate", "Omitted")]
    [Arguments("fix(cli): update example", "Public")]
    [Arguments("Merge branch 'feature'", "MergeSkipped")]
    public async Task EvaluateMessage_PreservesVisibilityWithGitAttribution(string message, string visibility)
    {
        CommitPolicyEvaluator evaluator = new(PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry());

        OperationResult<CommitEvaluation> result = evaluator.EvaluateMessage(
            $"{message}\n\nCo-authored-by: Alice <alice@example.org>");

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Visibility.ToString()).IsEqualTo(visibility);
    }

    [Test]
    public async Task EvaluateMessage_WhenPublicFeatureInternalBuildAndBreakingRefactor_ClassifiesVisibilityCorrectlyAsync()
    {
        CommitPolicyEvaluator evaluator = new(
            PolicyTestFixtures.CreateStandardPolicy(),
            PolicyTestFixtures.CreateCliScopeRegistry());

        OperationResult<CommitEvaluation> feature = evaluator.EvaluateMessage("feat(cli): add offline signature verification");
        OperationResult<CommitEvaluation> internalBuild = evaluator.EvaluateMessage("chore(build): update analyzer package lockfile");
        OperationResult<CommitEvaluation> breakingRefactor = evaluator.EvaluateMessage(
            "refactor(architecture)!: switch release config to schema v2\n\nBREAKING CHANGE: consumers must migrate release.config.yaml keys.");

        await Assert.That(feature.IsSuccess).IsTrue();
        await Assert.That(feature.Value!.Visibility).IsEqualTo(CommitVisibility.Public);
        await Assert.That(feature.Value.Group).IsEqualTo("Features");

        await Assert.That(internalBuild.IsSuccess).IsTrue();
        await Assert.That(internalBuild.Value!.Visibility).IsEqualTo(CommitVisibility.Omitted);

        await Assert.That(breakingRefactor.IsSuccess).IsTrue();
        await Assert.That(breakingRefactor.Value!.Visibility).IsEqualTo(CommitVisibility.Breaking);
        await Assert.That(breakingRefactor.Value.IsBreaking).IsTrue();
        await Assert.That(breakingRefactor.Value.BreakingDescription).IsEqualTo("consumers must migrate release.config.yaml keys.");
    }

    [Test]
    public async Task EvaluateMessage_WhenBreakingBangMissingFooterOrEmptyDescription_FailsClosedAsync()
    {
        CommitPolicyEvaluator evaluator = new(
            PolicyTestFixtures.CreateStandardPolicy(),
            PolicyTestFixtures.CreateCliScopeRegistry());

        OperationResult<CommitEvaluation> missingFooter = evaluator.EvaluateMessage("feat(cli)!: drop legacy option");
        OperationResult<CommitEvaluation> missingBang = evaluator.EvaluateMessage(
            "feat(cli): drop legacy option\n\nBREAKING CHANGE: removed flag.");
        OperationResult<CommitEvaluation> skipBreaking = evaluator.EvaluateMessage(
            "feat(cli)!: drop legacy option\n\nBREAKING CHANGE: removed flag.\nChangelog: skip");

        await Assert.That(missingFooter.IsSuccess).IsFalse();
        await Assert.That(missingFooter.DiagnosticCode).IsEqualTo(DiagnosticCodes.CommitBreakingMismatch);

        await Assert.That(missingBang.IsSuccess).IsFalse();
        await Assert.That(missingBang.DiagnosticCode).IsEqualTo(DiagnosticCodes.CommitBreakingMismatch);

        await Assert.That(skipBreaking.IsSuccess).IsFalse();
        await Assert.That(skipBreaking.DiagnosticCode).IsEqualTo(DiagnosticCodes.CommitBreakingCannotSkip);
    }

    [Test]
    public async Task EvaluateMessage_WhenScopeUnknownOrChangeIdMalformed_FailsClosedAsync()
    {
        CommitPolicyEvaluator evaluator = new(
            PolicyTestFixtures.CreateStandardPolicy(),
            PolicyTestFixtures.CreateCliScopeRegistry());

        OperationResult<CommitEvaluation> unknownScope = evaluator.EvaluateMessage("feat(unregistered): add experimental hook");
        OperationResult<CommitEvaluation> badChangeId = evaluator.EvaluateMessage("feat(cli): add command\n\nChange-Id: CHG-BAD");
        OperationResult<CommitEvaluation> validChangeId = evaluator.EvaluateMessage("feat(cli): add command\n\nChange-Id: CHG-2026-0001");

        await Assert.That(unknownScope.IsSuccess).IsFalse();
        await Assert.That(unknownScope.DiagnosticCode).IsEqualTo(DiagnosticCodes.CommitScopeUnknown);

        await Assert.That(badChangeId.IsSuccess).IsFalse();
        await Assert.That(badChangeId.DiagnosticCode).IsEqualTo(DiagnosticCodes.ChangeIdInvalid);

        await Assert.That(validChangeId.IsSuccess).IsTrue();
        await Assert.That(validChangeId.Value!.ChangeId!.Value.Value).IsEqualTo("CHG-2026-0001");
    }

    [Test]
    public async Task PolicyLoader_WhenScopesOverlapBetweenPublicAndEngineering_FailsClosedAsync()
    {
        const string overlappingScopesYaml = """
            schemaVersion: 1
            publicScopes:
              - cli
              - build
            engineeringScopes:
              - build
              - ci
            """;

        ReleasePolicyLoader loader = new();
        OperationResult<ScopeRegistry> result = loader.ParseScopeRegistry(overlappingScopesYaml);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ScopeOverlap);
    }
}
