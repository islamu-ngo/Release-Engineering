using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Release.Cli.Tests.Architecture;

internal static class DependencyGraph
{
    private enum AssemblyRole
    {
        Core,
        Application,
        Adapters,
        Host,
        Build,
        Peer,
        Probe,
        Tests,
    }

    private sealed record Subject(string Project, AssemblyRole Role, string[] References, string[] BuildOnly)
    {
        public string Name => Path.GetFileNameWithoutExtension(Project);
        public bool Shipped => Project.StartsWith("src/", StringComparison.Ordinal);
    }

    private static readonly Subject[] Subjects =
    [
        new("src/Release.Core/Release.Core.csproj", AssemblyRole.Core, [], []),
        new("src/Release.Application/Release.Application.csproj", AssemblyRole.Application, ["Release.Core"], []),
        new("src/Release.Infrastructure/Release.Infrastructure.csproj", AssemblyRole.Adapters, ["Release.Core", "Release.Application"], []),
        new("src/Release.Cli/Release.Cli.csproj", AssemblyRole.Host, ["Release.Core", "Release.Application", "Release.Infrastructure"], []),
        new("eng/automation/Release.Build/Release.Build.csproj", AssemblyRole.Build, [], []),
        new("tests/TestChild/TestChild.csproj", AssemblyRole.Peer, [], []),
        new("tests/TrimProbe/TrimProbe.csproj", AssemblyRole.Probe, ["Release.Core", "Release.Application", "Release.Infrastructure"], []),
        new("tests/Release.Cli.Tests/Release.Cli.Tests.csproj", AssemblyRole.Tests, ["Release.Cli", "Release.Core", "Release.Application", "Release.Infrastructure"], ["Release.Build", "TestChild", "TrimProbe"]),
    ];

    internal static IReadOnlyList<AssemblyInspectionResult> InspectDistribution() =>
        Subjects.Where(subject => subject.Shipped).Select(subject =>
        {
            var image = AssemblyIlInspector.Inspect(Path.Combine(AppContext.BaseDirectory, subject.Name + ".dll"));
            return image.AssemblyName == subject.Name ? image : throw new InvalidDataException("assembly identity");
        }).ToArray();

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

        var inputs = ProductImagePolicy.Inputs.Read(root);
        foreach (var subject in Subjects)
        {
            await InspectAsync(root, subject, report, inputs);
        }

        await VerifyPackageAsync(root, report, inputs);
        report.Add("missing=0 unclassified=0 duplicate=0");
        await File.WriteAllLinesAsync(Path.Combine(AppContext.BaseDirectory, "architecture-census.txt"), report);
    }

    private static async Task InspectAsync(string root, Subject subject, List<string> report, ProductImagePolicy.Inputs inputs)
    {
        string evaluation = await RunAsync(root, "dotnet", "msbuild", subject.Project, "-nologo", "-p:Configuration=Release",
            "-getProperty:TargetPath,AssemblyName", "-getItem:Compile,ProjectReference,TrimmerRootAssembly");
        using JsonDocument document = JsonDocument.Parse(evaluation);
        JsonElement properties = document.RootElement.GetProperty("Properties");
        JsonElement items = document.RootElement.GetProperty("Items");
        RequireSame($"{subject.Name} trimmer roots", subject.Role == AssemblyRole.Probe ? subject.References : [],
            items.GetProperty("TrimmerRootAssembly").EnumerateArray().Select(item => item.GetProperty("Identity").GetString()!));
        string target = properties.GetProperty("TargetPath").GetString()!;
        if (!File.Exists(target))
        {
            throw new InvalidDataException($"Missing assembly for {subject.Project}.");
        }

        var assembly = AssemblyIlInspector.Inspect(target);
        if (assembly.AssemblyName != subject.Name)
        {
            throw new InvalidDataException("assembly identity");
        }

        var references = items.GetProperty("ProjectReference").EnumerateArray().ToArray();
        RequireSame($"{subject.Name} project references", subject.References.Select(ProjectPath),
            references.Where(item => !IsBuildOnly(item)).Select(item => Relative(root, FullPath(item))));
        RequireSame($"{subject.Name} build-only references", subject.BuildOnly.Select(ProjectPath),
            references.Where(IsBuildOnly).Select(item => Relative(root, FullPath(item))));
        if (subject.Shipped)
        {
            ProductImagePolicy.Verify(subject.Name, assembly, inputs);
            VerifyProductReferences(subject.Name, assembly.ReferencedAssemblies);
        }
        else
        {
            RequireSame($"{subject.Name} compiled references", subject.References,
                assembly.ReferencedAssemblies.Where(IsFirstParty));
            if (subject.Role == AssemblyRole.Tests && (!assembly.ReferencedAssemblies.Contains("AsmResolver.DotNet", StringComparer.Ordinal)
                || assembly.ReferencedAssemblies.Any(IsCecil)))
            {
                throw new InvalidDataException("test reader reference");
            }
        }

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
            RequireClassified(subject.Name, assembly.SourceFileToTopLevelTypes.Values.SelectMany(types => types));
        }

        report.Add($"role={subject.Role.ToString().ToLowerInvariant()} project={subject.Project} assembly={assembly.AssemblyName} sources={sources.Length} types={assembly.DeclaredTypes.Count}");
        report.Add($"references={string.Join(',', assembly.ReferencedAssemblies.Select(ProductImagePolicy.SafeIdentifier))}");
        report.Add($"declarations={string.Join(',', assembly.DeclaredTypes.Select(ProductImagePolicy.SafeIdentifier))}");
    }

    private static async Task VerifyPackageAsync(string root, List<string> report, ProductImagePolicy.Inputs inputs)
    {
        DirectoryInfo output = Directory.CreateTempSubdirectory("architecture-pack-");
        try
        {
            await RunAsync(root, "dotnet", "pack", "src/Release.Cli/Release.Cli.csproj", "--no-build",
                "--configuration", "Release", "-m:1", "-nr:false", "--output", output.FullName);
            await using ZipArchive package = await ZipFile.OpenReadAsync(output.GetFiles("*.nupkg").Single().FullName);
            var expected = PackageCensus.Expectations.Read(root, inputs);
            PackageCensus.Verify(package, expected.PublishVersion, expected);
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

    internal static void VerifyProductReferences(string expectedName, IEnumerable<string> references)
    {
        var product = Product(expectedName);
        List<string> observed = [];
        foreach (string reference in references)
        {
            if (IsCecil(reference) || TestDependencies.Any(name => Matches(reference, name)))
            {
                throw new InvalidDataException("reader/test reference");
            }

            if (IsFirstParty(reference))
            {
                observed.Add(reference);
            }
        }

        if (!observed.Order(StringComparer.Ordinal).SequenceEqual(product.References.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidDataException("first-party references");
        }
    }

    private static readonly string[] TestDependencies =
    [
        "AsmResolver", "Release.Cli.Tests", "TestChild", "TrimProbe", "TUnit", "Verify", "testhost",
        "Microsoft.Testing", "Microsoft.TestPlatform", "Microsoft.VisualStudio.TestPlatform", "Microsoft.CodeCoverage",
        "coverlet", "coverage",
    ];

    private static bool IsCecil(string name) => Matches(name, "Mono.Cecil") || Matches(name, "Microsoft.DotNet.Cecil");
    private static bool Matches(string name, string prefix) => name.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase);

    private static Subject Product(string expectedName) =>
        Subjects.Single(subject => subject.Shipped && subject.Name == expectedName);

    internal static void RequireClassified(string expectedName, IEnumerable<string> declarations)
    {
        var product = Product(expectedName);
        foreach (string declaration in declarations)
        {
            var owner = declaration.Split('.', 4) switch
            {
                ["Release", "Core", "Values" or "Models" or "Collections" or "Rules" or "Diagnostics", _] => AssemblyRole.Core,
                ["Release", "Application", "Inputs" or "Outputs" or "Strategies" or "Operations" or "Ports", _] => AssemblyRole.Application,
                ["Release", "Infrastructure", "FileSystem" or "Git" or "OpenSsh" or "Processes" or "Tools" or "Json" or "Yaml", _] => AssemblyRole.Adapters,
                ["Release", "Cli", "Program"] or ["Release", "Cli", "Binding" or "Commands" or "Composition" or "Presentation", _] => AssemblyRole.Host,
                _ => throw new InvalidDataException($"Unclassified declaration: {ProductImagePolicy.SafeIdentifier(declaration)}"),
            };
            if (owner != product.Role)
            {
                throw new InvalidDataException($"declaration owner mismatch: {product.Name}");
            }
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
    private static bool IsFirstParty(string name) => name.StartsWith("Release.", StringComparison.OrdinalIgnoreCase) || name is "TestChild" or "TrimProbe";
    private static bool IsSource(string path) => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj");
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static async Task<string> RunAsync(string directory, string command, params string[] arguments)
    {
        var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest(command, arguments, WorkingDirectory: directory));
        if (!result.IsSuccess)
        {
            throw new InvalidDataException($"Project evaluation failed: {result.Failure.Code}.");
        }

        return result.Value!.ExitCode == 0
            ? result.Value.StandardOut.Trim()
            : throw new InvalidDataException($"Project evaluation exited {result.Value.ExitCode}.");
    }
}
