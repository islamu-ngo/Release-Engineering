using System.Text.RegularExpressions;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Core.Values;
using Release.Cli.Trust.Models;

namespace Release.Cli.Trust;

internal sealed partial class GitTagSignatureVerifier(IProcessRunner processRunner, GitRepositoryValidator gitValidator)
{
    private const int RegexTimeoutMs = 100;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly GitRepositoryValidator _gitValidator = gitValidator;

    public async Task<OperationResult<VerifiedReleaseTagInfo>> VerifyAsync(
        string repositoryRoot,
        string rawTag,
        string rawEventSha,
        string allowedSignersPath,
        string? requiredSignerPrincipal = null,
        CancellationToken cancellationToken = default)
    {
        OperationResult<SemVerVersion> parsedTag = SemVerVersion.ParseTag(rawTag);
        if (!parsedTag.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedReleaseTagInfo>(parsedTag);
        }

        OperationResult<GitOid> expectedEventOid = GitOid.Parse(rawEventSha);
        if (!expectedEventOid.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedReleaseTagInfo>(expectedEventOid);
        }

        string fullAllowedSigners = Path.GetFullPath(allowedSignersPath);
        if (!File.Exists(fullAllowedSigners))
        {
            return OperationResult.Fail<VerifiedReleaseTagInfo>(
                DiagnosticCodes.ConfigNotFound,
                $"allowed-signers trust file not found at '{fullAllowedSigners}'.",
                FailureKind.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullAllowedSigners))
        {
            return OperationResult.Fail<VerifiedReleaseTagInfo>(
                DiagnosticCodes.PathSymlinkRejected,
                $"allowed-signers file '{fullAllowedSigners}' must not be a symlink.");
        }

        OperationResult<string> objectType = await _gitValidator.GetTagObjectTypeAsync(repositoryRoot, rawTag, cancellationToken);
        if (!objectType.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedReleaseTagInfo>(objectType);
        }

        if (!string.Equals(objectType.Value, "tag", StringComparison.Ordinal))
        {
            return OperationResult.Fail<VerifiedReleaseTagInfo>(
                DiagnosticCodes.TagNotAnnotated,
                $"Release tag '{rawTag}' is a '{objectType.Value}' (lightweight tag); a signed annotated tag object is required.");
        }

        OperationResult<GitOid> tagObjectOid = await _gitValidator.GetTagObjectOidAsync(repositoryRoot, rawTag, cancellationToken);
        OperationResult<GitOid> targetCommitOid = await _gitValidator.ResolveTagTargetCommitOidAsync(repositoryRoot, rawTag, cancellationToken);
        if (!tagObjectOid.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedReleaseTagInfo>(tagObjectOid);
        }

        if (!targetCommitOid.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedReleaseTagInfo>(targetCommitOid);
        }

        if (!string.Equals(targetCommitOid.Value.Value, expectedEventOid.Value.Value, StringComparison.Ordinal))
        {
            return OperationResult.Fail<VerifiedReleaseTagInfo>(
                DiagnosticCodes.TagTargetMismatch,
                $"Release tag '{rawTag}' targets commit '{targetCommitOid.Value.Value}', which does not match expected event SHA '{expectedEventOid.Value.Value}'.");
        }

        OperationResult<ProcessExecutionResult> verifyResult = await _processRunner.RunAsync(
            new ProcessExecutionRequest(
                FileName: "git",
                Arguments:
                [
                    "-C", repositoryRoot,
                    "-c", "gpg.format=ssh",
                    "-c", $"gpg.ssh.allowedSignersFile={fullAllowedSigners}",
                    "verify-tag",
                    "--raw",
                    rawTag,
                ],
                Timeout: TimeSpan.FromSeconds(30)),
            cancellationToken);

        if (!verifyResult.IsSuccess)
        {
            return OperationResult.FailFrom<VerifiedReleaseTagInfo>(verifyResult);
        }

        ProcessExecutionResult proc = verifyResult.Value!;
        string? signer = ExtractVerifiedPrincipal(proc.StandardError);
        if (proc.ExitCode != 0 || string.IsNullOrEmpty(signer))
        {
            return OperationResult.Fail<VerifiedReleaseTagInfo>(
                DiagnosticCodes.TagSignatureInvalid,
                $"OpenSSH signature verification failed for annotated tag '{rawTag}': {proc.StandardError.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(requiredSignerPrincipal)
            && !string.Equals(signer, requiredSignerPrincipal, StringComparison.Ordinal))
        {
            return OperationResult.Fail<VerifiedReleaseTagInfo>(
                DiagnosticCodes.TagSignatureInvalid,
                $"Tag '{rawTag}' was signed by '{signer}', expected required signer '{requiredSignerPrincipal}'.");
        }

        return OperationResult.Ok<VerifiedReleaseTagInfo>(new VerifiedReleaseTagInfo(
            rawTag,
            parsedTag.Value,
            targetCommitOid.Value,
            tagObjectOid.Value,
            signer));
    }

    private static string? ExtractVerifiedPrincipal(string stderr)
    {
        foreach (string rawLine in stderr.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            Match sshMatch = GoodGitSshSignatureRegex().Match(rawLine.Trim());
            if (sshMatch.Success)
            {
                return sshMatch.Groups["principal"].Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\AGood ""git"" signature for (?<principal>\S+) with ", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex GoodGitSshSignatureRegex();
}
