using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Policy.Models;
using Release.Cli.Serialization;

namespace Release.Cli.Policy;

internal sealed class GitCliffRenderer(IToolchainStore toolchainStore, IProcessRunner processRunner)
{
    private readonly IToolchainStore _toolchainStore = toolchainStore;
    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<OperationResult<string>> RenderReleaseNotesAsync(
        string synthesizedCliffToml,
        ReleaseRenderingContextEntry[] renderingContext,
        string? cacheDirectory = null,
        string? overrideLockPath = null,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ToolchainBinaryInfo> binaryResult = _toolchainStore.VerifyTool(
            "git-cliff",
            cacheDirectory,
            platform: null,
            overrideLockPath);

        if (!binaryResult.IsSuccess)
        {
            return OperationResult<string>.FailFrom(binaryResult);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"islamu-cliff-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string configPath = Path.Combine(tempDir, "cliff.toml");
            string contextPath = Path.Combine(tempDir, "rendering-context.json");
            string outputPath = Path.Combine(tempDir, "release-notes.md");

            await File.WriteAllTextAsync(configPath, synthesizedCliffToml, new UTF8Encoding(false), cancellationToken);
            string contextJson = JsonSerializer.Serialize(renderingContext, ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray);
            await File.WriteAllTextAsync(contextPath, contextJson, new UTF8Encoding(false), cancellationToken);

            ProcessExecutionRequest request = new(
                FileName: binaryResult.Value!.ExecutablePath,
                Arguments:
                [
                    "--config", configPath,
                    "--no-exec",
                    "--offline",
                    "--from-context", contextPath,
                    "--output", outputPath,
                ],
                WorkingDirectory: tempDir,
                Timeout: TimeSpan.FromSeconds(60));

            OperationResult<ProcessExecutionResult> execResult = await _processRunner.RunAsync(request, cancellationToken);
            if (!execResult.IsSuccess)
            {
                return OperationResult<string>.FailFrom(execResult);
            }

            if (execResult.Value!.ExitCode != 0 || !File.Exists(outputPath))
            {
                return OperationResult<string>.Fail(
                    DiagnosticCodes.CliffExecutionFailed,
                    $"git-cliff failed with exit code {execResult.Value.ExitCode}: {execResult.Value.StandardError.Trim()}");
            }

            string markdown = (await File.ReadAllTextAsync(outputPath, cancellationToken))
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            if (ContentSafetyScanner.ContainsEmail(markdown))
            {
                return OperationResult<string>.Fail(
                    DiagnosticCodes.CliffOutputEmailLeaked,
                    "Rendered release notes contained an email address after sanitization; output blocked.");
            }

            return OperationResult<string>.Ok(markdown);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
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
            // Best-effort cleanup of ephemeral git-cliff scratch directory.
        }
    }
}
