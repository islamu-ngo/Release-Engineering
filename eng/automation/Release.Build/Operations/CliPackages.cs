using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Release.Build.Operations;

internal sealed partial record CliPackages(IReadOnlyDictionary<string, string> MemberDigests)
{
    public static async Task PackageReleaseAsync(string root, string scratch)
    {
        string version = Required("RELEASE_VERSION");
        RequirePackageVersion(version);
        string tag = Required("GITHUB_REF");
        BuildProcess process = new(root, new Dictionary<string, string?> { ["MinVerVersionOverride"] = null });
        if (tag != $"refs/tags/v{version}" || await process.RunAsync("tag-object", "git", ["rev-parse", "--verify", tag]) != Required("TAG_OBJECT")
            || await process.RunAsync("tag-commit", "git", ["rev-parse", $"{tag}^{{commit}}"]) != await process.RunAsync("checkout", "git", ["rev-parse", "HEAD"]))
        {
            throw new InvalidDataException("Release tag differs from preflight.");
        }

        await CreateValidatedAsync(process, scratch, version);
        Directory.Move(Path.Combine(scratch, "stage"), Required("STAGE"));
    }

    public static Task<CliPackages> CreateAsync(BuildProcess process, string scratch, string version)
    {
        RequirePackageVersion(version);
        return CreateValidatedAsync(process, scratch, version);
    }

    private static void RequirePackageVersion(string version)
    {
        if (!PackageIdentity.IsValidVersion(version))
        {
            throw new InvalidDataException("Packaging requires a valid package version without build metadata.");
        }
    }

    private static async Task<CliPackages> CreateValidatedAsync(BuildProcess process, string scratch, string version)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidDataException("Packaging requires Linux.");
        }

        string stage = Path.Combine(scratch, "stage");
        string[] options = [RuntimeClosure.Project, "-c", "Release", "-m:1", "-nr:false", "--verbosity", "minimal"];
        await process.RunAsync("pack", "dotnet", ["pack", .. options, "--output", stage]);
        if (!File.Exists(Path.Combine(stage, $"ISLAMU.Release.{version}.nupkg")))
        {
            throw new InvalidDataException("MinVer package version does not match the release.");
        }

        string revision = await process.RunAsync("checkout", "git", ["rev-parse", "HEAD"]);
        string attempt = Guid.NewGuid().ToString("N");
        string receipt = await process.RunReceiptAsync("scanner-tools", "dotnet", ["src/Release.Cli/bin/Release/net10.0/Release.Cli.dll",
            "ensure-tools", "--tools", "syft", "--json"]);
        var syft = CliResult.ReadTools(receipt, ["syft"]).Single();

        BuildProcess scanner = new(scratch, new Dictionary<string, string?> { ["SYFT_CHECK_FOR_APP_UPDATE"] = "false" });
        Dictionary<string, string> members = new(StringComparer.Ordinal);
        foreach (string rid in RuntimeClosure.Rids)
        {
            string directory = Path.Combine(scratch, rid);
            // Ask the SDK for the deps file it bundles, never the ordinary build's bin manifest.
            string deps = Path.Combine(Directory.CreateDirectory(Path.Combine(scratch, attempt, rid)).FullName, "Release.Cli.deps.json");
            await process.RunAsync("publish", "dotnet", ["publish", .. options, .. RuntimeClosure.StandaloneProperties(rid),
                $"-p:PublishDepsFilePath={deps}", "--output", directory]);
            bool windows = rid == "win-x64";
            string binary = Path.Combine(directory, windows ? "Release.Cli.exe" : "Release.Cli");
            string name = ArchiveName(version, rid);
            string destination = Path.Combine(stage, name);
            byte[] bytes = await File.ReadAllBytesAsync(binary);
            string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (windows)
            {
                await using var archive = await ZipFile.OpenAsync(destination, ZipArchiveMode.Create);
                await using var entry = await archive.CreateEntry("islamu-release.exe").OpenAsync();
                await entry.WriteAsync(bytes);
            }
            else
            {
                var mode = File.GetUnixFileMode(binary);
                if (!mode.HasFlag(UnixFileMode.UserExecute))
                {
                    throw new InvalidDataException($"Missing executable mode: {rid}.");
                }

                await WriteTarAsync(destination, bytes, mode);
                if (rid == "linux-x64")
                {
                    await process.RunAsync("package-version", binary, ["--version"]);
                }
            }

            var inventory = new PublishInventory(revision, attempt, version, rid, digest);
            await inventory.WriteAsync(scanner, syft, destination, deps);
            members.Add(rid, digest);
        }

        if (revision != await process.RunAsync("checkout", "git", ["rev-parse", "HEAD"]))
        {
            throw new InvalidDataException("Producer checkout changed during packaging.");
        }

        return new(members);
    }

    internal static string ArchiveName(string version, string rid) =>
        $"islamu-release-cli-{version}-{rid}." + (rid == "win-x64" ? "zip" : "tar.gz");

    private static async Task WriteTarAsync(string destination, byte[] bytes, UnixFileMode mode)
    {
        using MemoryStream payload = new(bytes, writable: false);
        await using FileStream file = File.Create(destination);
        await using GZipStream gzip = new(file, CompressionLevel.Optimal, leaveOpen: true);
        await using TarWriter writer = new(gzip, TarEntryFormat.Ustar, leaveOpen: true);
        await writer.WriteEntryAsync(new UstarTarEntry(TarEntryType.RegularFile, "islamu-release") { DataStream = payload, Mode = mode });
    }

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidDataException($"Missing {name}.");
}
