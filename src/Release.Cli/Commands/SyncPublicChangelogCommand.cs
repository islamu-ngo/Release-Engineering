using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Sealing;
using Release.Cli.Trust;
using Release.Cli.Trust.Models;

namespace Release.Cli.Commands;

internal sealed class SyncPublicChangelogCommand(
    CommandContextLoader contextLoader,
    SshBlobSignatureVerifier signatureVerifier,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly SshBlobSignatureVerifier _signatureVerifier = signatureVerifier;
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

            ReleaseArtifactSealer sealer = new(ctx.Value!.Config);
            PublicChangelogSynchronizer syncer = new(ctx.Value.Config, sealer, _signatureVerifier);
            OperationResult<PublicChangelogSyncResult> synced = await syncer.SynchronizeAsync(
                ctx.Value.RepositoryRoot,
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
