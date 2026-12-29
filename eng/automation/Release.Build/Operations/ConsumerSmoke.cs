using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Release.Build.Operations;

internal static partial class ConsumerSmoke
{
    [GeneratedRegex(@"\A[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant)]
    internal static partial Regex PackageVersion();

    public static async Task RunAsync(string root, string scratch, string package)
    {
        byte[] original = await File.ReadAllBytesAsync(package);
        string version = ReadVersion(package, original, out string revision);
        string digest = Convert.ToHexStringLower(SHA256.HashData(original));
        string approval = string.Create(CultureInfo.InvariantCulture, $"ISLAMU.Release:{version}:{revision}:{original.Length}:{digest}");
        string? expected = Environment.GetEnvironmentVariable("ISLAMU_TOOL_APPROVAL");
        if (expected is null
            ? revision != await new BuildProcess(root, new Dictionary<string, string?>()).RunAsync("checkout", "git", ["rev-parse", "HEAD"])
            : expected != approval)
        {
            throw new InvalidDataException("Candidate differs from the independent producer approval.");
        }

        string consumer = Directory.CreateDirectory(Path.Combine(scratch, "consumer")).FullName;
        string sdkPin = Path.Combine(consumer, "global.json");
        File.Copy(Path.Combine(root, "global.json"), sdkPin);
        using JsonDocument pin = JsonDocument.Parse(await File.ReadAllTextAsync(sdkPin));
        string packages = Path.Combine(consumer, "packages");
        BuildProcess process = new(consumer, new Dictionary<string, string?>(FixtureEnvironment(consumer))
        {
            ["DOTNET_CLI_HOME"] = Path.Combine(consumer, "home"),
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "1",
            ["DOTNET_ADDITIONAL_DEPS"] = null,
            ["DOTNET_SHARED_STORE"] = null,
            ["DOTNET_STARTUP_HOOKS"] = null,
            ["ISLAMU_TOOL_APPROVAL"] = null,
            ["NUGET_PACKAGES"] = packages,
            ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(consumer, "http"),
            ["NUGET_PLUGINS_CACHE_PATH"] = Path.Combine(consumer, "plugins"),
            ["NUGET_SCRATCH"] = Path.Combine(consumer, "temp"),
            ["NUGET_FALLBACK_PACKAGES"] = null,
            ["NUGET_PLUGIN_PATHS"] = null,
            ["NUGET_NETCORE_PLUGIN_PATHS"] = null,
            ["MinVerVersionOverride"] = null,
        });

        string sdk = await process.RunAsync("sdk-version", "dotnet", ["--version"]);
        if (sdk != pin.RootElement.GetProperty("sdk").GetProperty("version").GetString())
        {
            throw new InvalidDataException($"External consumer selected unexpected SDK {sdk}.");
        }

        string feed = Directory.CreateDirectory(Path.Combine(consumer, "feed")).FullName;
        string candidate = Path.Combine(feed, Path.GetFileName(package));
        await using (FileStream destination = new(candidate, FileMode.CreateNew, FileAccess.Write))
        {
            await destination.WriteAsync(original);
        }

        string manifest = Path.Combine(Directory.CreateDirectory(Path.Combine(consumer, ".config")).FullName, "dotnet-tools.json");
        await File.WriteAllTextAsync(manifest, $$$"""
            {"version":1,"isRoot":true,"tools":{"islamu.release":{"version":"{{{version}}}","commands":["islamu-release"]}} }
            """);
        string config = Path.Combine(consumer, "NuGet.Config");
        await File.WriteAllTextAsync(config, """
            <configuration>
              <packageSources><clear/><add key="candidate" value="./feed"/></packageSources>
              <fallbackPackageFolders><clear/></fallbackPackageFolders>
            </configuration>
            """);
        if (Directory.Exists(packages) || Directory.EnumerateFileSystemEntries(feed).Single() != candidate)
        {
            throw new InvalidDataException("Consumer requires a fresh cache and a single candidate.");
        }

        RequireApproved(candidate);
        Console.WriteLine($"consumer_restore approval={approval}");
        await process.RunAsync("tool-restore", "dotnet", ["tool", "restore", "--tool-manifest", manifest, "--configfile", config, "--disable-parallel"]);
        string normalized = version.ToLowerInvariant();
        string installed = Path.Combine(packages, "islamu.release", normalized);
        string restored = Path.Combine(installed, $"islamu.release.{normalized}.nupkg");
        RequireApproved(restored);
        foreach (string file in Directory.EnumerateFiles(packages, "*.nupkg", SearchOption.AllDirectories))
        {
            if (file != restored && file != Path.Combine(installed, "ISLAMU.Release.nupkg"))
            {
                throw new InvalidDataException("Unexpected package in isolated tool restore.");
            }

            RequireApproved(file);
        }

        VerifyInstalledTools(original, installed);
        Console.WriteLine("consumer_launch");
        string identity = await process.RunAsync("tool-version", "dotnet", ["tool", "run", "islamu-release", "--", "--version"]);
        if (identity != $"{version}+{revision}")
        {
            throw new InvalidDataException("Invoked tool version differs from the package manifest.");
        }

        await ExerciseResourcesAsync(root, consumer, process, ["dotnet", "tool", "run", "islamu-release", "--"]);
        RequireApproved(package);
        RequireApproved(candidate);
        Console.WriteLine($"consumer_ok sdk={sdk} id=ISLAMU.Release version={version} sha256={digest} tool={identity}");

        void RequireApproved(string path)
        {
            if (new FileInfo(path).Length != original.Length || Digest(path) != digest)
            {
                throw new InvalidDataException("Package differs from the approved original.");
            }
        }
    }

    public static async Task RunBinaryAsync(string root, string scratch, string binary)
    {
        BuildProcess process = new(scratch, FixtureEnvironment(scratch));
        await ExerciseResourcesAsync(root, scratch, process, [binary]);
    }

    private static Dictionary<string, string?> FixtureEnvironment(string directory) => new()
    {
        ["GIT_DIR"] = null,
        ["GIT_WORK_TREE"] = null,
        ["GIT_INDEX_FILE"] = null,
        ["GIT_COMMON_DIR"] = null,
        ["GIT_TEMPLATE_DIR"] = null,
        ["GIT_CONFIG_COUNT"] = null,
        ["GIT_CONFIG_GLOBAL"] = Path.Combine(directory, "empty.gitconfig"),
        ["GIT_CONFIG_NOSYSTEM"] = "1",
    };

    private static async Task ExerciseResourcesAsync(string root, string directory, BuildProcess process, string[] command)
    {
        string release = Directory.CreateDirectory(Path.Combine(directory, "eng", "release")).FullName;
        foreach (string file in new[] { "release-policy.yaml", "scope-registry.yaml" })
        {
            File.Copy(Path.Combine(root, "eng", "release", "policy", file), Path.Combine(release, file));
        }

        await File.WriteAllTextAsync(Path.Combine(release, "release.config.yaml"), """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample-smoke
              displayName: Sample Smoke
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample-smoke/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample-smoke.release-checksums
            policy:
              releasePolicyPath: eng/release/release-policy.yaml
              scopeRegistryPath: eng/release/scope-registry.yaml
            deliverables:
              images: []
              packages: []
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """);

        string fixtureHooks = Directory.CreateDirectory(Path.Combine(directory, "fixture-hooks")).FullName;
        await process.RunAsync("fixture-init", "git", ["init", "--quiet"]);
        string info = Directory.CreateDirectory(Path.Combine(directory, ".git", "info")).FullName;
        await File.WriteAllTextAsync(Path.Combine(info, "exclude"),
            "/prepared/\n/feed/\n/packages/\n/home/\n/http/\n/plugins/\n/temp/\n");
        await CommitAsync("chore(build): initialize sample");
        string baseline = await process.RunAsync("fixture-head", "git", ["rev-parse", "HEAD"]);
        string inputs = Directory.CreateDirectory(Path.Combine(release, "inputs", "0.1.0")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inputs, "release.yaml"), $"""
            schemaVersion: 1
            version: 0.1.0
            releaseDate: 2026-12-15
            previousPublishedTag: null
            baseCommitOid: {baseline}
            """);
        await File.WriteAllTextAsync(Path.Combine(inputs, "summary.md"), "External consumer proof");
        await process.RunAsync("fixture-stage", "git", ["add", "."]);
        await CommitAsync("fix(cli): restore local notes");
        string[] prefix = command[1..];
        await process.RunAsync("consumer-help", command[0], [.. prefix, "--help"]);
        await process.RunAsync("consumer-tools", command[0], [.. prefix, "verify-tools", "--tools", "git-cliff,oasdiff"]);
        await process.RunAsync("consumer-prepare", command[0], [.. prefix, "prepare", "--version", "0.1.0",
            "--dry-run", "--output-dir", "prepared"]);
        string notes = await File.ReadAllTextAsync(Path.Combine(directory, "prepared", "release-notes.md"));
        if (!notes.Contains("External consumer proof", StringComparison.Ordinal)
            || !notes.Contains("restore local notes", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Default template did not render the synthetic release.");
        }

        await process.RunAsync("consumer-usage", command[0], [.. prefix, "verify-tools", "--invalid-smoke-option"], expectedExit: 64);
        if ((await process.RunAsync("fixture-status", "git", ["status", "--porcelain"])).Length != 0)
        {
            throw new InvalidDataException("Consumer smoke left changes in the fixture checkout.");
        }

        Console.WriteLine("resources_ok embedded_lock=verified default_template=rendered usage_exit=64");

        Task<string> CommitAsync(string message) => process.RunAsync("fixture-commit", "git",
            ["-c", $"core.hooksPath={fixtureHooks}", "-c", "user.name=Sample", "-c", "user.email=sample@example.invalid", "-c", "commit.gpgSign=false",
                "commit", "--allow-empty", "--message", message]);
    }

    private static void VerifyInstalledTools(byte[] original, string directory)
    {
        using MemoryStream data = new(original, writable: false);
        using ZipArchive archive = new(data, ZipArchiveMode.Read);
        var tools = archive.Entries.Where(entry => entry.FullName.StartsWith("tools/", StringComparison.Ordinal))
            .ToDictionary(entry => entry.FullName, StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(directory, "tools"), "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (!tools.Remove(name, out ZipArchiveEntry? entry))
            {
                throw new InvalidDataException("Unexpected file in restored tool.");
            }

            using Stream packed = entry.Open();
            if (Convert.ToHexStringLower(SHA256.HashData(packed)) != Digest(file))
            {
                throw new InvalidDataException("Installed tool differs from the approved package.");
            }
        }

        if (tools.Count != 0)
        {
            throw new InvalidDataException("Incomplete restored tool.");
        }
    }

    private static string ReadVersion(string path, byte[] original, out string revision)
    {
        using MemoryStream data = new(original, writable: false);
        using ZipArchive archive = new(data, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.GetEntry("ISLAMU.Release.nuspec")
            ?? throw new InvalidDataException("Candidate is missing the ISLAMU.Release specification.");
        if (entry.Length > 1024 * 1024)
        {
            throw new InvalidDataException("Candidate package specification exceeds 1 MiB.");
        }

        using Stream stream = entry.Open();
        XElement spec;
        try
        {
            spec = XElement.Load(stream);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("Invalid candidate package specification.", ex);
        }

        XNamespace ns = spec.Name.Namespace;
        XElement? metadata = spec.Elements(ns + "metadata").SingleOrDefault();
        string? version = metadata?.Elements(ns + "version").SingleOrDefault()?.Value;
        revision = metadata?.Elements(ns + "repository").SingleOrDefault()?.Attribute("commit")?.Value ?? "";
        if (metadata?.Elements(ns + "id").SingleOrDefault()?.Value != "ISLAMU.Release" || version is null || !PackageVersion().IsMatch(version)
            || revision.Length != 40 || !revision.All(char.IsAsciiHexDigitLower)
            || Path.GetFileName(path) != $"ISLAMU.Release.{version}.nupkg")
        {
            throw new InvalidDataException("Candidate package identity is invalid.");
        }

        return version;
    }

    private static string Digest(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
