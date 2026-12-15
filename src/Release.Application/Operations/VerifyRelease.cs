namespace Release.Application.Operations;

public sealed class VerifyRelease(IArchiveReader archives, ISignatureVerifier verifier, IRepositoryFiles files)
{
    public async Task<OperationResult<VerifiedRelease>> ExecuteAsync(
        ReleaseConfig config, string repositoryRoot, string directory, SemVerVersion version,
        GitOid? expectedCommit, string? allowedSignersOverridePath, bool requireSignature, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var read = await archives.ReadAsync(config, directory, version, expectedCommit, cancellationToken);
        if (!read.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedRelease>(read);
        }

        VerifiedBundle bundle = read.Value!;
        if (!bundle.HasSignature)
        {
            return requireSignature
                ? OperationResult.Fail<VerifiedRelease>(DiagnosticCodes.ChecksumSignatureMissing, "Missing required SHA256SUMS.sig.")
                : OperationResult.Ok(new VerifiedRelease(bundle.Manifest, bundle.Checksums.Digest, Signer: null));
        }

        var signers = files.ResolvePath(repositoryRoot, config.Trust.AllowedSignersPath, allowedSignersOverridePath);
        if (!signers.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedRelease>(signers);
        }

        var signature = await verifier.VerifyAsync(bundle.Checksums, signaturePath: bundle.Checksums.FilePath + ".sig",
            allowedSignersPath: signers.Value!, expectedNamespace: config.Trust.ChecksumNamespace, cancellationToken);
        return signature.IsSuccess
            ? OperationResult.Ok(new VerifiedRelease(bundle.Manifest, bundle.Checksums.Digest, signature.Value!.SignerPrincipal))
            : OperationResult.FailFrom<VerifiedRelease>(signature);
    }
}
