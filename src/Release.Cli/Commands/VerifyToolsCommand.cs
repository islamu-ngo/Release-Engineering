using System.CommandLine;
using Release.Cli.Abstractions;

namespace Release.Cli.Commands;

internal sealed class VerifyToolsCommand(
    CommandContextLoader contextLoader,
    IToolchainStore store,
    ICommandOutput output)
{
    private static readonly string[] DefaultTools = ["git-cliff", "oasdiff"];

    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly IToolchainStore _store = store;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string?> toolsOption = new("--tools") { Description = "Comma-separated tool names to verify offline." };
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
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            string? overrideLock = ctx.IsSuccess ? CommandContextLoader.ResolveToolchainLockOverridePath(ctx.Value!) : null;

            string? toolsCsv = parseResult.GetValue(toolsOption);
            string[] requestedTools = string.IsNullOrWhiteSpace(toolsCsv)
                ? DefaultTools
                : toolsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            string? cacheDir = parseResult.GetValue(cacheDirOption);
            string? platform = parseResult.GetValue(platformOption);

            foreach (string tool in requestedTools)
            {
                OperationResult<ToolchainBinaryInfo> verified = _store.VerifyTool(tool, cacheDir, platform, overrideLock);
                if (!verified.IsSuccess)
                {
                    return _contextLoader.EmitFailure(verified);
                }

                ToolchainBinaryInfo info = verified.Value!;
                _output.WriteLine($"verified_tool: {info.ToolName}@{info.Version} ({info.Platform}) sha256={info.ExecutableSha256.Value}");
            }

            return ExitCodes.Success;
        });

        return command;
    }
}
