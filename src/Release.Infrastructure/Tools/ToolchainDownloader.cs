using System.Buffers;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Release.Infrastructure.Tools;

public sealed class ToolchainDownloader : IToolchainDownloader
{
    private const long MaximumArchiveBytes = 256L * 1024 * 1024;
    private const long MaximumExecutableBytes = 256L * 1024 * 1024;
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
        string toolName,
        string? cacheDirectory = null,
        string? platform = null,
        string? overrideLockPath = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var selected = _store.ResolveLockEntry(toolName, platform, overrideLockPath);
        if (!selected.IsSuccess)
        {
            return OperationResult.FailFrom<ToolchainBinaryInfo>(selected);
        }

        string rootCache = Path.GetFullPath(string.IsNullOrWhiteSpace(cacheDirectory) ? _store.ResolveDefaultCacheDirectory() : cacheDirectory);
        return await EnsureEntryAsync(rootCache, selected.Value!, cancellationToken);
    }

    internal async Task<OperationResult<ToolchainBinaryInfo>> EnsureEntryAsync(
        string rootCache, ResolvedToolLockEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

            return ToolchainStore.VerifyEntry(rootCache, entry);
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

    private static Task<OperationResult> ExtractExecutableSafelyAsync(
        ResolvedToolLockEntry entry,
        string archivePath,
        string destinationExePath,
        CancellationToken cancellationToken)
    {
        if (entry.ArchiveName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || entry.ArchiveName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractFromTarGzAsync(entry.ExecutableName, archivePath, destinationExePath, cancellationToken);
        }

        if (entry.ArchiveName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractFromZipAsync(entry.ExecutableName, archivePath, destinationExePath, cancellationToken);
        }

        return Task.FromResult(OperationResult.Fail(
            "toolchain_archive_unsupported",
            $"Unsupported archive extension for '{entry.ArchiveName}'."));
    }

    private static async Task<OperationResult> ExtractFromTarGzAsync(
        string executableName,
        string archivePath,
        string destinationExePath,
        CancellationToken cancellationToken)
    {
        await using FileStream fileStream = File.OpenRead(archivePath);
        await using GZipStream gzipStream = new(fileStream, CompressionMode.Decompress);
        await using TarReader reader = new(gzipStream);

        bool foundExecutable = false;
        TarEntry? tarEntry;
        while ((tarEntry = await reader.GetNextEntryAsync(copyData: false, cancellationToken)) is not null)
        {
            if (IsForbiddenTarEntryType(tarEntry.EntryType))
            {
                return OperationResult.Fail(
                    "toolchain_archive_unsafe_entry",
                    $"Tar archive contains forbidden entry type '{tarEntry.EntryType}' at '{tarEntry.Name}'.");
            }

            OperationResult pathCheck = ValidateArchiveEntryName(tarEntry.Name);
            if (!pathCheck.IsSuccess)
            {
                return pathCheck;
            }

            if (tarEntry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
            {
                continue;
            }

            string normalized = NormalizeArchivePath(tarEntry.Name);
            string baseName = normalized.Contains('/', StringComparison.Ordinal)
                ? normalized[(normalized.LastIndexOf('/') + 1)..]
                : normalized;

            if (!string.Equals(baseName, executableName, StringComparison.Ordinal))
            {
                continue;
            }

            if (foundExecutable)
            {
                return OperationResult.Fail(
                    "toolchain_archive_ambiguous",
                    $"Archive contains multiple entries named '{executableName}'.");
            }

            if (tarEntry.DataStream is null)
            {
                return OperationResult.Fail(
                    "toolchain_archive_invalid",
                    $"Tar entry '{tarEntry.Name}' has no data stream.");
            }

            OperationResult copyResult = await CopyStreamBoundedAsync(tarEntry.DataStream, destinationExePath, cancellationToken);
            if (!copyResult.IsSuccess)
            {
                return copyResult;
            }

            foundExecutable = true;
        }

        return foundExecutable
            ? OperationResult.Ok()
            : OperationResult.Fail(
                "toolchain_executable_not_found",
                $"Executable '{executableName}' was not found in archive '{Path.GetFileName(archivePath)}'.");
    }

    private static async Task<OperationResult> ExtractFromZipAsync(
        string executableName,
        string archivePath,
        string destinationExePath,
        CancellationToken cancellationToken)
    {
        await using FileStream fileStream = File.OpenRead(archivePath);
        using ZipArchive archive = new(fileStream, ZipArchiveMode.Read);

        bool foundExecutable = false;
        foreach (ZipArchiveEntry zipEntry in archive.Entries)
        {
            uint unixMode = (uint)(zipEntry.ExternalAttributes >> 16);
            if ((unixMode & 0xF000) == 0xA000)
            {
                return OperationResult.Fail(
                    "toolchain_archive_unsafe_entry",
                    $"Zip archive contains forbidden symlink entry '{zipEntry.FullName}'.");
            }

            OperationResult pathCheck = ValidateArchiveEntryName(zipEntry.FullName);
            if (!pathCheck.IsSuccess)
            {
                return pathCheck;
            }

            if (zipEntry.FullName.EndsWith('/'))
            {
                continue;
            }

            string normalized = NormalizeArchivePath(zipEntry.FullName);
            string baseName = normalized.Contains('/', StringComparison.Ordinal)
                ? normalized[(normalized.LastIndexOf('/') + 1)..]
                : normalized;

            if (!string.Equals(baseName, executableName, StringComparison.Ordinal))
            {
                continue;
            }

            if (foundExecutable)
            {
                return OperationResult.Fail(
                    "toolchain_archive_ambiguous",
                    $"Zip archive contains multiple entries named '{executableName}'.");
            }

            await using Stream entryStream = await zipEntry.OpenAsync(cancellationToken);
            OperationResult copyResult = await CopyStreamBoundedAsync(entryStream, destinationExePath, cancellationToken);
            if (!copyResult.IsSuccess)
            {
                return copyResult;
            }

            foundExecutable = true;
        }

        return foundExecutable
            ? OperationResult.Ok()
            : OperationResult.Fail(
                "toolchain_executable_not_found",
                $"Executable '{executableName}' was not found in archive '{Path.GetFileName(archivePath)}'.");
    }

    private static bool IsForbiddenTarEntryType(TarEntryType type) =>
        type is TarEntryType.SymbolicLink
            or TarEntryType.HardLink
            or TarEntryType.BlockDevice
            or TarEntryType.CharacterDevice
            or TarEntryType.Fifo;

    private static OperationResult ValidateArchiveEntryName(string rawName)
    {
        if (string.IsNullOrEmpty(rawName)
            || rawName.StartsWith('/')
            || rawName.Contains('\\', StringComparison.Ordinal)
            || rawName.Contains(':', StringComparison.Ordinal))
        {
            return OperationResult.Fail(
                "toolchain_archive_unsafe_entry",
                $"Archive entry '{rawName}' uses an unsafe absolute or platform-specific path.");
        }

        string trimmed = NormalizeArchivePath(rawName);
        if (string.IsNullOrEmpty(trimmed))
        {
            return OperationResult.Ok();
        }

        string[] segments = trimmed.Split('/');
        if (segments.Any(s => string.Equals(s, "..", StringComparison.Ordinal) || s.Any(c => c < 0x20 || c == 0x7F)))
        {
            return OperationResult.Fail(
                "toolchain_archive_unsafe_entry",
                $"Archive entry '{rawName}' contains path traversal or control characters.");
        }

        return OperationResult.Ok();
    }

    private static string NormalizeArchivePath(string rawName)
    {
        string normalized = rawName;
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized.TrimEnd('/');
    }

    private static async Task<OperationResult> CopyStreamBoundedAsync(
        Stream source,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
        try
        {
            await using FileStream destination = new(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, StreamBufferBytes, useAsync: true);
            long totalBytes = 0;
            int bytesRead;
            while ((bytesRead = await source.ReadAsync(buffer.AsMemory(0, StreamBufferBytes), cancellationToken)) > 0)
            {
                totalBytes += bytesRead;
                if (totalBytes > MaximumExecutableBytes)
                {
                    return OperationResult.Fail(
                        "toolchain_executable_too_large",
                        $"Extracted executable exceeded {MaximumExecutableBytes} byte ceiling.");
                }

                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            }

            await destination.FlushAsync(cancellationToken);
            return OperationResult.Ok();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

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
