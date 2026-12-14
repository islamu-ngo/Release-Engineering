using System.Buffers;
using System.Security.Cryptography;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;

namespace Release.Cli.Sealing;

internal static class StreamingFileHasher
{
    private const int ChunkBytes = 80 * 1024;

    public static async Task<OperationResult<(Sha256Digest Digest, long SizeBytes)>> HashAndOptionallyStageAsync(
        string sourcePath,
        string sourceRoot,
        string? destinationPath,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        OperationResult symlinkCheck = PathSafety.EnsureNoSymlinkOrReparsePointInChain(sourcePath, sourceRoot);
        if (!symlinkCheck.IsSuccess)
        {
            return OperationResult<(Sha256Digest, long)>.Fail(DiagnosticCodes.ArtifactSymlinkRejected, symlinkCheck.Message!);
        }

        if (!File.Exists(sourcePath))
        {
            return OperationResult<(Sha256Digest, long)>.Fail(
                DiagnosticCodes.ArtifactMissing,
                $"Declared artifact '{sourcePath}' does not exist.");
        }

        string? tempOutputPath = null;
        if (destinationPath is not null)
        {
            if (File.Exists(destinationPath))
            {
                return OperationResult<(Sha256Digest, long)>.Fail(
                    DiagnosticCodes.OutputExistsNoClobber,
                    $"Refusing to clobber existing sealed output '{destinationPath}'.");
            }

            string outDir = Path.GetDirectoryName(destinationPath)!;
            Directory.CreateDirectory(outDir);
            tempOutputPath = Path.Combine(outDir, $".islamu-seal-{Guid.NewGuid():N}");
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkBytes);
        try
        {
            await using FileStream source = new(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                ChunkBytes,
                FileOptions.SequentialScan | FileOptions.Asynchronous);

            await using FileStream? destination = tempOutputPath is not null
                ? new FileStream(tempOutputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, ChunkBytes, useAsync: true)
                : null;

            using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            long totalBytes = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, ChunkBytes), cancellationToken)) > 0)
            {
                totalBytes += read;
                if (totalBytes > maximumBytes)
                {
                    if (destination is not null)
                    {
                        await destination.DisposeAsync();
                        TryDeleteFile(tempOutputPath);
                    }

                    return OperationResult<(Sha256Digest, long)>.Fail(
                        DiagnosticCodes.ArtifactSizeCeilingExceeded,
                        $"Artifact '{Path.GetFileName(sourcePath)}' exceeds tier ceiling of {maximumBytes} bytes.");
                }

                hasher.AppendData(buffer, 0, read);
                if (destination is not null)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            if (destination is not null)
            {
                await destination.FlushAsync(cancellationToken);
                await destination.DisposeAsync();
                File.Move(tempOutputPath!, destinationPath!, overwrite: false);
                tempOutputPath = null;
            }

            Span<byte> hashBytes = stackalloc byte[SHA256.HashSizeInBytes];
            hasher.GetHashAndReset(hashBytes);
            return OperationResult<(Sha256Digest, long)>.Ok((Sha256Digest.FromHashBytes(hashBytes), totalBytes));
        }
        catch (IOException ex)
        {
            TryDeleteFile(tempOutputPath);
            return OperationResult<(Sha256Digest, long)>.Fail(
                DiagnosticCodes.OutputExistsNoClobber,
                $"I/O error while streaming '{Path.GetFileName(sourcePath)}': {ex.Message}");
        }
        finally
        {
            TryDeleteFile(tempOutputPath);
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of abandoned staging file.
        }
    }
}
