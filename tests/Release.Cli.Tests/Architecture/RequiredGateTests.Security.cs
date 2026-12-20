using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using YamlDotNet.RepresentationModel;

namespace Release.Cli.Tests.Architecture;

public sealed partial class RequiredGateTests
{
    private const string Policy = "Validate pins and workflow permissions";
    private const string Lint = "Verify and run actionlint";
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

    [Test]
    [Arguments("intact", null)]
    [Arguments("skip", Caller)]
    [Arguments("redirect", Caller)]
    [Arguments("missing-pr", "pull_request")]
    [Arguments("missing-linter", Lint)]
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
            case "caller-policy":
                ((YamlMappingNode)steps[0]["with"]).Children["ref"] = "${{ github.sha }}";
                break;
            case "caller-build":
                FindStep(steps, "Build trusted validators").Children["working-directory"] = "source";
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
        if (!IsRequired(job) || job["uses"].ToString() != "$/.github/workflows/_workflow-security.yml")
        {
            return Caller;
        }

        var steps = (YamlSequenceNode)workflow["jobs"]["audit"]["steps"];
        var policy = FindStep(steps, "Checkout validators at the called workflow commit");
        var sdk = FindStep(steps, "Select policy SDK");
        var build = FindStep(steps, "Build trusted validators");
        var source = FindStep(steps, "Checkout caller separately");
        var check = FindStep(steps, Policy);
        if (!IsRequired(policy) || !IsRequired(source) || !IsRequired(check)
            || policy["with"]["repository"].ToString() != "${{ job.workflow_repository }}"
            || policy["with"]["ref"].ToString() != "${{ job.workflow_sha }}"
            || policy["with"]["path"].ToString() != "policy" || source["with"]["path"].ToString() != "source"
            || !IsRequired(sdk) || sdk["with"]["global-json-file"].ToString() != "policy/global.json"
            || !IsRequired(build) || build["working-directory"].ToString() != "policy"
            || build["env"]["POLICY_SHA"].ToString() != "${{ job.workflow_sha }}"
            || ((YamlScalarNode)build["run"]).Value?.Trim() != BuildPolicy
            || steps.Children.IndexOf(build) >= steps.Children.IndexOf(source)
            || check["working-directory"].ToString() != "policy" || ((YamlScalarNode)check["run"]).Value?.Trim() != Validate)
        {
            return Policy;
        }

        return steps.Children.OfType<YamlMappingNode>().Any(step => Named(step, Lint) && IsRequired(step)
            && step["working-directory"].ToString() == "source"
            && ((YamlScalarNode)step["run"]).Value?.Trim().EndsWith("\n\"$tools/actionlint\"", StringComparison.Ordinal) == true) ? null : Lint;
    }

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
