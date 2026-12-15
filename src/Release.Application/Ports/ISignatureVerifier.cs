namespace Release.Application.Ports;

public interface ISignatureVerifier
{
    Task<OperationResult<VerifiedBlobSignatureInfo>> VerifyAsync(
        IChecksumEvidence payload, string signaturePath, string allowedSignersPath,
        OpenSshNamespace expectedNamespace, CancellationToken cancellationToken = default);
}
