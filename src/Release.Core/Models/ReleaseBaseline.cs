using Release.Core.Diagnostics;
using Release.Core.Values;

namespace Release.Core.Models;

public sealed class ReleaseBaseline
{
    private ReleaseBaseline(ReleaseManifestInput manifest, GitOid baseCommitOid)
    {
        Manifest = manifest;
        BaseCommitOid = baseCommitOid;
    }

    public ReleaseManifestInput Manifest { get; }
    public GitOid BaseCommitOid { get; }
    public BaselineStatus Status => Manifest.PreviousPublishedTag is null
        ? BaselineStatus.InitialRelease : BaselineStatus.TagAnchored;

    public static OperationResult<ReleaseBaseline> Resolve(ReleaseManifestInput manifest, GitOid? tagTarget)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.PreviousPublishedTag is null)
        {
            return tagTarget is null && manifest.DeclaredBase is { } initial
                ? OperationResult.Ok(new ReleaseBaseline(manifest, initial))
                : OperationResult.Fail<ReleaseBaseline>(DiagnosticCodes.TagTargetMismatch,
                    "An initial release cannot use a tag target.");
        }

        if (tagTarget is not { } target || target == default)
        {
            return OperationResult.Fail<ReleaseBaseline>(DiagnosticCodes.ReleaseBaselineMissing,
                "Resolve the previous published tag before evaluating the release.");
        }

        if (manifest.DeclaredBase is { } declared && declared != target)
        {
            return OperationResult.Fail<ReleaseBaseline>(DiagnosticCodes.TagTargetMismatch,
                $"baseCommitOid '{declared}' does not match '{manifest.PreviousPublishedTag.Value.TagName}' target '{target}'.");
        }

        return OperationResult.Ok(new ReleaseBaseline(manifest, target));
    }
}
