using Release.Cli.Primitives;

namespace Release.Cli.Trust.Models;

internal sealed record VerifiedBlobSignatureInfo(
    string FilePath,
    string SignaturePath,
    OpenSshNamespace Namespace,
    string SignerPrincipal);
