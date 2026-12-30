using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Release.Infrastructure.FileSystem;

public sealed class PreparedOutput : IPreparedOutput
{
    public async Task<OperationResult<string?>> WriteAsync(
        PreparationRequest request, string releaseDirectory, ContractDiffDocument comparison,
        ReleaseContextDocument context, RenderedPublication publication, CancellationToken cancellationToken)
    {
        string? retained = request.Destination.RetainedDirectory;
        string outputDir = retained ?? Path.Combine(Path.GetTempPath(), $"islamu-preview-{Guid.NewGuid():N}");

        List<string> inputs = [releaseDirectory];
        string?[] paths = [request.PackageManifest, request.ImageManifest];
        inputs.AddRange(paths.Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetDirectoryName(Path.GetFullPath(path!))!));

        var staged = StagedDirectory.TryCreate(outputDir, out var created, [.. inputs]);
        using StagedDirectory? workspace = created;
        if (workspace is null)
        {
            return OperationResult.FailFrom<string?>(staged);
        }

        OperationResult writeResult = await WritePreparedArtifactsAsync(
            workspace.Scratch,
            comparison,
            context,
            publication.Context,
            publication.Notes,
            request.Policy.EmbargoKeywords,
            cancellationToken);
        if (!writeResult.IsSuccess)
        {
            return OperationResult.FailFrom<string?>(writeResult);
        }

        if (retained is null)
        {
            return OperationResult.Ok<string?>(null);
        }

        OperationResult promoted = workspace.Promote(cancellationToken);
        return promoted.IsSuccess
            ? OperationResult.Ok<string?>(workspace.Destination)
            : OperationResult.FailFrom<string?>(promoted);
    }

    private static byte[] SerializeDocument<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, typeInfo).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");

    private static async Task<OperationResult> WritePreparedArtifactsAsync(
        string outputDir,
        ContractDiffDocument contractDiff,
        ReleaseContextDocument releaseContext,
        ReadOnlyMemory<byte> renderingContext,
        string releaseNotesMarkdown,
        IReadOnlyList<string> embargoKeywords,
        CancellationToken cancellationToken)
    {
        byte[] diff = SerializeDocument(contractDiff, ReleaseJsonContext.Default.ContractDiffDocument);
        byte[] context = SerializeDocument(releaseContext, ReleaseJsonContext.Default.ReleaseContextDocument);
        foreach (byte[] document in new[] { diff, context })
        {
            OperationResult safety = PublicJsonSafety.CheckPublicJson(document, embargoKeywords);
            if (!safety.IsSuccess)
            {
                return safety;
            }
        }

        // The renderer validated these exact context bytes and the resulting Markdown.
        (string FileName, ReadOnlyMemory<byte> Content)[] files =
        [
            (ArtifactInventory.ContractDiffFileName, diff),
            (ArtifactInventory.ReleaseContextFileName, context),
            (ArtifactInventory.RenderingContextFileName, renderingContext),
            (ArtifactInventory.ReleaseNotesFileName, Encoding.UTF8.GetBytes(releaseNotesMarkdown.EndsWith('\n') ? releaseNotesMarkdown : releaseNotesMarkdown + "\n")),
        ];
        long limit = ArtifactLimits.ForNewMember(ArtifactLimits.MetadataFileBytes);
        if (files.Any(file => file.Content.Length > limit))
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactSizeCeilingExceeded,
                $"Prepared metadata exceeds the per-file limit of {limit} bytes.");
        }

        foreach ((string name, ReadOnlyMemory<byte> content) in files)
        {
            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                Path.Combine(outputDir, name), content, overwrite: false, cancellationToken);
            if (!write.IsSuccess)
            {
                return write;
            }
        }

        return OperationResult.Ok();
    }
}
