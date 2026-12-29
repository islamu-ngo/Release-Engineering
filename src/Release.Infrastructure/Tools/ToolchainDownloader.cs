using System.Buffers;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Release.Infrastructure.Tools;

public sealed class ToolchainDownloader : IToolchainDownloader
{
    private const long MaximumArchiveBytes = 256L * 1024 * 1024;
    private const int StreamBufferBytes = 80 * 1024;

    private readonly ToolchainStore _store;
    private readonly HttpMessageHandler? _customHandler;

    private readonly TimeSpan _downloadTimeout;

    public ToolchainDownloader(ToolchainStore store, HttpMessageHandler? customHandler = null, TimeSpan? downloadTimeout = null)
    {
        _store = store;
        _customHandler = customHandler;
        _downloadTimeout = downloadTimeout ?? TimeSpan.FromMinutes(3);
    }

    public async Task<OperationResult<ToolchainBinaryInfo>> EnsureToolAsync(
        ResolvedToolLockEntry entry,
        string? cacheDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        string rootCache = _store.CacheRoot(cacheDirectory);
        var observed = CacheObservation.Inspect(rootCache, entry);
        if (!observed.IsSuccess)
        {
            return OperationResult.FailFrom<ToolchainBinaryInfo>(observed);
        }

        if (observed.Value!.Verified is { } cached)
        {
            return OperationResult.Ok(cached);
        }

        string stagingDir = Path.Combine(rootCache, $".staging-{entry.ToolName}-{Guid.NewGuid():N}");
        bool created = false;
        try
        {
            Directory.CreateDirectory(stagingDir);
            created = true;
            string archivePath = Path.Combine(stagingDir, entry.ArchiveName);
            OperationResult downloadResult = await DownloadAndVerifyArchiveAsync(entry, archivePath, cancellationToken);
            if (!downloadResult.IsSuccess)
            {
                return OperationResult.FailFrom<ToolchainBinaryInfo>(downloadResult);
            }

            string extractedExePath = Path.Combine(stagingDir, entry.ExecutableName);
            OperationResult extractResult = await ExtractExecutableSafelyAsync(entry, archivePath, extractedExePath, cancellationToken);
            if (!extractResult.IsSuccess)
            {
                return OperationResult.FailFrom<ToolchainBinaryInfo>(extractResult);
            }

            OperationResult<Sha256Digest> exeHash = ToolchainStore.ComputeFileSha256(extractedExePath);
            if (!exeHash.IsSuccess)
            {
                return OperationResult.FailFrom<ToolchainBinaryInfo>(exeHash);
            }

            if (!exeHash.Value.FixedTimeEquals(entry.ExecutableSha256))
            {
                return OperationResult.Fail<ToolchainBinaryInfo>(
                    "toolchain_sha256_mismatch",
                    $"Extracted executable '{entry.ExecutableName}' SHA-256 mismatch: expected '{entry.ExecutableSha256.Value}', got '{exeHash.Value.Value}'.");
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    extractedExePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var current = CacheObservation.Inspect(rootCache, entry);
            if (!current.IsSuccess)
            {
                return OperationResult.FailFrom<ToolchainBinaryInfo>(current);
            }

            if (current.Value!.Verified is { } winner)
            {
                return OperationResult.Ok(winner);
            }

            string finalPath = current.Value.Path;
            Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
            try
            {
                File.Move(extractedExePath, finalPath, overwrite: false);
            }
            catch (IOException) when (Path.Exists(finalPath))
            {
                // The concurrent winner must pass the same offline verification.
            }

            return _store.VerifyTool(entry, rootCache);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return OperationResult.Fail<ToolchainBinaryInfo>("toolchain_io_error", "Cannot write the tool cache.", FailureKind.NotConfigured);
        }
        finally
        {
            if (created)
            {
                TryDeleteDirectory(stagingDir);
            }
        }
    }

    private async Task<OperationResult> DownloadAndVerifyArchiveAsync(
        ResolvedToolLockEntry entry,
        string archivePath,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_downloadTimeout);
        try
        {
            return await TransferArchiveAsync(entry, archivePath, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return OperationResult.Fail("toolchain_download_timed_out",
                $"Download of '{entry.ToolName}' exceeded {_downloadTimeout}.", FailureKind.NotConfigured);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return OperationResult.Fail("toolchain_download_failed",
                $"Unable to transfer the archive for '{entry.ToolName}'.", FailureKind.NotConfigured);
        }
    }

    private async Task<OperationResult> TransferArchiveAsync(
        ResolvedToolLockEntry entry,
        string archivePath,
        CancellationToken cancellationToken)
    {
        using SocketsHttpHandler? ownedHandler = _customHandler is null
            ? new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            }
            : null;

        HttpMessageHandler activeHandler = _customHandler ?? ownedHandler!;
        using HttpClient client = new(activeHandler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        using HttpResponseMessage response = await client.GetAsync(
            entry.SourceUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return OperationResult.Fail(
                "toolchain_download_failed",
                $"Failed downloading '{entry.ToolName}': HTTP {(int)response.StatusCode}.",
                FailureKind.NotConfigured);
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
        try
        {
            await using Stream source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using FileStream destination = new(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, StreamBufferBytes, useAsync: true);
            using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            long totalBytes = 0;
            int bytesRead;
            while ((bytesRead = await source.ReadAsync(buffer.AsMemory(0, StreamBufferBytes), cancellationToken)) > 0)
            {
                totalBytes += bytesRead;
                if (totalBytes > MaximumArchiveBytes)
                {
                    return OperationResult.Fail(
                        "toolchain_archive_too_large",
                        $"Downloaded archive '{entry.ArchiveName}' exceeded {MaximumArchiveBytes} byte ceiling.");
                }

                hasher.AppendData(buffer, 0, bytesRead);
                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }

            await destination.FlushAsync(cancellationToken);

            Span<byte> digestBytes = stackalloc byte[SHA256.HashSizeInBytes];
            hasher.GetHashAndReset(digestBytes);
            Sha256Digest actualDigest = Sha256Digest.FromHashBytes(digestBytes);

            if (!actualDigest.FixedTimeEquals(entry.ArchiveSha256))
            {
                return OperationResult.Fail(
                    "toolchain_archive_sha256_mismatch",
                    $"Archive '{entry.ArchiveName}' SHA-256 mismatch: expected '{entry.ArchiveSha256.Value}', got '{actualDigest.Value}'.");
            }

            return OperationResult.Ok();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<OperationResult> ExtractExecutableSafelyAsync(
        ResolvedToolLockEntry entry,
        string archivePath,
        string destinationExePath,
        CancellationToken cancellationToken)
    {
        ExecutableSelection selection = new(entry.ExecutableName, destinationExePath);
        try
        {
            if (entry.ArchiveName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
                || entry.ArchiveName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
            {
                return await ExtractFromTarGzAsync(selection, archivePath, cancellationToken);
            }

            if (entry.ArchiveName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return await ExtractFromZipAsync(selection, archivePath, cancellationToken);
            }

            return OperationResult.Fail("toolchain_archive_unsupported", "Unsupported tool archive extension.");
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ExecutableSelection.InvalidArchive();
        }
    }

    private static async Task<OperationResult> ExtractFromTarGzAsync(
        ExecutableSelection selection,
        string archivePath,
        CancellationToken cancellationToken)
    {
        await using FileStream fileStream = File.OpenRead(archivePath);
        await using GZipStream gzipStream = new(fileStream, CompressionMode.Decompress);
        await using TarReader reader = new(gzipStream);

        TarEntry? tarEntry;
        while ((tarEntry = await reader.GetNextEntryAsync(copyData: false, cancellationToken)) is not null)
        {
            if (IsForbiddenTarEntryType(tarEntry.EntryType))
            {
                return ExecutableSelection.UnsafeEntry();
            }

            var selected = selection.Select(tarEntry.Name,
                tarEntry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile);
            if (!selected.IsSuccess)
            {
                return selected;
            }

            if (!selected.Value)
            {
                continue;
            }

            OperationResult copyResult = await selection.CopyAsync(tarEntry.DataStream, tarEntry.Length, cancellationToken);
            if (!copyResult.IsSuccess)
            {
                return copyResult;
            }
        }

        return selection.Complete();
    }

    private static async Task<OperationResult> ExtractFromZipAsync(
        ExecutableSelection selection,
        string archivePath,
        CancellationToken cancellationToken)
    {
        await using FileStream fileStream = File.OpenRead(archivePath);
        using ZipArchive archive = new(fileStream, ZipArchiveMode.Read);

        foreach (ZipArchiveEntry zipEntry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            uint unixMode = (uint)(zipEntry.ExternalAttributes >> 16);
            if ((unixMode & 0xF000) == 0xA000)
            {
                return ExecutableSelection.UnsafeEntry();
            }

            var selected = selection.Select(zipEntry.FullName, !zipEntry.FullName.EndsWith('/'));
            if (!selected.IsSuccess)
            {
                return selected;
            }

            if (!selected.Value)
            {
                continue;
            }

            await using Stream entryStream = await zipEntry.OpenAsync(cancellationToken);
            OperationResult copyResult = await selection.CopyAsync(entryStream, zipEntry.Length, cancellationToken);
            if (!copyResult.IsSuccess)
            {
                return copyResult;
            }
        }

        return selection.Complete();
    }

    private static bool IsForbiddenTarEntryType(TarEntryType type) =>
        type is TarEntryType.SymbolicLink
            or TarEntryType.HardLink
            or TarEntryType.BlockDevice
            or TarEntryType.CharacterDevice
            or TarEntryType.Fifo;

    private static void TryDeleteDirectory(string directoryPath)
    {
        try
        {
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of staging directory.
        }
    }
}
