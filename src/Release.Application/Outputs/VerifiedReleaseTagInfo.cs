namespace Release.Application.Outputs;

public sealed record VerifiedReleaseTagInfo(
    string TagName,
    SemVerVersion Version,
    GitOid TargetCommitOid,
    GitOid TagObjectOid,
    string SignerPrincipal);
