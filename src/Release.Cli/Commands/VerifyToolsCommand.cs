using System.CommandLine;

namespace Release.Cli.Commands;

internal sealed class VerifyToolsCommand(
    CommandContextLoader contextLoader,
    IToolchainStore store,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly IToolchainStore _store = store;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string?> toolsOption = new("--tools") { Description = "Comma-separated tool names to verify offline (defaults to all 4 pinned tools)." };
        Option<string?> cacheDirOption = ToolSelection.CacheDirectoryOption();
        Option<string?> platformOption = ToolSelection.PlatformOption();

        Command command = new("verify-tools", "Verify cached external tool binaries offline against toolchain.lock.json v2 SHA-256 digests.")
        {
            toolsOption,
            cacheDirOption,
            platformOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var selection = await _contextLoader.SelectToolsAsync(
                parseResult, parseResult.GetValue(toolsOption), parseResult.GetValue(platformOption), cancellationToken);
            if (!selection.IsSuccess)
            {
                return _contextLoader.EmitFailure(selection);
            }

            string? cacheDir = parseResult.GetValue(cacheDirOption);

            List<ToolchainBinaryInfo> results = [];
            foreach (var entry in selection.Value!.Entries)
            {
                var verified = _store.VerifyTool(entry, cacheDir);
                if (!verified.IsSuccess)
                {
                    return _contextLoader.EmitFailure(verified);
                }

                results.Add(verified.Value!);
            }

            foreach (ToolchainBinaryInfo info in results)
            {
                _output.WriteLine($"verified_tool: {info.ToolName}@{info.Version} ({info.Platform}) sha256={info.ExecutableSha256.Value}");
            }

            return ExitCodes.Success;
        });

        return command;
    }
}
