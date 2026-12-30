using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using YamlDotNet.RepresentationModel;

namespace Release.Cli.Tests.Architecture;

public sealed partial class RequiredGateTests
{
    [Test]
    [Arguments("intact", true)]
    [Arguments("remove-pack-id", false)]
    [Arguments("duplicate-pack-id", false)]
    [Arguments("swap-pack-upload-ids", false)]
    [Arguments("redirect-seal-output", false)]
    [Arguments("automatic", false)]
    [Arguments("omit-native", false)]
    [Arguments("replace-leg", false)]
    [Arguments("redirect-leg", false)]
    [Arguments("wrong-runner", false)]
    [Arguments("replace-record", false)]
    [Arguments("extra-writer", false)]
    [Arguments("select-by-name", false)]
    [Arguments("tolerate-mismatch", false)]
    [Arguments("bypass-record", false)]
    [Arguments("publish-rights", false)]
    public async Task Ci_DrillRequiresUnprivilegedOriginalTransfersAndAllLegs(string change, bool accepted)
    {
        var jobs = (YamlMappingNode)ReadWorkflow()["jobs"];
        var candidate = (YamlMappingNode)jobs["candidate"];
        var transfer = (YamlMappingNode)jobs["transfer"];
        var continuation = (YamlMappingNode)jobs["continuation"];
        var download = Steps(transfer).Single(IsDownload);
        switch (change)
        {
            case "intact":
                break;
            case "remove-pack-id":
                await Assert.That(Steps(candidate).Single(step => step.Children.TryGetValue("id", out var id)
                    && id.ToString() == "pack").Children.Remove("id")).IsTrue();
                break;
            case "duplicate-pack-id":
                ((YamlSequenceNode)candidate["steps"]).Add(new YamlMappingNode { { "id", "pack" }, { "run", "true" } });
                break;
            case "swap-pack-upload-ids":
                var pack = Steps(candidate).Single(step => step.Children.TryGetValue("id", out var id) && id.ToString() == "pack");
                Steps(candidate).Single(IsUpload).Children["id"] = "pack";
                pack.Children["id"] = "upload";
                break;
            case "redirect-seal-output":
                ((YamlMappingNode)candidate["outputs"]).Children["seal"] = "${{ steps.pack.outputs.artifact-id }}";
                break;
            case "automatic":
                candidate.Children.Remove("if");
                break;
            case "omit-native":
                ((YamlSequenceNode)candidate["needs"]).Children.RemoveAt(1);
                break;
            case "replace-leg":
                ((YamlMappingNode)transfer["strategy"]["matrix"]).Children["leg"] = "files";
                break;
            case "redirect-leg":
                ((YamlMappingNode)Steps(transfer).Single(step => step.Children.ContainsKey("env"))["env"]).Children["DRILL_LEG"] = "files";
                break;
            case "wrong-runner":
                transfer.Children["runs-on"] = "ubuntu-24.04";
                break;
            case "replace-record":
                ((YamlMappingNode)Steps(continuation).Last()["env"]).Children["ORIGINAL_RECORD"] = "other";
                break;
            case "extra-writer":
                Steps(transfer).Single(IsUpload).Children.Remove("if");
                break;
            case "select-by-name":
                ((YamlMappingNode)download["with"]).Add("name", "rehearsal-seal");
                break;
            case "tolerate-mismatch":
                ((YamlMappingNode)download["with"]).Children["digest-mismatch"] = "warn";
                break;
            case "bypass-record":
                ((YamlSequenceNode)continuation["needs"]).Children.RemoveAt(2);
                break;
            case "publish-rights":
                ((YamlMappingNode)continuation["permissions"]).Children["contents"] = "write";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }

        await Assert.That(ValidDrill(jobs)).IsEqualTo(accepted);
    }

    private static bool ValidDrill(YamlMappingNode jobs)
    {
        var candidate = (YamlMappingNode)jobs["candidate"];
        var transfer = (YamlMappingNode)jobs["transfer"];
        var record = (YamlMappingNode)jobs["record"];
        var continuation = (YamlMappingNode)jobs["continuation"];
        if (!candidate.Children.TryGetValue("if", out var trigger)
            || trigger.ToString() != "github.event_name == 'workflow_dispatch' && inputs.drill != 'disabled'"
            || !Needs(candidate, "build-and-test", "native") || transfer["needs"].ToString() != "candidate"
            || !Needs(record, "candidate", "transfer") || !Needs(continuation, "candidate", "transfer", "record")
            || !IsRequired(transfer) || !IsRequired(record) || !IsRequired(continuation)
            || transfer["strategy"]["max-parallel"].ToString() != "1"
            || transfer["strategy"]["matrix"]["leg"].ToString() != "${{ fromJSON(needs.candidate.outputs.proof).Legs }}"
            || transfer["runs-on"].ToString() != "${{ matrix.leg == 'osx-arm64' && 'macos-15' || matrix.leg == 'win-x64' && 'windows-2025' || matrix.leg == 'linux-arm64' && 'ubuntu-24.04-arm' || 'ubuntu-24.04' }}"
            || RoleStep((YamlSequenceNode)candidate["steps"], "upload") is not { } sealUpload
            || !IsUpload(sealUpload) || !IsRequired(sealUpload) || Steps(candidate).Count(IsUpload) != 1
            || RoleStep((YamlSequenceNode)transfer["steps"], "upload") is not { } bundleUpload
            || !IsUpload(bundleUpload) || Steps(transfer).Count(IsUpload) != 1 || bundleUpload.Children.ContainsKey("continue-on-error")
            || !bundleUpload.Children.TryGetValue("if", out var owner)
            || owner.ToString() != "matrix.leg == 'files'")
        {
            return false;
        }

        const string seal = "${{ needs.candidate.outputs.seal || '0' }}";
        const string bundle = "${{ needs.transfer.outputs.bundle || '0' }}";
        return candidate["outputs"] is YamlMappingNode { Children.Count: 3 } sealedOutputs
            && Field(sealedOutputs, "proof") == "${{ steps.pack.outputs.proof }}"
            && Field(sealedOutputs, "seal") == "${{ steps.upload.outputs.artifact-id }}"
            && Field(sealedOutputs, "digest") == "${{ steps.upload.outputs.artifact-digest }}"
            && transfer["outputs"] is YamlMappingNode { Children.Count: 3 } transferred
            && Field(transferred, "bundle") == "${{ steps.upload.outputs.artifact-id }}"
            && Field(transferred, "digest") == "${{ steps.upload.outputs.artifact-digest }}"
            && Field(transferred, "bound") == "${{ steps.upload.outcome == 'success' && needs.candidate.outputs.seal || '' }}"
            && record["outputs"] is YamlMappingNode { Children.Count: 1 } retained && Field(retained, "record") == "${{ steps.capture.outputs.record }}"
            && HasStep(candidate, "pack", "pack") && HasStep(transfer, "verify-leg", "leg") && HasStep(record, "capture", "record")
            && HasStep(continuation, "resume", "resume") && Downloads(transfer, seal) && Downloads(record, bundle)
            && Downloads(continuation, bundle, seal);

        static bool Needs(YamlMappingNode job, params string[] expected) =>
            ((YamlSequenceNode)job["needs"]).Children.Select(item => item.ToString()).SequenceEqual(expected);

        static bool HasStep(YamlMappingNode job, string id, string step) =>
            job["permissions"] is YamlMappingNode { Children.Count: 1 } grants && grants["contents"].ToString() == "read"
            && !job.Children.ContainsKey("environment") && !job.Children.ContainsKey("continue-on-error")
            && RoleStep((YamlSequenceNode)job["steps"], id) is { } item && IsRequired(item) && item.Children.TryGetValue("run", out var run)
                && run.ToString() == $"dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll drill-{step}"
                && item["env"]["APPROVED_REVISION"].ToString() == "${{ inputs.revision }}"
                && (step != "leg" || item["env"]["DRILL_LEG"].ToString() == "${{ matrix.leg }}")
                && (step != "resume" || item["env"]["ORIGINAL_RECORD"].ToString() == "${{ needs.record.outputs.record }}");

        static bool Downloads(YamlMappingNode job, params string[] expected)
        {
            var downloads = Steps(job).Where(IsDownload).ToArray();
            return downloads.Length == expected.Length && downloads.Zip(expected).All(pair =>
                IsRequired(pair.First) && pair.First["with"] is YamlMappingNode { Children.Count: 3 } settings
                && settings["artifact-ids"].ToString() == pair.Second && settings["digest-mismatch"].ToString() == "error");
        }
    }

    private static IEnumerable<YamlMappingNode> Steps(YamlMappingNode job) =>
        ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>();

    private static bool IsDownload(YamlMappingNode step) => step.Children.TryGetValue("uses", out var action)
        && action.ToString().StartsWith("actions/download-artifact@", StringComparison.Ordinal);

    private static bool IsUpload(YamlMappingNode step) => step.Children.TryGetValue("uses", out var action)
        && action.ToString().StartsWith("actions/upload-artifact@", StringComparison.Ordinal);
}
