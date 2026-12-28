using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Conformance;

internal sealed class HybridPayloadInventory(string version, string identity, string scannerVersion)
{
    private const string Deps = "Hybrid.Cli.deps.json";
    private const string Theme = "node_modules/hybrid-theme/";
    private const string DesktopPage = "usr/share/hybrid/index.html";
    private const string Launcher = "usr/share/applications/hybrid.desktop";

    internal async Task CheckBrowserAsync(byte[] archive, string source)
    {
        var files = await ReadAsync(archive);
        RequireSet(files.Keys, ["index.html", Theme + "package.json", Theme + "theme.css"]);
        await MatchSourceAsync(files, source);
        string html = Encoding.UTF8.GetString(files["index.html"]);
        if (!html.Contains(identity, StringComparison.Ordinal) || !html.Contains(Theme + "theme.css", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Browser identity or stylesheet reference differs.");
        }
    }

    internal async Task CheckCliAsync(ActionWorkspace work, byte[] archive, string publish)
    {
        var files = await ReadAsync(archive);
        RequireSet(files.Keys, ["Hybrid.Cli", "Hybrid.Cli.dll", "Hybrid.Delay.dll", Deps, "Hybrid.Cli.runtimeconfig.json"]);
        await MatchSourceAsync(files, publish);
        CheckDependencies(files);
        string run = Directory.CreateDirectory(Path.Combine(work.Path, "hybrid", version, "run")).FullName;
        foreach (var (name, bytes) in files)
        {
            await File.WriteAllBytesAsync(Path.Combine(run, name), bytes);
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The hybrid apphost requires Linux.");
        }

        string executable = Path.Combine(run, "Hybrid.Cli");
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        string seconds = version == FixtureRepository.First ? "2" : "1.25";
        string expected = version == FixtureRepository.First ? "2000" : "1250";
        var result = await work.RunAsync(executable, [seconds], run);
        if (result.StandardOut.TrimEnd() != $"{identity} {RuntimeInformation.RuntimeIdentifier}: {expected} ms")
        {
            throw new InvalidDataException("Extracted CLI identity or delay calculation differs.");
        }

        if (version == FixtureRepository.Next)
        {
            byte[] previous = await File.ReadAllBytesAsync(Path.Combine(work.Path, "hybrid", FixtureRepository.First, "publish", Deps));
            Refuse(() => CheckDependencies(new(files, StringComparer.Ordinal) { [Deps] = previous }), "prior publish metadata");
        }
    }

    private void CheckDependencies(Dictionary<string, byte[]> files)
    {
        var manifest = JsonNode.Parse(files[Deps])!;
        const string target = ".NETCoreApp,Version=v10.0";
        if ((string?)manifest["runtimeTarget"]!["name"] != target)
        {
            throw new InvalidDataException("Unexpected hybrid runtime target.");
        }

        string[] libraries = [$"Hybrid.Cli/{version}", $"Hybrid.Delay/{version}"];
        RequireSet(manifest["libraries"]!.AsObject().Select(pair => pair.Key), libraries);
        var runtime = manifest["targets"]![target]!.AsObject();
        RequireSet(runtime.Select(pair => pair.Key), libraries);
        foreach (string library in libraries)
        {
            RequireSet(runtime[library]!["runtime"]!.AsObject().Select(pair => pair.Key), [library.Split('/')[0] + ".dll"]);
        }
    }

    internal async Task CheckDebianAsync(ActionWorkspace work, byte[] archive, byte[] page)
    {
        string dir = Directory.CreateDirectory(Path.Combine(work.Path, "hybrid", version, "debian")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(dir, "desktop.deb"), archive);
        var list = await work.RunAsync("ar", ["t", "desktop.deb"], dir);
        RequireSet(list.StandardOut.Split('\n', StringSplitOptions.RemoveEmptyEntries), ["debian-binary", "control.tar.gz", "data.tar.gz"]);
        await work.RunAsync("ar", ["x", "desktop.deb"], dir);
        var control = await ReadAsync(await File.ReadAllBytesAsync(Path.Combine(dir, "control.tar.gz")));
        RequireSet(control.Keys, ["control", "md5sums"]);
        string[] fields = Encoding.UTF8.GetString(control["control"]).Split('\n');
        RequireSet(fields.Where(line => line.StartsWith("Package:", StringComparison.Ordinal)
            || line.StartsWith("Architecture:", StringComparison.Ordinal) || line.StartsWith("Version:", StringComparison.Ordinal)),
            ["Package: hybrid-desktop", "Architecture: all", $"Version: {version}"]);
        var data = await ReadAsync(await File.ReadAllBytesAsync(Path.Combine(dir, "data.tar.gz")));
        RequireSet(data.Keys, [Launcher, DesktopPage]);
        byte[] launcher = await File.ReadAllBytesAsync(Path.Combine(work.Root, "tests/fixtures/HybridApplication/payload/hybrid.desktop.txt"));
        if (!data[Launcher].SequenceEqual(launcher) || !data[DesktopPage].SequenceEqual(page)
            || !Encoding.UTF8.GetString(data[DesktopPage]).Contains(identity, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Desktop launcher, page or producer differs.");
        }
    }

    private static async Task<Dictionary<string, byte[]>> ReadAsync(byte[] archive)
    {
        using MemoryStream stream = new(archive, writable: false);
        await using GZipStream gzip = new(stream, CompressionMode.Decompress, leaveOpen: true);
        await using TarReader reader = new(gzip, leaveOpen: true);
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        while (await reader.GetNextEntryAsync() is { } entry)
        {
            string name = entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name;
            if (entry.EntryType == TarEntryType.Directory)
            {
                continue;
            }

            if (entry.EntryType != TarEntryType.RegularFile || entry.DataStream is null
                || entry.Mode.HasFlag(UnixFileMode.UserExecute) != (name == "Hybrid.Cli"))
            {
                throw new InvalidDataException($"Unexpected member or mode: {name}.");
            }

            using MemoryStream bytes = new();
            await entry.DataStream.CopyToAsync(bytes);
            files.Add(name, bytes.ToArray());
        }

        return files;
    }

    private static async Task MatchSourceAsync(Dictionary<string, byte[]> files, string source)
    {
        foreach (var (name, bytes) in files)
        {
            byte[] original = await File.ReadAllBytesAsync(Path.Combine(source, name));
            if (!bytes.SequenceEqual(original))
            {
                throw new InvalidDataException($"Member differs from producer: {name}.");
            }
        }
    }

    internal void CheckReports(Dictionary<string, byte[]> subjects, Dictionary<string, byte[]> reports)
    {
        string browser = $"hybrid-browser-{version}.tar.gz";
        string cli = $"hybrid-cli-{version}.tar.gz";
        string desktop = $"hybrid-desktop-{version}.deb";
        Dictionary<string, string[]> expected = new(StringComparer.Ordinal)
        {
            [browser] = [$"pkg:npm/hybrid-theme@{version}"],
            [cli] = [$"pkg:nuget/Hybrid.Cli@{version}", $"pkg:nuget/Hybrid.Delay@{version}"],
            [desktop] = [$"pkg:deb/hybrid-desktop@{version}?arch=all"],
        };
        Verify(subjects, reports);

        Dictionary<string, byte[]> incomplete = new(subjects, StringComparer.Ordinal);
        incomplete.Remove(browser);
        Refuse(() => Verify(incomplete, reports), "missing browser archive");
        Refuse(() => Verify(subjects, new(reports, StringComparer.Ordinal)
        {
            [browser] = reports[cli],
            [cli] = reports[browser],
        }), "exchanged predicates");
        byte[] changed = [.. subjects[desktop]];
        changed[^1] ^= 1;
        Refuse(() => Verify(new(subjects, StringComparer.Ordinal) { [desktop] = changed }, reports), "different package digest");
        JsonNode missing = JsonNode.Parse(reports[cli])!;
        var components = missing["components"]!.AsArray();
        components.Remove(components.Single(item => (string?)item!["name"] == "Hybrid.Delay"));
        Refuse(() => Verify(subjects, new(reports, StringComparer.Ordinal)
        {
            [cli] = Encoding.UTF8.GetBytes(missing.ToJsonString()),
        }), "omitted delay library");

        void Verify(Dictionary<string, byte[]> artifacts, Dictionary<string, byte[]> predicates)
        {
            RequireSet(artifacts.Keys, [.. expected.Keys]);
            RequireSet(predicates.Keys, [.. expected.Keys]);
            foreach (var (name, packages) in expected)
            {
                JsonNode report = JsonNode.Parse(predicates[name])!;
                CheckOwner(name, report, artifacts[name]);
                CheckComponents(report, packages);
            }
        }

        void CheckOwner(string name, JsonNode report, byte[] bytes)
        {
            var metadata = report["metadata"]!;
            var scanner = metadata["tools"]!["components"]!.AsArray().Single()!;
            var owner = metadata["component"]!;
            string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if ((string?)report["bomFormat"] != "CycloneDX" || (string?)scanner["name"] != "syft"
                || (string?)scanner["version"] != scannerVersion || (string?)owner["type"] != "file"
                || (string?)owner["name"] != name || (string?)owner["version"] != "sha256:" + digest)
            {
                throw new InvalidDataException($"Predicate binding differs for {name}.");
            }
        }
    }

    private void CheckComponents(JsonNode report, string[] packages)
    {
        List<string> observed = [];
        foreach (var component in report["components"]!.AsArray())
        {
            if ((string?)component!["type"] == "file")
            {
                continue;
            }

            string purl = component["purl"]!.GetValue<string>();
            string name = component["name"]!.GetValue<string>();
            if ((string?)component["version"] != version || !purl.Contains($"/{name}@{version}", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Hybrid component identity differs: {purl}.");
            }

            observed.Add(purl);
        }

        RequireSet(observed, packages);
    }

    private static void Refuse(Action check, string caseName)
    {
        try
        {
            check();
        }
        catch (InvalidDataException)
        {
            return;
        }

        throw new InvalidOperationException($"Hybrid inventory accepted {caseName}.");
    }

    private static void RequireSet(IEnumerable<string> actual, string[] expected)
    {
        string[] observed = [.. actual.Order(StringComparer.Ordinal)];
        if (!observed.SequenceEqual(expected.Order(StringComparer.Ordinal)))
        {
            throw new InvalidDataException($"Expected [{string.Join(", ", expected)}], observed [{string.Join(", ", observed)}].");
        }
    }
}
