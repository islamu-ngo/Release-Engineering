using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Release.Build.Operations;

internal sealed class VerifiedCli(BuildProcess process, string executable, string[] prefix)
{
    public Task<string> RunAsync(string operation, params string[] arguments) =>
        process.RunAsync(operation, executable, [.. prefix, .. arguments]);

    public Task<string> ToolsAsync(List<string> names) =>
        process.RunReceiptAsync("prepare-tools", executable, [.. prefix, "ensure-tools", "--tools", string.Join(',', names), "--json"]);

    public static async Task<VerifiedCli> ResolveAsync(BuildProcess process, string scratch, string version, string commit)
    {
        string revision = Value("CLI_REVISION");
        if (!IsHex(revision, 40))
        {
            throw new InvalidDataException("A reviewed CLI commit SHA is required.");
        }

        VerifiedCli cli;
        string mode = Value("CLI_MODE");
        switch (mode)
        {
            case "source":
                if (Value("GITHUB_REPOSITORY").Length == 0 || Value("CLI_ACTION_REPOSITORY") != Value("GITHUB_REPOSITORY")
                    || Value("GITHUB_WORKFLOW_SHA") != revision || await process.RunAsync("source-head", "git", ["rev-parse", "--verify", "HEAD"]) != revision
                    || await process.RunAsync("source-root", "git", ["rev-parse", "--show-toplevel"]) != Directory.GetCurrentDirectory())
                {
                    throw new InvalidDataException("The approved source, workflow and checkout revisions must match.");
                }

                if (await process.RunAsync("source-status", "git", ["status", "--porcelain", "--ignored", "--untracked-files=all", "--ignore-submodules=none"]) != "")
                {
                    throw new InvalidDataException("Expected a fresh source checkout.");
                }

                cli = new(process, "dotnet", ["src/Release.Cli/bin/Release/net10.0/Release.Cli.dll"]);
                break;
            case "standalone":
                cli = new(process, await CaptureAsync(process, scratch, revision), []);
                break;
            default:
                throw new InvalidDataException("cli-mode must be source or standalone.");
        }

        await VerifyEventAsync(process, version, commit);
        if (mode == "source")
        {
            await process.RunAsync("source-build", "dotnet", ["build", "src/Release.Cli/Release.Cli.csproj",
                "--configuration", "Release", "-m:1", "-nr:false", "--verbosity", "quiet", "-p:RestoreLockedMode=true"]);
        }

        if (!(await cli.RunAsync("cli-identity", "--version")).EndsWith("+" + revision, StringComparison.Ordinal))
        {
            throw new InvalidDataException("CLI producer revision mismatch.");
        }

        return cli;
    }

    private static async Task VerifyEventAsync(BuildProcess process, string version, string commit)
    {
        if (version.Length == 0 || Value("GITHUB_REF") != "refs/tags/v" + version)
        {
            throw new InvalidDataException("Event tag differs from verified release version.");
        }

        if (Value("GITHUB_SHA") != commit || await HeadAsync(process) != commit)
        {
            throw new InvalidDataException("Checkout or event differs from verified release commit.");
        }
    }

    internal static Task<string> HeadAsync(BuildProcess process) => process.RunAsync("prepare-head", "git", ["rev-parse", "HEAD"]);

    private static async Task<string> CaptureAsync(BuildProcess process, string scratch, string revision)
    {
        string archive = Value("CLI_ARCHIVE");
        if (archive.Length != 0)
        {
            archive = Path.GetFullPath(archive);
        }
        string archiveDigest = Value("CLI_ARCHIVE_SHA256");
        string digest = Value("CLI_SHA256");
        if (revision != Value("CLI_ACTION_REF") || !IsHex(archiveDigest, 64) || !IsHex(digest, 64)
            || !await IsRegularFileAsync(process, archive))
        {
            throw new InvalidDataException("Pin the Action revision, CLI archive and executable independently.");
        }

        string binary = Path.Combine(scratch, "islamu-release");
        using FileStream capture = new(Path.Combine(scratch, "cli.tar.gz"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using (var source = File.OpenRead(archive))
        {
            await CopyVerifiedAsync(source, capture, archiveDigest, "CLI archive digest mismatch.");
        }

        capture.Position = 0;
        using GZipStream gzip = new(capture, CompressionMode.Decompress);
        using TarReader reader = new(gzip);
        var member = await reader.GetNextEntryAsync();
        if (member is not { Name: "islamu-release", EntryType: TarEntryType.RegularFile or TarEntryType.V7RegularFile, DataStream: { } data }
            || !member.Mode.HasFlag(UnixFileMode.UserExecute))
        {
            throw new InvalidDataException("Expected a single executable islamu-release archive member.");
        }

        using (FileStream output = new(binary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await CopyVerifiedAsync(data, output, digest, "CLI executable digest mismatch.");
        }

        if (await reader.GetNextEntryAsync() is not null)
        {
            throw new InvalidDataException("Expected a single executable islamu-release archive member.");
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidDataException("Preparation requires a Linux runner.");
        }

        File.SetUnixFileMode(binary, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return binary;
    }

    private static async Task CopyVerifiedAsync(Stream source, Stream destination, string expected, string error)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        long length = 0;
        int count;
        while ((count = await source.ReadAsync(buffer)) > 0)
        {
            length += count;
            if (length > 1024L * 1024 * 1024)
            {
                throw new InvalidDataException("CLI input exceeds the size limit.");
            }

            hash.AppendData(buffer, 0, count);
            await destination.WriteAsync(buffer.AsMemory(0, count));
        }

        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != expected)
        {
            throw new InvalidDataException(error);
        }
    }

    internal static async Task<bool> IsRegularFileAsync(BuildProcess process, string path)
    {
        if (path.Length == 0 || !File.Exists(path) || !Unlinked(path))
        {
            return false;
        }

        // File.Exists also accepts Unix FIFOs. Check the file type without opening it.
        try
        {
            await process.RunAsync("regular-file", "/usr/bin/test", ["-f", path]);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static bool Unlinked(string path)
    {
        for (string? item = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); item is not null; item = Path.GetDirectoryName(item))
        {
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }
        }

        return true;
    }

    internal static string Value(string key) => Environment.GetEnvironmentVariable(key) ?? "";
    private static bool IsHex(string value, int length) => value.Length == length && value.All(char.IsAsciiHexDigitLower);
}
