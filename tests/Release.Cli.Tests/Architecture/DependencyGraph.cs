using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Release.Cli.Tests.Architecture;

internal static class DependencyGraph
{
    private sealed record Subject(string Project, string Role, string[] References, string[] BuildOnly)
    {
        public string Name => Path.GetFileNameWithoutExtension(Project);
        public bool Shipped => Project.StartsWith("src/", StringComparison.Ordinal);
    }

    private static readonly Subject[] Subjects =
    [
        new("src/Release.Core/Release.Core.csproj", "core", [], []),
        new("src/Release.Application/Release.Application.csproj", "application", ["Release.Core"], []),
        new("src/Release.Infrastructure/Release.Infrastructure.csproj", "adapters", ["Release.Core", "Release.Application"], []),
        new("src/Release.Cli/Release.Cli.csproj", "host", ["Release.Core", "Release.Application", "Release.Infrastructure"], []),
        new("eng/automation/Release.Build/Release.Build.csproj", "build", [], []),
        new("tests/TestChild/TestChild.csproj", "peer", [], []),
        new("tests/TrimProbe/TrimProbe.csproj", "probe", ["Release.Core", "Release.Application", "Release.Infrastructure"], []),
        new("tests/Release.Cli.Tests/Release.Cli.Tests.csproj", "tests", ["Release.Cli", "Release.Core", "Release.Application", "Release.Infrastructure"], ["Release.Build", "TestChild", "TrimProbe"]),
    ];

    internal static IReadOnlyList<AssemblyInspectionResult> InspectDistribution() =>
        Subjects.Where(subject => subject.Shipped)
            .Select(subject => AssemblyIlInspector.Inspect(Path.Combine(AppContext.BaseDirectory, subject.Name + ".dll")))
            .ToArray();

    public static async Task VerifyAsync()
    {
        string root = await RunAsync(AppContext.BaseDirectory, "git", "rev-parse", "--show-toplevel");
        string head = await RunAsync(root, "git", "rev-parse", "HEAD");
        List<string> report = [$"utc={DateTimeOffset.UtcNow:O} commit={head}"];
        string[] projects = Subjects.Select(subject => subject.Project).ToArray();
        var solution = XDocument.Load(Path.Combine(root, "Release.slnx"));
        RequireSame("solution", projects, solution.Descendants("Project").Select(project => project.Attribute("Path")!.Value));
        RequireSame("filesystem", projects, new[] { "src", "tests", "eng" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.csproj", SearchOption.AllDirectories))
            .Where(IsSource).Select(path => Relative(root, path)));

        foreach (var subject in Subjects)
        {
            await InspectAsync(root, subject, report);
        }

        await VerifyPackageAsync(root, report);
        report.Add("missing=0 unclassified=0 duplicate=0");
        await File.WriteAllLinesAsync(Path.Combine(AppContext.BaseDirectory, "architecture-census.txt"), report);
    }

    private static async Task InspectAsync(string root, Subject subject, List<string> report)
    {
        string evaluation = await RunAsync(root, "dotnet", "msbuild", subject.Project, "-nologo", "-p:Configuration=Release",
            "-getProperty:TargetPath,AssemblyName", "-getItem:Compile,ProjectReference,TrimmerRootAssembly");
        using JsonDocument document = JsonDocument.Parse(evaluation);
        JsonElement properties = document.RootElement.GetProperty("Properties");
        JsonElement items = document.RootElement.GetProperty("Items");
        RequireSame($"{subject.Name} trimmer roots", subject.Role == "probe" ? subject.References : [],
            items.GetProperty("TrimmerRootAssembly").EnumerateArray().Select(item => item.GetProperty("Identity").GetString()!));
        string target = properties.GetProperty("TargetPath").GetString()!;
        if (!File.Exists(target))
        {
            throw new InvalidDataException($"Missing assembly for {subject.Project}: {target}");
        }

        var assembly = AssemblyIlInspector.Inspect(target);
        RequireSame("assembly identity", [subject.Name], [assembly.AssemblyName]);
        var references = items.GetProperty("ProjectReference").EnumerateArray().ToArray();
        RequireSame($"{subject.Name} project references", subject.References.Select(ProjectPath),
            references.Where(item => !IsBuildOnly(item)).Select(item => Relative(root, FullPath(item))));
        RequireSame($"{subject.Name} build-only references", subject.BuildOnly.Select(ProjectPath),
            references.Where(IsBuildOnly).Select(item => Relative(root, FullPath(item))));
        RequireSame($"{subject.Name} compiled references", subject.References,
            assembly.ReferencedAssemblies.Where(IsFirstParty));

        string directory = Path.GetDirectoryName(Path.Combine(root, subject.Project))!;
        string[] sources = items.GetProperty("Compile").EnumerateArray().Select(FullPath)
            .Select(path => Relative(directory, path)).ToArray();
        RequireSame($"{subject.Name} compile inputs",
            Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories).Where(IsSource)
                .Select(path => Relative(directory, path)), sources);

        if (subject.Shipped)
        {
            string[] documents = assembly.SourceFileToTopLevelTypes.Keys.Select(path => path.Replace('\\', '/')).ToArray();
            RequireSame($"{subject.Name} declarations", sources,
                documents.SelectMany(path => sources.Where(source => path.EndsWith('/' + source, StringComparison.Ordinal))));
            foreach (string declaration in assembly.SourceFileToTopLevelTypes.Values.SelectMany(types => types))
            {
                RequireClassified(declaration);
            }
        }

        report.Add($"role={subject.Role} project={subject.Project} assembly={assembly.AssemblyName} sources={sources.Length} types={assembly.DeclaredTypes.Count}");
        report.Add($"references={string.Join(',', assembly.ReferencedAssemblies)}");
        report.Add($"declarations={string.Join(',', assembly.DeclaredTypes)}");
    }

    private static async Task VerifyPackageAsync(string root, List<string> report)
    {
        DirectoryInfo output = Directory.CreateTempSubdirectory("architecture-pack-");
        try
        {
            await RunAsync(root, "dotnet", "pack", "src/Release.Cli/Release.Cli.csproj", "--no-build",
                "--configuration", "Release", "-m:1", "-nr:false", "--output", output.FullName);
            await using ZipArchive package = await ZipFile.OpenReadAsync(output.GetFiles("*.nupkg").Single().FullName);
            // The no-build tool publish can use a different project version from the MinVer nuspec.
            using var publish = JsonDocument.Parse(await File.ReadAllBytesAsync(
                Path.Combine(root, "src/Release.Cli/bin/Release/net10.0/publish/Release.Cli.deps.json")));
            string cli = publish.RootElement.GetProperty("libraries").EnumerateObject()
                .Single(item => item.Name.StartsWith("Release.Cli/", StringComparison.Ordinal)).Name;
            PackageCensus.Verify(package, cli["Release.Cli/".Length..]);
            string[] shipped = package.Entries.Where(entry => entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Select(entry => Path.GetFileNameWithoutExtension(entry.Name)).Where(IsFirstParty).ToArray();
            RequireSame("packed assemblies", Subjects.Where(subject => subject.Shipped).Select(subject => subject.Name), shipped);
            report.Add($"packed={string.Join(',', shipped.Order(StringComparer.Ordinal))}");
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }

    internal static void RequireClassified(string declaration)
    {
        if (declaration.StartsWith("Release.Core.Values.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Core.Models.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Core.Collections.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Core.Rules.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Core.Diagnostics.", StringComparison.Ordinal)
            || declaration == "Release.Cli.Program" || declaration.StartsWith("Release.Application.Inputs.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Application.Outputs.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Application.Strategies.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Application.Operations.", StringComparison.Ordinal)
            || declaration.StartsWith("Release.Application.Ports.", StringComparison.Ordinal))
        {
            return;
        }

        string[] parts = declaration.Split('.');
        bool known = parts.Length >= 4 && parts[0] == "Release" && parts[1] switch
        {
            "Cli" => parts[2] is "Binding" or "Commands" or "Composition" or "Presentation",
            "Infrastructure" => parts[2] is "FileSystem" or "Git" or "OpenSsh" or "Processes" or "Tools" or "Json" or "Yaml",
            _ => false,
        };
        if (!known)
        {
            throw new InvalidDataException($"Unclassified declaration: {declaration}");
        }
    }

    internal static void RequireSame(string subject, IEnumerable<string> expected, IEnumerable<string> actual)
    {
        string[] required = expected.Order(StringComparer.Ordinal).ToArray();
        string[] observed = actual.Order(StringComparer.Ordinal).ToArray();
        if (!required.SequenceEqual(observed, StringComparer.Ordinal) || observed.Distinct(StringComparer.Ordinal).Count() != observed.Length)
        {
            string missing = string.Join(", ", required.Except(observed, StringComparer.Ordinal));
            string unknown = string.Join(", ", observed.Except(required, StringComparer.Ordinal));
            string duplicates = string.Join(", ", observed.GroupBy(name => name, StringComparer.Ordinal)
                .Where(group => group.Count() > 1).Select(group => group.Key));
            throw new InvalidDataException($"{subject}: missing [{missing}], unexpected [{unknown}], duplicate [{duplicates}].");
        }
    }

    private static string ProjectPath(string name) => Subjects.Single(subject => subject.Name == name).Project;
    private static string FullPath(JsonElement item) => item.GetProperty("FullPath").GetString()!;
    private static bool IsBuildOnly(JsonElement item) => item.TryGetProperty("ReferenceOutputAssembly", out var value)
        && string.Equals(value.GetString(), "false", StringComparison.OrdinalIgnoreCase);
    private static bool IsFirstParty(string name) => name.StartsWith("Release.", StringComparison.Ordinal) || name is "TestChild" or "TrimProbe";
    private static bool IsSource(string path) => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj");
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static async Task<string> RunAsync(string directory, string command, params string[] arguments)
    {
        var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest(command, arguments, WorkingDirectory: directory));
        return result.IsSuccess && result.Value!.ExitCode == 0
            ? result.Value.StandardOut.Trim()
            : throw new InvalidDataException($"Cannot evaluate {command} {arguments[0]}: {result.Message ?? result.Value?.StandardError}");
    }
}
