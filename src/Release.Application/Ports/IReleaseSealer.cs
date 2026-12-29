namespace Release.Application.Ports;

/// <summary>Seals staged artifacts for a release identity. Reading historical archives is a separate capability.</summary>
public interface IReleaseSealer
{
    Task<OperationResult<SealedReleaseOutcome>> SealAsync(
        ReleaseConfig config, ReleaseIdentity identity, string directory, string? preparedDirectory,
        string outputDirectory, CancellationToken cancellationToken);
}
