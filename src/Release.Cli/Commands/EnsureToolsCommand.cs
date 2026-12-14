using System.CommandLine;
using Release.Cli.Abstractions;

namespace Release.Cli.Commands;

internal sealed class EnsureToolsCommand(
    CommandContextLoader contextLoader,
    IToolchainDownloader downloader,
    ICommandOutput output)
{
    private static readonly string[] DefaultTools = ["git-cliff", "oasdiff", "nfpm", "syft"];

    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly IToolchainDownloader _downloader = downloader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string?> toolsOption = new("--tools") { Description = "Comma-separated tool names (defaults to all 4 pinned tools)." };
        Option<string?> cacheDirOption = new("--cache-dir") { Description = "Override toolchain cache directory." };
        Option<string?> platformOption = new("--platform") { Description = "Override target platform RID." };
        Option<bool> printPathsOption = new("--print-paths") { Description = "Print KEY=PATH lines suitable for CI GITHUB_OUTPUT/env." };

        Command command = new("ensure-tools", "Download and SHA-256-verify pinned external OSS binaries from toolchain.lock.json v2.")
        {
            toolsOption,
            cacheDirOption,
            platformOption,
            printPathsOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            string? overrideLock = ctx.IsSuccess ? CommandContextLoader.ResolveToolchainLockOverridePath(ctx.Value!) : null;

            string? toolsCsv = parseResult.GetValue(toolsOption);
            string[] requestedTools = string.IsNullOrWhiteSpace(toolsCsv)
                ? DefaultTools
                : toolsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            string? cacheDir = parseResult.GetValue(cacheDirOption);
            string? platform = parseResult.GetValue(platformOption);
            bool printPaths = parseResult.GetValue(printPathsOption);

            foreach (string tool in requestedTools)
            {
                OperationResult<ToolchainBinaryInfo> ensured = await _downloader.EnsureToolAsync(
                    tool, cacheDir, platform, overrideLock, cancellationToken);
                if (!ensured.IsSuccess)
                {
                    return _contextLoader.EmitFailure(ensured);
                }

                ToolchainBinaryInfo info = ensured.Value!;
                if (printPaths)
                {
                    string key = info.ToolName.Replace('-', '_').ToUpperInvariant() + "_PATH";
                    _output.WriteLine($"{key}={info.ExecutablePath}");
                }
                else
                {
                    _output.WriteLine($"ensured_tool: {info.ToolName}@{info.Version} ({info.Platform}) sha256={info.ExecutableSha256.Value} path={info.ExecutablePath}");
                }
            }

            return ExitCodes.Success;
        });

        return command;
    }
}
