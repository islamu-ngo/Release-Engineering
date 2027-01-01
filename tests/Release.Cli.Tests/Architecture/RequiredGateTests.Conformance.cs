using System.Reflection;
using System.Runtime.CompilerServices;
using YamlDotNet.RepresentationModel;

namespace Release.Cli.Tests.Architecture;

public sealed partial class RequiredGateTests
{
    private const string Checkout = "checkout";
    private const string Sdk = "setup-sdk";
    private const string Products = "build-products";
    private const string Tools = "provision-tools";
    private const string Packs = "provision-packs";
    private const string Level = "RELEASE_CONFORMANCE";
    private const string ToolRunner = "dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- ";
    private const string ToolList = " --tools git-cliff,oasdiff,nfpm,syft";
    private const string ProductBuildCommand = FailFast +
        "\ndotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity minimal" +
        "\ndotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity minimal";
    private static readonly string ToolsCommand = string.Join('\n', FailFast,
        ToolRunner + "ensure-tools" + ToolList, ToolRunner + "verify-tools" + ToolList);
    private const string WarmCommand =
        "dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- warm-runtime-packs";

    private static string? MissingBuildStep(YamlSequenceNode steps) =>
        MissingOrderedStep(steps,
        [
            (Checkout, null), (Sdk, null), (Products, ProductBuildCommand),
            (BuildHost, HostCommand), (Tools, ToolsCommand), (RuntimeClosure, RuntimeCommand),
            (Packs, WarmCommand), (Suite, TestCommand), (Ledger, CheckCommand), (History, HistoryCommand),
            (Consumer, ConsumerCommand),
        ]);

    private static string? MissingOrderedStep(YamlSequenceNode steps, (string Name, string? Command)[] required)
    {
        int previous = -1;
        foreach (var (name, command) in required)
        {
            var step = RoleStep(steps, name);
            if (step is null || !IsRequired(step)
                || !(command is null ? HasBuildSetup(step, name)
                    : Field(step, "shell") == "bash" && !step.Children.ContainsKey("working-directory")
                        && Field(step, "run")?.Trim() == command)
                || name != Suite && step.Children.ContainsKey("env"))
            {
                return name;
            }

            int position = steps.Children.IndexOf(step);
            if (position <= previous)
            {
                return name;
            }
            previous = position;

            if (name == Suite && (!step.Children.TryGetValue("env", out var env)
                || env is not YamlMappingNode { Children.Count: 1 } settings
                || !settings.Children.TryGetValue(Level, out var level) || level.ToString() != "full"))
            {
                return Suite;
            }
        }

        return null;
    }

    private static bool HasBuildSetup(YamlMappingNode step, string role) =>
        !step.Children.ContainsKey("env")
        && step.Children.TryGetValue("with", out var inputs) && inputs is YamlMappingNode settings
        && (role switch
        {
            Checkout => Field(step, "uses") == "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1"
                && settings.Children.Count == 2 && Field(settings, "fetch-depth") == "0"
                && Field(settings, "persist-credentials") == "false",
            Sdk => Field(step, "uses") == "actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73"
                && settings.Children.Count == 1 && Field(settings, "global-json-file") == "global.json",
            _ => false,
        });

    [Test]
    [Arguments("rename-build-setup", null)]
    [Arguments("rename-suite", null)]
    [Arguments("remove-checkout-id", Checkout)]
    [Arguments("duplicate-checkout-id", Checkout)]
    [Arguments("redirect-checkout", Checkout)]
    [Arguments("redirect-sdk", Sdk)]
    [Arguments("skip-sdk", Sdk)]
    [Arguments("build-before-sdk", Products)]
    [Arguments("tolerate-product-build", Products)]
    [Arguments("omit-test-build", Products)]
    [Arguments("redirect-build-default", Job)]
    [Arguments("remove-tools", Tools)]
    [Arguments("skip-tools", Tools)]
    [Arguments("missing-tool", Tools)]
    [Arguments("replace-verification", Tools)]
    [Arguments("missing-pack", Packs)]
    [Arguments("disposable-cache", Packs)]
    [Arguments("swap-runners", "native")]
    [Arguments("duplicate-rid", "native")]
    [Arguments("late-packs", Suite)]
    [Arguments("skip-suite", Suite)]
    [Arguments("tolerate-suite", Suite)]
    [Arguments("filter-suite", Suite)]
    [Arguments("missing-level", Suite)]
    [Arguments("downgrade", Suite)]
    public async Task Ci_RequiresProvisioningBeforeUnfilteredFullConformance(string mutation, string? expected)
    {
        var workflow = ReadWorkflow();
        var job = (YamlMappingNode)workflow["jobs"][Job];
        var steps = (YamlSequenceNode)job["steps"];
        var tools = FindStep(steps, Tools);
        var packs = FindStep(steps, Packs);
        var suite = FindStep(steps, Suite);
        switch (mutation)
        {
            case "rename-build-setup":
                foreach (string role in new[] { Checkout, Sdk, Products })
                {
                    FindStep(steps, role).Children["name"] = "Updated label";
                }
                break;
            case "remove-checkout-id":
                await Assert.That(FindStep(steps, Checkout).Children.Remove("id")).IsTrue();
                break;
            case "duplicate-checkout-id":
                steps.Children.Add(new YamlMappingNode { { "id", Checkout }, { "run", "true" } });
                break;
            case "redirect-checkout":
                ((YamlMappingNode)FindStep(steps, Checkout)["with"]).Add("ref", "refs/heads/main");
                break;
            case "redirect-sdk":
                ((YamlMappingNode)FindStep(steps, Sdk)["with"]).Children["global-json-file"] = "other/global.json";
                break;
            case "skip-sdk":
                FindStep(steps, Sdk).Add("if", "false");
                break;
            case "build-before-sdk":
                var build = FindStep(steps, Products);
                steps.Children.Remove(build);
                steps.Children.Insert(steps.Children.IndexOf(FindStep(steps, Sdk)), build);
                break;
            case "tolerate-product-build":
                FindStep(steps, Products).Add("continue-on-error", "true");
                break;
            case "omit-test-build":
                var productBuild = FindStep(steps, Products);
                var commands = ((YamlScalarNode)productBuild["run"]).Value!.TrimEnd();
                productBuild.Children["run"] = commands[..commands.LastIndexOf('\n')];
                break;
            case "redirect-build-default":
                job.Add("defaults", new YamlMappingNode { { "run", new YamlMappingNode { { "working-directory", "other" } } } });
                break;
            case "rename-suite":
                suite.Children["name"] = "Exercise the release CLI";
                break;
            case "remove-tools":
                steps.Children.Remove(tools);
                break;
            case "skip-tools":
                tools.Add("if", "false");
                break;
            case "missing-tool":
                tools.Children["run"] = ToolsCommand.Replace(",nfpm", "", StringComparison.Ordinal);
                break;
            case "replace-verification":
                tools.Children["run"] = ToolsCommand.Replace("verify-tools", "ensure-tools", StringComparison.Ordinal);
                break;
            case "missing-pack":
                packs.Children["run"] = RuntimeCommand;
                break;
            case "disposable-cache":
                packs.Add("env", new YamlMappingNode { { "NUGET_PACKAGES", "${{ runner.temp }}/discard" } });
                break;
            case "swap-runners":
            case "duplicate-rid":
                var rows = (YamlSequenceNode)workflow["jobs"]["native"]["strategy"]["matrix"]["include"];
                var linux = rows.Children.Cast<YamlMappingNode>().Single(row => row["rid"].ToString() == "linux-x64");
                var arm = rows.Children.Cast<YamlMappingNode>().Single(row => row["rid"].ToString() == "linux-arm64");
                if (mutation == "swap-runners")
                {
                    (linux.Children["runner"], arm.Children["runner"]) = (arm["runner"], linux["runner"]);
                }
                else
                {
                    arm.Children["rid"] = linux["rid"];
                }
                break;
            case "late-packs":
                steps.Children.Remove(packs);
                steps.Children.Add(packs);
                break;
            case "skip-suite":
                suite.Add("if", "false");
                break;
            case "tolerate-suite":
                suite.Add("continue-on-error", "true");
                break;
            case "filter-suite":
                suite.Children["run"] = TestCommand + " -- --treenode-filter /*/*/*NotesTests/*";
                break;
            case "missing-level":
                suite.Children.Remove("env");
                break;
            case "downgrade":
                ((YamlMappingNode)suite["env"]).Children[Level] = "normal";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        await Assert.That(MissingGate(workflow)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(Job)]
    [Arguments("native")]
    public async Task Ci_RequiresRepositorySdkBeforeBuildingAsync(string job)
    {
        var steps = (YamlSequenceNode)ReadWorkflow()["jobs"][job]["steps"];
        var setup = steps.Children.OfType<YamlMappingNode>().Single(step =>
            step.Children.TryGetValue("uses", out var action)
            && action.ToString().StartsWith("actions/setup-dotnet@", StringComparison.Ordinal));
        var inputs = (YamlMappingNode)setup["with"];
        bool UsesRepositorySdk() => IsRequired(setup)
            && steps.Children.IndexOf(setup) < steps.Children.IndexOf(FindStep(steps, BuildHost))
            && inputs.Children.Count == 1 && inputs.Children.TryGetValue("global-json-file", out var file)
            && file.ToString() == "global.json";

        await Assert.That(UsesRepositorySdk()).IsTrue();
        inputs.Children["global-json-file"] = "other/global.json";
        await Assert.That(UsesRepositorySdk()).IsFalse();
    }

    private const string Notes = "NotesTests.CountersignedNotes_SurviveStagingAndRejectTamperingOutsideTheRepository";
    private const string LedgerUpdate = "LedgerUpdateTests.RotationPreservesOldEvidenceButOnlyCurrentKeysCanAuthorizeTheAddition";
    private const string Distribution = "ReleaseHistoryTests.ToolDistribution";
    private const string Platform = "ReleaseHistoryTests.ContainerPlatform";
    private const string Hybrid = "ReleaseHistoryTests.HybridApplication";

    [Test]
    [Arguments("intact", null)]
    [Arguments("remove", Notes)]
    [Arguments("remove", LedgerUpdate)]
    [Arguments("remove", Distribution)]
    [Arguments("substitute", Platform)]
    [Arguments("skip", Hybrid)]
    public async Task Ci_RequiresDistinctRunnableConformanceTests(string mutation, string? expected)
    {
        var cases = typeof(RequiredGateTests).Assembly.GetTypes()
            .Where(type => type.Namespace == "Release.Cli.Tests.Conformance" && type.IsPublic && !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(TestAttribute), inherit: false)
                && method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false)
                && method.ReturnType == typeof(Task) && !method.ContainsGenericParameters && method.GetParameters().Length == 0)
            .Select(method => (Name: $"{method.DeclaringType!.Name}.{method.Name}",
                Attributes: method.Module.Assembly.CustomAttributes.Concat(method.DeclaringType.CustomAttributes)
                    .Concat(method.CustomAttributes).Where(attribute => !AllowsLinux(attribute))
                    .Select(attribute => attribute.AttributeType).ToList()))
            .ToList();

        if (expected is not null)
        {
            var entry = cases.Single(item => item.Name == expected);
            switch (mutation)
            {
                case "remove":
                    cases.Remove(entry);
                    break;
                case "substitute":
                    cases.Remove(entry);
                    cases.Add((Distribution, entry.Attributes));
                    break;
                case "skip":
                    entry.Attributes.Add(typeof(SkipAttribute));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mutation));
            }
        }

        string[] required = [Notes, LedgerUpdate, Distribution, Platform, Hybrid];
        var missing = required.FirstOrDefault(name => !cases.Any(item => item.Name == name && !item.Attributes.Any(ExcludesLinux)));
        await Assert.That(missing).IsEqualTo(expected);
    }

    private static bool AllowsLinux(CustomAttributeData attribute) =>
        attribute.AttributeType == typeof(RunOnAttribute)
        && attribute.ConstructorArguments is [{ Value: { } os }]
        && ((TUnit.Core.Enums.OS)Enum.ToObject(typeof(TUnit.Core.Enums.OS), os)).HasFlag(TUnit.Core.Enums.OS.Linux);

    private static bool ExcludesLinux(Type attribute) =>
        typeof(SkipAttribute).IsAssignableFrom(attribute) || attribute == typeof(ExplicitAttribute)
        || attribute == typeof(RunOnAttribute) || attribute == typeof(ExcludeOnAttribute);
}
