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
        string consumer = Directory.CreateDirectory(Path.Combine(scratch, "consumer")).FullName;
        string sdkPin = Path.Combine(consumer, "global.json");
        File.Copy(Path.Combine(root, "global.json"), sdkPin);
        using JsonDocument pin = JsonDocument.Parse(await File.ReadAllTextAsync(sdkPin));
        string packages = Path.Combine(consumer, "packages");
        BuildProcess process = new(consumer, new Dictionary<string, string?>
        {
            ["DOTNET_CLI_HOME"] = Path.Combine(consumer, "home"),
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["NUGET_PACKAGES"] = packages,
            ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(consumer, "http"),
            ["NUGET_PLUGINS_CACHE_PATH"] = Path.Combine(consumer, "plugins"),
            ["NUGET_SCRATCH"] = Path.Combine(consumer, "temp"),
            ["NUGET_FALLBACK_PACKAGES"] = null,
            ["MinVerVersionOverride"] = null,
        });

        string sdk = await process.RunAsync("dotnet", ["--version"]);
        if (sdk != pin.RootElement.GetProperty("sdk").GetProperty("version").GetString())
        {
            throw new InvalidDataException($"External consumer selected unexpected SDK {sdk}.");
        }

        string feed = Directory.CreateDirectory(Path.Combine(consumer, "feed")).FullName;
        string candidate = Path.Combine(feed, Path.GetFileName(package));
        File.Copy(package, candidate);
        string version = ReadVersion(candidate);
        string digest = Digest(candidate);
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
        await process.RunAsync("dotnet", ["tool", "restore", "--tool-manifest", manifest, "--configfile", config, "--disable-parallel"]);
        string restored = Directory.EnumerateFiles(Path.Combine(packages, "islamu.release"), "islamu.release.*.nupkg",
            SearchOption.AllDirectories).Single();
        if (Digest(restored) != digest)
        {
            throw new InvalidDataException("Restored package differs from the packed candidate.");
        }

        string identity = await process.RunAsync("dotnet", ["tool", "run", "islamu-release", "--", "--version"]);
        if (identity.Split('+', 2)[0] != version)
        {
            throw new InvalidDataException("Invoked tool version differs from the package manifest.");
        }

        await ExerciseResourcesAsync(root, consumer, process, ["dotnet", "tool", "run", "islamu-release", "--"]);
        Console.WriteLine($"consumer_ok sdk={sdk} id=ISLAMU.Release version={version} sha256={digest} tool={identity}");
    }

    public static async Task RunBinaryAsync(string root, string scratch, string binary)
    {
        BuildProcess process = new(scratch, new Dictionary<string, string?>());
        await ExerciseResourcesAsync(root, scratch, process, [binary]);
    }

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
        await process.RunAsync("git", ["init", "--quiet"]);
        await CommitAsync("chore(build): initialize sample");
        string baseline = await process.RunAsync("git", ["rev-parse", "HEAD"]);
        await CommitAsync("fix(cli): restore local notes");
        string inputs = Directory.CreateDirectory(Path.Combine(release, "inputs", "0.1.0")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inputs, "release.yaml"), $"""
            schemaVersion: 1
            version: 0.1.0
            releaseDate: 2026-12-15
            previousPublishedTag: null
            baseCommitOid: {baseline}
            """);
        await File.WriteAllTextAsync(Path.Combine(inputs, "summary.md"), "External consumer proof");
        string[] prefix = command[1..];
        await process.RunAsync(command[0], [.. prefix, "--help"]);
        await process.RunAsync(command[0], [.. prefix, "verify-tools", "--tools", "git-cliff,oasdiff"]);
        await process.RunAsync(command[0], [.. prefix, "prepare", "--version", "0.1.0",
            "--dry-run", "--output-dir", "prepared"]);
        string notes = await File.ReadAllTextAsync(Path.Combine(directory, "prepared", "release-notes.md"));
        if (!notes.Contains("External consumer proof", StringComparison.Ordinal)
            || !notes.Contains("restore local notes", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Default template did not render the synthetic release.");
        }

        await process.RunAsync(command[0], [.. prefix, "verify-tools", "--invalid-smoke-option"], expectedExit: 64);
        Console.WriteLine("resources_ok embedded_lock=verified default_template=rendered usage_exit=64");

        Task<string> CommitAsync(string message) => process.RunAsync("git",
            ["-c", $"core.hooksPath={fixtureHooks}", "-c", "user.name=Sample", "-c", "user.email=sample@example.invalid", "-c", "commit.gpgSign=false",
                "commit", "--allow-empty", "--message", message]);
    }

    private static string ReadVersion(string path)
    {
        using ZipArchive archive = ZipFile.OpenRead(path);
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
        XElement? metadata = spec.Element(ns + "metadata");
        string? version = metadata?.Element(ns + "version")?.Value;
        if (metadata?.Element(ns + "id")?.Value != "ISLAMU.Release" || version is null || !PackageVersion().IsMatch(version)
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
