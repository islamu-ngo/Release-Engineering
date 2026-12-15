using Release.Core.Diagnostics;

namespace Release.Core.Values;

public sealed class ReleaseIdentity
{
    private ReleaseIdentity(SemVerVersion version, GitOid commit)
    {
        Version = version;
        Commit = commit;
    }

    public SemVerVersion Version { get; }
    public GitOid Commit { get; }

    public static OperationResult<ReleaseIdentity> Parse(string? version, string? tag, string? commit)
    {
        var parsed = SemVerVersion.Parse(version);
        if (!parsed.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseIdentity>(parsed);
        }

        var tagged = SemVerVersion.ParseTag(tag);
        if (!tagged.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseIdentity>(tagged);
        }

        var oid = GitOid.Parse(commit);
        return oid.IsSuccess
            ? Create(parsed.Value, tagged.Value, oid.Value)
            : OperationResult.FailFrom<ReleaseIdentity>(oid);
    }

    public static OperationResult<ReleaseIdentity> Create(SemVerVersion version, SemVerVersion tagVersion, GitOid commit)
    {
        if (version == default || tagVersion == default || version != tagVersion || commit == default)
        {
            return OperationResult.Fail<ReleaseIdentity>(DiagnosticCodes.ArtifactDigestMismatch,
                "A release requires a commit and an exact version/tag match, including build metadata.");
        }

        return OperationResult.Ok<ReleaseIdentity>(new ReleaseIdentity(version, commit));
    }
}
