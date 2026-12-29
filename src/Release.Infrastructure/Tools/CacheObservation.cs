namespace Release.Infrastructure.Tools;

// Only a missing component in an otherwise inspected chain permits transfer.
internal sealed record CacheObservation(string Path, ToolchainBinaryInfo? Verified)
{
    public OperationResult<ToolchainBinaryInfo> RequireVerified() => Verified is null
        ? OperationResult.Fail<ToolchainBinaryInfo>("toolchain_binary_missing",
            "Pinned tool is absent. Provision it with ensure-tools.", FailureKind.NotConfigured)
        : OperationResult.Ok(Verified);

    public static OperationResult<CacheObservation> Inspect(string root, ResolvedToolLockEntry entry)
    {
        string executable = ToolchainStore.ResolveExecutablePath(root, entry);
        try
        {
            string current = System.IO.Path.GetPathRoot(executable)!;
            foreach (string part in System.IO.Path.GetRelativePath(current, executable).Split(System.IO.Path.DirectorySeparatorChar))
            {
                current = System.IO.Path.Combine(current, part);
                FileAttributes attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return OperationResult.Fail<CacheObservation>(DiagnosticCodes.PathSymlinkRejected,
                        "Linked cache entries are forbidden.");
                }

                if (((attributes & FileAttributes.Directory) != 0) == (current == executable))
                {
                    return Unavailable();
                }
            }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return OperationResult.Ok(new CacheObservation(executable, null));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Unavailable();
        }

        var actual = ToolchainStore.ComputeFileSha256(executable);
        if (!actual.IsSuccess)
        {
            return OperationResult.FailFrom<CacheObservation>(actual);
        }

        if (!actual.Value.FixedTimeEquals(entry.ExecutableSha256))
        {
            return OperationResult.Fail<CacheObservation>("toolchain_sha256_mismatch",
                $"SHA-256 verification failed for '{entry.ToolName}'. Inspect the cache and select a fresh directory.");
        }

        ToolchainBinaryInfo binary = new(entry.ToolName, entry.Version, entry.Platform, executable, actual.Value);
        return OperationResult.Ok(new CacheObservation(executable, binary));
    }

    private static OperationResult<CacheObservation> Unavailable() =>
        OperationResult.Fail<CacheObservation>("toolchain_io_error", "Cannot inspect the tool cache.", FailureKind.NotConfigured);
}
