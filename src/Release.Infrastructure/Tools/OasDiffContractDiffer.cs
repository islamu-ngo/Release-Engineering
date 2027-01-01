using System.Text;
using System.Text.Json;

namespace Release.Infrastructure.Tools;

public sealed class OasDiffContractDiffer(
    IToolchainStore toolchainStore,
    IProcessRunner processRunner,
    IGitObjectReader gitObjectReader) : IContractDiffer
{
    private const int ExitCodeSpecParseFailure = 102;

    private readonly IToolchainStore _toolchainStore = toolchainStore;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public DifferKind Kind => DifferKind.OasDiff;

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Targets.Kind != Kind)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected OpenAPI files.");
        }

        List<ContractDiffEntry> allFindings = [];
        foreach (var entry in request.Targets.Entries)
        {
            OperationResult<IReadOnlyList<ContractDiffEntry>> specFindings = await DiffSingleSpecAsync(
                request,
                entry,
                cancellationToken);

            if (!specFindings.IsSuccess)
            {
                return specFindings;
            }

            allFindings.AddRange(specFindings.Value!);
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(allFindings);
    }

    private async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffSingleSpecAsync(
        ContractDiffRequest request,
        PairedTargets.Entry entry,
        CancellationToken cancellationToken)
    {
        if (entry.Before is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([
                ContractDiffEntry.Create(
                    ContractDiffFamily.OpenApi,
                    ContractDiffSeverity.Info,
                    "spec-added",
                    entry.Path,
                    $"Added OpenAPI contract specification '{entry.Path}'.",
                    path: entry.Path),
            ]);
        }

        if (entry.After is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([
                ContractDiffEntry.Create(
                    ContractDiffFamily.OpenApi,
                    ContractDiffSeverity.Breaking,
                    "spec-removed",
                    entry.Path,
                    $"Removed OpenAPI contract specification '{entry.Path}'.",
                    path: entry.Path),
            ]);
        }

        if (request.Pins is null)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                "toolchain_lock_missing", "OpenAPI comparison requires toolchain pins.", FailureKind.NotConfigured);
        }

        var pin = request.Pins.Resolve("oasdiff");
        if (!pin.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(pin);
        }

        var baseContent = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.BaseCommitOid, entry.Before.Path, cancellationToken);
        if (!baseContent.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseContent);
        }

        var headContent = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.HeadCommitOid, entry.After.Path, cancellationToken);
        if (!headContent.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headContent);
        }

        return await ExecuteOasDiffAsync(pin.Value!, request.ToolchainCacheDirectory, entry.After.Path, baseContent.Value!, headContent.Value!, cancellationToken);
    }

    private async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> ExecuteOasDiffAsync(
        ResolvedToolLockEntry pin,
        string? cacheDirectory,
        SafeRelativePath specPath,
        string baseSpecText,
        string headSpecText,
        CancellationToken cancellationToken)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"islamu-oasdiff-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string ext = Path.GetExtension(specPath.Value);
            string safeExt = string.IsNullOrEmpty(ext) ? ".json" : ext;
            string baseFile = Path.Combine(tempDir, "base" + safeExt);
            string headFile = Path.Combine(tempDir, "head" + safeExt);

            await File.WriteAllTextAsync(baseFile, baseSpecText, new UTF8Encoding(false), cancellationToken);
            await File.WriteAllTextAsync(headFile, headSpecText, new UTF8Encoding(false), cancellationToken);

            var binary = _toolchainStore.VerifyTool(pin, cacheDirectory);
            if (!binary.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(binary);
            }

            OperationResult<ProcessExecutionResult> execResult = await _processRunner.RunAsync(
                new ProcessExecutionRequest(
                    FileName: binary.Value!.ExecutablePath,
                    Arguments: ["changelog", baseFile, headFile, "--format", "json"],
                    WorkingDirectory: tempDir,
                    Timeout: TimeSpan.FromSeconds(60)),
                cancellationToken);

            if (!execResult.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(execResult);
            }

            ProcessExecutionResult process = execResult.Value!;
            if (process.ExitCode == ExitCodeSpecParseFailure)
            {
                return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                    DiagnosticCodes.OasDiffSpecParseFailed,
                    "oasdiff failed to parse an OpenAPI specification (exit 102).");
            }

            if (process.ExitCode != 0)
            {
                return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                    DiagnosticCodes.OasDiffExecutionFailed,
                    $"oasdiff exited with code {process.ExitCode}.");
            }

            return ParseOasDiffJson(process.StandardOut, specPath);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private static OperationResult<IReadOnlyList<ContractDiffEntry>> ParseOasDiffJson(
        string stdout,
        SafeRelativePath specPath)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        OasDiffChangelogItem[]? items;
        try
        {
            items = JsonSerializer.Deserialize(stdout, ReleaseJsonContext.Default.OasDiffChangelogItemArray);
        }
        catch (JsonException)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                DiagnosticCodes.OasDiffExecutionFailed,
                "oasdiff emitted invalid JSON.");
        }

        if (items is null || items.Length == 0)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        List<ContractDiffEntry> mapped = new(items.Length);
        foreach (OasDiffChangelogItem item in items)
        {
            if (item is null || item.Text is null)
            {
                return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                    DiagnosticCodes.OasDiffExecutionFailed, "oasdiff emitted an invalid finding.");
            }

            ContractDiffSeverity severity = MapLevel(item.Level);
            string target = BuildTargetLabel(item, specPath);
            mapped.Add(ContractDiffEntry.Create(
                ContractDiffFamily.OpenApi,
                severity,
                item.Section ?? "openapi",
                target,
                item.Text,
                ruleId: item.Id,
                path: specPath.Value));
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(mapped);
    }

    private static ContractDiffSeverity MapLevel(int level) =>
        level switch
        {
            >= 3 => ContractDiffSeverity.Breaking,
            2 => ContractDiffSeverity.Warning,
            _ => ContractDiffSeverity.Info,
        };

    private static string BuildTargetLabel(OasDiffChangelogItem item, SafeRelativePath specPath)
    {
        if (!string.IsNullOrWhiteSpace(item.Operation) && !string.IsNullOrWhiteSpace(item.Path))
        {
            return $"{item.Operation} {item.Path}";
        }

        if (!string.IsNullOrWhiteSpace(item.Path))
        {
            return item.Path;
        }

        return specPath.Value;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of ephemeral oasdiff temp directory.
        }
    }
}
