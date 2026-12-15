using System.Text;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;

namespace Release.Cli.Sealing;

internal sealed class CapturedMetadata
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private CapturedMetadata(string path, byte[] bytes)
    {
        FilePath = path;
        Text = StrictUtf8.GetString(bytes);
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
                return OperationResult<CapturedMetadata>.Fail(DiagnosticCodes.ArtifactSymlinkRejected, safe.Message!);
            }

            await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, options: FileOptions.Asynchronous | FileOptions.SequentialScan);
            long length = stream.Length;
            if (length > maximumBytes || length > Array.MaxLength)
            {
                return OperationResult<CapturedMetadata>.Fail(DiagnosticCodes.ArtifactSizeCeilingExceeded,
                    $"Metadata '{Path.GetFileName(path)}' exceeds the {maximumBytes} byte ceiling.");
            }

            byte[] bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellationToken);
            if (await stream.ReadAsync(new byte[1], cancellationToken) != 0)
            {
                return OperationResult<CapturedMetadata>.Fail(DiagnosticCodes.ArtifactDigestMismatch,
                    $"Metadata '{Path.GetFileName(path)}' grew during capture.");
            }

            return OperationResult<CapturedMetadata>.Ok(new CapturedMetadata(path, bytes));
        }
        catch (DecoderFallbackException)
        {
            return OperationResult<CapturedMetadata>.Fail(DiagnosticCodes.ArtifactDigestMismatch,
                $"Metadata '{Path.GetFileName(path)}' is not valid UTF-8.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<CapturedMetadata>.Fail(DiagnosticCodes.ArtifactMissing,
                $"Cannot capture metadata '{Path.GetFileName(path)}': {ex.Message}");
        }
    }
}
