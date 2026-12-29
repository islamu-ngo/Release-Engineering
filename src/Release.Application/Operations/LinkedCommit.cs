namespace Release.Application.Operations;

internal sealed class LinkedCommit
{
    private LinkedCommit(CommitEvaluation commit, ChangeFragment? fragment) =>
        (Commit, Fragment) = (commit, fragment);

    internal CommitEvaluation Commit { get; }
    internal ChangeFragment? Fragment { get; }

    internal static OperationResult<IReadOnlyList<LinkedCommit>> BindVisible(
        IReadOnlyList<ChangeFragment> fragments, IReadOnlyList<CommitEvaluation> commits)
    {
        Dictionary<ChangeId, ChangeFragment> available = [];
        foreach (ChangeFragment fragment in fragments)
        {
            ChangeId identifier = fragment.Id;
            if (!available.TryAdd(identifier, fragment))
            {
                return OperationResult.Fail<IReadOnlyList<LinkedCommit>>(
                    "change_fragment_duplicate", $"Duplicate fragment for {identifier}.");
            }
        }

        HashSet<ChangeId> linked = [];
        List<LinkedCommit> visible = [];
        foreach (CommitEvaluation commit in commits)
        {
            bool publish = commit.Visibility is CommitVisibility.Public or CommitVisibility.Breaking;
            ChangeFragment? fragment = null;
            if (commit.ChangeId is { } id)
            {
                if (!available.TryGetValue(id, out fragment))
                {
                    return OperationResult.Fail<IReadOnlyList<LinkedCommit>>(
                        "change_fragment_missing", $"No fragment for {id} in this release.");
                }

                if (!linked.Add(id))
                {
                    return OperationResult.Fail<IReadOnlyList<LinkedCommit>>(
                        "change_fragment_reused", $"Multiple commits reference {id}.");
                }

                if (!publish || commit.Type != fragment.Type || commit.Scope != fragment.Scope)
                {
                    return OperationResult.Fail<IReadOnlyList<LinkedCommit>>(
                        "change_fragment_mismatch", $"Fragment {id} must match a visible commit type and scope.");
                }
            }

            if (publish)
            {
                visible.Add(new LinkedCommit(commit, fragment));
            }
        }

        return linked.Count == available.Count
            ? OperationResult.Ok<IReadOnlyList<LinkedCommit>>(visible.AsReadOnly())
            : OperationResult.Fail<IReadOnlyList<LinkedCommit>>(
                "change_fragment_unlinked", "Each fragment must be referenced by one visible commit in the selected range.");
    }
}
