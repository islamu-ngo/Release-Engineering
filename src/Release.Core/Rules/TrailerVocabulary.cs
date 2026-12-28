using Release.Core.Diagnostics;
using Release.Core.Models;
using Release.Core.Values;

namespace Release.Core.Rules;

public sealed class TrailerVocabulary
{
    private const string ChangeKey = "Change-Id";
    private readonly string _breaking;
    private readonly string _skip;
    private readonly string _reason;
    private readonly string _token;

    private TrailerVocabulary(ReleasePolicy policy)
    {
        _breaking = policy.RequiredBreakingSignals.Footer + ":";
        _skip = policy.SkipTrailer + ":";
        _reason = policy.SkipReasonTrailer + ":";
        _token = policy.SkipValue;
    }

    public static OperationResult<TrailerVocabulary> Create(ReleasePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        string? breaking = policy.RequiredBreakingSignals?.Footer;
        if ((breaking != "BREAKING CHANGE" && !ValidName(breaking)) ||
            !ValidName(policy.SkipTrailer) || !ValidName(policy.SkipReasonTrailer) || !ValidName(policy.SkipValue))
        {
            return Invalid();
        }

        string[] names = [breaking!, policy.SkipTrailer, policy.SkipReasonTrailer, ChangeKey];
        return names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length
            ? OperationResult.Ok(new TrailerVocabulary(policy))
            : Invalid();
    }

    private static bool ValidName(string? name) =>
        !string.IsNullOrEmpty(name) && CommitVocabulary.TrailerPattern().IsMatch(name);

    private static OperationResult<TrailerVocabulary> Invalid() =>
        OperationResult.Fail<TrailerVocabulary>(DiagnosticCodes.PolicyInvalid,
            "Use distinct trailer keys and a valid skip token. Only the breaking footer may use BREAKING CHANGE.");

    internal OperationResult<ParsedCommitTrailers> Parse(ReadOnlySpan<string> body, bool isMerge)
    {
        const string changePrefix = ChangeKey + ":";
        string? description = null;
        string? reason = null;
        bool seenSkip = false;
        bool skip = false;
        bool duplicate = false;
        ChangeId? id = null;

        foreach (string raw in body)
        {
            string line = raw.TrimEnd();
            if (!isMerge && line.StartsWith(_breaking, StringComparison.Ordinal))
            {
                duplicate |= description is not null;
                description ??= line[_breaking.Length..].Trim();
            }
            else if (line.StartsWith(_skip, StringComparison.Ordinal))
            {
                duplicate |= seenSkip;
                seenSkip = true;
                skip |= line[_skip.Length..].Trim() == _token;
            }
            else if (line.StartsWith(_reason, StringComparison.Ordinal))
            {
                duplicate |= reason is not null;
                reason ??= line[_reason.Length..].Trim();
            }
            else if (!isMerge && line.StartsWith(changePrefix, StringComparison.Ordinal))
            {
                if (id.HasValue)
                {
                    return OperationResult.Fail<ParsedCommitTrailers>(
                        DiagnosticCodes.ChangeIdInvalid, "Only one Change-Id trailer is allowed per commit.");
                }

                var parsed = ChangeId.Parse(line[changePrefix.Length..].Trim());
                if (!parsed.IsSuccess)
                {
                    return OperationResult.FailFrom<ParsedCommitTrailers>(parsed);
                }

                id = parsed.Value;
            }
        }

        if (skip && description is not null)
        {
            return OperationResult.Fail<ParsedCommitTrailers>(
                DiagnosticCodes.CommitBreakingCannotSkip, "Breaking commits cannot be omitted with a skip trailer.");
        }

        if (skip && string.IsNullOrWhiteSpace(reason))
        {
            return OperationResult.Fail<ParsedCommitTrailers>(
                DiagnosticCodes.CommitSkipReasonMissing, $"'{_skip} {_token}' requires a non-empty '{_reason}' trailer.");
        }

        return duplicate
            ? OperationResult.Fail<ParsedCommitTrailers>(DiagnosticCodes.CommitTrailerDuplicate,
                "Supply each recognized trailer at most once per commit.")
            : OperationResult.Ok(new ParsedCommitTrailers(description is not null, description, skip, reason, id));
    }
}
