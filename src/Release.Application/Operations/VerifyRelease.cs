namespace Release.Application.Operations;

public sealed class VerifyRelease(IArchiveReader archives, ISignatureVerifier verifier, IRepositoryFiles files)
{
    public async Task<OperationResult<VerifiedRelease>> VerifyStandaloneAsync(
        ReleaseConfig config, string repositoryRoot, StandaloneVerificationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        var read = await archives.ReadAsync(config, request.Directory, request.Identity.Version, request.Identity.Commit, cancellationToken);
        if (!read.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedRelease>(read);
        }

        VerifiedBundle bundle = read.Value!;
        if (!bundle.HasSignature && !request.RequireSignature)
        {
            return OperationResult.Ok(new VerifiedRelease(bundle.Manifest, bundle.Checksums.Digest, Signer: null));
        }

        var signature = await VerifySignatureAsync(bundle, config, repositoryRoot, request.AllowedSignersOverridePath, cancellationToken);
        return signature.IsSuccess
            ? OperationResult.Ok(new VerifiedRelease(bundle.Manifest, bundle.Checksums.Digest, signature.Value!.SignerPrincipal))
            : OperationResult.FailFrom<VerifiedRelease>(signature);
    }

    internal async Task<OperationResult<SignedArchive>> VerifyArchiveAsync(
        ReleaseConfig config, string repositoryRoot, ArchiveVerificationRequest request, CancellationToken cancellationToken)
    {
        var read = await archives.ReadAsync(config, request.Directory, request.Version, expectedCommit: null, cancellationToken);
        if (!read.IsSuccess)
        {
            return OperationResult.FailFrom<SignedArchive>(read);
        }

        VerifiedBundle bundle = read.Value!;
        var signature = await VerifySignatureAsync(bundle, config, repositoryRoot, request.AllowedSignersOverridePath, cancellationToken);
        return signature.IsSuccess
            ? OperationResult.Ok(new SignedArchive(bundle.Manifest, bundle.Checksums.Digest))
            : OperationResult.FailFrom<SignedArchive>(signature);
    }

    private async Task<OperationResult<VerifiedBlobSignatureInfo>> VerifySignatureAsync(
        VerifiedBundle bundle, ReleaseConfig config, string repositoryRoot, string? allowedSignersOverridePath,
        CancellationToken cancellationToken)
    {
        if (!bundle.HasSignature)
        {
            return OperationResult.Fail<VerifiedBlobSignatureInfo>(DiagnosticCodes.ChecksumSignatureMissing, "Missing required SHA256SUMS.sig.");
        }

        var signers = files.ResolvePath(repositoryRoot, config.Trust.AllowedSignersPath, allowedSignersOverridePath);
        if (!signers.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedBlobSignatureInfo>(signers);
        }

        return await verifier.VerifyAsync(bundle.Checksums, signaturePath: bundle.Checksums.FilePath + ".sig",
            allowedSignersPath: signers.Value!, expectedNamespace: config.Trust.ChecksumNamespace, cancellationToken);
    }
}
