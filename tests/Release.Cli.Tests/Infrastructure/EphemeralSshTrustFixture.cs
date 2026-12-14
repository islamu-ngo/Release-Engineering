using Release.Cli.Abstractions;
using Release.Cli.Toolchain;

namespace Release.Cli.Tests.Infrastructure;

internal sealed class EphemeralSshTrustFixture : IDisposable
{
    private readonly ProcessRunner _runner = new();

    private EphemeralSshTrustFixture(string rootDir, string privateKeyPath, string publicKeyLine, string principal)
    {
        RootDirectory = rootDir;
        PrivateKeyPath = privateKeyPath;
        PublicKeyLine = publicKeyLine;
        Principal = principal;
    }

    public string RootDirectory { get; }

    public string PrivateKeyPath { get; }

    public string PublicKeyLine { get; }

    public string Principal { get; }

    public static async Task<EphemeralSshTrustFixture> CreateAsync(string principal = "steward@openislamu.invalid")
    {
        string rootDir = Path.Combine(Path.GetTempPath(), $"islamu-ssh-trust-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        string keyPath = Path.Combine(rootDir, "id_ed25519");

        ProcessRunner runner = new();
        OperationResult<ProcessExecutionResult> keygen = await runner.RunAsync(new ProcessExecutionRequest(
            FileName: "ssh-keygen",
            Arguments: ["-t", "ed25519", "-N", string.Empty, "-C", "ephemeral-test", "-f", keyPath],
            WorkingDirectory: rootDir));

        if (!keygen.IsSuccess || keygen.Value!.ExitCode != 0)
        {
            throw new InvalidOperationException($"ssh-keygen failed: {keygen.Message} {keygen.Value?.StandardError}");
        }

        string pubKey = (await File.ReadAllTextAsync(keyPath + ".pub")).Trim();
        return new EphemeralSshTrustFixture(rootDir, keyPath, pubKey, principal);
    }

    public async Task<string> WriteAllowedSignersAsync(string fileName, string namespacesCsv, string? overridePrincipal = null, string? overridePublicKey = null)
    {
        string path = Path.Combine(RootDirectory, fileName);
        string line = $"{overridePrincipal ?? Principal} namespaces=\"{namespacesCsv}\" {overridePublicKey ?? PublicKeyLine}\n";
        await File.WriteAllTextAsync(path, line);
        return path;
    }

    public async Task<string> SignBlobAsync(string targetFilePath, string sshNamespace)
    {
        OperationResult<ProcessExecutionResult> sign = await _runner.RunAsync(new ProcessExecutionRequest(
            FileName: "ssh-keygen",
            Arguments: ["-Y", "sign", "-f", PrivateKeyPath, "-n", sshNamespace, targetFilePath],
            WorkingDirectory: RootDirectory));

        if (!sign.IsSuccess || sign.Value!.ExitCode != 0)
        {
            throw new InvalidOperationException($"ssh-keygen -Y sign failed: {sign.Message} {sign.Value?.StandardError}");
        }

        return targetFilePath + ".sig";
    }

    public async Task<string> RunGitAsync(string repoDir, params string[] args)
    {
        List<string> fullArgs = ["-C", repoDir, .. args];
        OperationResult<ProcessExecutionResult> result = await _runner.RunAsync(new ProcessExecutionRequest("git", fullArgs));
        if (!result.IsSuccess || result.Value!.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {result.Message} {result.Value?.StandardError}");
        }

        return result.Value.StandardOut.Trim();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDirectory))
            {
                Directory.Delete(RootDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }
}
