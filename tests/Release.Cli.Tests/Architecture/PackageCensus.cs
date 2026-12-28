using System.IO.Compression;
using System.Text.Json;

namespace Release.Cli.Tests.Architecture;

internal static class PackageCensus
{
    private const string Tools = "tools/net10.0/any/";
    internal const string Manifest = Tools + "Release.Cli.deps.json";
    private static readonly string[] Locales =
        ["cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant"];

    internal static void Verify(ZipArchive package, string version)
    {
        DependencyGraph.RequireSame("packed entries",
        [
            "_rels/.rels", "[Content_Types].xml", "package/services/metadata/core-properties/nuget.psmdcp",
            "ISLAMU.Release.nuspec", "README.md", Tools + "DotnetToolSettings.xml",
            Manifest, Tools + "Release.Cli.runtimeconfig.json",
            Tools + "Release.Cli.dll", Tools + "Release.Application.dll", Tools + "Release.Core.dll",
            Tools + "Release.Infrastructure.dll", Tools + "System.CommandLine.dll", Tools + "YamlDotNet.dll",
            .. Locales.Select(locale => $"{Tools}{locale}/System.CommandLine.resources.dll"),
        ], package.Entries.Select(entry => entry.FullName));

        using Stream stream = package.GetEntry(Manifest)!.Open();
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
        JsonElement root = document.RootElement;
        const string framework = ".NETCoreApp,Version=v10.0";
        const string command = "System.CommandLine/2.0.0";
        const string yaml = "YamlDotNet/18.1.2";
        string cli = $"Release.Cli/{version}";
        string[] libraries = [cli, "Release.Application/1.0.0", "Release.Core/1.0.0", "Release.Infrastructure/1.0.0", command, yaml];
        RequireKeys(root, "libraries", libraries);
        RequireKeys(root, "targets", [framework]);
        JsonElement targets = root.GetProperty("targets");
        RequireKeys(targets, framework, libraries);
        if (root.GetProperty("runtimeTarget").GetProperty("name").GetString() != framework)
        {
            throw new InvalidDataException($"{Manifest}: unexpected runtime target.");
        }

        foreach (string library in libraries)
        {
            string expectedType = library is command or yaml ? "package" : "project";
            if (root.GetProperty("libraries").GetProperty(library).GetProperty("type").GetString() != expectedType)
            {
                throw new InvalidDataException($"{Manifest}: unexpected library type for {library}.");
            }
        }

        JsonElement runtime = targets.GetProperty(framework);
        VerifyTarget(cli, "Release.Cli.dll", ["Release.Application/1.0.0", "Release.Core/1.0.0", "Release.Infrastructure/1.0.0", command]);
        VerifyTarget("Release.Application/1.0.0", "Release.Application.dll", ["Release.Core/1.0.0"]);
        VerifyTarget("Release.Core/1.0.0", "Release.Core.dll", []);
        VerifyTarget("Release.Infrastructure/1.0.0", "Release.Infrastructure.dll", ["Release.Application/1.0.0", "Release.Core/1.0.0", yaml]);
        VerifyTarget(yaml, "lib/net10.0/YamlDotNet.dll", []);
        VerifyTarget(command, "lib/net8.0/System.CommandLine.dll", []);
        DependencyGraph.RequireSame($"{Manifest} satellites",
            Locales.Select(locale => $"lib/net8.0/{locale}/System.CommandLine.resources.dll:{locale}"),
            runtime.GetProperty(command).GetProperty("resources").EnumerateObject()
                .Select(item => $"{item.Name}:{item.Value.GetProperty("locale").GetString()}"));

        void VerifyTarget(string library, string asset, string[] dependencies)
        {
            JsonElement target = runtime.GetProperty(library);
            List<string> sections = ["runtime"];
            if (library == command)
            {
                sections.Add("resources");
            }

            if (dependencies.Length != 0)
            {
                sections.Add("dependencies");
                DependencyGraph.RequireSame($"{Manifest} {library} dependencies", dependencies,
                    target.GetProperty("dependencies").EnumerateObject().Select(item => $"{item.Name}/{item.Value.GetString()}"));
            }

            RequireKeys(runtime, library, sections);
            RequireKeys(target, "runtime", [asset]);
        }
    }

    private static void RequireKeys(JsonElement parent, string name, IEnumerable<string> expected) =>
        DependencyGraph.RequireSame($"{Manifest} {name}", expected, parent.GetProperty(name).EnumerateObject().Select(item => item.Name));
}
