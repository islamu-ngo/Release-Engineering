using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;

namespace Release.Cli.Commands;

internal sealed record ReleaseInputDirectory(string VersionTree, string Selected)
{
    public static OperationResult<ReleaseInputDirectory> Resolve(LoadedCommandContext context, SemVerVersion version, string? explicitDirectory)
    {
        if (explicitDirectory is not null && string.IsNullOrWhiteSpace(explicitDirectory))
        {
            return OperationResult<ReleaseInputDirectory>.Fail(
                DiagnosticCodes.ConfigPathInvalid, "Provide a nonempty --release-dir or omit it.", ExitCodeCategory.Usage);
        }

        string repository = context.RepositoryRoot;
        string tree = Path.Combine(repository, "eng", "release", "inputs");
        string selected = explicitDirectory is null ? Path.Combine(tree, version.Value) : Path.GetFullPath(explicitDirectory);
        string archive = Path.Combine(repository, context.Config.Changelog.ArchiveRoot.Value);
        string relative = Path.GetRelativePath(archive, selected);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            return OperationResult<ReleaseInputDirectory>.Fail(
                DiagnosticCodes.ConfigPathInvalid, "Author inputs must be outside the signed release archive.");
        }

        OperationResult safe = PathSafety.EnsureNoSymlinkOrReparsePointInChain(tree, repository);
        if (!safe.IsSuccess)
        {
            return OperationResult<ReleaseInputDirectory>.FailFrom(safe);
        }

        for (DirectoryInfo? current = new(Path.Combine(selected, "changes")); current is not null; current = current.Parent)
        {
            if (PathSafety.IsSymlinkOrReparsePoint(current.FullName))
            {
                return OperationResult<ReleaseInputDirectory>.Fail(
                    DiagnosticCodes.PathSymlinkRejected, "Release inputs and changes must be regular directories.");
            }

            if (current.FullName == repository)
            {
                break;
            }
        }

        return OperationResult<ReleaseInputDirectory>.Ok(new(tree, selected));
    }
}
