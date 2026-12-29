using System.Text;
using Release.Core.Diagnostics;
using Release.Core.Rules;

namespace Release.Core.Models;

public sealed class ChangeDraft
{
    private ChangeDraft(string type, string scope, string group, string title, string summary) =>
        (Type, Scope, Group, Title, Summary) = (type, scope, group, title, summary);

    public string Type { get; }
    public string Scope { get; }
    public string Group { get; }
    public string Title { get; }
    public string Summary { get; }

    public static OperationResult<ChangeDraft> Create(ReleasePolicy policy, ScopeRegistry scopes,
        string type, string scope, string title, string summary, string? group)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(summary) || summary.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ||
            !CommitVocabulary.IdentifierPattern().IsMatch(type) || !CommitVocabulary.IdentifierPattern().IsMatch(scope))
        {
            return Invalid();
        }

        if ((long)Encoding.UTF8.GetByteCount(title) + type.Length + scope.Length + 4 > policy.MaximumCommitMessageBytes)
        {
            return OperationResult.Fail<ChangeDraft>(DiagnosticCodes.CommitMessageTooLarge, "Change header exceeds the commit message limit.");
        }

        var eligibility = new ChangeEligibility(policy, scopes).Evaluate(type, scope, breaking: false, skip: false);
        if (!eligibility.IsSuccess)
        {
            return OperationResult.FailFrom<ChangeDraft>(eligibility);
        }

        group ??= eligibility.Value.Group;
        if (eligibility.Value.Visibility != CommitVisibility.Public || string.IsNullOrWhiteSpace(group) || group.Any(char.IsControl))
        {
            return Invalid();
        }

        var safety = ContentSafetyScanner.CheckPublicText($"{type}\n{scope}\n{group}\n{title}\n{summary}", policy.EmbargoKeywords, "change fragment");
        return safety.IsSuccess
            ? OperationResult.Ok(new ChangeDraft(type, scope, group, title, summary))
            : OperationResult.FailFrom<ChangeDraft>(safety);
    }

    private static OperationResult<ChangeDraft> Invalid() => OperationResult.Fail<ChangeDraft>("change_fragment_invalid",
        "Provide a visible type and scope, single-line group and title, and nonempty guidance.");
}
