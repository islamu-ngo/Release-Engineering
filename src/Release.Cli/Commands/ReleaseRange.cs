using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Trust;

namespace Release.Cli.Commands;

internal sealed record ReleaseRange(ReleaseManifestInput Manifest, GitOid Head, IReadOnlyList<GitCommitRecord> Commits)
{
    public static async Task<OperationResult<ReleaseRange>> ResolveAsync(
        GitRepositoryValidator git,
        string repositoryRoot,
        ReleaseManifestInput manifest,
        CancellationToken cancellationToken)
    {
        OperationResult<GitOid> head = await git.ResolveCommitOidAsync(repositoryRoot, "HEAD", cancellationToken);
        if (!head.IsSuccess)
        {
            return OperationResult<ReleaseRange>.FailFrom(head);
        }

        if (manifest.PreviousPublishedTag is { } previous)
        {
            OperationResult<GitOid> target = await git.ResolveTagTargetCommitOidAsync(
                repositoryRoot, previous.TagName, cancellationToken);
            if (!target.IsSuccess)
            {
                return OperationResult<ReleaseRange>.FailFrom(target);
            }

            if (manifest.BaseCommitOid is { } declared && declared != target.Value)
            {
                return OperationResult<ReleaseRange>.Fail(
                    DiagnosticCodes.TagTargetMismatch,
                    $"baseCommitOid '{declared}' does not match '{previous.TagName}' target '{target.Value}'.");
            }

            manifest = manifest with { BaseCommitOid = target.Value };
        }

        // Use the same immutable endpoints for history, contract diffs and the published context.
        OperationResult<IReadOnlyList<GitCommitRecord>> commits = await git.ReadCommitRangeAsync(
            repositoryRoot, $"{manifest.BaseCommitOid!.Value}..{head.Value}", cancellationToken);
        return commits.IsSuccess
            ? OperationResult<ReleaseRange>.Ok(new ReleaseRange(manifest, head.Value, commits.Value!))
            : OperationResult<ReleaseRange>.FailFrom(commits);
    }
}
