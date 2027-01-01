using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using YamlDotNet.RepresentationModel;

namespace Release.Cli.Tests.Architecture;

public sealed partial class RequiredGateTests
{
    private const string Policy = "validate-policy";
    private const string Lint = "actionlint";
    private const string Offline = "offline-audit";
    private const string Caller = "security";
    private const string BuildPolicy = """
        set -euo pipefail
        [[ -n "$POLICY_REPO" && "$POLICY_SHA" == "$(git rev-parse HEAD)" ]]
        dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity minimal
        """;
    private const string Validate = """
        set -euo pipefail
        dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll validate ../source
        mkdir -p ../source/actions ../source/.github/actions
        """;
    private const string LintCommand = """
        set -euo pipefail
        tools="$(mktemp -d "$RUNNER_TEMP/actionlint.XXXXXXXX")"
        curl --fail --silent --show-error --location --proto '=https' --retry 3 \
          https://github.com/kjanat/actionlint/releases/download/v1.17.1/actionlint_1.17.1_linux_amd64.tar.gz \
          -o "$tools/archive"
        printf '%s  %s\n' 6bfe0f49f0e108b9b23732baf7de63bfa4d89174fa40f9cb98feb9676df3318f "$tools/archive" | sha256sum --check
        tar -xzf "$tools/archive" -C "$tools" actionlint
        "$tools/actionlint"
        """;

    [Test]
    [Arguments("intact", null)]
    [Arguments("skip", Caller)]
    [Arguments("redirect", Caller)]
    [Arguments("missing-pr", "pull_request")]
    [Arguments("missing-linter", Lint)]
    [Arguments("rename-linter", null)]
    [Arguments("skip-audit-job", "audit")]
    [Arguments("write-audit", "audit")]
    [Arguments("redirect-source", Policy)]
    [Arguments("validate-before-source", Policy)]
    [Arguments("skip-lint-body", Lint)]
    [Arguments("lose-offline-audit", Offline)]
    [Arguments("caller-policy", Policy)]
    [Arguments("caller-build", Policy)]
    [Arguments("missing-validator", Policy)]
    public async Task Security_RequiresTrustedPolicyAndBothMainTriggers(string scenario, string? expected)
    {
        var caller = ReadWorkflow("workflow-security.yml");
        var workflow = ReadWorkflow("_workflow-security.yml");
        var job = (YamlMappingNode)caller["jobs"][Caller];
        var steps = (YamlSequenceNode)workflow["jobs"]["audit"]["steps"];
        switch (scenario)
        {
            case "intact":
                break;
            case "skip":
                job.Add("if", "false");
                break;
            case "redirect":
                job.Children["uses"] = "./.github/workflows/other.yml";
                break;
            case "missing-pr":
                ((YamlMappingNode)caller["on"]).Children.Remove("pull_request");
                break;
            case "missing-linter":
                steps.Children.Remove(FindStep(steps, Lint));
                break;
            case "rename-linter":
                FindStep(steps, Lint).Children["name"] = "Lint the checked-out workflows";
                break;
            case "skip-audit-job":
                ((YamlMappingNode)workflow["jobs"]["audit"]).Add("if", "false");
                break;
            case "write-audit":
                ((YamlMappingNode)workflow["jobs"]["audit"]).Add("permissions", new YamlMappingNode { { "contents", "write" } });
                break;
            case "redirect-source":
                ((YamlMappingNode)FindStep(steps, "checkout-source")["with"]).Add("ref", "${{ job.workflow_sha }}");
                break;
            case "validate-before-source":
                var check = FindStep(steps, Policy);
                steps.Children.Remove(check);
                steps.Children.Insert(steps.Children.IndexOf(FindStep(steps, "checkout-source")), check);
                break;
            case "skip-lint-body":
                var lint = FindStep(steps, Lint);
                lint.Children["run"] = "exit 0\n" + ((YamlScalarNode)lint["run"]).Value;
                break;
            case "lose-offline-audit":
                steps.Children.Remove(FindStep(steps, Offline));
                break;
            case "caller-policy":
                ((YamlMappingNode)FindStep(steps, "checkout-policy")["with"]).Children["ref"] = "${{ github.sha }}";
                break;
            case "caller-build":
                FindStep(steps, "build-policy").Children["working-directory"] = "source";
                break;
            case "missing-validator":
                FindStep(steps, Policy).Children["run"] = "mkdir -p ../source/actions ../source/.github/actions";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        await Assert.That(MissingAudit(caller, workflow)).IsEqualTo(expected);
    }

    private static string? MissingAudit(YamlMappingNode caller, YamlMappingNode workflow)
    {
        if (MissingTrigger(caller) is { } trigger)
        {
            return trigger;
        }

        var job = (YamlMappingNode)caller["jobs"][Caller];
        if (!IsRequired(job) || !ReadsContents(caller, job) || Field(job, "uses") != "$/.github/workflows/_workflow-security.yml")
        {
            return Caller;
        }

        var audit = (YamlMappingNode)workflow["jobs"]["audit"];
        if (!IsRequired(audit) || !ReadsContents(workflow, audit))
        {
            return "audit";
        }

        var steps = (YamlSequenceNode)audit["steps"];
        int previous = -1;
        var policy = Next("checkout-policy");
        var sdk = Next("policy-sdk");
        var build = Next("build-policy");
        var source = Next("checkout-source");
        var check = Next(Policy);
        const string checkout = "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
        if (policy is null || Field(policy, "uses") != checkout
            || policy["with"] is not YamlMappingNode { Children.Count: 5 } trusted
            || Field(trusted, "repository") != "${{ job.workflow_repository }}" || Field(trusted, "ref") != "${{ job.workflow_sha }}"
            || Field(trusted, "path") != "policy" || Field(trusted, "persist-credentials") != "false"
            || Field(trusted, "sparse-checkout") != "eng/automation/Release.Build"
            || sdk is null || Field(sdk, "uses") != "actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73"
            || sdk["with"] is not YamlMappingNode { Children.Count: 1 } select || Field(select, "global-json-file") != "policy/global.json"
            || build is null || !Runs(build, "policy", BuildPolicy) || build["env"] is not YamlMappingNode { Children.Count: 2 } bindings
            || Field(bindings, "POLICY_REPO") != "${{ job.workflow_repository }}" || Field(bindings, "POLICY_SHA") != "${{ job.workflow_sha }}"
            || source is null || Field(source, "uses") != checkout || source["with"] is not YamlMappingNode { Children.Count: 2 } input
            || Field(input, "path") != "source" || Field(input, "persist-credentials") != "false" || !Runs(check, "policy", Validate))
        {
            return Policy;
        }

        if (!Runs(Next(Lint), "source", LintCommand))
        {
            return Lint;
        }

        var offline = Next(Offline);
        return offline is not null && Field(offline, "uses") == "zizmorcore/zizmor-action@7bb00a7818c4d515db0e8288a84e3d9d643647d0"
            && offline["env"] is YamlMappingNode { Children.Count: 1 } env && Field(env, "ZIZMOR_OFFLINE") == "true"
            && offline["with"] is YamlMappingNode { Children.Count: 6 } settings && Field(settings, "version") == "1.33.1"
            && Field(settings, "inputs") == "source/.github/workflows source/actions source/.github/actions"
            && Field(settings, "strict-collection") == "true" && Field(settings, "online-audits") == "false"
            && Field(settings, "advanced-security") == "false" && Field(settings, "token") == "offline" ? null : Offline;

        YamlMappingNode? Next(string id)
        {
            var step = RoleStep(steps, id);
            if (step is null || !IsRequired(step) || steps.Children.IndexOf(step) <= previous)
            {
                return null;
            }
            previous = steps.Children.IndexOf(step);
            return step;
        }

        static bool Runs(YamlMappingNode? step, string directory, string command) => step is not null
            && Field(step, "shell") == "bash" && Field(step, "working-directory") == directory && Field(step, "run")?.Trim() == command;
    }

    private static bool ReadsContents(YamlMappingNode workflow, YamlMappingNode job) =>
        (job.Children.TryGetValue("permissions", out var grants) ? grants : workflow["permissions"]) is YamlMappingNode { Children.Count: 1 } permissions
        && Field(permissions, "contents") == "read";

    [Test]
    [Arguments("ci.yml")]
    [Arguments("workflow-security.yml")]
    [Arguments("_workflow-security.yml")]
    [Arguments("_container-build.yml")]
    [Arguments("release.yml")]
    public async Task OnlyCallerSigningAndRegistryJobsCanRequestIdentity(string file)
    {
        var workflow = ReadWorkflow(file);
        var defaults = (YamlMappingNode)workflow["permissions"];
        await Assert.That(defaults.Children.Values.All(value => value.ToString() == "read")).IsTrue();
        foreach (var (key, node) in ((YamlMappingNode)workflow["jobs"]).Children)
        {
            var job = (YamlMappingNode)node;
            var grants = job.Children.TryGetValue("permissions", out var permissions) ? (YamlMappingNode)permissions : defaults;
            bool signing = file == "release.yml" && key.ToString() == "sign-and-attest";
            bool registry = file == "release.yml" && key.ToString() == "publish-nuget";
            await Assert.That(grants.Children.ContainsKey("id-token")).IsEqualTo(signing || registry);
            await Assert.That(grants.Children.ContainsKey("attestations")).IsEqualTo(signing);
            if (signing || registry)
            {
                await Assert.That(job["environment"].ToString()).IsEqualTo("release");
                await Assert.That(grants["id-token"].ToString()).IsEqualTo("write");
                await Assert.That(job.Children.ContainsKey("uses")).IsFalse();
            }
            if (signing)
            {
                await Assert.That(grants["attestations"].ToString()).IsEqualTo("write");
                var matrix = (YamlMappingNode)job["strategy"]["matrix"];
                await Assert.That(matrix.Children.Count).IsEqualTo(1);
                await Assert.That(matrix["subject"].ToString()).IsEqualTo("${{ fromJSON(needs.prepare-and-seal.outputs.subjects) }}");
                var sign = ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>()
                    .Single(step => step["uses"].ToString() == "$/actions/sign-and-attest");
                await Assert.That(IsRequired(sign)).IsTrue();
                await Assert.That(sign["with"]["subject"].ToString()).IsEqualTo("${{ matrix.subject }}");
            }
        }
    }
}
