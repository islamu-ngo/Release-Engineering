using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Architecture;

public sealed partial class ArchitectureBoundaryTests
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
        var violations = host.TypeReferences.Where(OutsideComposition).Select(entry => entry.ToString()).ToArray();
        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task ArtifactPorts_DoNotRetainTheCombinedStore()
    {
        var application = Distribution.Value.Single(image => image.AssemblyName == "Release.Application");
        await Assert.That(application.DeclaredTypes.Contains("Release.Application.Ports.IArtifactStore")).IsFalse();
    }

    [Test]
    [Arguments(typeof(Release.Cli.Commands.DiffContractsCommand), "IComparisonWriter", "WriteAsync(String,ContractDiffDocument,CancellationToken)")]
    [Arguments(typeof(Release.Cli.Commands.BuildPackageManifestCommand), "IPackageCatalog",
        "BuildPackagesAsync(DeliverablesConfig,String,SemVerVersion,GitOid,CancellationToken);WriteAsync(String,ReleasePackageManifestDocument,CancellationToken)")]
    [Arguments(typeof(SealRelease), "IReleaseSealer", "SealAsync(ReleaseConfig,ReleaseIdentity,String,String,String,CancellationToken)")]
    public async Task ArtifactHandlers_UseOnlyTheirAssignedWorkspaceEffects(Type handler, string portName, string operations)
    {
        var workspacePorts = typeof(ReleaseWorkspace).GetInterfaces();
        string expected = "Release.Application.Ports." + portName;
        var workspaceTypes = workspacePorts.Append(typeof(ReleaseWorkspace)).Select(type => type.FullName).ToHashSet(StringComparer.Ordinal);
        var image = Distribution.Value.Single(item => item.AssemblyName == handler.Assembly.GetName().Name);
        var edges = image.TypeReferences.Where(edge => edge.SourceFullTypeName == handler.FullName
            && workspaceTypes.Contains(edge.TargetTypeFullName)).ToArray();
        await Assert.That(string.Join(';', edges.Select(edge => edge.TargetTypeFullName).Distinct().Order(StringComparer.Ordinal)))
            .IsEqualTo(expected);

        var port = workspacePorts.Single(type => type.FullName == expected);
        var surface = port.GetInterfaces().Append(port).SelectMany(type => type.GetMethods())
            .Select(method => $"{method.Name}({string.Join(',', method.GetParameters().Select(parameter => parameter.ParameterType.Name))})");
        await Assert.That(string.Join(';', surface.Order(StringComparer.Ordinal))).IsEqualTo(operations);

        var invoked = edges.Where(edge => edge.Kind == ReferenceKind.MethodUse).Select(edge => edge.TargetMemberName).Distinct();
        await Assert.That(string.Join(';', invoked.Order(StringComparer.Ordinal)))
            .IsEqualTo(string.Join(';', operations.Split(';').Select(signature => signature[..signature.IndexOf('(')])));
    }

    [Test]
    public async Task Diagnostics_ExcludeDocumentPathsAndParserPayloads()
    {
        var image = Distribution.Value[0] with
        {
            SourceFileToTopLevelTypes = new Dictionary<string, IReadOnlySet<string>>
            {
                ["/private/islamu.event/source.cs"] = new HashSet<string>(StringComparer.Ordinal) { "A", "B" },
            },
        };
        await Assert.That(DocumentViolations(image).Single() == "multiple declarations in document #0").IsTrue();
        try
        {
            AssemblyIlInspector.Inspect("/private/islamu.event/source.cs"u8.ToArray());
        }
        catch (InvalidDataException error)
        {
            await Assert.That(error.InnerException is null && !error.ToString().Contains("islamu.event", StringComparison.Ordinal)).IsTrue();
            return;
        }

        throw new InvalidOperationException("Expected an invalid image.");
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
    public async Task Census_RejectsMissingDuplicateAndUnclassifiedSubjects()
    {
        await Assert.That(() => DependencyGraph.RequireSame("packed", ["Release.Cli"], []))
            .Throws<InvalidDataException>().WithMessageContaining("Release.Cli");
        await Assert.That(() => DependencyGraph.RequireSame("packed", ["Release.Cli"], ["Release.Cli", "Release.Cli"]))
            .Throws<InvalidDataException>().WithMessageContaining("packed");
        await Assert.That(() => DependencyGraph.RequireClassified("Release.Cli", ["Release.Cli.Unknown.Adapter"]))
            .Throws<InvalidDataException>().WithMessageContaining("Unknown.Adapter");
    }

    [Test]
    public async Task ProductPolicy_RejectsSubstitutedAssemblyNameWithUnchangedModuleAndEntryPoint()
    {
        using ActionWorkspace work = new();
        var inputs = ProductImagePolicy.Inputs.Read(work.Root);
        var core = Distribution.Value.Single(image => image.AssemblyName == "Release.Core");
        ProductImagePolicy.Verify("Release.Core", core, inputs);
        await Assert.That(() => ProductImagePolicy.Verify("Release.Core", core with { AssemblyName = "Release.Application" }, inputs))
            .Throws<InvalidDataException>().WithMessageContaining("assembly identity");
    }

    [Test]
    public async Task Inspector_MapsJsonPartialToAuthoredDocumentOnly()
    {
        var image = Distribution.Value.Single(product => product.AssemblyName == "Release.Infrastructure");
        var documents = image.SourceFileToTopLevelTypes
            .Where(item => item.Value.Contains("Release.Infrastructure.Json.ReleaseJsonContext"))
            .Select(item => Path.GetFileName(item.Key));
        await Assert.That(documents.Single()).IsEqualTo("ReleaseJsonContext.cs");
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
        await Assert.That(Distribution.Value.SelectMany(assembly => assembly.TypeReferences)
            .Where(ForbiddenHostUse).Select(entry => entry.ToString())).IsEmpty();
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
                    violations.Add($"{rule.Key}: {entry}");
                }
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenInspectingHttpClientUsage_RestrictsToToolchainDownloaderAsync()
    {
        await Assert.That(Distribution.Value.SelectMany(assembly => assembly.TypeReferences)
            .Where(OutsideDownloader).Select(entry => entry.ToString())).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenInspectingEmbeddedPdb_EnforcesOneTopLevelTypePerFileAsync()
    {
        foreach (var inspection in Distribution.Value)
        {
            await Assert.That(inspection.SourceFileToTopLevelTypes.Count).IsGreaterThan(0);
        }

        await Assert.That(Distribution.Value.SelectMany(DocumentViolations)).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenScanningUserStrings_ContainsZeroHardcodedConsumerIdentifiersAsync()
    {
        foreach (var image in Distribution.Value)
        {
            ProductImagePolicy.VerifyLiterals(image);
        }

        await Assert.That(Distribution.Value.Sum(image => image.UserStrings.Count)).IsGreaterThan(0);
    }

    private static IEnumerable<string> DocumentViolations(AssemblyInspectionResult image) =>
        image.SourceFileToTopLevelTypes.Values.Select((types, index) => (types.Count, index))
            .Where(item => item.Count > 1).Select(item => $"multiple declarations in document #{item.index}");

    internal static bool OutsideDownloader(IlReference edge) =>
        edge.TargetTypeFullName == "System.Net.Http.HttpClient"
        && edge.SourceFullTypeName != "Release.Infrastructure.Tools.ToolchainDownloader";

    private static bool OutsideComposition(IlReference edge) =>
        edge.TargetTypeFullName.StartsWith("Release.Infrastructure.", StringComparison.Ordinal)
        && edge.SourceNamespace != "Release.Cli.Composition";

    private static bool ForbiddenHostUse(IlReference edge) =>
        IsCoreNamespace(edge.SourceNamespace) && (edge.TargetTypeFullName.StartsWith("System.CommandLine", StringComparison.Ordinal)
            || edge.TargetTypeFullName.StartsWith("Release.Cli.Commands", StringComparison.Ordinal)
            || edge.TargetTypeFullName == "System.Console"
            || edge is { Kind: ReferenceKind.MethodUse, TargetTypeFullName: "System.Environment", TargetMemberName: "Exit" or "FailFast" });

    [Test]
    public async Task OwnerExceptions_AreLimitedToTheirActualSites()
    {
        var edges = Distribution.Value.SelectMany(image => image.TypeReferences).ToArray();
        var http = edges.First(edge => edge.TargetTypeFullName == "System.Net.Http.HttpClient");
        await Assert.That(OutsideDownloader(http)).IsFalse();
        await Assert.That(OutsideDownloader(http with { SourceFullTypeName = "Release.Infrastructure.Tools.Other" })).IsTrue();
        var host = Distribution.Value.Single(image => image.AssemblyName == "Release.Cli");
        var adapter = host.TypeReferences.First(edge => edge.TargetTypeFullName.StartsWith("Release.Infrastructure.", StringComparison.Ordinal));
        await Assert.That(OutsideComposition(adapter)).IsFalse();
        await Assert.That(OutsideComposition(adapter with { SourceNamespace = "Release.Cli.Commands" })).IsTrue();
        var console = host.TypeReferences.First(edge => edge.TargetTypeFullName == "System.Console");
        await Assert.That(ForbiddenHostUse(console)).IsFalse();
        await Assert.That(ForbiddenHostUse(console with { SourceNamespace = "Release.Core" })).IsTrue();
        var uses = AssemblyIlInspector.Inspect(typeof(ArchitectureBoundaryTests).Assembly.Location).TypeReferences
            .Where(edge => edge.SourceMethodName == nameof(ExitReferences) && edge.TargetTypeFullName == "System.Environment")
            .Select(edge => edge with { SourceNamespace = "Release.Application" }).ToArray();
        await Assert.That(string.Join(',', uses.Where(ForbiddenHostUse).Select(edge => edge.TargetMemberName))).IsEqualTo("Exit,FailFast");
        await Assert.That(uses.Any(edge => edge.TargetMemberName == "get_ProcessorCount" && !ForbiddenHostUse(edge))).IsTrue();
    }

    // Inspected as metadata, never executed.
    internal static void ExitReferences(int code)
    {
        if (code > Environment.ProcessorCount)
        {
            Environment.Exit(code);
        }

        Environment.FailFast("fixture");
    }

    private static bool IsCoreNamespace(string ns) =>
        CoreNamespaces.Any(coreNs => MatchesNamespacePrefix(ns, coreNs));

    private static bool MatchesNamespacePrefix(string candidate, string prefix) =>
        string.Equals(candidate, prefix, StringComparison.Ordinal)
        || candidate.StartsWith(prefix + ".", StringComparison.Ordinal);
}
