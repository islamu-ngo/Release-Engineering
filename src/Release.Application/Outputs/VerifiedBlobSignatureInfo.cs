namespace Release.Application.Outputs;

public sealed record VerifiedBlobSignatureInfo(
    string FilePath,
    string SignaturePath,
    OpenSshNamespace Namespace,
    string SignerPrincipal);
