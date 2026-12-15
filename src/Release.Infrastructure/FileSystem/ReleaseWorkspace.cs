using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Release.Infrastructure.FileSystem;

public static class ReleaseWorkspace
{
    public static OperationResult ValidateToolchainLock(string path) => ToolchainLockLoader.LoadFromFile(path);

    public static Task<OperationResult> WriteAsync(string path, ContractDiffDocument comparison, CancellationToken cancellationToken) =>
        WriteDocumentAsync(path, comparison, ReleaseJsonContext.Default.ContractDiffDocument, cancellationToken);

    public static Task<OperationResult> WriteAsync(string path, ReleasePackageManifestDocument packages, CancellationToken cancellationToken) =>
        WriteDocumentAsync(path, packages, ReleaseJsonContext.Default.ReleasePackageManifestDocument, cancellationToken);

    private static Task<OperationResult> WriteDocumentAsync<T>(string path, T document, JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(document, type).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        return PathSafety.WriteFileAtomicallyAsync(path, Encoding.UTF8.GetBytes(json), overwrite: true, cancellationToken);
    }
}
