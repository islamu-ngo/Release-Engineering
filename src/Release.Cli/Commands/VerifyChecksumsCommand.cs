using System.CommandLine;
using Release.Core.Values;

namespace Release.Cli.Commands;

internal sealed class VerifyChecksumsCommand(
    CommandContextLoader contextLoader,
    VerifyRelease verify,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> dirOption = new("--directory") { Description = "Directory containing sealed release artifacts and SHA256SUMS.", Required = true };
        Option<string> versionOption = new("--version") { Description = "Expected release SemVer version.", Required = true };
        Option<string> tagOption = new("--tag") { Description = "Expected release Git tag (vX.Y.Z).", Required = true };
        Option<string> commitOption = new("--commit") { Description = "Expected Git commit OID.", Required = true };
        Option<string?> allowedSignersOption = new("--allowed-signers") { Description = "Optional override path to allowed-signers." };
        Option<bool> requireSignatureOption = new("--require-signature") { Description = "Require and verify SHA256SUMS.sig under trust.checksumNamespace." };

        Command command = new("verify-checksums", "Verify sealed release artifacts, SHA256SUMS, and optional/required SHA256SUMS.sig offline.")
        {
            dirOption,
            versionOption,
            tagOption,
            commitOption,
            allowedSignersOption,
            requireSignatureOption,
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
            var verified = await verify.ExecuteAsync(ctx.Value!.Config, ctx.Value.RepositoryRoot,
                directory: parseResult.GetValue(dirOption)!, version: identity.Version, expectedCommit: identity.Commit,
                allowedSignersOverridePath: parseResult.GetValue(allowedSignersOption),
                requireSignature: parseResult.GetValue(requireSignatureOption), cancellationToken: cancellationToken);
            if (!verified.IsSuccess)
            {
                return _contextLoader.EmitFailure(verified);
            }

            var bundle = verified.Value!;
            string signerSummary = bundle.Signer ?? "unsigned";
            _output.WriteLine($"verified_checksums: version={identity.Version.Value} artifacts={bundle.Manifest.Artifacts.Count} signer={signerSummary}");
            return ExitCodes.Success;
        });

        return command;
    }
}
