using System.CommandLine;

namespace Release.Cli.Commands;

internal sealed class SyncPublicChangelogCommand(
    CommandContextLoader contextLoader,
    SyncLedger sync,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<bool> checkOption = new("--check") { Description = "Verify public changelog and publication-manifest.v1.json are up to date without modifying files." };
        Option<string?> archiveRootOption = new("--sealed-artifacts-root") { Description = "Optional override path to sealed release archive root." };
        Option<string?> allowedSignersOption = new("--allowed-signers") { Description = "Optional override path to allowed-signers." };

        Command command = new("sync-public-changelog", "Verify archived SHA256SUMS.sig files offline and sync or check the public changelog ledger.")
        {
            checkOption,
            archiveRootOption,
            allowedSignersOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            var synced = await sync.SynchronizeAsync(ctx.Value!.Config, ctx.Value.RepositoryRoot,
                parseResult.GetValue(archiveRootOption),
                parseResult.GetValue(allowedSignersOption),
                parseResult.GetValue(checkOption),
                cancellationToken);

            if (!synced.IsSuccess)
            {
                return _contextLoader.EmitFailure(synced);
            }

            _output.WriteLine($"sync_public_changelog_ok: releases={synced.Value!.ReleaseCount} manifest={synced.Value.ManifestPath}");
            return ExitCodes.Success;
        });

        return command;
    }
}
