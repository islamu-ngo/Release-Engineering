using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Core.Values;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;

namespace Release.Cli.Commands;

internal sealed class SealArtifactsCommand(CommandContextLoader contextLoader, ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> dirOption = new("--directory") { Description = "Staging directory containing prepared release artifacts.", Required = true };
        Option<string> versionOption = new("--version") { Description = "Release SemVer version (X.Y.Z).", Required = true };
        Option<string> tagOption = new("--tag") { Description = "Release Git tag (vX.Y.Z).", Required = true };
        Option<string> commitOption = new("--commit") { Description = "Target Git commit OID.", Required = true };
        Option<string> outputDirOption = new("--output-dir") { Description = "Fresh destination for the sealed bundle.", Required = true };
        Option<string?> preparedOption = new("--prepared-dir") { Description = "Separate prepared metadata directory when sealing a package stage." };

        Command command = new("seal-artifacts", "Seal release metadata, manifests, binaries, and SBOMs in one streaming pass into SHA256SUMS.")
        {
            dirOption,
            versionOption,
            tagOption,
            commitOption,
            outputDirOption,
            preparedOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            var parsed = ReleaseIdentity.Parse(
                version: parseResult.GetValue(versionOption),
                tag: parseResult.GetValue(tagOption),
                commit: parseResult.GetValue(commitOption));
            if (!parsed.IsSuccess)
            {
                return _contextLoader.EmitFailure(parsed);
            }

            ReleaseIdentity identity = parsed.Value!;
            ReleaseArtifactSealer sealer = new(ctx.Value!.Config);
            OperationResult<SealedReleaseOutcome> outcome = await sealer.SealAsync(
                parseResult.GetValue(dirOption)!,
                version: identity.Version,
                commitOid: identity.Commit,
                outputDirectory: parseResult.GetValue(outputDirOption)!,
                preparedDirectory: parseResult.GetValue(preparedOption),
                cancellationToken: cancellationToken);

            if (!outcome.IsSuccess)
            {
                return _contextLoader.EmitFailure(outcome);
            }

            _output.WriteLine($"sealed_ok: artifacts={outcome.Value!.Manifest.Artifacts.Count} sha256sums={outcome.Value.Sha256SumsPath}");
            return ExitCodes.Success;
        });

        return command;
    }
}
