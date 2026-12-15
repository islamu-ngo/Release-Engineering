using System.CommandLine;
using Release.Cli.Abstractions;

namespace Release.Cli.Commands;

internal sealed class EnsureToolsCommand(
    CommandContextLoader contextLoader,
    IToolchainDownloader downloader,
    ICommandOutput output)
{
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
            var selection = await _contextLoader.SelectToolsAsync(parseResult, parseResult.GetValue(toolsOption), cancellationToken);
            if (!selection.IsSuccess)
            {
                return _contextLoader.EmitFailure(selection);
            }

            string? cacheDir = parseResult.GetValue(cacheDirOption);
            string? platform = parseResult.GetValue(platformOption);
            bool printPaths = parseResult.GetValue(printPathsOption);

            List<ToolchainBinaryInfo> results = [];
            foreach (string tool in selection.Value!.Names)
            {
                OperationResult<ToolchainBinaryInfo> ensured = await _downloader.EnsureToolAsync(
                    tool, cacheDir, platform, overrideLockPath: selection.Value.OverrideLockPath, cancellationToken: cancellationToken);
                if (!ensured.IsSuccess)
                {
                    return _contextLoader.EmitFailure(ensured);
                }

                results.Add(ensured.Value!);
            }

            foreach (ToolchainBinaryInfo info in results)
            {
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
