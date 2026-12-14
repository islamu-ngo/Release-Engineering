using Release.Cli.Primitives;

namespace Release.Cli.Trust.Models;

internal sealed record VerifiedReleaseTagInfo(
    string TagName,
    SemVerVersion Version,
    GitOid TargetCommitOid,
    GitOid TagObjectOid,
    string SignerPrincipal);
