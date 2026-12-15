using Release.Cli.Abstractions;
using Release.Cli.Primitives;

namespace Release.Cli.Configuration;

internal static class PathSafety
{
    public static bool Overlap(string first, string second) =>
        Contains(first, second) || Contains(second, first);

    private static bool Contains(string root, string candidate)
    {
        string relative = Path.GetRelativePath(root, candidate);
        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    public static OperationResult EnsureNoLinkedAncestor(string path)
    {
        for (DirectoryInfo? current = new(path); current is not null; current = current.Parent)
        {
            if (IsSymlinkOrReparsePoint(current.FullName))
            {
                return OperationResult.Fail(DiagnosticCodes.PathSymlinkRejected,
                    $"Linked input or output path '{current.FullName}' is forbidden.");
            }
        }

        return OperationResult.Ok();
    }

    public static OperationResult EnsureNoSymlinkOrReparsePointInChain(string fullPath, string stopAtRoot)
    {
        string normalizedRoot = Path.GetFullPath(stopAtRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedTarget = Path.GetFullPath(fullPath);

        if (IsSymlinkOrReparsePoint(normalizedRoot))
        {
            return OperationResult.Fail(
                "path_symlink_rejected",
                $"Root directory '{normalizedRoot}' is a symlink or reparse point.");
        }

        string relative = Path.GetRelativePath(normalizedRoot, normalizedTarget);
        if (string.Equals(relative, ".", StringComparison.Ordinal))
        {
            return OperationResult.Ok();
        }

        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            return OperationResult.Fail(
                "path_escape_rejected",
                $"Resolved path '{normalizedTarget}' escapes root directory '{normalizedRoot}'.");
        }

        string[] parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        string current = normalizedRoot;
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
            if (IsSymlinkOrReparsePoint(current))
            {
                return OperationResult.Fail(
                    "path_symlink_rejected",
                    $"Path segment '{current}' is a symlink or reparse point.");
            }
        }

        return OperationResult.Ok();
    }

    public static OperationResult<string> ResolveContainedPath(string rootDirectory, SafeRelativePath relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            return OperationResult<string>.Fail("path_root_invalid", "Root directory must be non-empty.");
        }

        string normalizedRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string[] segments = relativePath.Value.Split('/');
        string combined = normalizedRoot;
        foreach (string segment in segments)
        {
            combined = Path.Combine(combined, segment);
        }

        string resolved = Path.GetFullPath(combined);
        string requiredPrefix = normalizedRoot + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(requiredPrefix, StringComparison.Ordinal))
        {
            return OperationResult<string>.Fail(
                "path_escape_rejected",
                $"Path '{relativePath.Value}' escapes root directory '{normalizedRoot}'.");
        }

        OperationResult symlinkCheck = EnsureNoSymlinkOrReparsePointInChain(resolved, normalizedRoot);
        if (!symlinkCheck.IsSuccess)
        {
            return OperationResult<string>.Fail(symlinkCheck.DiagnosticCode!, symlinkCheck.Message!);
        }

        return OperationResult<string>.Ok(resolved);
    }

    public static async Task<OperationResult> WriteFileAtomicallyAsync(
        string destinationPath,
        ReadOnlyMemory<byte> content,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        string fullDestination = Path.GetFullPath(destinationPath);
        string? directory = Path.GetDirectoryName(fullDestination);
        if (string.IsNullOrEmpty(directory))
        {
            return OperationResult.Fail("path_invalid", $"Destination '{destinationPath}' has no parent directory.");
        }

        Directory.CreateDirectory(directory);

        if (!overwrite && File.Exists(fullDestination))
        {
            return OperationResult.Fail(
                "output_exists_no_clobber",
                $"Refusing to overwrite existing sealed output file '{fullDestination}'.");
        }

        string tempPath = Path.Combine(directory, $".islamu-tmp-{Guid.NewGuid():N}");
        try
        {
            await using (FileStream stream = new(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await stream.WriteAsync(content, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            if (!overwrite && File.Exists(fullDestination))
            {
                File.Delete(tempPath);
                return OperationResult.Fail(
                    "output_exists_no_clobber",
                    $"Refusing to overwrite existing sealed output file '{fullDestination}'.");
            }

            File.Move(tempPath, fullDestination, overwrite);
            return OperationResult.Ok();
        }
        catch (IOException ex) when (!overwrite && File.Exists(fullDestination))
        {
            TryDeleteTempFile(tempPath);
            return OperationResult.Fail(
                "output_exists_no_clobber",
                $"Refusing to overwrite existing output '{fullDestination}': {ex.Message}");
        }
        catch (IOException ex)
        {
            TryDeleteTempFile(tempPath);
            return OperationResult.Fail("io_write_failed", $"Failed writing '{fullDestination}': {ex.Message}");
        }
    }

    public static bool IsSymlinkOrReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            // Also detect dangling symlinks whose target does not exist
            FileInfo fileInfo = new(path);
            if (fileInfo.LinkTarget is not null)
            {
                return true;
            }

            return false;
        }

        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            return true;
        }

        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget is not null;
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of abandoned staging temp file.
        }
    }
}
