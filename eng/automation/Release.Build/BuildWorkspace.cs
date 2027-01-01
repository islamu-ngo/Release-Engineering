namespace Release.Build;

internal sealed class BuildWorkspace : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("release-build-");
    public string Path => _directory.FullName;
    public bool CleanupFailed { get; private set; }

    public void Dispose()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                ClearGitAttributes();
            }

            _directory.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Report cleanup separately without replacing a dispatch failure.
            CleanupFailed = true;
            Console.Error.WriteLine("Release.Build: Workspace cleanup failed.");
        }
    }

    private void ClearGitAttributes()
    {
        // Windows refuses to delete read-only Git objects in private clones.
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false,
        };
        foreach (FileInfo file in _directory.EnumerateFiles("*", options))
        {
            if (file.IsReadOnly && file.FullName.Contains(@"\.git\objects\", StringComparison.OrdinalIgnoreCase))
            {
                file.IsReadOnly = false;
            }
        }
    }
}
