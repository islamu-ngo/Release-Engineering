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
        ReleaseBaseline baseline = range.Baseline;
        ReleaseManifestInput manifest = baseline.Manifest;
        var commits = new CommitPolicyEvaluator(request.Policy, request.Scopes).EvaluateRange(range.Commits);
        if (!commits.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(commits);
        }

        var publication = PublicationProjector.Bind(request.Policy, manifest, commits.Value!);
        if (!publication.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(publication);
        }

        var comparison = await comparisons.RunAsync(request.RepositoryRoot, request.Config.Contracts,
            baseCommitOid: baseline.BaseCommitOid, headCommitOid: range.Head,
            origin: baseline.Status switch
            {
                BaselineStatus.InitialRelease => ComparisonOrigin.InitialRelease,
                BaselineStatus.TagAnchored => ComparisonOrigin.ResolvedTag,
                _ => throw new InvalidOperationException("Unsupported release baseline."),
            },
            pins: request.Pins, cancellationToken: cancellationToken);
        if (!comparison.IsSuccess)
        {
            return OperationResult.FailFrom<PreparationOutcome>(comparison);
        }

        ContractDiffDocument diff = comparison.Value!;
        var context = new ReleaseContextEvaluator(request.Config, request.Policy).Evaluate(baseline, commits.Value!, diff.Changes);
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

        var projection = publication.Value!.Project(
            context.Value!,
            new PublicationDiff(diff.Origin, diff.BaseCommitOid, diff.HeadCommitOid, diff.Coverage, diff.Changes),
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
}
