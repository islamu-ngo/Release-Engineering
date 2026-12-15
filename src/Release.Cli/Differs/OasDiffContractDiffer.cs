using System.Text;
using System.Text.Json;
using Release.Application.Inputs;
using Release.Application.Ports;
using Release.Cli.Abstractions;
using Release.Cli.Differs.Models;
using Release.Core.Values;
using Release.Cli.Serialization;

namespace Release.Cli.Differs;

internal sealed class OasDiffContractDiffer(
    IToolchainStore toolchainStore,
    IProcessRunner processRunner,
    IGitObjectReader gitObjectReader) : IContractDiffer
{
    private const int ExitCodeSpecParseFailure = 102;

    private readonly IToolchainStore _toolchainStore = toolchainStore;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public string Kind => "oasdiff";

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.DifferConfig.Paths.Count == 0)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        if (request.BaseCommitOid is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        OperationResult<ToolchainBinaryInfo> binary = _toolchainStore.VerifyTool(
            "oasdiff",
            request.ToolchainCacheDirectory,
            platform: null,
            request.OverrideToolchainLockPath);

        if (!binary.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(binary);
        }

        List<ContractDiffEntry> allFindings = [];
        foreach (SafeRelativePath specPath in request.DifferConfig.Paths)
        {
            OperationResult<IReadOnlyList<ContractDiffEntry>> specFindings = await DiffSingleSpecAsync(
                binary.Value!.ExecutablePath,
                request.RepositoryRoot,
                request.BaseCommitOid.Value,
                request.HeadCommitOid,
                specPath,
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
        string oasdiffExecutable,
        string repositoryRoot,
        GitOid baseOid,
        GitOid headOid,
        SafeRelativePath specPath,
        CancellationToken cancellationToken)
    {
        OperationResult<bool> baseExists = await _gitObjectReader.FileExistsAtCommitAsync(repositoryRoot, baseOid, specPath, cancellationToken);
        OperationResult<bool> headExists = await _gitObjectReader.FileExistsAtCommitAsync(repositoryRoot, headOid, specPath, cancellationToken);
        if (!baseExists.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseExists);
        }

        if (!headExists.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headExists);
        }

        if (!baseExists.Value && !headExists.Value)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        if (!baseExists.Value)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([
                ContractDiffWireFormat.CreateEntry(
                    ContractDiffFamily.OpenApi,
                    ContractDiffSeverity.Info,
                    "spec-added",
                    specPath.Value,
                    $"Added OpenAPI contract specification '{specPath.Value}'.",
                    path: specPath.Value),
            ]);
        }

        if (!headExists.Value)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([
                ContractDiffWireFormat.CreateEntry(
                    ContractDiffFamily.OpenApi,
                    ContractDiffSeverity.Breaking,
                    "spec-removed",
                    specPath.Value,
                    $"Removed OpenAPI contract specification '{specPath.Value}'.",
                    path: specPath.Value),
            ]);
        }

        OperationResult<string> baseContent = await _gitObjectReader.ReadBlobTextAsync(repositoryRoot, baseOid, specPath, cancellationToken);
        OperationResult<string> headContent = await _gitObjectReader.ReadBlobTextAsync(repositoryRoot, headOid, specPath, cancellationToken);
        if (!baseContent.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseContent);
        }

        if (!headContent.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headContent);
        }

        return await ExecuteOasDiffAsync(oasdiffExecutable, specPath, baseContent.Value!, headContent.Value!, cancellationToken);
    }

    private async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> ExecuteOasDiffAsync(
        string oasdiffExecutable,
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

            OperationResult<ProcessExecutionResult> execResult = await _processRunner.RunAsync(
                new ProcessExecutionRequest(
                    FileName: oasdiffExecutable,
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
                    $"oasdiff failed to parse OpenAPI specification '{specPath.Value}' (exit 102): {process.StandardError.Trim()}");
            }

            if (process.ExitCode != 0)
            {
                return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                    DiagnosticCodes.OasDiffExecutionFailed,
                    $"oasdiff exited with code {process.ExitCode} for '{specPath.Value}': {process.StandardError.Trim()}");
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
        catch (JsonException ex)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(
                DiagnosticCodes.OasDiffExecutionFailed,
                $"oasdiff emitted invalid JSON for '{specPath.Value}': {ex.Message}");
        }

        if (items is null || items.Length == 0)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        List<ContractDiffEntry> mapped = new(items.Length);
        foreach (OasDiffChangelogItem item in items)
        {
            ContractDiffSeverity severity = MapLevel(item.Level);
            string target = BuildTargetLabel(item, specPath);
            mapped.Add(ContractDiffWireFormat.CreateEntry(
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
