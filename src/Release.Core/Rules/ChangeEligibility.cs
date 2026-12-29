using Release.Core.Diagnostics;
using Release.Core.Models;

namespace Release.Core.Rules;

internal sealed class ChangeEligibility(ReleasePolicy policy, ScopeRegistry scopes)
{
    private readonly HashSet<string> _visibleTypes = new(policy.ReleaseVisibleTypes, StringComparer.Ordinal);
    private readonly HashSet<string> _internalTypes = new(policy.InternalTypes, StringComparer.Ordinal);
    private readonly HashSet<string> _publicScopes = new(scopes.PublicScopes, StringComparer.Ordinal);
    private readonly HashSet<string> _engineeringScopes = new(scopes.EngineeringScopes, StringComparer.Ordinal);

    public OperationResult<(CommitVisibility Visibility, string? Group)> Evaluate(
        string type, string scope, bool breaking, bool skip)
    {
        bool internalType = _internalTypes.Contains(type);
        bool engineeringScope = _engineeringScopes.Contains(scope);
        if (!internalType && !_visibleTypes.Contains(type))
        {
            return OperationResult.Fail<(CommitVisibility, string?)>(
                DiagnosticCodes.CommitTypeUnknown, "Commit type is not allowed by release-policy.yaml.");
        }

        if (!engineeringScope && !_publicScopes.Contains(scope))
        {
            return OperationResult.Fail<(CommitVisibility, string?)>(
                DiagnosticCodes.CommitScopeUnknown, "Commit scope is not registered in scope-registry.yaml.");
        }

        if (breaking)
        {
            return OperationResult.Ok<(CommitVisibility, string?)>((CommitVisibility.Breaking,
                internalType || engineeringScope ? "Breaking Changes" : CommitVocabulary.PublicGroup(type)));
        }

        return skip || internalType || engineeringScope
            ? OperationResult.Ok<(CommitVisibility, string?)>((CommitVisibility.Omitted, null))
            : OperationResult.Ok<(CommitVisibility, string?)>((CommitVisibility.Public, CommitVocabulary.PublicGroup(type)));
    }
}
