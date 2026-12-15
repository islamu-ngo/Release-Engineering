using Release.Cli.Policy;
using Release.Cli.Configuration;
using Release.Core.Values;

namespace Release.Cli.Commands;

internal sealed class ReleaseInputs : IReleaseInputs
{
    public OperationResult<ReleaseInputDirectory> Resolve(
        string repositoryRoot, ReleaseConfig config, SemVerVersion version, string? explicitDirectory)
    {
        if (explicitDirectory is not null && string.IsNullOrWhiteSpace(explicitDirectory))
        {
            return OperationResult.Fail<ReleaseInputDirectory>(
                DiagnosticCodes.ConfigPathInvalid, "Provide a nonempty --release-dir or omit it.", FailureKind.Usage);
        }

        string tree = Path.Combine(repositoryRoot, "eng", "release", "inputs");
        string selected = explicitDirectory is null ? Path.Combine(tree, version.Value) : Path.GetFullPath(explicitDirectory);
        string archive = Path.Combine(repositoryRoot, config.Changelog.ArchiveRoot.Value);
        string relative = Path.GetRelativePath(archive, selected);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            return OperationResult.Fail<ReleaseInputDirectory>(
                DiagnosticCodes.ConfigPathInvalid, "Author inputs must be outside the signed release archive.");
        }

        OperationResult safe = PathSafety.EnsureNoSymlinkOrReparsePointInChain(tree, repositoryRoot);
        if (!safe.IsSuccess)
        {
            return OperationResult.FailFrom<ReleaseInputDirectory>(safe);
        }

        for (DirectoryInfo? current = new(Path.Combine(selected, "changes")); current is not null; current = current.Parent)
        {
            if (PathSafety.IsSymlinkOrReparsePoint(current.FullName))
            {
                return OperationResult.Fail<ReleaseInputDirectory>(
                    DiagnosticCodes.PathSymlinkRejected, "Release inputs and changes must be regular directories.");
            }

            if (current.FullName == repositoryRoot)
            {
                break;
            }
        }

        return OperationResult.Ok<ReleaseInputDirectory>(new(tree, selected));
    }

    public OperationResult<ReleaseManifestInput> Load(string releaseDirectory, ReleasePolicy policy) =>
        new ReleaseInputValidator(policy).LoadAndValidate(releaseDirectory);

    public Task<OperationResult<IReadOnlyList<PublicationImage>>> LoadImagesAsync(
        PreparationRequest request, GitOid head, CancellationToken cancellationToken) =>
        new RenderingManifestLoader(request.Config.Deliverables, request.Version, head)
            .LoadImagesAsync(request.ImageManifest, cancellationToken);

    public Task<OperationResult<IReadOnlyList<PublicationPackage>>> LoadPackagesAsync(
        PreparationRequest request, GitOid head, CancellationToken cancellationToken) =>
        new RenderingManifestLoader(request.Config.Deliverables, request.Version, head)
            .LoadPackagesAsync(request.PackageManifest, cancellationToken);
}
