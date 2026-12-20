using System.IO.Compression;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Architecture;

public sealed class ArchitectureBoundaryTests
{
    [Test]
    public async Task Inspector_AttributesGenericCallInsideAsyncBodyToAuthoredType()
    {
        var inspection = AssemblyIlInspector.Inspect(typeof(AsyncReferenceFixture).Assembly.Location);
        var targets = inspection.TypeReferences
            .Where(edge => edge.SourceFullTypeName == typeof(AsyncReferenceFixture).FullName)
            .Select(edge => edge.TargetTypeFullName);
        await Assert.That(targets).Contains("Release.Cli.Composition.CliApplication");
    }

    [Test]
    public async Task Host_OnlyCompositionMayReferenceInfrastructure()
    {
        var host = Distribution.Value.Single(assembly => assembly.AssemblyName == "Release.Cli");
        var violations = host.TypeReferences.Where(entry =>
                entry.TargetTypeFullName.StartsWith("Release.Infrastructure.", StringComparison.Ordinal)
                && entry.SourceNamespace != "Release.Cli.Composition")
            .Select(entry => $"{entry.SourceFullTypeName} -> {entry.TargetTypeFullName}")
            .Distinct(StringComparer.Ordinal).ToArray();
        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task Distribution_EmbedsEachOfflineResourceOnlyInInfrastructure()
    {
        string[] required = ["Release.Cli.Resources.toolchain.lock.json", "Release.Cli.Resources.cliff.base.toml"];
        foreach (string resource in required)
        {
            string[] owners = Distribution.Value
                .Where(subject => System.Reflection.Assembly.Load(subject.AssemblyName).GetManifestResourceNames()
                    .Contains(resource, StringComparer.Ordinal))
                .Select(subject => subject.AssemblyName).ToArray();
            await Assert.That(owners.Length).IsEqualTo(1);
            await Assert.That(owners.Single()).IsEqualTo("Release.Infrastructure");
        }
    }

    [Test]
    public async Task Preparation_IsOwnedByApplicationWithoutAdapterDependencies()
    {
        var application = Distribution.Value.SingleOrDefault(assembly => assembly.AssemblyName == "Release.Application");
        await Assert.That(application).IsNotNull();
        await Assert.That(application!.DeclaredTypes).Contains("Release.Application.Operations.PrepareRelease");
        await Assert.That(application.DeclaredTypes).Contains("Release.Application.Outputs.PublicationProjection");
        await Assert.That(application.TypeReferences.Where(entry =>
            entry.TargetTypeFullName.StartsWith("Release.Cli.", StringComparison.Ordinal)
            || entry.TargetTypeFullName.StartsWith("Release.Infrastructure.", StringComparison.Ordinal))).IsEmpty();
    }

    [Test]
    [NotInParallel]
    public async Task Distribution_AccountsForEveryProjectAssemblyAndCompileInput() =>
        await DependencyGraph.VerifyAsync();

    [Test]
    [NotInParallel]
    public async Task Distribution_RejectsUnreviewedEntriesAndManifestOnlyChanges()
    {
        using ActionWorkspace work = new();
        await work.RunAsync("dotnet", ["pack", "src/Release.Cli/Release.Cli.csproj", "--no-build",
            "--configuration", "Release", "-m:1", "-nr:false", "--output", work.Path]);
        byte[] packed = await File.ReadAllBytesAsync(Directory.GetFiles(work.Path, "*.nupkg").Single());
        using MemoryStream data = new(packed, writable: false);
        await using ZipArchive control = new(data, ZipArchiveMode.Read);
        await using Stream manifest = await control.GetEntry(PackageCensus.Manifest)!.OpenAsync();
        JsonNode deps = (await JsonNode.ParseAsync(manifest))!;
        string version = deps["libraries"]!.AsObject().Single(item => item.Key.StartsWith("Release.Cli/", StringComparison.Ordinal))
            .Key["Release.Cli/".Length..];
        PackageCensus.Verify(control, version);
        await Assert.That(control.GetEntry("tools/net10.0/any/zh-Hant/System.CommandLine.resources.dll")).IsNotNull();

        foreach (string entry in new[]
        {
            "nested/AsmResolver.PE.dll", "Mono.Cecil.Rocks.dll", "tools/net10.0/any/foreign.DlL",
            "testhost.dll", "coverage.dll", "tools/net10.0/any/Release.Core.dll", PackageCensus.Manifest,
        })
        {
            await RejectAsync(archive => archive.CreateEntry(entry), entry);
        }

        await RejectAsync(archive => archive.GetEntry(PackageCensus.Manifest)!.Delete(), PackageCensus.Manifest);
        await RejectAsync(archive =>
        {
            deps["libraries"]!["Mono.Cecil/0.11.6"] = new JsonObject { ["type"] = "package" };
            archive.GetEntry(PackageCensus.Manifest)!.Delete();
            using Stream output = archive.CreateEntry(PackageCensus.Manifest).Open();
            using System.Text.Json.Utf8JsonWriter writer = new(output);
            deps.WriteTo(writer);
        }, "Mono.Cecil/0.11.6");

        async Task RejectAsync(Action<ZipArchive> mutate, string offending)
        {
            using MemoryStream copy = new();
            await copy.WriteAsync(packed);
            copy.Position = 0;
            await using ZipArchive archive = new(copy, ZipArchiveMode.Update);
            mutate(archive);
            await Assert.That(() => PackageCensus.Verify(archive, version))
                .Throws<InvalidDataException>().WithMessageContaining(offending);
        }
    }

    [Test]
    public async Task Census_RejectsMissingDuplicateAndUnclassifiedSubjects()
    {
        await Assert.That(() => DependencyGraph.RequireSame("packed", ["Release.Cli"], []))
            .Throws<InvalidDataException>().WithMessageContaining("Release.Cli");
        await Assert.That(() => DependencyGraph.RequireSame("packed", ["Release.Cli"], ["Release.Cli", "Release.Cli"]))
            .Throws<InvalidDataException>().WithMessageContaining("packed");
        await Assert.That(() => DependencyGraph.RequireClassified("Release.Cli.Unknown.Adapter"))
            .Throws<InvalidDataException>().WithMessageContaining("Unknown.Adapter");
    }

    [Test]
    public async Task Inspector_IdentifiesReferencesWithoutMethodBodies()
    {
        var inspection = AssemblyIlInspector.Inspect(typeof(IArchitectureFixture).Assembly.Location);
        var references = inspection.TypeReferences.Where(entry => entry.SourceFullTypeName == typeof(IArchitectureFixture).FullName)
            .Select(entry => $"{entry.SourceMethodName}:{entry.TargetTypeFullName}").ToArray();
        await Assert.That(references).Contains("ForbiddenSignature:Release.Cli.Composition.CliApplication");
        await Assert.That(references).Contains("PermittedSignature:System.String");
    }

    private static readonly Lazy<IReadOnlyList<AssemblyInspectionResult>> Distribution = new(DependencyGraph.InspectDistribution);

    private static readonly string[] CoreNamespaces =
        ["Release.Core", "Release.Application", "Release.Infrastructure"];

    private static readonly string[] ForbiddenConsumerLiterals =
    [
        string.Concat("islamu", ".event"),
        string.Concat("islamu", ".configurator"),
        string.Concat("islamu-ngo/", "Event"),
        string.Concat("islamu-ngo/", "Configurator"),
        string.Concat("Explore.", "Persistence"),
        string.Concat("ISLAMU.", "ReleaseEngineering"),
    ];

    private static readonly IReadOnlyDictionary<string, string[]> ForbiddenLayerDependencies =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Release.Core"] = ["Release.Cli", "Release.Application", "Release.Infrastructure"],
            ["Release.Application"] = ["Release.Cli", "Release.Infrastructure"],
            ["Release.Infrastructure"] = ["Release.Cli"],
            ["Release.Cli.Binding"] = ["Release.Infrastructure"],
        };

    [Test]
    public async Task Inspector_MapsMethodlessEnumToItsSource()
    {
        var declarations = Distribution.Value.SelectMany(assembly => assembly.SourceFileToTopLevelTypes)
            .Where(item => Path.GetFileName(item.Key) == "ContractDiffSeverity.cs")
            .SelectMany(item => item.Value);
        await Assert.That(declarations).Contains("Release.Core.Models.ContractDiffSeverity");
    }

    [Test]
    public async Task IlInspector_WhenScanningEntryPoint_DetectsSystemConsoleReferenceAsync()
    {
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);

        bool foundConsoleInEntryOrCommands = inspection.TypeReferences.Any(entry =>
            (string.Equals(entry.SourceFullTypeName, "Release.Cli.Program", StringComparison.Ordinal)
                || entry.SourceNamespace.StartsWith("Release.Cli.Presentation", StringComparison.Ordinal))
            && string.Equals(entry.TargetTypeFullName, "System.Console", StringComparison.Ordinal));

        await Assert.That(foundConsoleInEntryOrCommands).IsTrue();
    }

    [Test]
    public async Task CoreNamespaces_WhenInspectingCompiledIl_NeverReferenceCliOrConsoleOrExitAsync()
    {
        List<string> violations = [];

        foreach (IlReference entry in Distribution.Value.SelectMany(assembly => assembly.TypeReferences))
        {
            if (!IsCoreNamespace(entry.SourceNamespace))
            {
                continue;
            }

            bool isForbidden =
                entry.TargetTypeFullName.StartsWith("System.CommandLine", StringComparison.Ordinal)
                || entry.TargetTypeFullName.StartsWith("Release.Cli.Commands", StringComparison.Ordinal)
                || string.Equals(entry.TargetTypeFullName, "System.Console", StringComparison.Ordinal)
                || (string.Equals(entry.TargetTypeFullName, "System.Environment", StringComparison.Ordinal)
                    && (string.Equals(entry.TargetMemberName, "Exit", StringComparison.Ordinal)
                        || string.Equals(entry.TargetMemberName, "FailFast", StringComparison.Ordinal)));

            if (isForbidden)
            {
                violations.Add($"{entry.SourceFullTypeName}.{entry.SourceMethodName} -> {entry.TargetTypeFullName}::{entry.TargetMemberName}");
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CoreNamespaces_WhenInspectingLayerDependencies_EnforceAcyclicLayerDirectionAsync()
    {
        List<string> violations = [];

        foreach (IlReference entry in Distribution.Value.SelectMany(assembly => assembly.TypeReferences))
        {
            foreach (KeyValuePair<string, string[]> rule in ForbiddenLayerDependencies)
            {
                if (!MatchesNamespacePrefix(entry.SourceNamespace, rule.Key))
                {
                    continue;
                }

                bool forbiddenHit = rule.Value.Any(forbiddenNs =>
                    MatchesNamespacePrefix(entry.TargetTypeFullName, forbiddenNs));

                if (forbiddenHit)
                {
                    violations.Add($"{entry.SourceFullTypeName}.{entry.SourceMethodName} -> {entry.TargetTypeFullName}::{entry.TargetMemberName}");
                }
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenInspectingHttpClientUsage_RestrictsToToolchainDownloaderAsync()
    {
        List<string> violations = [];

        foreach (IlReference entry in Distribution.Value.SelectMany(assembly => assembly.TypeReferences))
        {
            if (!string.Equals(entry.TargetTypeFullName, "System.Net.Http.HttpClient", StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(entry.SourceFullTypeName, "Release.Infrastructure.Tools.ToolchainDownloader", StringComparison.Ordinal))
            {
                violations.Add($"{entry.SourceFullTypeName}.{entry.SourceMethodName} -> {entry.TargetTypeFullName}::{entry.TargetMemberName}");
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenInspectingEmbeddedPdb_EnforcesOneTopLevelTypePerFileAsync()
    {
        foreach (var inspection in Distribution.Value)
        {
            await Assert.That(inspection.SourceFileToTopLevelTypes.Count).IsGreaterThan(0);
        }

        List<string> violations = Distribution.Value.SelectMany(assembly => assembly.SourceFileToTopLevelTypes)
            .Where(kvp => kvp.Value.Count > 1)
            .Select(kvp => $"{kvp.Key} declares multiple top-level types: {string.Join(", ", kvp.Value.OrderBy(t => t, StringComparer.Ordinal))}")
            .ToList();

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenScanningUserStrings_ContainsZeroHardcodedConsumerIdentifiersAsync()
    {
        List<string> violations = Distribution.Value.SelectMany(assembly => assembly.UserStrings)
            .SelectMany(literal => ForbiddenConsumerLiterals
                .Where(forbidden => literal.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                .Select(forbidden => $"UserString '{literal}' contains forbidden consumer literal '{forbidden}'."))
            .ToList();

        await Assert.That(violations).IsEmpty();
    }

    private static bool IsCoreNamespace(string ns) =>
        CoreNamespaces.Any(coreNs => MatchesNamespacePrefix(ns, coreNs));

    private static bool MatchesNamespacePrefix(string candidate, string prefix) =>
        string.Equals(candidate, prefix, StringComparison.Ordinal)
        || candidate.StartsWith(prefix + ".", StringComparison.Ordinal);
}
