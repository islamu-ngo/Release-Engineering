using System.CommandLine;

namespace Release.Cli.Commands;

internal sealed class EnsureToolsCommand(
    CommandContextLoader contextLoader,
    IToolchainDownloader downloader,
    Func<IReadOnlyList<ToolchainBinaryInfo>, OperationResult<string>> formatResult,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly IToolchainDownloader _downloader = downloader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string?> toolsOption = new("--tools") { Description = "Comma-separated tool names (defaults to all 4 pinned tools)." };
        Option<string?> cacheDirOption = ToolSelection.CacheDirectoryOption();
        Option<string?> platformOption = ToolSelection.PlatformOption();
        Option<bool> jsonOption = new("--json") { Description = "Emit one versioned JSON receipt for the verified tools." };

        Command command = new("ensure-tools", "Download and SHA-256-verify pinned external OSS binaries from toolchain.lock.json v2.")
        {
            toolsOption,
            cacheDirOption,
            platformOption,
            jsonOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            bool json = parseResult.GetValue(jsonOption);
            var selection = await _contextLoader.SelectToolsAsync(
                parseResult, parseResult.GetValue(toolsOption), parseResult.GetValue(platformOption), cancellationToken);
            if (!selection.IsSuccess)
            {
                return EmitFailure(selection, json);
            }

            string? cacheDir = parseResult.GetValue(cacheDirOption);

            List<ToolchainBinaryInfo> results = [];
            foreach (var entry in selection.Value!.Entries)
            {
                var ensured = await _downloader.EnsureToolAsync(entry, cacheDir, cancellationToken);
                if (!ensured.IsSuccess)
                {
                    return EmitFailure(ensured, json);
                }

                results.Add(ensured.Value!);
            }

            if (json)
            {
                var receipt = formatResult(results);
                if (!receipt.IsSuccess)
                {
                    return EmitFailure(receipt, json);
                }

                _output.StandardOut.Write(receipt.Value);
                return ExitCodes.Success;
            }

            foreach (ToolchainBinaryInfo info in results)
            {
                _output.WriteLine($"ensured_tool: {info.ToolName}@{info.Version} ({info.Platform}) sha256={info.ExecutableSha256.Value} path={info.ExecutablePath}");
            }

            return ExitCodes.Success;
        });

        return command;
    }

    private int EmitFailure(OperationResult failure, bool json) => _contextLoader.EmitFailure(json
        ? OperationResult.Fail(failure.Failure.Code, "Cannot produce a verified tool receipt.", failure.Failure.Kind)
        : failure);
}
