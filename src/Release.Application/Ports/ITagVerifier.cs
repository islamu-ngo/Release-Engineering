namespace Release.Application.Ports;

public interface ITagVerifier
{
    Task<OperationResult<VerifiedReleaseTagInfo>> VerifyAsync(
        string repositoryRoot, string rawTag, string rawEventSha, string allowedSignersPath,
        string? requiredSignerPrincipal = null, CancellationToken cancellationToken = default);
}
