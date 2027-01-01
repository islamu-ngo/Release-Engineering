namespace Release.Infrastructure.FileSystem;

public static class PathSafety
{
    internal static OperationResult EnsureCleanFlatDirectory(string directory)
    {
        OperationResult rootCheck = EnsureNoSymlinkOrReparsePointInChain(directory, directory);
        if (!rootCheck.IsSuccess)
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactSymlinkRejected, rootCheck.Message!);
        }

        string[] subdirs = Directory.GetDirectories(directory, "*", SearchOption.TopDirectoryOnly);
        if (subdirs.Length > 0)
        {
            return OperationResult.Fail(
                DiagnosticCodes.ArtifactExtraFileRejected,
                $"Unexpected subdirectory '{Path.GetFileName(subdirs[0])}' inside release artifact directory.");
        }

        foreach (string entry in Directory.GetFileSystemEntries(directory, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(entry);
            OperationResult<SafeRelativePath> safe = SafeRelativePath.Parse(name);
            if (!safe.IsSuccess)
            {
                return safe;
            }

            if (IsSymlinkOrReparsePoint(entry))
            {
                return OperationResult.Fail(
                    DiagnosticCodes.ArtifactSymlinkRejected,
                    $"Symlink or reparse point '{name}' is forbidden inside release artifact directory.");
            }
        }

        return OperationResult.Ok();
    }

    public static bool Overlap(string first, string second) =>
        Contains(first, second) || Contains(second, first);

    private static bool Contains(string root, string candidate) =>
        !EscapesRoot(Path.GetRelativePath(root, candidate));

    private static bool EscapesRoot(string relative) =>
        Path.IsPathRooted(relative) || relative == ".."
        || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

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
                DiagnosticCodes.PathSymlinkRejected,
                $"Root directory '{normalizedRoot}' is a symlink or reparse point.");
        }

        string relative = Path.GetRelativePath(normalizedRoot, normalizedTarget);
        if (string.Equals(relative, ".", StringComparison.Ordinal))
        {
            return OperationResult.Ok();
        }

        if (EscapesRoot(relative))
        {
            return OperationResult.Fail(
                DiagnosticCodes.PathEscapeRejected,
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
                    DiagnosticCodes.PathSymlinkRejected,
                    $"Path segment '{current}' is a symlink or reparse point.");
            }
        }

        return OperationResult.Ok();
    }

    public static OperationResult<string> ResolveContainedPath(string rootDirectory, SafeRelativePath relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            return OperationResult.Fail<string>(DiagnosticCodes.PathRootInvalid, "Root directory must be non-empty.");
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
            return OperationResult.Fail<string>(
                DiagnosticCodes.PathEscapeRejected,
                $"Path '{relativePath.Value}' escapes root directory '{normalizedRoot}'.");
        }

        OperationResult symlinkCheck = EnsureNoSymlinkOrReparsePointInChain(resolved, normalizedRoot);
        if (!symlinkCheck.IsSuccess)
        {
            return OperationResult.FailFrom<string>(symlinkCheck);
        }

        return OperationResult.Ok<string>(resolved);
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
            return OperationResult.Fail(DiagnosticCodes.PathInvalid, $"Destination '{destinationPath}' has no parent directory.");
        }

        if (!overwrite && Path.Exists(fullDestination))
        {
            return OperationResult.Fail(
                DiagnosticCodes.OutputExistsNoClobber,
                $"Refusing to overwrite existing sealed output file '{fullDestination}'.");
        }

        try
        {
            return await StageFileAsync(fullDestination, content, temporary =>
            {
                File.Move(temporary, fullDestination, overwrite);
                return Task.FromResult(OperationResult.Ok());
            }, cancellationToken);
        }
        catch (IOException) when (!overwrite && Path.Exists(fullDestination))
        {
            return OperationResult.Fail(
                DiagnosticCodes.OutputExistsNoClobber,
                "Another writer already created the destination.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail(DiagnosticCodes.IoWriteFailed, "Cannot write the requested output.", FailureKind.NotConfigured);
        }
    }

    internal static async Task<OperationResult> StageFileAsync(
        string destination, ReadOnlyMemory<byte> content, Func<string, Task<OperationResult>> promote,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        string temporary = Path.Combine(parent, $".islamu-tmp-{Guid.NewGuid():N}");
        FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        bool ownsTemporary = true;
        try
        {
            await using (stream)
            {
                await stream.WriteAsync(content, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var result = await promote(temporary);
            ownsTemporary = !result.IsSuccess;
            return result;
        }
        finally
        {
            if (ownsTemporary)
            {
                TryDeleteTempFile(temporary);
            }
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of abandoned staging temp file.
        }
    }
}
