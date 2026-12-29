using System.Buffers;

namespace Release.Infrastructure.Tools;

internal sealed class ExecutableSelection(string executableName, string destinationPath)
{
    private const long MaximumExecutableBytes = 256L * 1024 * 1024;
    private const int StreamBufferBytes = 80 * 1024;
    private bool _copied;

    internal static OperationResult UnsafeEntry() =>
        OperationResult.Fail("toolchain_archive_unsafe_entry", "Tool archive contains an unsafe path or entry type.");

    internal static OperationResult InvalidArchive() =>
        OperationResult.Fail("toolchain_archive_invalid", "Tool archive is malformed or incomplete.");

    internal OperationResult<bool> Select(string name, bool regularFile)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith('/') || name.Contains('\\') || name.Contains(':')
            || name.Any(c => c < 0x20 || c == 0x7F) || name.Split('/').Contains("..", StringComparer.Ordinal))
        {
            return OperationResult.FailFrom<bool>(UnsafeEntry());
        }

        string normalized = name.TrimEnd('/');
        string basename = normalized[(normalized.LastIndexOf('/') + 1)..];
        if (!regularFile || !string.Equals(basename, executableName, StringComparison.Ordinal))
        {
            return OperationResult.Ok(false);
        }

        return _copied
            ? OperationResult.Fail<bool>("toolchain_archive_ambiguous", "Tool archive contains multiple matching executables.")
            : OperationResult.Ok(true);
    }

    internal async Task<OperationResult> CopyAsync(Stream? source, long length, CancellationToken cancellationToken)
    {
        if (source is null)
        {
            return InvalidArchive();
        }

        if (length > MaximumExecutableBytes)
        {
            return TooLarge();
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
        try
        {
            await using FileStream destination = new(destinationPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, StreamBufferBytes, useAsync: true);
            long totalBytes = 0;
            int bytesRead;
            while ((bytesRead = await source.ReadAsync(buffer.AsMemory(0, StreamBufferBytes), cancellationToken)) > 0)
            {
                totalBytes += bytesRead;
                if (totalBytes > MaximumExecutableBytes)
                {
                    return TooLarge();
                }

                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }

            if (totalBytes != length)
            {
                return InvalidArchive();
            }

            await destination.FlushAsync(cancellationToken);
            _copied = true;
            return OperationResult.Ok();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal OperationResult Complete() => _copied
        ? OperationResult.Ok()
        : OperationResult.Fail("toolchain_executable_not_found", "Tool archive contains no matching executable.");

    private static OperationResult TooLarge() =>
        OperationResult.Fail("toolchain_executable_too_large", $"Extracted executable exceeded {MaximumExecutableBytes} byte ceiling.");
}
