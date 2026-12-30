using System.CommandLine;

namespace Release.Cli.Commands;

internal sealed class SyncPublicChangelogCommand(
    CommandContextLoader contextLoader,
    SyncLedger sync,
    Func<PublicChangelogSyncResult, OperationResult<string>> formatResult,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<bool> checkOption = new("--check") { Description = "Verify public changelog and publication-manifest.v1.json are up to date without modifying files." };
        Option<string?> archiveRootOption = new("--sealed-artifacts-root") { Description = "Optional override path to sealed release archive root." };
        Option<string?> allowedSignersOption = new("--allowed-signers") { Description = "Optional override path to allowed-signers." };
        Option<bool> jsonOption = new("--json") { Description = "Emit one versioned JSON receipt for the synchronized ledger." };

        Command command = new("sync-public-changelog", "Verify archived SHA256SUMS.sig files offline and sync or check the public changelog ledger.")
        {
            checkOption,
            archiveRootOption,
            allowedSignersOption,
            jsonOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            bool json = parseResult.GetValue(jsonOption);
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return EmitFailure(ctx, json);
            }

            var synced = await sync.SynchronizeAsync(ctx.Value!.Config, ctx.Value.RepositoryRoot,
                parseResult.GetValue(archiveRootOption),
                parseResult.GetValue(allowedSignersOption),
                parseResult.GetValue(checkOption),
                cancellationToken);

            if (!synced.IsSuccess)
            {
                return EmitFailure(synced, json);
            }

            if (json)
            {
                var receipt = formatResult(synced.Value!);
                if (!receipt.IsSuccess)
                {
                    return EmitFailure(receipt, json);
                }

                _output.StandardOut.Write(receipt.Value);
                return ExitCodes.Success;
            }

            _output.WriteLine($"sync_public_changelog_ok: releases={synced.Value!.ReleaseCount} manifest={synced.Value.ManifestPath}");
            return ExitCodes.Success;
        });

        return command;
    }

    private int EmitFailure(OperationResult failure, bool json) => _contextLoader.EmitFailure(json && failure.DiagnosticCode != DiagnosticCodes.ChangelogPartial
        ? OperationResult.Fail(failure.Failure.Code, "Cannot produce a verified ledger receipt.", failure.Failure.Kind)
        : failure);
}
