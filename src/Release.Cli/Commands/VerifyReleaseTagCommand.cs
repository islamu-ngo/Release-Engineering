using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Trust;
using Release.Cli.Trust.Models;

namespace Release.Cli.Commands;

internal sealed class VerifyReleaseTagCommand(
    CommandContextLoader contextLoader,
    GitTagSignatureVerifier tagVerifier,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly GitTagSignatureVerifier _tagVerifier = tagVerifier;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> tagOption = new("--tag") { Description = "Release Git tag (vX.Y.Z).", Required = true };
        Option<string> eventShaOption = new("--event-sha") { Description = "Expected target commit OID.", Required = true };
        Option<string?> allowedSignersOption = new("--allowed-signers") { Description = "Optional override path to allowed-signers." };
        Option<string?> signerOption = new("--signer") { Description = "Optional required signer principal." };

        Command command = new("verify-release-tag", "Verify a signed annotated Git release tag offline against allowed-signers.")
        {
            tagOption,
            eventShaOption,
            allowedSignersOption,
            signerOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: true, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            string? signersOverride = parseResult.GetValue(allowedSignersOption);
            OperationResult<string> signersPath = string.IsNullOrWhiteSpace(signersOverride)
                ? PathSafety.ResolveContainedPath(ctx.Value!.RepositoryRoot, ctx.Value.Config.Trust.AllowedSignersPath)
                : OperationResult<string>.Ok(Path.GetFullPath(signersOverride));
            if (!signersPath.IsSuccess)
            {
                return _contextLoader.EmitFailure(signersPath);
            }

            OperationResult<VerifiedReleaseTagInfo> verified = await _tagVerifier.VerifyAsync(
                ctx.Value!.RepositoryRoot,
                parseResult.GetValue(tagOption)!,
                parseResult.GetValue(eventShaOption)!,
                signersPath.Value!,
                parseResult.GetValue(signerOption),
                cancellationToken);

            if (!verified.IsSuccess)
            {
                return _contextLoader.EmitFailure(verified);
            }

            VerifiedReleaseTagInfo info = verified.Value!;
            _output.WriteLine($"verified_release_tag: {info.TagName} target={info.TargetCommitOid.Value} tag_object={info.TagObjectOid.Value} signer={info.SignerPrincipal}");
            return ExitCodes.Success;
        });

        return command;
    }
}
