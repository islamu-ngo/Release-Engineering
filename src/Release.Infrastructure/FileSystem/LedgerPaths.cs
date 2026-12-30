namespace Release.Infrastructure.FileSystem;

internal sealed class LedgerPaths
{
    private LedgerPaths(string page, string manifest, string? archive)
    {
        Page = page;
        Manifest = manifest;
        Archive = archive;
    }

    public string Page { get; }
    public string Manifest { get; }
    public string? Archive { get; }

    public static OperationResult<LedgerPaths> Resolve(ChangelogConfig config, string repositoryRoot, string? archiveOverride)
    {
        if (archiveOverride is not null && string.IsNullOrWhiteSpace(archiveOverride))
        {
            return Invalid();
        }

        string root = Path.GetFullPath(repositoryRoot);
        string page = Path.GetFullPath(config.PublicPage.Value, root);
        string manifest = Path.GetFullPath(config.ManifestPath.Value, root);
        string configured = Path.GetFullPath(config.ArchiveRoot.Value, root);
        string selected = archiveOverride is null ? configured : Path.TrimEndingDirectorySeparator(Path.GetFullPath(archiveOverride));

        if (page.Any(char.IsControl) || manifest.Any(char.IsControl)
            || Overlaps(page, manifest) || Overlaps(page, configured) || Overlaps(manifest, configured)
            || Overlaps(page, selected) || Overlaps(manifest, selected)
            || !ValidChain(page, directory: false) || !ValidChain(manifest, directory: false)
            || !ValidChain(configured, directory: true) || !ValidChain(selected, directory: true))
        {
            return Invalid();
        }

        bool present = Attributes(selected) is not null;
        if (!present && archiveOverride is not null)
        {
            return OperationResult.Fail<LedgerPaths>(DiagnosticCodes.ChangelogUnavailable,
                "The explicitly selected archive is missing.", FailureKind.NotConfigured);
        }

        return OperationResult.Ok(new LedgerPaths(page, manifest, present ? selected : null));
    }

    private static OperationResult<LedgerPaths> Invalid() =>
        OperationResult.Fail<LedgerPaths>(DiagnosticCodes.ChangelogLayoutInvalid,
            "Use distinct, unlinked ledger files without control characters outside both archive roots. Archive roots must be directories.");

    private static bool Overlaps(string left, string right) =>
        IsAncestor(left, right) || IsAncestor(right, left);

    private static bool IsAncestor(string parent, string path) =>
        path.StartsWith(parent, StringComparison.OrdinalIgnoreCase) &&
        (path.Length == parent.Length || Path.EndsInDirectorySeparator(parent) || path[parent.Length] == Path.DirectorySeparatorChar);

    // Missing components are allowed; an inaccessible component is not a missing one.
    public static bool ValidChain(string path, bool directory)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Attributes(current) is { } attributes &&
                ((attributes & FileAttributes.ReparsePoint) != 0 || attributes.HasFlag(FileAttributes.Directory) != directory))
            {
                return false;
            }

            directory = true;
        }

        return true;
    }

    public static FileAttributes? Attributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
