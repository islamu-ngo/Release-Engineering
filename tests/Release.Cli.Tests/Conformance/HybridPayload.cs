using System.Text;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Conformance;

internal static class HybridPayload
{
    internal static async Task CreateAsync(ActionWorkspace work, string packages, string sboms, string version, string revision)
    {
        ToolPins pins = ToolchainLockLoader.LoadEmbedded().Value!;
        ResolvedToolLockEntry nfpm = pins.Resolve("nfpm").Value!;
        ResolvedToolLockEntry syft = pins.Resolve("syft").Value!;
        string identity = $"{version}+{revision}.{Guid.NewGuid():N}";
        string root = Directory.CreateDirectory(Path.Combine(work.Path, "hybrid", version)).FullName;
        string inputs = Path.Combine(work.Root, "tests/fixtures/HybridApplication/payload");
        string browser = $"hybrid-browser-{version}.tar.gz";
        string cli = $"hybrid-cli-{version}.tar.gz";
        string desktop = $"hybrid-desktop-{version}.deb";
        string[] names = [browser, cli, desktop];
        string web = Path.Combine(root, "web");
        string publish = Path.Combine(root, "publish");
        string theme = Directory.CreateDirectory(Path.Combine(web, "node_modules/hybrid-theme")).FullName;
        string html = (await File.ReadAllTextAsync(Path.Combine(inputs, "index.html.txt")))
            .Replace("{identity}", identity, StringComparison.Ordinal);
        string css = await File.ReadAllTextAsync(Path.Combine(inputs, "theme.css.txt"));
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), html);
        await File.WriteAllTextAsync(Path.Combine(theme, "theme.css"), css);
        await ExpandAsync("package.json", theme);
        await work.RunAsync("tar", ["-czf", Path.Combine(root, browser), "index.html",
            "node_modules/hybrid-theme/package.json", "node_modules/hybrid-theme/theme.css"], web);

        await PublishAsync(work, root, identity);
        await work.RunAsync("tar", ["-czf", Path.Combine(root, cli), .. Directory.EnumerateFiles(publish)
            .Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)], publish);

        string page = html.Replace("""<link rel="stylesheet" href="node_modules/hybrid-theme/theme.css">""",
            $"<style>{css}</style>", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(root, "index.html"), page);
        File.Copy(Path.Combine(inputs, "hybrid.desktop.txt"), Path.Combine(root, "hybrid.desktop"));
        await ExpandAsync("nfpm.yaml", root);
        await work.RunAsync(VerifiedPath(nfpm), ["package", "--config", "nfpm.yaml", "--packager", "deb",
            "--target", Path.Combine(root, desktop)], root);

        Dictionary<string, byte[]> subjects = new(StringComparer.Ordinal);
        Dictionary<string, byte[]> reports = new(StringComparer.Ordinal);
        using ActionWorkspace scanner = new();
        scanner.Env["SYFT_CHECK_FOR_APP_UPDATE"] = "false";
        scanner.Env["SYFT_DOTNET_EXCLUDE_PROJECT_REFERENCES"] = "false";
        scanner.Env["SYFT_JAVASCRIPT_SEARCH_REMOTE_LICENSES"] = "false";
        foreach (string name in names)
        {
            subjects.Add(name, await File.ReadAllBytesAsync(Path.Combine(root, name)));
            string report = name + ".cdx.json";
            string[] extra = name == browser ? ["--select-catalogers", "+javascript-package-cataloger"] : [];
            await scanner.RunAsync(VerifiedPath(syft), ["scan", $"file:{name}", .. extra, "-o", $"cyclonedx-json={report}"], root);
            reports.Add(name, await File.ReadAllBytesAsync(Path.Combine(root, report)));
        }

        HybridPayloadInventory inventory = new(version, identity, syft.Version);
        await inventory.CheckBrowserAsync(subjects[browser], web);
        await inventory.CheckCliAsync(work, subjects[cli], publish);
        await inventory.CheckDebianAsync(work, subjects[desktop], Encoding.UTF8.GetBytes(page));
        inventory.CheckReports(subjects, reports);
        Directory.CreateDirectory(packages);
        Directory.CreateDirectory(sboms);
        foreach (string name in names)
        {
            await File.WriteAllBytesAsync(Path.Combine(packages, name), subjects[name]);
            await File.WriteAllBytesAsync(Path.Combine(sboms, name + ".cdx.json"), reports[name]);
        }

        async Task ExpandAsync(string file, string destination)
        {
            string template = await File.ReadAllTextAsync(Path.Combine(inputs, file + ".txt"));
            await File.WriteAllTextAsync(Path.Combine(destination, file), template.Replace("{version}", version, StringComparison.Ordinal));
        }
    }

    private static async Task PublishAsync(ActionWorkspace work, string root, string identity)
    {
        string inputs = Path.Combine(work.Root, "tests/fixtures/HybridApplication/payload");
        string source = Path.Combine(root, "source");
        Directory.CreateDirectory(Path.Combine(source, "Delay"));
        File.Copy(Path.Combine(work.Root, "global.json"), Path.Combine(source, "global.json"));
        foreach (string file in new[] { "Hybrid.Cli.csproj", "Program.cs", "Delay/Hybrid.Delay.csproj", "Delay/Delay.cs" })
        {
            File.Copy(Path.Combine(inputs, Path.GetFileName(file) + ".txt"), Path.Combine(source, file));
        }

        await File.WriteAllTextAsync(Path.Combine(source, "NuGet.Config"),
            "<configuration><packageSources><clear /></packageSources></configuration>");
        await work.RunAsync("dotnet", ["publish", "Hybrid.Cli.csproj", "-c", "Release", "-m:1", "-nr:false",
            "-p:UseSharedCompilation=false", "-p:DebugType=embedded", $"-p:Version={identity.Split('+')[0]}",
            $"-p:InformationalVersion={identity}", "--self-contained", "false", "--output", Path.Combine(root, "publish")], source);
    }

    private static string VerifiedPath(ResolvedToolLockEntry entry)
    {
        var tool = new ToolchainStore().VerifyTool(entry);
        return tool.IsSuccess ? tool.Value!.ExecutablePath : throw new InvalidDataException(tool.Message);
    }
}
