using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Release.Infrastructure.FileSystem;

public sealed class ReleaseWorkspace : IArtifactStore, IArchiveReader
{
    public Task<OperationResult<SealedReleaseOutcome>> SealAsync(
        ReleaseConfig config, ReleaseIdentity identity, string directory, string? preparedDirectory,
        string outputDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return new ReleaseArtifactSealer(config).SealAsync(directory, identity.Version, identity.Commit,
            outputDirectory, preparedDirectory, cancellationToken);
    }

    public Task<OperationResult<ReleasePackageManifestDocument>> BuildPackagesAsync(
        DeliverablesConfig deliverables, string directory, SemVerVersion version, GitOid commit, CancellationToken cancellationToken) =>
        new ReleasePackageManifestBuilder(deliverables).BuildAsync(directory, version, commit, cancellationToken);

    public Task<OperationResult<VerifiedBundle>> ReadAsync(
        ReleaseConfig config, string directory, SemVerVersion version, GitOid? expectedCommit, CancellationToken cancellationToken) =>
        new ReleaseArtifactSealer(config).VerifySealedDirectoryAsync(directory, version, expectedCommit, cancellationToken);

    public OperationResult<IReadOnlyList<string>> ListVersionDirectories(string archiveRoot)
    {
        try
        {
            var safe = PathSafety.EnsureNoLinkedAncestor(archiveRoot);
            if (!safe.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<string>>(safe);
            }

            return OperationResult.Ok<IReadOnlyList<string>>(Directory.GetDirectories(archiveRoot).Order(StringComparer.Ordinal).ToArray());
        }
        catch (DirectoryNotFoundException)
        {
            return OperationResult.Ok<IReadOnlyList<string>>([]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<IReadOnlyList<string>>(DiagnosticCodes.ArtifactMissing, "Cannot enumerate the sealed archive.");
        }
    }

    public Task<OperationResult> WriteAsync(string path, ContractDiffDocument comparison, CancellationToken cancellationToken) =>
        WriteDocumentAsync(path, comparison, ReleaseJsonContext.Default.ContractDiffDocument, cancellationToken);

    public Task<OperationResult> WriteAsync(string path, ReleasePackageManifestDocument packages, CancellationToken cancellationToken) =>
        WriteDocumentAsync(path, packages, ReleaseJsonContext.Default.ReleasePackageManifestDocument, cancellationToken);

    private static Task<OperationResult> WriteDocumentAsync<T>(string path, T document, JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(document, type).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        return PathSafety.WriteFileAtomicallyAsync(path, Encoding.UTF8.GetBytes(json), overwrite: true, cancellationToken);
    }
}
