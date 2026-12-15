using System.CommandLine;
using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Differs;
using Release.Cli.Differs.Models;
using Release.Cli.Primitives;
using Release.Cli.Serialization;

namespace Release.Cli.Commands;

internal sealed class DiffContractsCommand(
    CommandContextLoader contextLoader,
    ContractDiffPipeline pipeline,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ContractDiffPipeline _pipeline = pipeline;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string?> baseOption = new("--base") { Description = "Base Git commit OID (optional with --initial-release)." };
        Option<string> headOption = new("--head") { Description = "Head Git commit OID.", Required = true };
        Option<string> outputOption = new("--output") { Description = "Output path for canonical contract-diff.v1.json.", Required = true };
        Option<bool> initialReleaseOption = new("--initial-release") { Description = "Run in initial-release baseline mode (zero prior tags)." };

        Command command = new("diff-contracts", "Execute configured contract differs between pinned revisions and emit contract-diff.v1.json.")
        {
            baseOption,
            headOption,
            outputOption,
            initialReleaseOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: true, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            OperationResult<GitOid> headOid = GitOid.Parse(parseResult.GetValue(headOption));
            if (!headOid.IsSuccess)
            {
                return _contextLoader.EmitFailure(headOid);
            }

            GitOid? baseOid = null;
            string? rawBase = parseResult.GetValue(baseOption);
            if (rawBase is not null)
            {
                OperationResult<GitOid> parsedBase = GitOid.Parse(rawBase);
                if (!parsedBase.IsSuccess)
                {
                    return _contextLoader.EmitFailure(parsedBase);
                }

                baseOid = parsedBase.Value;
            }

            bool isInitial = parseResult.GetValue(initialReleaseOption);
            var lockOverride = CommandContextLoader.ResolveToolchainLockOverridePath(ctx.Value!);
            if (!lockOverride.IsSuccess)
            {
                return _contextLoader.EmitFailure(lockOverride);
            }

            OperationResult<ContractDiffDocument> diffResult = await _pipeline.RunAsync(
                ctx.Value!.RepositoryRoot,
                ctx.Value.Config.Contracts,
                baseOid,
                headOid.Value,
                origin: isInitial ? ComparisonOrigin.InitialRelease : ComparisonOrigin.ExplicitOids,
                overrideToolchainLockPath: lockOverride.Value,
                cancellationToken: cancellationToken);

            if (!diffResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(diffResult);
            }

            string json = JsonSerializer.Serialize(diffResult.Value!, ReleaseJsonContext.Default.ContractDiffDocument)
                .Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
            string outPath = Path.GetFullPath(parseResult.GetValue(outputOption)!);

            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                outPath, new UTF8Encoding(false).GetBytes(json), overwrite: true, cancellationToken);
            if (!write.IsSuccess)
            {
                return _contextLoader.EmitFailure(write);
            }

            _output.WriteLine($"contract_diff_ok: baseline={diffResult.Value!.BaselineStatus} changes={diffResult.Value.Changes.Count} breaking={diffResult.Value.HasBreakingChanges} {diffResult.Value.DescribeRange()} output={outPath}");
            return ExitCodes.Success;
        });

        return command;
    }
}
