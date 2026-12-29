using System.Text;
using System.Text.RegularExpressions;
using Release.Core.Values;
using Release.Core.Diagnostics;
using Release.Core.Models;

namespace Release.Core.Rules;

public sealed class CommitPolicyEvaluator
{
    private readonly ReleasePolicy _policy;
    private readonly OperationResult<TrailerVocabulary> _vocabulary;
    private readonly ChangeEligibility _eligibility;

    public CommitPolicyEvaluator(ReleasePolicy policy, ScopeRegistry scopeRegistry)
    {
        _policy = policy;
        _vocabulary = TrailerVocabulary.Create(policy);
        _eligibility = new ChangeEligibility(policy, scopeRegistry);
    }

    public OperationResult<CommitEvaluation> EvaluateMessage(string rawMessage, GitOid? oid = null)
    {
        if (!_vocabulary.IsSuccess)
        {
            return OperationResult.FailFrom<CommitEvaluation>(_vocabulary);
        }

        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return OperationResult.Fail<CommitEvaluation>(DiagnosticCodes.CommitMessageEmpty, "Commit message must not be empty.");
        }

        string normalized = NormalizeCommitText(rawMessage);
        if (Encoding.UTF8.GetByteCount(normalized) > _policy.MaximumCommitMessageBytes)
        {
            return OperationResult.Fail<CommitEvaluation>(
                DiagnosticCodes.CommitMessageTooLarge,
                $"Commit message exceeds maximum allowed {_policy.MaximumCommitMessageBytes} UTF-8 bytes.");
        }

        OperationResult safety = ContentSafetyScanner.CheckContent(rawMessage, _policy.EmbargoKeywords, "commit message");
        if (!safety.IsSuccess)
        {
            return OperationResult.FailFrom<CommitEvaluation>(safety);
        }

        string[] lines = normalized.Split('\n');
        string header = lines[0];
        bool isMerge = header.StartsWith("Merge ", StringComparison.Ordinal);
        var trailersResult = _vocabulary.Value!.Parse(lines.AsSpan(1), isMerge);
        if (!trailersResult.IsSuccess)
        {
            return OperationResult.FailFrom<CommitEvaluation>(trailersResult);
        }

        ParsedCommitTrailers trailers = trailersResult.Value!;
        if (isMerge)
        {
            return OperationResult.Ok<CommitEvaluation>(new CommitEvaluation(
                oid, "merge", "git", header, false, null, null, false, null, null, CommitVisibility.MergeSkipped));
        }

        Match headerMatch = CommitVocabulary.HeaderPattern().Match(header);
        if (!headerMatch.Success)
        {
            return OperationResult.Fail<CommitEvaluation>(
                DiagnosticCodes.CommitFormatInvalid,
                "Commit header must follow '<type>(<scope>)[!]: <subject>'.");
        }

        string type = headerMatch.Groups["type"].Value;
        string scope = headerMatch.Groups["scope"].Value;
        bool hasBang = headerMatch.Groups["bang"].Success;
        string subject = headerMatch.Groups["subject"].Value.Trim();

        bool isBreaking = hasBang || trailers.HasBreakingFooter;
        var eligibility = _eligibility.Evaluate(type, scope, isBreaking, trailers.ExplicitSkip);
        if (!eligibility.IsSuccess)
        {
            return OperationResult.FailFrom<CommitEvaluation>(eligibility);
        }

        OperationResult breakingCheck = ValidateBreakingSignals(hasBang, trailers);
        if (!breakingCheck.IsSuccess)
        {
            return OperationResult.FailFrom<CommitEvaluation>(breakingCheck);
        }

        var (visibility, group) = eligibility.Value;
        if (visibility is CommitVisibility.Public or CommitVisibility.Breaking
            && lines.Any(line => !line.StartsWith("Co-authored-by:", StringComparison.OrdinalIgnoreCase)
                && ContentSafetyScanner.ContainsEmail(line)))
        {
            return OperationResult.Fail<CommitEvaluation>(
                DiagnosticCodes.ReleasePiiEmailDetected,
                "Email addresses are prohibited in release-visible commit prose.");
        }

        return OperationResult.Ok<CommitEvaluation>(new CommitEvaluation(
            oid,
            type,
            scope,
            subject,
            isBreaking,
            trailers.BreakingDescription,
            trailers.ChangeId,
            trailers.ExplicitSkip,
            trailers.SkipReason,
            group,
            visibility));
    }

    public OperationResult<IReadOnlyList<CommitEvaluation>> EvaluateRange(IReadOnlyList<GitCommitRecord> commits)
    {
        if (!_vocabulary.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<CommitEvaluation>>(_vocabulary);
        }

        List<CommitEvaluation> results = new(commits.Count);
        foreach (GitCommitRecord commit in commits)
        {
            OperationResult<CommitEvaluation> evaluated = EvaluateMessage(commit.RawMessage, commit.Oid);
            if (!evaluated.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<CommitEvaluation>>(evaluated, $"Commit {commit.Oid.ShortValue}");
            }

            results.Add(evaluated.Value!);
        }

        return OperationResult.Ok<IReadOnlyList<CommitEvaluation>>(results);
    }

    private OperationResult ValidateBreakingSignals(bool hasBang, ParsedCommitTrailers trailers)
    {
        bool requireBang = _policy.RequiredBreakingSignals.Bang;
        if (hasBang && !trailers.HasBreakingFooter)
        {
            return OperationResult.Fail(
                DiagnosticCodes.CommitBreakingMismatch,
                $"Breaking header '!' requires a non-empty '{_policy.RequiredBreakingSignals.Footer}:' footer.");
        }

        if (trailers.HasBreakingFooter && requireBang && !hasBang)
        {
            return OperationResult.Fail(
                DiagnosticCodes.CommitBreakingMismatch,
                $"'{_policy.RequiredBreakingSignals.Footer}:' footer requires '!' in the Conventional Commit header.");
        }

        if (trailers.HasBreakingFooter && string.IsNullOrWhiteSpace(trailers.BreakingDescription))
        {
            return OperationResult.Fail(
                DiagnosticCodes.CommitBreakingDescriptionEmpty,
                $"'{_policy.RequiredBreakingSignals.Footer}:' footer must include a non-empty description.");
        }

        return OperationResult.Ok();
    }

    private static string NormalizeCommitText(string raw)
    {
        string lf = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        IEnumerable<string> nonComments = lf.Split('\n').Where(line => !line.StartsWith('#'));
        return string.Join('\n', nonComments).Trim();
    }

}
