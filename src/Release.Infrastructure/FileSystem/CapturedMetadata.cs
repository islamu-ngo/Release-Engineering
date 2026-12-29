namespace Release.Infrastructure.FileSystem;

internal sealed class CapturedMetadata : IChecksumEvidence
{
    private CapturedMetadata(string path, byte[] bytes)
    {
        FilePath = path;
        // Signed text must preserve every byte, including an unexpected BOM.
        Text = BoundedText.DecodeExact(bytes);
        Digest = Sha256Digest.Compute(bytes);
        SizeBytes = bytes.Length;
    }

    public string FilePath { get; }
    public string Text { get; }
    public Sha256Digest Digest { get; }
    public int SizeBytes { get; }

    public static async Task<OperationResult<CapturedMetadata>> ReadAsync(
        string path, string root, long maximumBytes, CancellationToken cancellationToken)
    {
        try
        {
            OperationResult safe = PathSafety.EnsureNoSymlinkOrReparsePointInChain(path, root);
            if (!safe.IsSuccess)
            {
                return OperationResult.Fail<CapturedMetadata>(DiagnosticCodes.ArtifactSymlinkRejected, safe.Message!);
            }

            await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, options: FileOptions.Asynchronous | FileOptions.SequentialScan);
            long length = stream.Length;
            if (length > maximumBytes || length > Array.MaxLength)
            {
                return OperationResult.Fail<CapturedMetadata>(DiagnosticCodes.ArtifactSizeCeilingExceeded,
                    $"Metadata '{Path.GetFileName(path)}' exceeds the {maximumBytes} byte ceiling.");
            }

            byte[] bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellationToken);
            if (await stream.ReadAsync(new byte[1], cancellationToken) != 0)
            {
                return OperationResult.Fail<CapturedMetadata>(DiagnosticCodes.ArtifactDigestMismatch,
                    $"Metadata '{Path.GetFileName(path)}' grew during capture.");
            }

            return OperationResult.Ok(new CapturedMetadata(path, bytes));
        }
        catch (System.Text.DecoderFallbackException)
        {
            return OperationResult.Fail<CapturedMetadata>(DiagnosticCodes.ArtifactDigestMismatch, "Metadata is not valid UTF-8.");
        }
        catch (EndOfStreamException)
        {
            return OperationResult.Fail<CapturedMetadata>(DiagnosticCodes.ArtifactDigestMismatch, "Metadata shrank during capture.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<CapturedMetadata>(DiagnosticCodes.ArtifactMissing,
                $"Cannot capture metadata '{Path.GetFileName(path)}': {ex.Message}");
        }
    }
}
