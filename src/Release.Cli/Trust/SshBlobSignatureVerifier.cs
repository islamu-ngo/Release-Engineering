using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;
using Release.Cli.Trust.Models;

namespace Release.Cli.Trust;

internal sealed class SshBlobSignatureVerifier(IProcessRunner processRunner)
{
    private const long MaximumSignedBlobBytes = 16L * 1024 * 1024;
    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<OperationResult<VerifiedBlobSignatureInfo>> VerifyAsync(
        string filePath,
        string signaturePath,
        string allowedSignersPath,
        OpenSshNamespace expectedNamespace,
        CancellationToken cancellationToken = default)
    {
        string fullFile = Path.GetFullPath(filePath);
        string fullSig = Path.GetFullPath(signaturePath);
        string fullSigners = Path.GetFullPath(allowedSignersPath);

        OperationResult inputCheck = ValidateInputFiles(fullFile, fullSig, fullSigners);
        if (!inputCheck.IsSuccess)
        {
            return OperationResult<VerifiedBlobSignatureInfo>.FailFrom(inputCheck);
        }

        OperationResult<IReadOnlyList<string>> principals = await FindEnrolledPrincipalsAsync(fullSigners, fullSig, cancellationToken);
        if (!principals.IsSuccess)
        {
            return OperationResult<VerifiedBlobSignatureInfo>.FailFrom(principals);
        }

        string payloadText = await File.ReadAllTextAsync(fullFile, cancellationToken);
        foreach (string principal in principals.Value!)
        {
            OperationResult<ProcessExecutionResult> verifyProc = await _processRunner.RunAsync(
                new ProcessExecutionRequest(
                    FileName: "ssh-keygen",
                    Arguments:
                    [
                        "-Y", "verify",
                        "-f", fullSigners,
                        "-I", principal,
                        "-n", expectedNamespace.Value,
                        "-s", fullSig,
                    ],
                    StandardInput: payloadText,
                    Timeout: TimeSpan.FromSeconds(30)),
                cancellationToken);

            if (verifyProc.IsSuccess
                && verifyProc.Value!.ExitCode == 0
                && verifyProc.Value.StandardOut.Contains($"Good \"{expectedNamespace.Value}\" signature", StringComparison.Ordinal))
            {
                return OperationResult<VerifiedBlobSignatureInfo>.Ok(new VerifiedBlobSignatureInfo(
                    fullFile,
                    fullSig,
                    expectedNamespace,
                    principal));
            }
        }

        return OperationResult<VerifiedBlobSignatureInfo>.Fail(
            DiagnosticCodes.ChecksumSignatureInvalid,
            $"Detached OpenSSH signature '{fullSig}' failed verification under namespace '{expectedNamespace.Value}'.");
    }

    private async Task<OperationResult<IReadOnlyList<string>>> FindEnrolledPrincipalsAsync(
        string fullSigners,
        string fullSig,
        CancellationToken cancellationToken)
    {
        OperationResult<ProcessExecutionResult> findProc = await _processRunner.RunAsync(
            new ProcessExecutionRequest(
                FileName: "ssh-keygen",
                Arguments: ["-Y", "find-principals", "-f", fullSigners, "-s", fullSig],
                Timeout: TimeSpan.FromSeconds(15)),
            cancellationToken);

        if (!findProc.IsSuccess)
        {
            return OperationResult<IReadOnlyList<string>>.FailFrom(findProc);
        }

        if (findProc.Value!.ExitCode != 0)
        {
            return OperationResult<IReadOnlyList<string>>.Fail(
                DiagnosticCodes.ChecksumSignatureInvalid,
                $"No enrolled signer principal matched signature '{fullSig}': {findProc.Value.StandardError.Trim()}");
        }

        List<string> principals = findProc.Value.StandardOut
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return principals.Count > 0
            ? OperationResult<IReadOnlyList<string>>.Ok(principals)
            : OperationResult<IReadOnlyList<string>>.Fail(
                DiagnosticCodes.ChecksumSignatureInvalid,
                $"ssh-keygen find-principals returned no principal for '{fullSig}'.");
    }

    private static OperationResult ValidateInputFiles(string fullFile, string fullSig, string fullSigners)
    {
        if (!File.Exists(fullSigners))
        {
            return OperationResult.Fail(DiagnosticCodes.ConfigNotFound, $"allowed-signers file not found at '{fullSigners}'.", ExitCodeCategory.NotConfigured);
        }

        if (!File.Exists(fullFile))
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactMissing, $"Signed checksum file not found at '{fullFile}'.");
        }

        if (!File.Exists(fullSig))
        {
            return OperationResult.Fail(DiagnosticCodes.ChecksumSignatureMissing, $"Detached signature file not found at '{fullSig}'.");
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullFile)
            || PathSafety.IsSymlinkOrReparsePoint(fullSig)
            || PathSafety.IsSymlinkOrReparsePoint(fullSigners))
        {
            return OperationResult.Fail(DiagnosticCodes.PathSymlinkRejected, "Symlinks are forbidden for signed checksums, signatures, or allowed-signers.");
        }

        if (new FileInfo(fullFile).Length > MaximumSignedBlobBytes)
        {
            return OperationResult.Fail(DiagnosticCodes.ArtifactSizeCeilingExceeded, $"Signed checksum file '{fullFile}' exceeds {MaximumSignedBlobBytes} byte ceiling.");
        }

        return OperationResult.Ok();
    }
}
