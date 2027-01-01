using System.CommandLine;
using Release.Core.Values;

namespace Release.Cli.Commands;

internal sealed class DiffContractsCommand(
    CommandContextLoader contextLoader,
    ContractDiffPipeline pipeline,
    IComparisonWriter writer,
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
            var pins = _contextLoader.ResolvePins(ctx.Value!);
            if (!pins.IsSuccess)
            {
                return _contextLoader.EmitFailure(pins);
            }

            OperationResult<ContractDiffDocument> diffResult = await _pipeline.RunAsync(
                ctx.Value!.RepositoryRoot,
                ctx.Value.Config.Contracts,
                baseOid,
                headOid.Value,
                origin: isInitial ? ComparisonOrigin.InitialRelease : ComparisonOrigin.ExplicitOids,
                pins: pins.Value!,
                cancellationToken: cancellationToken);

            if (!diffResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(diffResult);
            }

            string outPath = Path.GetFullPath(parseResult.GetValue(outputOption)!);
            OperationResult write = await writer.WriteAsync(outPath, diffResult.Value!, cancellationToken);
            if (!write.IsSuccess)
            {
                return _contextLoader.EmitFailure(write);
            }

            var diff = diffResult.Value!;
            string baseline = ContractDiffVocabulary.OriginName(diff.Origin);
            _output.WriteLine($"contract_diff_ok: baseline={baseline} changes={diff.Changes.Count} breaking={diff.HasBreakingChanges} {diff.DescribeRange()} output={outPath}");
            return ExitCodes.Success;
        });

        return command;
    }
}
