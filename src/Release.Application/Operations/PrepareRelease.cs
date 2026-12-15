namespace Release.Application.Operations;

public sealed class PrepareRelease(
    IReleaseInputs inputs,
    IReleaseHistory history,
    ContractDiffPipeline comparisons,
    IReleaseRenderer renderer,
    IPreparedOutput output)
{
    public async Task<OperationResult<PreparationOutcome>> ExecuteAsync(
        PreparationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var directory = inputs.Resolve(request.RepositoryRoot, request.Config, request.Version, request.ReleaseDirectory);
        if (!directory.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(directory);
        }

        var source = inputs.Load(directory.Value!.Selected, request.Policy);
        if (!source.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(source);
        }

        if (source.Value!.Version != request.Version)
        {
            return OperationResult.Fail<PreparationOutcome>(DiagnosticCodes.ReleaseVersionMismatch,
                $"release.yaml version '{source.Value.Version}' does not match --version '{request.Version}'.");
        }

        var resolved = await ReleaseRange.ResolveAsync(history, request.RepositoryRoot, source.Value, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(resolved);
        }

        ReleaseRange range = resolved.Value!;
        ReleaseManifestInput manifest = range.Manifest;
        var commits = new CommitPolicyEvaluator(request.Policy, request.Scopes).EvaluateRange(range.Commits);
        if (!commits.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(commits);
        }

        OperationResult links = ValidateLinks(manifest.Fragments, commits.Value!);
        if (!links.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(links);
        }

        var comparison = await comparisons.RunAsync(request.RepositoryRoot, request.Config.Contracts,
            baseCommitOid: manifest.BaseCommitOid, headCommitOid: range.Head,
            origin: manifest.PreviousPublishedTag is null ? ComparisonOrigin.InitialRelease : ComparisonOrigin.ResolvedTag,
            overrideToolchainLockPath: request.ToolchainLock, cancellationToken: cancellationToken);
        if (!comparison.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(comparison);
        }

        ContractDiffDocument diff = comparison.Value!;
        var context = new ReleaseContextEvaluator(request.Config, request.Policy).Evaluate(manifest, commits.Value!, diff.Changes);
        if (!context.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(context);
        }

        var images = await inputs.LoadImagesAsync(request, range.Head, cancellationToken);
        if (!images.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(images);
        }

        var packages = await inputs.LoadPackagesAsync(request, range.Head, cancellationToken);
        if (!packages.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(packages);
        }

        var projection = new GitCliffContextEnricher(request.Policy).BuildRenderingContext(
            context.Value!, manifest, commits.Value!,
            new PublicationDiff(diff.BaselineStatus, diff.BaseCommitOid, diff.HeadCommitOid, diff.Coverage, diff.Changes),
            images.Value!, packages.Value!);
        if (!projection.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(projection);
        }

        var rendered = await renderer.RenderAsync(request, projection.Value!, cancellationToken);
        if (!rendered.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(rendered);
        }

        var written = await output.WriteAsync(request, directory.Value.Selected, diff, context.Value!, rendered.Value!, cancellationToken);
        return written.IsSuccess
            ? OperationResult.Ok(new PreparationOutcome(context.Value!, diff, written.Value!))
            : OperationResult.FailFrom<PreparationOutcome>(written);
    }

    private static OperationResult ValidateLinks(IReadOnlyList<ChangeFragment> fragments, IReadOnlyList<CommitEvaluation> commits)
    {
        Dictionary<ChangeId, ChangeFragment> available = fragments.ToDictionary(fragment => fragment.Id);
        HashSet<ChangeId> linked = [];
        foreach (CommitEvaluation commit in commits)
        {
            if (commit.ChangeId is not { } id)
            {
                continue;
            }

            if (!available.TryGetValue(id, out ChangeFragment? fragment))
            {
                return OperationResult.Fail("change_fragment_missing", $"No fragment for {id} in this release.");
            }

            if (!linked.Add(id))
            {
                return OperationResult.Fail("change_fragment_reused", $"Multiple commits reference {id}.");
            }

            if (commit.Visibility is CommitVisibility.Omitted or CommitVisibility.MergeSkipped
                || commit.Type != fragment.Type || commit.Scope != fragment.Scope)
            {
                return OperationResult.Fail("change_fragment_mismatch", $"Fragment {id} must match a visible commit type and scope.");
            }
        }

        return linked.Count == available.Count
            ? OperationResult.Ok()
            : OperationResult.Fail("change_fragment_unlinked", "Each fragment must be referenced by one visible commit in the selected range.");
    }
}
