using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;
using Release.Cli.Trust;
using Release.Cli.Trust.Models;

namespace Release.Cli.Commands;

internal sealed class VerifyChecksumsCommand(
    CommandContextLoader contextLoader,
    SshBlobSignatureVerifier signatureVerifier,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly SshBlobSignatureVerifier _signatureVerifier = signatureVerifier;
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

            string dir = Path.GetFullPath(parseResult.GetValue(dirOption)!);
            ReleaseArtifactSealer sealer = new(ctx.Value!.Config);
            OperationResult<ReleaseArtifactManifestDocument> verified = await sealer.VerifySealedDirectoryAsync(
                dir, version.Value, commit.Value, cancellationToken);
            if (!verified.IsSuccess)
            {
                return _contextLoader.EmitFailure(verified);
            }

            bool requireSig = parseResult.GetValue(requireSignatureOption);
            string sumsPath = Path.Combine(dir, ReleaseArtifactSealer.Sha256SumsFileName);
            string sigPath = sumsPath + ".sig";
            string signerSummary = "unsigned";

            if (requireSig || File.Exists(sigPath))
            {
                string? signersOverride = parseResult.GetValue(allowedSignersOption);
                OperationResult<string> signersPath = string.IsNullOrWhiteSpace(signersOverride)
                    ? PathSafety.ResolveContainedPath(ctx.Value.RepositoryRoot, ctx.Value.Config.Trust.AllowedSignersPath)
                    : OperationResult<string>.Ok(Path.GetFullPath(signersOverride));
                if (!signersPath.IsSuccess)
                {
                    return _contextLoader.EmitFailure(signersPath);
                }

                OperationResult<VerifiedBlobSignatureInfo> sigResult = await _signatureVerifier.VerifyAsync(
                    sumsPath, sigPath, signersPath.Value!, ctx.Value.Config.Trust.ChecksumNamespace, cancellationToken);
                if (!sigResult.IsSuccess)
                {
                    return _contextLoader.EmitFailure(sigResult);
                }

                signerSummary = sigResult.Value!.SignerPrincipal;
            }

            _output.WriteLine($"verified_checksums: version={version.Value.Value} artifacts={verified.Value!.Artifacts.Count} signer={signerSummary}");
            return ExitCodes.Success;
        });

        return command;
    }
}
