using System.Text;
using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Policy;

internal sealed partial class CommitPolicyEvaluator
{
    private const int RegexTimeoutMs = 100;

    private readonly ReleasePolicy _policy;
    private readonly HashSet<string> _releaseVisibleTypes;
    private readonly HashSet<string> _internalTypes;
    private readonly HashSet<string> _publicScopes;
    private readonly HashSet<string> _engineeringScopes;

    public CommitPolicyEvaluator(ReleasePolicy policy, ScopeRegistry scopeRegistry)
    {
        _policy = policy;
        _releaseVisibleTypes = new HashSet<string>(policy.ReleaseVisibleTypes, StringComparer.Ordinal);
        _internalTypes = new HashSet<string>(policy.InternalTypes, StringComparer.Ordinal);
        _publicScopes = new HashSet<string>(scopeRegistry.PublicScopes, StringComparer.Ordinal);
        _engineeringScopes = new HashSet<string>(scopeRegistry.EngineeringScopes, StringComparer.Ordinal);
    }

    public OperationResult<CommitEvaluation> EvaluateMessage(string rawMessage, GitOid? oid = null)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return OperationResult<CommitEvaluation>.Fail(DiagnosticCodes.CommitMessageEmpty, "Commit message must not be empty.");
        }

        string normalized = NormalizeCommitText(rawMessage);
        if (Encoding.UTF8.GetByteCount(normalized) > _policy.MaximumCommitMessageBytes)
        {
            return OperationResult<CommitEvaluation>.Fail(
                DiagnosticCodes.CommitMessageTooLarge,
                $"Commit message exceeds maximum allowed {_policy.MaximumCommitMessageBytes} UTF-8 bytes.");
        }

        OperationResult safety = ContentSafetyScanner.CheckContent(rawMessage, _policy.EmbargoKeywords, "commit message");
        if (!safety.IsSuccess)
        {
            return OperationResult<CommitEvaluation>.FailFrom(safety);
        }

        string[] lines = normalized.Split('\n');
        string header = lines[0];
        bool isMerge = header.StartsWith("Merge ", StringComparison.Ordinal);
        OperationResult<ParsedCommitTrailers> trailersResult = ParseTrailers(lines.AsSpan(1), isMerge);
        if (!trailersResult.IsSuccess)
        {
            return OperationResult<CommitEvaluation>.FailFrom(trailersResult);
        }

        ParsedCommitTrailers trailers = trailersResult.Value!;
        if (isMerge)
        {
            return OperationResult<CommitEvaluation>.Ok(new CommitEvaluation(
                oid, "merge", "git", header, false, null, null, false, null, null, CommitVisibility.MergeSkipped));
        }

        Match headerMatch = ConventionalHeaderRegex().Match(header);
        if (!headerMatch.Success)
        {
            return OperationResult<CommitEvaluation>.Fail(
                DiagnosticCodes.CommitFormatInvalid,
                "Commit header must follow '<type>(<scope>)[!]: <subject>'.");
        }

        string type = headerMatch.Groups["type"].Value;
        string scope = headerMatch.Groups["scope"].Value;
        bool hasBang = headerMatch.Groups["bang"].Success;
        string subject = headerMatch.Groups["subject"].Value.Trim();

        OperationResult typeScopeCheck = ValidateTypeAndScope(type, scope);
        if (!typeScopeCheck.IsSuccess)
        {
            return OperationResult<CommitEvaluation>.FailFrom(typeScopeCheck);
        }

        OperationResult breakingCheck = ValidateBreakingSignals(hasBang, trailers);
        if (!breakingCheck.IsSuccess)
        {
            return OperationResult<CommitEvaluation>.FailFrom(breakingCheck);
        }

        bool isBreaking = hasBang || trailers.HasBreakingFooter;
        CommitVisibility visibility = DetermineVisibility(type, scope, isBreaking, trailers.ExplicitSkip);
        if (visibility is CommitVisibility.Public or CommitVisibility.Breaking
            && lines.Any(line => !line.StartsWith("Co-authored-by:", StringComparison.OrdinalIgnoreCase)
                && ContentSafetyScanner.ContainsEmail(line)))
        {
            return OperationResult<CommitEvaluation>.Fail(
                DiagnosticCodes.ReleasePiiEmailDetected,
                "Email addresses are prohibited in release-visible commit prose.");
        }

        string? group = DetermineGroup(type, scope, isBreaking, visibility);

        return OperationResult<CommitEvaluation>.Ok(new CommitEvaluation(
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
        List<CommitEvaluation> results = new(commits.Count);
        foreach (GitCommitRecord commit in commits)
        {
            OperationResult<CommitEvaluation> evaluated = EvaluateMessage(commit.RawMessage, commit.Oid);
            if (!evaluated.IsSuccess)
            {
                return OperationResult<IReadOnlyList<CommitEvaluation>>.Fail(
                    evaluated.DiagnosticCode!,
                    $"Commit {commit.Oid.ShortValue}: {evaluated.Message}");
            }

            results.Add(evaluated.Value!);
        }

        return OperationResult<IReadOnlyList<CommitEvaluation>>.Ok(results);
    }

    private OperationResult ValidateTypeAndScope(string type, string scope)
    {
        if (!_releaseVisibleTypes.Contains(type) && !_internalTypes.Contains(type))
        {
            return OperationResult.Fail(DiagnosticCodes.CommitTypeUnknown, $"Commit type '{type}' is not allowed by release-policy.yaml.");
        }

        if (!_publicScopes.Contains(scope) && !_engineeringScopes.Contains(scope))
        {
            return OperationResult.Fail(DiagnosticCodes.CommitScopeUnknown, $"Commit scope '{scope}' is not registered in scope-registry.yaml.");
        }

        return OperationResult.Ok();
    }

    private OperationResult<ParsedCommitTrailers> ParseTrailers(ReadOnlySpan<string> bodyLines, bool isMerge)
    {
        bool hasBreakingFooter = false;
        string? breakingDescription = null;
        bool explicitSkip = false;
        string? skipReason = null;
        ChangeId? changeId = null;

        string breakingPrefix = _policy.RequiredBreakingSignals.Footer + ":";
        string skipPrefix = _policy.SkipTrailer + ":";
        string skipReasonPrefix = _policy.SkipReasonTrailer + ":";

        foreach (string rawLine in bodyLines)
        {
            string line = rawLine.TrimEnd();
            if (!isMerge && line.StartsWith(breakingPrefix, StringComparison.Ordinal))
            {
                hasBreakingFooter = true;
                breakingDescription = line[breakingPrefix.Length..].Trim();
                continue;
            }

            if (line.StartsWith(skipPrefix, StringComparison.Ordinal))
            {
                string val = line[skipPrefix.Length..].Trim();
                explicitSkip |= string.Equals(val, _policy.SkipValue, StringComparison.Ordinal);
                continue;
            }

            if (line.StartsWith(skipReasonPrefix, StringComparison.Ordinal))
            {
                skipReason = line[skipReasonPrefix.Length..].Trim();
                continue;
            }

            if (!isMerge && line.StartsWith("Change-Id:", StringComparison.Ordinal))
            {
                string rawId = line["Change-Id:".Length..].Trim();
                OperationResult<ChangeId> parsedId = ChangeId.Parse(rawId);
                if (!parsedId.IsSuccess)
                {
                    return OperationResult<ParsedCommitTrailers>.FailFrom(parsedId);
                }

                changeId = parsedId.Value;
            }
        }

        if (explicitSkip && hasBreakingFooter)
        {
            return OperationResult<ParsedCommitTrailers>.Fail(
                DiagnosticCodes.CommitBreakingCannotSkip,
                "Breaking commits cannot be omitted with a skip trailer.");
        }

        if (explicitSkip && string.IsNullOrWhiteSpace(skipReason))
        {
            return OperationResult<ParsedCommitTrailers>.Fail(
                DiagnosticCodes.CommitSkipReasonMissing,
                $"'{_policy.SkipTrailer}: {_policy.SkipValue}' requires a non-empty '{_policy.SkipReasonTrailer}:' trailer.");
        }

        return OperationResult<ParsedCommitTrailers>.Ok(new ParsedCommitTrailers(
            hasBreakingFooter,
            breakingDescription,
            explicitSkip,
            skipReason,
            changeId));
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

    private CommitVisibility DetermineVisibility(string type, string scope, bool isBreaking, bool explicitSkip)
    {
        if (isBreaking)
        {
            return CommitVisibility.Breaking;
        }

        if (explicitSkip || _internalTypes.Contains(type) || _engineeringScopes.Contains(scope))
        {
            return CommitVisibility.Omitted;
        }

        return CommitVisibility.Public;
    }

    private string? DetermineGroup(string type, string scope, bool isBreaking, CommitVisibility visibility)
    {
        if (visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped)
        {
            return null;
        }

        if (isBreaking && (_internalTypes.Contains(type) || _engineeringScopes.Contains(scope)))
        {
            return "Breaking Changes";
        }

        return type switch
        {
            "feat" => "Features",
            "fix" => "Bug Fixes",
            "perf" => "Performance",
            "revert" => "Reverts",
            "docs" => "Documentation",
            _ => "Breaking Changes",
        };
    }

    private static string NormalizeCommitText(string raw)
    {
        string lf = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        IEnumerable<string> nonComments = lf.Split('\n').Where(line => !line.StartsWith('#'));
        return string.Join('\n', nonComments).Trim();
    }

    [GeneratedRegex(@"\A(?<type>[a-z]+)\((?<scope>[a-z0-9-]+)\)(?<bang>!)?:\s(?<subject>[^\r\n]+)\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ConventionalHeaderRegex();
}
