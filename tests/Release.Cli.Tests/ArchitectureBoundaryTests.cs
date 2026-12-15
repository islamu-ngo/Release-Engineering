using Release.Cli.Tests.Infrastructure;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests;

public sealed class ArchitectureBoundaryTests
{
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
        await Assert.That(() => DependencyGraph.RequireClassified("Release.Cli.Unknown.Adapter"))
            .Throws<InvalidDataException>().WithMessageContaining("Unknown.Adapter");
    }

    [Test]
    public async Task Inspector_IdentifiesReferencesWithoutMethodBodies()
    {
        var inspection = AssemblyIlInspector.Inspect(typeof(IArchitectureFixture).Assembly.Location);
        var references = inspection.TypeReferences.Where(entry => entry.SourceFullTypeName == typeof(IArchitectureFixture).FullName)
            .Select(entry => $"{entry.SourceMethodName}:{entry.TargetTypeFullName}").ToArray();
        await Assert.That(references).Contains("ForbiddenSignature:Release.Cli.Configuration.Models.ContractDifferConfig");
        await Assert.That(references).Contains("PermittedSignature:System.String");
    }

    private static readonly string[] CoreNamespaces =
    [
        "Release.Application",
        "Release.Cli.Infrastructure",
        "Release.Cli.Abstractions",
        "Release.Cli.Primitives",
        "Release.Cli.Serialization",
        "Release.Cli.Yaml",
        "Release.Cli.Configuration",
        "Release.Cli.Toolchain",
        "Release.Cli.Policy",
        "Release.Cli.Differs",
        "Release.Cli.Sealing",
        "Release.Cli.Trust",
    ];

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
            ["Release.Cli.Abstractions"] =
            [
                "Release.Cli.Configuration",
                "Release.Cli.Differs",
                "Release.Cli.Policy",
                "Release.Cli.Toolchain",
                "Release.Cli.Sealing",
                "Release.Cli.Trust",
                "Release.Cli.Commands",
            ],
            ["Release.Cli.Primitives"] =
            [
                "Release.Cli.Yaml",
                "Release.Cli.Configuration",
                "Release.Cli.Toolchain",
                "Release.Cli.Policy",
                "Release.Cli.Differs",
                "Release.Cli.Sealing",
                "Release.Cli.Trust",
                "Release.Cli.Commands",
            ],
            ["Release.Cli.Yaml"] =
            [
                "Release.Cli.Configuration",
                "Release.Cli.Toolchain",
                "Release.Cli.Policy",
                "Release.Cli.Differs",
                "Release.Cli.Sealing",
                "Release.Cli.Trust",
                "Release.Cli.Commands",
            ],
            ["Release.Cli.Configuration"] =
            [
                "Release.Cli.Toolchain",
                "Release.Cli.Policy",
                "Release.Cli.Differs",
                "Release.Cli.Sealing",
                "Release.Cli.Trust",
                "Release.Cli.Commands",
            ],
            ["Release.Cli.Toolchain"] =
            [
                "Release.Cli.Policy",
                "Release.Cli.Differs",
                "Release.Cli.Sealing",
                "Release.Cli.Trust",
                "Release.Cli.Commands",
            ],
        };

    [Test]
    public async Task Inspector_MapsMethodlessEnumToItsSource()
    {
        var inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);
        var declarations = inspection.SourceFileToTopLevelTypes
            .Where(item => Path.GetFileName(item.Key) == "ContractDiffSeverity.cs")
            .SelectMany(item => item.Value);
        await Assert.That(declarations).Contains("Release.Cli.Abstractions.ContractDiffSeverity");
    }

    [Test]
    public async Task IlInspector_WhenScanningEntryPoint_DetectsSystemConsoleReferenceAsync()
    {
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);

        bool foundConsoleInEntryOrCommands = inspection.TypeReferences.Any(entry =>
            (string.Equals(entry.SourceFullTypeName, "Release.Cli.Program", StringComparison.Ordinal)
                || entry.SourceNamespace.StartsWith("Release.Cli.Commands", StringComparison.Ordinal))
            && string.Equals(entry.TargetTypeFullName, "System.Console", StringComparison.Ordinal));

        await Assert.That(foundConsoleInEntryOrCommands).IsTrue();
    }

    [Test]
    public async Task CoreNamespaces_WhenInspectingCompiledIl_NeverReferenceCliOrConsoleOrExitAsync()
    {
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);
        List<string> violations = [];

        foreach (IlReference entry in inspection.TypeReferences)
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
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);
        List<string> violations = [];

        foreach (IlReference entry in inspection.TypeReferences)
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
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);
        List<string> violations = [];

        foreach (IlReference entry in inspection.TypeReferences)
        {
            if (!string.Equals(entry.TargetTypeFullName, "System.Net.Http.HttpClient", StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(entry.SourceFullTypeName, "Release.Cli.Toolchain.ToolchainDownloader", StringComparison.Ordinal))
            {
                violations.Add($"{entry.SourceFullTypeName}.{entry.SourceMethodName} -> {entry.TargetTypeFullName}::{entry.TargetMemberName}");
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenInspectingEmbeddedPdb_EnforcesOneTopLevelTypePerFileAsync()
    {
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);

        await Assert.That(inspection.SourceFileToTopLevelTypes.Count).IsGreaterThan(0);

        List<string> violations = inspection.SourceFileToTopLevelTypes
            .Where(kvp => kvp.Value.Count > 1)
            .Select(kvp => $"{kvp.Key} declares multiple top-level types: {string.Join(", ", kvp.Value.OrderBy(t => t, StringComparer.Ordinal))}")
            .ToList();

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenScanningUserStrings_ContainsZeroHardcodedConsumerIdentifiersAsync()
    {
        AssemblyInspectionResult inspection = AssemblyIlInspector.Inspect(typeof(Program).Assembly.Location);
        List<string> violations = inspection.UserStrings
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
