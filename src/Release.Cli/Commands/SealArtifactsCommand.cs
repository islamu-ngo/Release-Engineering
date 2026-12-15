using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Primitives;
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

            OperationResult<SemVerVersion> version = SemVerVersion.Parse(parseResult.GetValue(versionOption));
            OperationResult<SemVerVersion> tagVersion = SemVerVersion.ParseTag(parseResult.GetValue(tagOption));
            OperationResult<GitOid> commit = GitOid.Parse(parseResult.GetValue(commitOption));
            if (!version.IsSuccess)
            {
                return _contextLoader.EmitFailure(version);
            }

            if (!tagVersion.IsSuccess)
            {
                return _contextLoader.EmitFailure(tagVersion);
            }

            if (!string.Equals(version.Value.Value, tagVersion.Value.Value, StringComparison.Ordinal))
            {
                return _contextLoader.EmitFailure(OperationResult.Fail(
                    DiagnosticCodes.ArtifactDigestMismatch,
                    $"--version '{version.Value.Value}' does not match --tag '{tagVersion.Value.TagName}'."));
            }

            if (!commit.IsSuccess)
            {
                return _contextLoader.EmitFailure(commit);
            }

            ReleaseArtifactSealer sealer = new(ctx.Value!.Config);
            OperationResult<SealedReleaseOutcome> outcome = await sealer.SealAsync(
                parseResult.GetValue(dirOption)!,
                version.Value,
                commit.Value,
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
