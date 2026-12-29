using System.CommandLine;
using Release.Core.Values;

namespace Release.Cli.Commands;

internal sealed class PrepareCommand(CommandContextLoader contextLoader, PrepareRelease prepare, ICommandOutput output)
{
    public Command Build()
    {
        Option<string> versionOption = new("--version") { Description = "Target SemVer version (X.Y.Z).", Required = true };
        Option<string?> releaseDirOption = new("--release-dir") { Description = "Author inputs (default eng/release/inputs/<version>)." };
        Option<string?> imageManifestOption = new("--image-manifest") { Description = "Optional path to release-images.v1.json." };
        Option<string?> packageManifestOption = new("--package-manifest") { Description = "Optional path to release-packages.v1.json." };
        Option<string?> outputDirOption = new("--output-dir") { Description = "Retain prepared metadata in a fresh directory instead of --dry-run." };
        Option<bool> dryRunOption = new("--dry-run") { Arity = ArgumentArity.Zero, Description = "Validate and discard prepared metadata instead of using --output-dir." };

        Command command = new("prepare", "Validate inputs, diff contracts, synthesize cliff.toml, and render 3-persona release notes offline.")
        {
            versionOption,
            releaseDirOption,
            imageManifestOption,
            packageManifestOption,
            outputDirOption,
            dryRunOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var destination = PreparationDestination.Create(parseResult.GetValue(dryRunOption), parseResult.GetValue(outputDirOption));
            if (!destination.IsSuccess)
            {
                return contextLoader.EmitFailure(destination);
            }

            OperationResult<LoadedCommandContext> ctxResult = await contextLoader.LoadAsync(parseResult, requireGitRepository: true, cancellationToken);
            if (!ctxResult.IsSuccess)
            {
                return contextLoader.EmitFailure(ctxResult);
            }

            LoadedCommandContext ctx = ctxResult.Value!;
            var pins = contextLoader.ResolvePins(ctx);
            if (!pins.IsSuccess)
            {
                return contextLoader.EmitFailure(pins);
            }

            OperationResult<SemVerVersion> versionResult = SemVerVersion.Parse(parseResult.GetValue(versionOption));
            if (!versionResult.IsSuccess)
            {
                return contextLoader.EmitFailure(versionResult);
            }

            OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> policies = contextLoader.LoadPolicies(ctx);
            if (!policies.IsSuccess)
            {
                return contextLoader.EmitFailure(policies);
            }

            PreparationRequest request = new(
                RepositoryRoot: ctx.RepositoryRoot,
                Config: ctx.Config,
                Policy: policies.Value.Policy,
                Scopes: policies.Value.Scopes,
                Version: versionResult.Value,
                ReleaseDirectory: parseResult.GetValue(releaseDirOption),
                ImageManifest: parseResult.GetValue(imageManifestOption),
                PackageManifest: parseResult.GetValue(packageManifestOption),
                Destination: destination.Value!,
                Pins: pins.Value!);
            var result = await prepare.ExecuteAsync(request, cancellationToken);
            if (!result.IsSuccess)
            {
                return contextLoader.EmitFailure(result);
            }

            var prepared = result.Value!;
            string baseline = ContractDiffVocabulary.OriginName(prepared.Comparison.Origin);
            string retained = prepared.RetainedDirectory is { } path ? $" output_dir={path}" : string.Empty;
            output.WriteLine($"prepare_ok: version={request.Version.Value} baseline={baseline} dry_run={prepared.RetainedDirectory is null} {prepared.Comparison.DescribeRange()}{retained}");
            return ExitCodes.Success;
        });

        return command;
    }
}
