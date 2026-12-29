using System.Text;

namespace Release.Infrastructure.FileSystem;

internal sealed record BoundedText(string Text, int SizeBytes)
{
    internal const int MaximumBytes = 1024 * 1024;
    private static readonly UTF8Encoding Strict = new(false, true);

    internal static OperationResult Check(string text, long limit)
    {
        try
        {
            return Strict.GetByteCount(text) <= limit ? OperationResult.Ok() : TooLarge();
        }
        catch (EncoderFallbackException)
        {
            return InvalidEncoding();
        }
    }

    internal static OperationResult<BoundedText> ReadFile(string path, long limit = MaximumBytes)
    {
        try
        {
            if (PathSafety.IsSymlinkOrReparsePoint(path))
            {
                return OperationResult.Fail<BoundedText>(DiagnosticCodes.PathSymlinkRejected, "Linked inputs are forbidden.");
            }

            using FileStream stream = File.OpenRead(path);
            return Read(stream, limit);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return OperationResult.Fail<BoundedText>(DiagnosticCodes.ConfigNotFound, "Input file not found.", FailureKind.NotConfigured);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<BoundedText>("config_unreadable", "Cannot read input file.", FailureKind.NotConfigured);
        }
    }

    internal static OperationResult<BoundedText> Read(Stream stream, long limit = MaximumBytes)
    {
        long length = stream.Length;
        if (length > limit || length > Array.MaxLength)
        {
            return TooLarge();
        }

        byte[] bytes = new byte[(int)length];
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (EndOfStreamException)
        {
            return Changed();
        }

        return stream.ReadByte() == -1 ? Decode(bytes) : Changed();
    }

    internal static string DecodeExact(ReadOnlySpan<byte> bytes) => Strict.GetString(bytes);

    private static OperationResult<BoundedText> Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var content = bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;
            return OperationResult.Ok(new BoundedText(DecodeExact(content), bytes.Length));
        }
        catch (DecoderFallbackException)
        {
            return InvalidEncoding();
        }
    }

    private static OperationResult<BoundedText> InvalidEncoding() =>
        OperationResult.Fail<BoundedText>("input_invalid_utf8", "Input must contain valid UTF-8.");

    private static OperationResult<BoundedText> Changed() =>
        OperationResult.Fail<BoundedText>("input_changed", "Input length changed while reading.");

    private static OperationResult<BoundedText> TooLarge() =>
        OperationResult.Fail<BoundedText>(DiagnosticCodes.ConfigTooLarge, "Input exceeds its byte limit.");
}
