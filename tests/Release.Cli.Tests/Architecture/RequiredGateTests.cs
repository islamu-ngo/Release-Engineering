using Release.Cli.Tests.Fixtures;
using YamlDotNet.RepresentationModel;

namespace Release.Cli.Tests.Architecture;

public sealed partial class RequiredGateTests
{
    [Test]
    public async Task PreparationTargetsOnlyTheDedicatedReadOnlyRunnerGroup()
    {
        var job = (YamlMappingNode)ReadWorkflow("release.yml")["jobs"]["prepare-and-seal"];
        await Assert.That(job["runs-on"]).IsTypeOf<YamlMappingNode>();
        var target = (YamlMappingNode)job["runs-on"];
        await Assert.That(target.Children.Count).IsEqualTo(1);
        await Assert.That(target["group"].ToString()).IsEqualTo("islamu-release-preparation");
        await Assert.That(((YamlMappingNode)job["permissions"]).Children.Count).IsEqualTo(1);
        await Assert.That(job["permissions"]["contents"].ToString()).IsEqualTo("read");
    }

    private const string Job = "build-and-test";
    private const string Suite = "full-suite";
    private const string Ledger = "check-ledger";
    private const string Consumer = "verify-consumer";
    private const string BuildHost = "build-host";
    private const string RuntimeClosure = "runtime-closure";
    private const string RuntimeCommand = "dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- runtime-closure";
    private const string NativeCommand = "dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- native-smoke \"$TARGET_RID\"";
    private const string HostCommand = "dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity minimal";
    private const string ConsumerCommand =
        "dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- consumer-smoke \"$RUNNER_TEMP\"/nupkg/ISLAMU.Release.*.nupkg";
    private const string FailFast = "set -euo pipefail";
    private const string TestCommand = FailFast +
        "\ndotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build";
    private const string CheckCommand =
        "dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog --check";
    private const string History = "preflight-range";
    private const string ReviewedBaseline = "5250ba3f965849cbb1713418206dfcfd2a3672da";
    private const string HistoryCommand = FailFast + "\n" + ToolRunner + "preflight-range --target " + ReviewedBaseline + " --head HEAD";

    [Test]
    [Arguments("tests/**")]
    [Arguments(".editorconfig")]
    [Arguments("Release.slnx")]
    public async Task CodeOwners_RequiresExplicitAssuranceRoutingToStewardAsync(string pattern)
    {
        var rules = File.ReadLines(Path.Combine(RepositoryLayout.FindRoot(), ".github", "CODEOWNERS"))
            .Select(line => line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToArray();

        await Assert.That(HasSteward(rules)).IsTrue();
        await Assert.That(HasSteward(rules.Where(rule => !Matches(rule)))).IsFalse();
        await Assert.That(HasSteward(rules.Append([pattern]))).IsFalse();

        // Check only exact patterns. A later ownerless entry clears the earlier assignment.
        bool Matches(string[] rule) => rule.Length > 0 && rule[0] == pattern;
        bool HasSteward(IEnumerable<string[]> entries) => entries.LastOrDefault(Matches) is [_, "@amirakrari"];
    }

    [Test]
    public async Task WorkflowSecurity_RequiresStrictOfflineCollectionWithoutCredentials()
    {
        var caller = ReadWorkflow("workflow-security.yml")["jobs"]["security"];
        await Assert.That(caller["uses"].ToString()).IsEqualTo("$/.github/workflows/_workflow-security.yml");
        var job = (YamlMappingNode)ReadWorkflow("_workflow-security.yml")["jobs"]["audit"];
        await Assert.That(IsRequired(job)).IsTrue();
        var steps = (YamlSequenceNode)job["steps"];
        var audit = FindStep(steps, Offline);
        await Assert.That(IsRequired(audit)).IsTrue();
        await Assert.That(audit["env"]["ZIZMOR_OFFLINE"].ToString()).IsEqualTo("true");
        await Assert.That(audit["with"]["online-audits"].ToString()).IsEqualTo("false");
        await Assert.That(audit["with"]["strict-collection"].ToString()).IsEqualTo("true");
        await Assert.That(audit["with"]["inputs"].ToString()).IsEqualTo("source/.github/workflows source/actions source/.github/actions");
        await Assert.That(audit["with"]["token"].ToString()).IsEqualTo("offline");
    }

    [Test]
    [Arguments("prepare-and-seal", "registry-candidate")]
    [Arguments("registry-ready", "registry-ready")]
    [Arguments("verify-acceptance", "registry-confirm")]
    public async Task Release_RequiresReadOnlyEvidenceBeforePublication(string jobName, string operation)
    {
        var jobs = ReadWorkflow("release.yml")["jobs"];
        var job = (YamlMappingNode)jobs[jobName];
        await Assert.That(IsRequired(job)).IsTrue();
        await Assert.That(((YamlMappingNode)job["permissions"]).Children.Count).IsEqualTo(1);
        await Assert.That(job["permissions"]["contents"].ToString()).IsEqualTo("read");
        string command = $"dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- {operation}";
        var step = ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>()
            .Single(candidate => candidate.Children.TryGetValue("run", out var script) && script.ToString() == command);
        await Assert.That(IsRequired(step)).IsTrue();
        await Assert.That(step["env"]["RELEASE_NEEDS"].ToString()).IsEqualTo("${{ toJSON(needs) }}");
        var publisher = (YamlMappingNode)jobs["publish-release"];
        await Assert.That(IsRequired(publisher)).IsTrue();
        await Assert.That(((YamlSequenceNode)publisher["needs"]).Children.Select(node => node.ToString())).Contains("publish-nuget");
    }

    [Test]
    public async Task Ci_RequiresFullSuiteAndReadOnlyLedgerOnMainAsync()
    {
        await Assert.That(MissingGate(ReadWorkflow())).IsNull();
    }

    [Test]
    [Arguments("")]
    [Arguments("PreflightTests")]
    [Arguments("PublicationTests")]
    public async Task Ci_RequiresCompiledActionSuitesEvenWhenOtherTestsStillRun(string removed)
    {
        var suites = typeof(RequiredGateTests).Assembly.GetTypes()
            .Where(type => type.Namespace == "Release.Cli.Tests.Actions"
                && type.GetMethods().Any(method => method.IsDefined(typeof(TestAttribute), inherit: false)))
            .Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        if (removed.Length != 0)
        {
            await Assert.That(suites.Remove(removed)).IsTrue();
        }

        string[] required = ["ActionSyntaxTests", "CommitHookTests", "PreflightTests", "PublicationTests",
            "PublicationRegistryTests", "SigningSubjectTests", "WorkflowPolicyTests"];
        await Assert.That(required.FirstOrDefault(name => !suites.Contains(name)) ?? "").IsEqualTo(removed);
    }

    [Test]
    [Arguments("remove-pr", "pull_request")]
    [Arguments("restrict-push", "push")]
    [Arguments("restrict-pr", "pull_request")]
    [Arguments("skip-job", Job)]
    [Arguments("tolerate-job", Job)]
    [Arguments("remove-step", Ledger)]
    [Arguments("skip-step", Ledger)]
    [Arguments("tolerate-step", Ledger)]
    [Arguments("write-ledger", Ledger)]
    [Arguments("wrong-project", Suite)]
    [Arguments("wrong-suite-id", Suite)]
    [Arguments("redirect-suite-directory", Suite)]
    [Arguments("wrong-target", History)]
    [Arguments("duplicate-history", History)]
    [Arguments("remove-consumer", Consumer)]
    [Arguments("remove-closure", RuntimeClosure)]
    [Arguments("remove-suite", Suite)]
    [Arguments("remove-native", "native")]
    [Arguments("remove-platform", "native")]
    [Arguments("redirect-native-checkout", "native")]
    [Arguments("redirect-native-sdk", "native")]
    [Arguments("skip-native-build", "native")]
    [Arguments("reorder-native-build", "native")]
    [Arguments("duplicate-native-smoke", "native")]
    public async Task Ci_WhenGateIsWeakened_IdentifiesLostObligationAsync(string mutation, string expected)
    {
        YamlMappingNode workflow = ReadWorkflow();
        YamlMappingNode events = (YamlMappingNode)workflow["on"];
        YamlMappingNode job = (YamlMappingNode)workflow["jobs"][Job];
        YamlSequenceNode steps = (YamlSequenceNode)job["steps"];
        YamlMappingNode ledger = FindStep(steps, Ledger);
        var nativeSteps = (YamlSequenceNode)workflow["jobs"]["native"]["steps"];
        switch (mutation)
        {
            case "remove-pr":
                events.Children.Remove("pull_request");
                break;
            case "restrict-push":
                ((YamlMappingNode)events["push"]).Add("paths", new YamlSequenceNode("src/**"));
                break;
            case "restrict-pr":
                ((YamlSequenceNode)events["pull_request"]["branches"]).Children[0] = "develop";
                break;
            case "skip-job":
                job.Add("if", "false");
                break;
            case "tolerate-job":
                job.Add("continue-on-error", "true");
                break;
            case "remove-step":
                steps.Children.Remove(ledger);
                break;
            case "skip-step":
                ledger.Add("if", "false");
                break;
            case "tolerate-step":
                ledger.Add("continue-on-error", "true");
                break;
            case "write-ledger":
                ledger.Children["run"] = CheckCommand.Replace(" --check", "", StringComparison.Ordinal);
                break;
            case "wrong-project":
                FindStep(steps, Suite).Children["run"] = TestCommand.Replace("Release.Cli.Tests.csproj", "Other.csproj", StringComparison.Ordinal);
                break;
            case "wrong-suite-id":
                FindStep(steps, Suite).Children["id"] = "unrelated-step";
                break;
            case "redirect-suite-directory":
                FindStep(steps, Suite).Add("working-directory", "other");
                break;
            case "duplicate-history":
                steps.Children.Add(FindStep(steps, History));
                break;
            case "wrong-target":
                var history = FindStep(steps, History);
                history.Children["run"] = HistoryCommand.Replace(ReviewedBaseline, "5250ba3f965849cbb1713418206dfcfd2a3672db", StringComparison.Ordinal);
                break;
            case "remove-consumer":
                steps.Children.Remove(FindStep(steps, Consumer));
                break;
            case "remove-closure":
                steps.Children.Remove(FindStep(steps, RuntimeClosure));
                break;
            case "remove-suite":
                steps.Children.Remove(FindStep(steps, Suite));
                break;
            case "remove-native":
                ((YamlMappingNode)workflow["jobs"]).Children.Remove("native");
                break;
            case "remove-platform":
                ((YamlSequenceNode)workflow["jobs"]["native"]["strategy"]["matrix"]["include"]).Children.RemoveAt(0);
                break;
            case "redirect-native-checkout":
                ((YamlMappingNode)FindStep(nativeSteps, Checkout)["with"]).Add("ref", "refs/heads/main");
                break;
            case "redirect-native-sdk":
                ((YamlMappingNode)FindStep(nativeSteps, Sdk)["with"]).Children["global-json-file"] = "other/global.json";
                break;
            case "skip-native-build":
                FindStep(nativeSteps, BuildHost).Add("if", "false");
                break;
            case "reorder-native-build":
                var build = FindStep(nativeSteps, BuildHost);
                nativeSteps.Children.Remove(build);
                nativeSteps.Children.Add(build);
                break;
            case "duplicate-native-smoke":
                var native = (YamlMappingNode)workflow["jobs"]["native"];
                var second = Steps((YamlMappingNode)ReadWorkflow()["jobs"]["native"])
                    .Single(step => step.Children.TryGetValue("run", out var run) && run.ToString() == NativeCommand);
                second.Children["id"] = "second-smoke";
                ((YamlSequenceNode)native["steps"]).Add(second);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        await Assert.That(MissingGate(workflow)).IsEqualTo(expected);
    }

    private static string? MissingTrigger(YamlMappingNode workflow)
    {
        foreach (string trigger in new[] { "pull_request", "push" })
        {
            if (workflow["on"] is not YamlMappingNode events
                || !events.Children.TryGetValue(trigger, out YamlNode? node)
                || node is not YamlMappingNode { Children.Count: 1 } filters
                || !filters.Children.TryGetValue("branches", out YamlNode? branches)
                || branches is not YamlSequenceNode { Children: [YamlScalarNode { Value: "main" }] })
            {
                return trigger;
            }
        }

        return null;
    }

    private static string? MissingGate(YamlMappingNode workflow)
    {
        if (MissingTrigger(workflow) is { } trigger)
        {
            return trigger;
        }

        if (workflow["jobs"] is not YamlMappingNode jobs
            || !jobs.Children.TryGetValue(Job, out YamlNode? candidate)
            || candidate is not YamlMappingNode job || !IsRequired(job) || !ReadsContents(workflow, job)
            || workflow.Children.ContainsKey("defaults") || job.Children.ContainsKey("defaults")
            || !job.Children.TryGetValue("steps", out YamlNode? sequence)
            || sequence is not YamlSequenceNode steps)
        {
            return Job;
        }

        if (MissingBuildStep(steps) is { } missing)
        {
            return missing;
        }

        if (!jobs.Children.TryGetValue("native", out var native) || native is not YamlMappingNode matrixJob || !IsRequired(matrixJob)
            || !ReadsContents(workflow, matrixJob) || matrixJob["runs-on"].ToString() != "${{ matrix.runner }}"
            || matrixJob["strategy"]["matrix"] is not YamlMappingNode { Children.Count: 1 } matrix
            || matrix["include"] is not YamlSequenceNode rows)
        {
            return "native";
        }

        string[] expected = ["linux-arm64:ubuntu-24.04-arm", "linux-x64:ubuntu-24.04", "osx-arm64:macos-15", "win-x64:windows-2025"];
        var actual = rows.Children.Select(row => $"{row["rid"]}:{row["runner"]}").Order(StringComparer.Ordinal);
        var nativeSteps = (YamlSequenceNode)matrixJob["steps"];
        if (matrixJob.Children.ContainsKey("defaults") || matrixJob.Children.ContainsKey("env")
            || MissingOrderedStep(nativeSteps, [(Checkout, null), (Sdk, null), (BuildHost, HostCommand)]) is not null)
        {
            return "native";
        }

        var smoke = RoleStep(nativeSteps, "native-smoke");
        bool invokesSmoke = smoke is not null && IsRequired(smoke)
            && nativeSteps.Children.IndexOf(smoke) > nativeSteps.Children.IndexOf(FindStep(nativeSteps, BuildHost))
            && Field(smoke, "shell") == "bash" && !smoke.Children.ContainsKey("working-directory") && Field(smoke, "run") == NativeCommand
            && smoke.Children.TryGetValue("env", out var env) && env is YamlMappingNode { Children.Count: 1 } bindings
            && Field(bindings, "TARGET_RID") == "${{ matrix.rid }}"
            && Steps(matrixJob).Count(step => Field(step, "run") == NativeCommand) == 1;
        return invokesSmoke && actual.SequenceEqual(expected, StringComparer.Ordinal) ? null : "native";
    }

    private static bool IsRequired(YamlMappingNode node) =>
        !node.Children.ContainsKey("if") && !node.Children.ContainsKey("continue-on-error");

    private static string? Field(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(key, out var value) && value is YamlScalarNode scalar ? scalar.Value : null;

    private static YamlMappingNode? RoleStep(YamlSequenceNode steps, string id) =>
        steps.Children.OfType<YamlMappingNode>().Where(step => Field(step, "id") == id).Take(2).ToArray()
            is [var match] ? match : null;

    private static YamlMappingNode FindStep(YamlSequenceNode steps, string id) =>
        RoleStep(steps, id) ?? throw new InvalidOperationException($"Mutation fixture needs one '{id}' step.");

    private static YamlMappingNode ReadWorkflow(string file = "ci.yml")
    {
        using StreamReader reader = File.OpenText(Path.Combine(RepositoryLayout.FindRoot(), ".github", "workflows", file));
        YamlStream stream = new();
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents.Single().RootNode;
    }
}
