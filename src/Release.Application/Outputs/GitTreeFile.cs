namespace Release.Application.Outputs;

public sealed record GitTreeFile(SafeRelativePath Path, GitOid? BlobOid)
{
    public bool HasSameContent(GitTreeFile other) =>
        BlobOid is { } oid && oid != default && other is not null && oid == other.BlobOid;
}
