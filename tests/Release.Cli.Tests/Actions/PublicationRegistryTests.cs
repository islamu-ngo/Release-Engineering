using System.Text.Json;
using System.Text.Json.Nodes;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static Release.Cli.Tests.Actions.PublicationFixture;

namespace Release.Cli.Tests.Actions;

[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class PublicationRegistryTests
{
    private const string Package = "ISLAMU.Release.1.0.0-rc.1.nupkg";
    private static readonly string[] Subjects = ["files", "islamu-release-cli-1.0.0-rc.1-linux-x64.tar.gz",
        "islamu-release-cli-1.0.0-rc.1-linux-arm64.tar.gz", "islamu-release-cli-1.0.0-rc.1-osx-arm64.tar.gz",
        "islamu-release-cli-1.0.0-rc.1-win-x64.zip"];

    [Test]
    [NotInParallel]
    [Arguments("lost")]
    [Arguments("duplicate")]
    [Arguments("confirmed")]
    public async Task Recovery_RequiresOriginalAcknowledgementAndNeverPushesAgain(string outcome)
    {
        using var work = new ActionWorkspace();
        var api = new PublicationFixture(work);
        work.Env["GITHUB_REF_NAME"] = Tag;
        work.Env["GITHUB_WORKFLOW_SHA"] = Commit;
        work.Env["GITHUB_RUN_ID"] = "1234";
        work.Env["GITHUB_RUN_ATTEMPT"] = "1";
        work.Env["SEAL_ID"] = "101";
        work.Env["SEAL_DIGEST"] = new string('c', 64);
        work.Env["SIGNING_SUBJECTS"] = JsonSerializer.Serialize(Subjects);

        // Same producer, signing labels and artifact IDs. Only the package byte
        // and its dependent digests distinguish these two valid candidates.
        string original = Path.Combine(work.Path, "101");
        string replacement = Path.Combine(work.Path, "B");
        JsonObject first = await CandidateAsync(original, "A");
        JsonObject second = await CandidateAsync(replacement, "B");
        bool duplicate = outcome == "duplicate";
        string registry = Directory.CreateDirectory(Path.Combine(work.Path, "registry")).FullName;
        string stored = Path.Combine(registry, Package);
        string requests = Path.Combine(registry, "requests");
        if (duplicate) await File.WriteAllTextAsync(stored, "A");

        var (receipt, accepted) = duplicate
            ? await AttemptAsync(second, replacement)
            : await AttemptAsync(first, original);
        await Assert.That(accepted).IsEqualTo(outcome == "confirmed");

        work.Env["GITHUB_RUN_ATTEMPT"] = "2";
        await AttemptAsync(second, replacement, reject: true);
        if (!accepted) await ConfirmAsync(first);
        if (accepted)
        {
            string witness = JsonSerializer.Serialize(new
            {
                ProofDigest = new string('a', 64),
                SealId = "101",
                SealDigest = new string('c', 64),
            });
            await ConfirmAsync(first, acknowledgement: witness);
        }

        await ConfirmAsync(second);
        await Assert.That(api.Writes).IsEmpty();
        await Assert.That(api.Output).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(stored)).IsEqualTo("A");
        await Assert.That(await File.ReadAllTextAsync(requests)).IsEqualTo($"PUT {Package}\n");
        if (!accepted) return;

        work.Env["GITHUB_RUN_ATTEMPT"] = "1";
        await ConfirmAsync(first, "moved");
        await api.CheckAssetsAsync(created: true, published: false);
        await Assert.That(api.Output).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(api.State(Package))).IsEqualTo(await File.ReadAllTextAsync(stored));

        api.Reset();
        work.Env["GITHUB_RUN_ATTEMPT"] = "2";
        await ConfirmAsync(first, "resume");
        await api.CheckAssetsAsync(created: false, published: true);
        await Assert.That(await File.ReadAllTextAsync(api.State(Package))).IsEqualTo(await File.ReadAllTextAsync(stored));
        await Assert.That(await File.ReadAllTextAsync(requests)).IsEqualTo($"PUT {Package}\n");

        async Task<(string Receipt, bool Accepted)> AttemptAsync(JsonObject needs, string directory, bool reject = false)
        {
            string ready = await VerifyAsync("registry-ready", needs,
                reject ? "A retry cannot produce a new candidate or request another push." : null);
            if (ready.Length == 0) return ("", false);
            await File.AppendAllTextAsync(requests, $"PUT {Package}\n");
            try
            {
                File.Copy(Path.Combine(directory, Package), stored, overwrite: false);
                return (ready, outcome != "lost");
            }
            catch (IOException) when (duplicate && File.Exists(stored))
            {
                return (ready, false);
            }
        }

        async Task<JsonObject> CandidateAsync(string directory, string payload)
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, Package), payload);
            var packages = new JsonArray
            {
                new JsonObject { ["fileName"] = Package, ["sizeBytes"] = 1, ["sha256"] = Hash(await File.ReadAllBytesAsync(Path.Combine(directory, Package))) },
            };
            foreach (string subject in Subjects.Skip(1))
            {
                packages.Add(new JsonObject { ["fileName"] = subject, ["sbomFileName"] = subject + ".cdx.json" });
            }

            var catalog = new { schemaVersion = 1, version = Tag[1..], commitOid = Commit, packages };
            await File.WriteAllTextAsync(Path.Combine(directory, "release-packages.v1.json"), JsonSerializer.Serialize(catalog));
            api.Seal(directory);
            work.Env["SEALED_DIRECTORY"] = directory;
            var needs = new JsonObject
            {
                ["preflight"] = Job(new JsonObject { ["version"] = Tag[1..], ["commit"] = Commit, ["tag-object"] = TagObject }),
            };
            string candidate = await VerifyAsync("registry-candidate", needs);
            needs["prepare-and-seal"] = Job(new JsonObject
            {
                ["candidate"] = candidate,
                ["subjects"] = JsonSerializer.Serialize(Subjects),
                ["sealed"] = work.Env["SEAL_ID"],
                ["seal-digest"] = work.Env["SEAL_DIGEST"],
            });
            needs["sign-and-attest"] = Job(new JsonObject
            {
                ["bundle"] = "102",
                ["bundle-digest"] = new string('d', 64),
                ["signed-seal"] = work.Env["SEAL_ID"],
            });
            return needs;
        }

        async Task ConfirmAsync(JsonObject needs, string? publication = null, string? acknowledgement = null)
        {
            needs["registry-ready"] = Job(new JsonObject { ["receipt"] = receipt });
            needs["publish-nuget"] = Job(new JsonObject { ["accepted"] = acknowledgement ?? (accepted ? receipt : "") }, accepted);
            string? refusal = null;
            if (publication is null)
            {
                refusal = !accepted
                    ? "Required job publish-nuget did not succeed."
                    : "No matching original push acknowledgement. Hold for operator review.";
            }
            string confirmed = await VerifyAsync("registry-confirm", needs, refusal);
            if (confirmed.Length == 0) return;
            await Assert.That(confirmed).IsEqualTo(receipt);
            JsonNode evidence = JsonNode.Parse(confirmed)!;
            api.SelectArtifacts(evidence["sealId"]!.GetValue<string>(), evidence["bundleId"]!.GetValue<string>());
            await api.PublishAsync(publication ?? "create", expectedExit: publication == "moved" ? 1 : 0);
        }

        async Task<string> VerifyAsync(string command, JsonObject needs, string? refusal = null)
        {
            string evidence = Path.Combine(work.Path, "evidence");
            await File.WriteAllTextAsync(evidence, "");
            work.Env["GITHUB_OUTPUT"] = evidence;
            work.Env["RELEASE_NEEDS"] = needs.ToJsonString();
            ProcessExecutionResult process;
            try
            {
                process = await work.RunAsync("dotnet", [work.BuildHost, command], expectedExit: refusal is null ? 0 : 1);
            }
            finally
            {
                work.Env["GITHUB_OUTPUT"] = work.Output;
            }
            string output = await File.ReadAllTextAsync(evidence);
            if (refusal is not null)
            {
                await Assert.That(process.StandardError.TrimEnd() == $"Release.Build: {refusal}").IsTrue().Because(refusal);
                await Assert.That(output).IsEmpty();
                return "";
            }

            string prefix = command == "registry-candidate" ? "candidate=" : "receipt=";
            await Assert.That(output).StartsWith(prefix);
            return output[prefix.Length..].TrimEnd('\n');
        }
    }

    private static JsonObject Job(JsonObject outputs, bool success = true) =>
        new() { ["result"] = success ? "success" : "failure", ["outputs"] = outputs };
}
