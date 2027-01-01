namespace Release.Application.Operations;

public sealed class SealRelease(IReleaseSealer sealer)
{
    public Task<OperationResult<SealedReleaseOutcome>> ExecuteAsync(
        ReleaseConfig config, ReleaseIdentity identity, string directory, string? preparedDirectory,
        string outputDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(outputDirectory)
            || (preparedDirectory is not null && string.IsNullOrWhiteSpace(preparedDirectory)))
        {
            return Task.FromResult(OperationResult.Fail<SealedReleaseOutcome>(DiagnosticCodes.ConfigPathInvalid,
                "Input and output directory arguments must be nonempty.", FailureKind.Usage));
        }

        return sealer.SealAsync(config, identity, directory, preparedDirectory, outputDirectory, cancellationToken);
    }
}
