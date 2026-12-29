namespace Release.Application.Operations;

public sealed class ReleaseRange
{
    private ReleaseRange(ReleaseBaseline baseline, GitOid head, IReadOnlyList<GitCommitRecord> commits)
    {
        Baseline = baseline;
        Head = head;
        Commits = Array.AsReadOnly(commits.ToArray());
    }

    public ReleaseBaseline Baseline { get; }
    public GitOid Head { get; }
    public IReadOnlyList<GitCommitRecord> Commits { get; }

    public static async Task<OperationResult<ReleaseRange>> ResolveAsync(
        IReleaseHistory git,
        string repositoryRoot,
        ReleaseManifestInput manifest,
        CancellationToken cancellationToken)
    {
        OperationResult<GitOid> head = await git.ResolveCommitOidAsync(repositoryRoot, "HEAD", cancellationToken);
        if (!head.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseRange>(head);
        }

        GitOid? tagTarget = null;
        if (manifest.PreviousPublishedTag is { } previous)
        {
            OperationResult<GitOid> target = await git.ResolveTagTargetCommitOidAsync(
                repositoryRoot, previous.TagName, cancellationToken);
            if (!target.IsSuccess)
            {
                return OperationResult.FailFrom<ReleaseRange>(target);
            }

            tagTarget = target.Value;
        }

        var resolved = ReleaseBaseline.Resolve(manifest, tagTarget);
        if (!resolved.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseRange>(resolved);
        }

        // Use the same immutable endpoints for history, contract diffs and the published context.
        ReleaseBaseline baseline = resolved.Value!;
        OperationResult<IReadOnlyList<GitCommitRecord>> commits = await git.ReadCommitRangeAsync(
            repositoryRoot, $"{baseline.BaseCommitOid}..{head.Value}", cancellationToken);
        return commits.IsSuccess
            ? OperationResult.Ok(new ReleaseRange(baseline, head.Value, commits.Value!))
            : OperationResult.FailFrom<ReleaseRange>(commits);
    }
}
