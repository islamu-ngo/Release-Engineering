using System.Security.Cryptography;

namespace Release.Cli.Tests.Actions;

internal sealed record PreflightBinary(string Executable, string Archive, string Revision, string Digest, string ArchiveDigest)
{
    public static async Task<PreflightBinary> PublishAsync(ActionWorkspace work)
    {
        string revision = (await work.RunAsync("git", ["rev-parse", "HEAD"])).StandardOut.Trim();
        string publish = Path.Combine(work.Path, "publish");
        await work.RunAsync("dotnet", ["publish", "src/Release.Cli/Release.Cli.csproj", "--configuration", "Release",
            "-r", new ToolchainStore().ResolveCurrentPlatform(), "--artifacts-path", Path.Combine(work.Path, "artifacts"),
            "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true",
            "-p:PackAsTool=false", "-m:1", "-nr:false", "--output", publish, "--verbosity", "minimal"]);
        string binary = Path.Combine(publish, "islamu-release");
        File.Move(Path.Combine(publish, "Release.Cli"), binary);
        string archive = Path.Combine(work.Path, "cli.tar.gz");
        await work.RunAsync("tar", ["-czf", archive, "-C", publish, "islamu-release"]);
        return new(binary, archive, revision, Hash(binary), Hash(archive));
    }

    public static string Hash(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
