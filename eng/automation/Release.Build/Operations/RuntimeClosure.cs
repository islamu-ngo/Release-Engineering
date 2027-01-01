using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Release.Build.Operations;

internal static class RuntimeClosure
{
    internal const string Project = "src/Release.Cli/Release.Cli.csproj";
    internal const string CliAssembly = "src/Release.Cli/bin/Release/net10.0/Release.Cli.dll";
    internal static IReadOnlyList<string> Rids { get; } = ["linux-x64", "linux-arm64", "osx-arm64", "win-x64"];

    public static async Task WarmAsync(string root, string scratch)
    {
        RequireReferenceHost();
        BuildProcess process = new(root, new Dictionary<string, string?>());
        using var pins = ReadPins(root);
        var targets = await RequireTargetsAsync(process, pins.RootElement);
        using var producerAssets = await ReadAssetsAsync(Path.Combine(root, "src/Release.Cli/obj/project.assets.json"));
        string cache = PackageCache(producerAssets.RootElement);
        string[] locks = ReadLocks(root);
        foreach (string rid in Rids)
        {
            string artifacts = Path.Combine(scratch, rid, "artifacts");
            await RestoreAsync(process, rid, artifacts);
            using var restored = await ReadAssetsAsync(Path.Combine(artifacts, "obj/Release.Cli/project.assets.json"));
            var assets = restored.RootElement;
            if (!string.Equals(PackageCache(assets), cache, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Runtime restore did not use the producer cache.");
            }

            _ = assets.GetProperty("targets").GetProperty($"net10.0/{rid}");
            await VerifyRuntimePacksAsync(assets, cache, targets.GetProperty(rid));
            RequireSet("ordinary locks", locks, ReadLocks(root));
            Console.WriteLine($"runtime_packs_warmed rid={rid}");
        }
    }

    private static JsonDocument ReadPins(string root) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng/release/standalone-dependencies.json")));

    private static async Task<JsonElement> RequireTargetsAsync(BuildProcess process, JsonElement manifest)
    {
        if (await process.RunAsync("sdk-version", "dotnet", ["--version"]) != manifest.GetProperty("sdk").GetString())
        {
            throw new InvalidDataException("Unexpected SDK for standalone closure.");
        }

        var targets = manifest.GetProperty("targets");
        RequireSet("RIDs", Rids, targets.EnumerateObject().Select(entry => entry.Name));
        return targets;
    }

    private static Task<string> RestoreAsync(BuildProcess process, string rid, string artifacts, string? isolatedCache = null)
    {
        string[] isolation = isolatedCache is null
            ? [$"-p:ReleaseRuntimePackLockDirectory={Directory.CreateDirectory(Path.Combine(artifacts, "locks")).FullName}"]
            : ["--force", "--packages", isolatedCache];
        return process.RunAsync("restore", "dotnet", ["restore", Project, "--disable-parallel", .. isolation,
            "--artifacts-path", artifacts, .. StandaloneProperties(rid)]);
    }

    public static async Task VerifyAsync(string root, string scratch)
    {
        RequireReferenceHost();
        BuildProcess process = new(root, new Dictionary<string, string?>());
        using var pins = ReadPins(root);
        var manifest = pins.RootElement;
        var targets = await RequireTargetsAsync(process, manifest);
        var locks = ReadLocks(root);
        foreach (string rid in Rids)
        {
            string packages = Path.Combine(scratch, rid, "packages");
            string artifacts = Path.Combine(scratch, rid, "artifacts");
            foreach (string pass in new[] { "clean", "warm" })
            {
                await RestoreAsync(process, rid, artifacts, packages);
                string path = Path.Combine(artifacts, "obj/Release.Cli/project.assets.json");
                await VerifyAssetsAsync(path, rid, packages, manifest.GetProperty("packages"), targets.GetProperty(rid));
                RequireSet("ordinary locks", locks, ReadLocks(root));
                Console.WriteLine($"runtime_closure_ok rid={rid} pass={pass}");
            }
        }

        await process.RunAsync("publish-probe", "dotnet", ["publish", "tests/TrimProbe/TrimProbe.csproj", "-c", "Release",
            "-r", "linux-x64", "--self-contained", "true", "-p:PackAsTool=false", "-m:1", "-nr:false",
            "--artifacts-path", Path.Combine(scratch, "probe-artifacts"), "--output", Path.Combine(scratch, "probe")]);
        string roots = await process.RunAsync("trim-probe", Path.Combine(scratch, "probe/TrimProbe"), []);
        RequireSet("rooted probe", ["Release.Core", "Release.Application", "Release.Infrastructure"],
            roots.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        RequireSet("ordinary locks", locks, ReadLocks(root));
        Console.WriteLine("trim_probe_ok");
    }

    private static void RequireReferenceHost()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            throw new InvalidOperationException("The reference cross-restore host is linux-x64.");
        }
    }

    internal static void RequireHost(string rid)
    {
        string host = OperatingSystem.IsLinux()
            ? $"linux-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}"
            : RuntimeInformation.RuntimeIdentifier;
        if (!Rids.Contains(rid, StringComparer.Ordinal) || rid != host)
        {
            throw new InvalidOperationException("Native runner does not match the requested RID.");
        }
    }

    public static async Task RunNativeAsync(string root, string scratch, string rid)
    {
        RequireHost(rid);
        string publish = Path.Combine(scratch, "native");
        BuildProcess process = new(root, new Dictionary<string, string?>());
        string[] locks = ReadLocks(root);
        await process.RunAsync("publish", "dotnet", ["publish", Project, "--configuration", "Release",
            "-m:1", "-nr:false", "--output", publish, "--artifacts-path", Path.Combine(scratch, "publish-artifacts"),
            .. StandaloneProperties(rid)]);
        RequireSet("ordinary locks", locks, ReadLocks(root));
        string binary = Path.Combine(publish, OperatingSystem.IsWindows() ? "Release.Cli.exe" : "Release.Cli");
        await process.RunAsync("native-version", binary, ["--version"]);
        await process.RunAsync("native-tools", binary, ["ensure-tools", "--tools", "git-cliff,oasdiff"]);
        await ConsumerSmoke.RunBinaryAsync(root, Directory.CreateDirectory(Path.Combine(scratch, "consumer")).FullName, binary);
        Console.WriteLine($"native_smoke_ok rid={rid}");
    }

    internal static string[] StandaloneProperties(string rid) =>
    [
        $"-p:RuntimeIdentifier={rid}", "-p:PackAsTool=false", "-p:SelfContained=true",
        "-p:PublishTrimmed=true", "-p:PublishSingleFile=true", "-p:ILLinkTreatWarningsAsErrors=true",
    ];

    private static async Task<JsonDocument> ReadAssetsAsync(string path) =>
        JsonDocument.Parse(await File.ReadAllBytesAsync(path));

    private static string PackageCache(JsonElement assets)
    {
        string? path = assets.GetProperty("project").GetProperty("restore").GetProperty("packagesPath").GetString();
        return path is not null && Path.IsPathFullyQualified(path)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
            : throw new InvalidDataException("Missing absolute NuGet package cache.");
    }

    private static async Task VerifyAssetsAsync(string path, string rid, string cache, JsonElement packages, JsonElement runtime)
    {
        using var document = await ReadAssetsAsync(path);
        JsonElement assets = document.RootElement;
        var resolved = assets.GetProperty("libraries").EnumerateObject()
            .Where(item => item.Value.GetProperty("type").GetString() == "package")
            .ToDictionary(item => item.Name, item => item.Value.GetProperty("sha512").GetString(), StringComparer.Ordinal);
        RequireSet("resolved packages", packages.EnumerateObject().Select(item => item.Name), resolved.Keys);
        var target = assets.GetProperty("targets").GetProperty($"net10.0/{rid}");
        RequireSet("target packages", resolved.Keys, target.EnumerateObject()
            .Where(item => item.Value.GetProperty("type").GetString() == "package").Select(item => item.Name));
        foreach (var item in packages.EnumerateObject())
        {
            if (resolved[item.Name] != item.Value.GetProperty("contentHash").GetString())
            {
                throw new InvalidDataException($"Changed content hash: {item.Name}.");
            }

            await VerifyArchiveAsync(cache, item.Name, item.Value.GetProperty("archiveSha512"));
        }

        await VerifyRuntimePacksAsync(assets, cache, runtime);
    }

    private static async Task VerifyRuntimePacksAsync(JsonElement assets, string cache, JsonElement runtime)
    {
        var downloads = assets.GetProperty("project").GetProperty("frameworks").GetProperty("net10.0")
            .GetProperty("downloadDependencies").EnumerateArray().Select(item =>
                $"{item.GetProperty("name").GetString()!.ToLowerInvariant()}:{item.GetProperty("version").GetString()}");
        RequireSet("runtime packs", runtime.EnumerateObject().Select(item =>
        {
            string[] identity = item.Name.Split('/');
            return $"{identity[0]}:[{identity[1]}, {identity[1]}]";
        }), downloads);
        foreach (var pack in runtime.EnumerateObject())
        {
            await VerifyArchiveAsync(cache, pack.Name, pack.Value);
        }
    }

    private static async Task VerifyArchiveAsync(string cache, string key, JsonElement expected)
    {
        string[] identity = key.ToLowerInvariant().Split('/');
        string archive = Path.Combine(cache, identity[0], identity[1], $"{identity[0]}.{identity[1]}.nupkg");
        await using var stream = File.OpenRead(archive);
        string observed = Convert.ToBase64String(await SHA512.HashDataAsync(stream));
        if (observed != expected.GetString())
        {
            throw new InvalidDataException($"Changed archive hash: {key}.");
        }
    }

    private static string[] ReadLocks(string root) =>
        [.. Directory.EnumerateFiles(root, "packages.lock.json", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin" or ".git"))
            .Select(path => $"{path}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}")];

    private static void RequireSet(string label, IEnumerable<string> expected, IEnumerable<string> actual)
    {
        if (!expected.Order(StringComparer.Ordinal).SequenceEqual(actual.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidDataException($"Missing, extra or changed {label}.");
        }
    }
}
