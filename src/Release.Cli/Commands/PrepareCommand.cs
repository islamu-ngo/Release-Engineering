using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Policy;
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
        Option<string?> outputDirOption = new("--output-dir") { Description = "Fresh directory for prepared metadata. Required unless --dry-run is set." };
        Option<bool> dryRunOption = new("--dry-run") { Description = "Write prepared artifacts only to --output-dir or an ephemeral temp directory." };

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
            OperationResult<LoadedCommandContext> ctxResult = await contextLoader.LoadAsync(parseResult, requireGitRepository: true, cancellationToken);
            if (!ctxResult.IsSuccess)
            {
                return contextLoader.EmitFailure(ctxResult);
            }

            LoadedCommandContext ctx = ctxResult.Value!;
            var lockOverride = CommandContextLoader.ResolveToolchainLockOverridePath(ctx);
            if (!lockOverride.IsSuccess)
            {
                return contextLoader.EmitFailure(lockOverride);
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
                OutputDirectory: parseResult.GetValue(outputDirOption),
                ToolchainLock: lockOverride.Value,
                DryRun: parseResult.GetValue(dryRunOption));
            var result = await prepare.ExecuteAsync(request, cancellationToken);
            if (!result.IsSuccess)
            {
                return contextLoader.EmitFailure(result);
            }

            var prepared = result.Value!;
            string baseline = BaselineStatusFormat.ToWireValue(prepared.Context.BaselineStatus);
            output.WriteLine($"prepare_ok: version={request.Version.Value} baseline={baseline} dry_run={request.DryRun} {prepared.Comparison.DescribeRange()} output_dir={prepared.Destination}");
            return ExitCodes.Success;
        });

        return command;
    }
}
