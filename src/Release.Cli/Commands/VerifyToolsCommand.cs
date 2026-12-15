using System.CommandLine;
using Release.Cli.Abstractions;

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
        Option<string?> cacheDirOption = new("--cache-dir") { Description = "Override toolchain cache directory." };
        Option<string?> platformOption = new("--platform") { Description = "Override target platform RID." };

        Command command = new("verify-tools", "Verify cached external tool binaries offline against toolchain.lock.json v2 SHA-256 digests.")
        {
            toolsOption,
            cacheDirOption,
            platformOption,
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

            List<ToolchainBinaryInfo> results = [];
            foreach (string tool in selection.Value!.Names)
            {
                OperationResult<ToolchainBinaryInfo> verified = _store.VerifyTool(
                    tool, cacheDir, platform, overrideLockPath: selection.Value.OverrideLockPath);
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
