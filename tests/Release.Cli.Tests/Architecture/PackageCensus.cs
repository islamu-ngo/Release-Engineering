using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Release.Cli.Tests.Architecture;

internal static class PackageCensus
{
    private const string Tools = "tools/net10.0/any/";
    internal const string Manifest = Tools + "Release.Cli.deps.json";
    private static readonly string[] Locales =
        ["cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant"];

    private static readonly string[] Products = ["Release.Cli", "Release.Application", "Release.Core", "Release.Infrastructure"];
    private static readonly string[] Neutral = [.. Products, "System.CommandLine", "YamlDotNet"];

    internal sealed record Expectations(ProductImagePolicy.Inputs Inputs, string PublishVersion, IReadOnlyDictionary<string, byte[]> Images)
    {
        internal static Expectations Read(string root, ProductImagePolicy.Inputs inputs)
        {
            // Both packs publish here. The subsequent standalone publishes use separate RID directories.
            string directory = Path.Combine(root, "src/Release.Cli/bin/Release/net10.0/publish");
            try
            {
                // A no-build publish can differ from the MinVer nuspec.
                using var publish = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "Release.Cli.deps.json")),
                    new JsonDocumentOptions { AllowDuplicateProperties = false });
                const string prefix = "Release.Cli/";
                string cli = publish.RootElement.GetProperty("libraries").EnumerateObject()
                    .Single(item => item.Name.StartsWith(prefix, StringComparison.Ordinal)).Name;
                return new(inputs, cli[prefix.Length..], Neutral.ToDictionary(name => name,
                    name => File.ReadAllBytes(Path.Combine(directory, name + ".dll")), StringComparer.Ordinal));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or KeyNotFoundException)
            {
                throw new InvalidDataException("publish snapshot");
            }
        }
    }

    internal static void Verify(ZipArchive package, string version, Expectations expected)
    {
        DependencyGraph.RequireSame("packed entries",
        [
            "_rels/.rels", "[Content_Types].xml", "package/services/metadata/core-properties/nuget.psmdcp",
            "ISLAMU.Release.nuspec", "README.md", Tools + "DotnetToolSettings.xml",
            Manifest, Tools + "Release.Cli.runtimeconfig.json",
            .. Neutral.Select(name => Tools + name + ".dll"),
            .. Locales.Select(locale => $"{Tools}{locale}/System.CommandLine.resources.dll"),
        ], package.Entries.Select(entry => entry.FullName));

        if (version != expected.PublishVersion)
        {
            throw new InvalidDataException("publish version");
        }

        VerifyManifest(package, version);
        foreach (string name in Neutral)
        {
            byte[] bytes = Capture(package.GetEntry(Tools + name + ".dll")!);
            if (Products.Contains(name, StringComparer.Ordinal))
            {
                var image = InspectProduct(bytes);
                ProductImagePolicy.Verify(name, image, expected.Inputs);
                DependencyGraph.VerifyProductReferences(name, image.ReferencedAssemblies);
            }
            else
            {
                VerifyLibrary(name, bytes);
            }

            if (!bytes.AsSpan().SequenceEqual(expected.Images[name]))
            {
                throw new InvalidDataException("publish bytes");
            }
        }
    }

    private static byte[] Capture(ZipArchiveEntry entry)
    {
        using Stream source = entry.Open();
        using MemoryStream buffer = new();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static AssemblyInspectionResult InspectProduct(byte[] bytes)
    {
        try
        {
            return AssemblyIlInspector.Inspect(bytes);
        }
        catch (Exception error) when (error is InvalidDataException or BadImageFormatException or IOException)
        {
            throw new InvalidDataException("invalid managed image");
        }
    }

    private static void VerifyLibrary(string name, byte[] bytes)
    {
        // Third-party dependencies need identity and role checks, not product-specific traversal.
        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            using PEReader pe = new(stream);
            MetadataReader metadata = pe.GetMetadataReader();
            if (!metadata.IsAssembly || metadata.GetString(metadata.GetAssemblyDefinition().Name) != name)
            {
                throw new InvalidDataException("assembly identity");
            }

            if (metadata.GetString(metadata.GetModuleDefinition().Name) != name + ".dll")
            {
                throw new InvalidDataException("module identity");
            }

            if (pe.PEHeaders.CorHeader?.EntryPointTokenOrRelativeVirtualAddress != 0)
            {
                throw new InvalidDataException("entry point role");
            }
        }
        catch (Exception error) when (error is BadImageFormatException or InvalidOperationException or IOException)
        {
            throw new InvalidDataException("invalid managed image");
        }
    }

    private static void VerifyManifest(ZipArchive package, string version)
    {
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
