using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using YamlDotNet.RepresentationModel;

namespace Release.Cli.Tests.Commands;

public sealed partial class RegistryRecoveryTests
{
    private const string Package = "ISLAMU.Release.1.2.3.nupkg";
    private static readonly string[] Subjects = ["files", "islamu-release-cli-1.2.3-linux-x64.tar.gz",
        "islamu-release-cli-1.2.3-linux-arm64.tar.gz", "islamu-release-cli-1.2.3-osx-arm64.tar.gz", "islamu-release-cli-1.2.3-win-x64.zip"];
    private const string DigestA = "559aead08264d5795d3909718cdd05abd49572e84fe55590eef31a88a08fdffd";
    private const string DigestB = "df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c";
    private static readonly string Commit = new('a', 40);
    private static readonly string Tag = new('b', 40);
    private static readonly string SealDigest = new('c', 64);
    private static readonly string BundleDigest = new('d', 64);

    [Test]
    [Arguments("0.1.0-Issue-01.0.01a", true, true)]
    [Arguments("1.2.3+build.7", true, false)]
    [Arguments("01.2.3", false, false)]
    [Arguments("1.02.3", false, false)]
    [Arguments("1.2.03", false, false)]
    [Arguments("2147483648.2.3", false, false)]
    [Arguments("1.2.3-rc.01", false, false)]
    [Arguments("1.2.3-.rc", false, false)]
    [Arguments("1.2.3-a..b", false, false)]
    [Arguments("1.2.3-rc.", false, false)]
    [Arguments("1.2.3-İ", false, false)]
    public async Task RegistryCandidate_OnlyPackageSubsetOfSignedTagsProducesEvidence(string version, bool validTag, bool validPackage)
    {
        var tag = SemVerVersion.ParseTag($"v{version}");
        await Assert.That(tag.IsSuccess).IsEqualTo(validTag);
        using ActionWorkspace work = new();
        await WriteFixtureAsync(work.Path, version, ("A", DigestA));
        SetProducer(work.Env, work.Path, version);
        work.Env["LC_ALL"] = "tr_TR.UTF-8";
        work.Env["RELEASE_NEEDS"] = new JsonObject { ["preflight"] = Preflight(version) }.ToJsonString();
        var result = await work.RunAsync("dotnet", [work.BuildHost, "registry-candidate"], expectedExit: validPackage ? 0 : 1);
        if (!validPackage)
        {
            await Assert.That(result.StandardError).Contains("version");
            await Assert.That(File.Exists(work.Output)).IsFalse();
            return;
        }

        string line = File.ReadLines(work.Output).Single();
        await Assert.That(line).StartsWith("candidate=");
        var candidate = JsonNode.Parse(line["candidate=".Length..]);
        await Assert.That(candidate?["producer"]?["version"]?.GetValue<string>()).IsEqualTo(version);
        await Assert.That(candidate?["packageSha256"]?.GetValue<string>()).IsEqualTo(DigestA);
    }

    [Test]
    public async Task Workflow_ConflictCannotReportAcceptanceOrReachGitHubByName()
    {
        string root = await RepositoryAsync();
        using StreamReader reader = File.OpenText(Path.Combine(root, ".github", "workflows", "release.yml"));
        YamlStream workflow = new();
        workflow.Load(reader);
        YamlNode jobs = workflow.Documents.Single().RootNode["jobs"];
        YamlNode preparation = jobs["prepare-and-seal"];
        YamlNode identity = Steps(preparation).Single(step =>
            step.Children.TryGetValue("id", out var id) && id.ToString() == "identity");
        await Assert.That(identity["env"]["SIGNING_SUBJECTS"].ToString()).IsEqualTo("${{ steps.prepare.outputs.subjects }}");
        await Assert.That(preparation["outputs"]["subjects"].ToString()).IsEqualTo("${{ steps.prepare.outputs.subjects }}");
        await Assert.That(jobs["sign-and-attest"]["strategy"]["matrix"]["subject"].ToString())
            .IsEqualTo("${{ fromJSON(needs.prepare-and-seal.outputs.subjects) }}");
        await Assert.That(((YamlMappingNode)preparation["permissions"]).Children.Count).IsEqualTo(1);
        await Assert.That(preparation["permissions"]["contents"].ToString()).IsEqualTo("read");
        YamlNode nuget = jobs["publish-nuget"];
        YamlNode push = Steps(nuget).Single(step => step.Children.TryGetValue("run", out var run)
            && run.ToString().Contains("dotnet nuget push", StringComparison.Ordinal));
        await Assert.That(push["run"].ToString()).DoesNotContain("--skip-duplicate");
        await Assert.That(push["id"].ToString()).IsEqualTo("push");
        await Assert.That(push["if"].ToString()).Contains("github.run_attempt == '1'");
        await Assert.That(((YamlMappingNode)push).Children.ContainsKey("continue-on-error")).IsFalse();
        await Assert.That(nuget["outputs"]["accepted"].ToString())
            .IsEqualTo("${{ steps.push.outcome == 'success' && needs.registry-ready.outputs.receipt || '' }}");
        await Assert.That(jobs["sign-and-attest"]["outputs"]["bundle"].ToString()).Contains("steps.upload.outputs.artifact-id");
        await Assert.That(Steps(jobs["sign-and-attest"]).Single(step =>
            step.Children.TryGetValue("id", out var id) && id.ToString() == "upload")["if"].ToString()).IsEqualTo("matrix.subject == 'files'");
        YamlNode publisher = jobs["publish-release"];
        await Assert.That(((YamlSequenceNode)publisher["needs"]).Children.Select(node => node.ToString())).Contains("verify-acceptance");
        await Assert.That(((YamlSequenceNode)jobs["verify-acceptance"]["needs"]).Children.Select(node => node.ToString())).Contains("publish-nuget");
        foreach (string job in new[] { "sign-and-attest", "publish-nuget", "publish-release" })
        {
            var privileged = (YamlMappingNode)jobs[job];
            await Assert.That(privileged.Children.ContainsKey("continue-on-error")).IsFalse();
            foreach (var step in Steps(privileged))
            {
                if (step.Children.TryGetValue("run", out var script))
                {
                    await Assert.That(script.ToString()).DoesNotContain("Release.Build");
                }
            }
        }

        YamlMappingNode[] downloads = Steps(publisher).Where(step => step["uses"].ToString().StartsWith("actions/download-artifact@", StringComparison.Ordinal)).ToArray();
        await Assert.That(downloads.Length).IsEqualTo(2);
        foreach (string field in new[] { "sealId", "bundleId" })
        {
            string expected = "${{ fromJSON(needs.verify-acceptance.outputs.receipt)." + field + " }}";
            var transfer = (YamlMappingNode)downloads.Single(step => step["with"]["artifact-ids"].ToString() == expected)["with"];
            await Assert.That(transfer.Children.ContainsKey("name")).IsFalse();
            await Assert.That(transfer["digest-mismatch"].ToString()).IsEqualTo("error");
        }

        static IEnumerable<YamlMappingNode> Steps(YamlNode job) =>
            ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>();
    }

    [Test]
    [Arguments(false, "\"schemaVersion\":1", "\"schemaVersion\":2,\"schemaVersion\":1", "Cannot access or decode build inputs or outputs.")]
    [Arguments(true, "\"sizeBytes\":1}", "\"\\u0073izeBytes\":2,\"sizeBytes\":1}", "Cannot access or decode build inputs or outputs.")]
    [Arguments(false, "\"schemaVersion\":1", "\"schemaVersion\":2147483648", "Sealed manifest identity differs from preflight.")]
    [Arguments(true, "\"schemaVersion\":1", "\"schemaVersion\":\"1\"", "Sealed manifest identity differs from preflight.")]
    [Arguments(true, "\"sizeBytes\":1}", "\"sizeBytes\":9223372036854775808}", "Sealed member does not match the candidate bytes.")]
    [Arguments(false, "\"sizeBytes\":1}", "\"sizeBytes\":\"1\"}", "Sealed member does not match the candidate bytes.")]
    public async Task RegistryCandidate_RejectsMalformedSealedEvidenceWithoutChangingOutput(
        bool catalog, string original, string replacement, string diagnostic)
    {
        using ActionWorkspace work = new();
        await WriteFixtureAsync(work.Path, "1.2.3", ("A", DigestA), (catalog, original, replacement));
        SetProducer(work.Env, work.Path, "1.2.3");
        work.Env["RELEASE_NEEDS"] = new JsonObject { ["preflight"] = Preflight("1.2.3") }.ToJsonString();
        byte[] before = "existing=preserve\r\n"u8.ToArray();
        await File.WriteAllBytesAsync(work.Output, before);

        var result = await work.RunAsync("dotnet", [work.BuildHost, "registry-candidate"], expectedExit: 1);

        await Assert.That(result.StandardError).Contains(diagnostic);
        await Assert.That(result.StandardOut).IsEmpty();
        await Assert.That((await File.ReadAllBytesAsync(work.Output)).SequenceEqual(before)).IsTrue();
    }

    [Test]
    [Arguments("lost-reply")]
    [Arguments("duplicate")]
    [Arguments("different-bytes")]
    [Arguments("acknowledged-other-candidate")]
    [Arguments("swapped-acknowledgement-ids")]
    [Arguments("bundle")]
    [Arguments("seal")]
    [Arguments("signing-failed")]
    [Arguments("missing-leg")]
    [Arguments("substituted-leg")]
    [Arguments("seal-digest")]
    [Arguments("bundle-id")]
    [Arguments("wrong-run")]
    [Arguments("lost-output")]
    [Arguments("retry-confirmed")]
    public async Task Registry_OnlyConfirmedOriginalCanResumeOnLaterAttempt(string scenario)
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("registry-replay-");
        try
        {
            string root = await RepositoryAsync();
            var needs = new JsonObject { ["preflight"] = Preflight("1.2.3") };
            Dictionary<string, string?> environment = new();
            SetProducer(environment, temp.FullName, "1.2.3");
            string original = await CandidateAsync("A", DigestA);
            JsonObject seal = new() { ["candidate"] = original, ["sealed"] = "101", ["seal-digest"] = SealDigest };
            seal["subjects"] = JsonSerializer.Serialize(Subjects);
            JsonObject signing = new() { ["bundle"] = "102", ["bundle-digest"] = BundleDigest, ["signed-seal"] = "101" };
            needs["prepare-and-seal"] = Success(seal);
            needs["sign-and-attest"] = Success(signing);
            string receipt = await InvokeAsync("registry-ready", expectedExit: 0);

            // Independent registry store: the first write lands even when the acknowledgement is lost.
            Dictionary<string, string> registry = new(StringComparer.Ordinal) { [Package] = DigestA };
            JsonObject acceptance = new() { ["accepted"] = receipt };
            needs["publish-nuget"] = Success(acceptance);
            needs["registry-ready"] = Success(new() { ["receipt"] = receipt });
            switch (scenario)
            {
                case "acknowledged-other-candidate":
                    seal["candidate"] = await CandidateAsync("B", DigestB);
                    acceptance["accepted"] = await InvokeAsync("registry-ready", expectedExit: 0);
                    seal["candidate"] = original;
                    break;
                case "swapped-acknowledgement-ids":
                    var swapped = JsonNode.Parse(receipt)!;
                    swapped["sealId"] = "102";
                    swapped["bundleId"] = "101";
                    acceptance["accepted"] = swapped.ToJsonString();
                    break;
                case "duplicate":
                case "different-bytes":
                    await Assert.That(registry.TryAdd(Package, DigestB)).IsFalse();
                    seal["candidate"] = await CandidateAsync("B", DigestB);
                    if (scenario == "duplicate")
                    {
                        needs["publish-nuget"]!["result"] = "failure";
                        acceptance["accepted"] = "";
                    }

                    break;
                case "lost-reply": needs["publish-nuget"]!["result"] = "failure"; break;
                case "lost-output": acceptance.Remove("accepted"); break;
                case "bundle": signing["bundle-digest"] = new string('e', 64); break;
                case "seal": seal["sealed"] = "109"; break;
                case "seal-digest": seal["seal-digest"] = new string('f', 64); break;
                case "bundle-id": signing["bundle"] = "103"; break;
                case "missing-leg": seal["subjects"] = """["files"]"""; break;
                case "substituted-leg":
                    seal["subjects"] = JsonSerializer.Serialize(Subjects.SkipLast(1).Append("other.zip"));
                    await Assert.That(await InvokeAsync("registry-ready", expectedExit: 1)).IsEqualTo(string.Empty);
                    break;
                case "signing-failed": needs["sign-and-attest"]!["result"] = "failure"; break;
                case "wrong-run": environment["GITHUB_RUN_ID"] = "1235"; break;
                case "retry-confirmed": break;
                default: throw new ArgumentOutOfRangeException(nameof(scenario));
            }

            environment["GITHUB_RUN_ATTEMPT"] = "2";
            string retryPush = await InvokeAsync("registry-ready", expectedExit: 1);
            await Assert.That(retryPush).IsEqualTo(string.Empty);
            bool confirmed = scenario == "retry-confirmed";
            string authorization = await InvokeAsync("registry-confirm", expectedExit: confirmed ? 0 : 1);
            await Assert.That(authorization).IsEqualTo(confirmed ? receipt : string.Empty);
            await Assert.That(registry[Package]).IsEqualTo(DigestA);

            async Task<string> CandidateAsync(string bytes, string digest)
            {
                await WriteFixtureAsync(temp.FullName, "1.2.3", (bytes, digest));
                string candidate = await InvokeAsync("registry-candidate", expectedExit: 0);
                await Assert.That(candidate).Contains(digest);
                return candidate;
            }

            async Task<string> InvokeAsync(string command, int expectedExit)
            {
                string file = Path.Combine(temp.FullName, Guid.NewGuid().ToString("N"));
                environment["GITHUB_OUTPUT"] = file;
                environment["RELEASE_NEEDS"] = needs.ToJsonString();
                var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest(
                    FileName: "dotnet",
                    Arguments: ["eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll", command],
                    WorkingDirectory: root, EnvironmentVariables: environment));
                await Assert.That(result.IsSuccess).IsTrue();
                await Assert.That(result.Value!.ExitCode).IsEqualTo(expectedExit);
                if (!File.Exists(file))
                {
                    return string.Empty;
                }

                string[] output = File.ReadLines(file).Single().Split('=', 2);
                await Assert.That(output[0]).IsEqualTo(command == "registry-candidate" ? "candidate" : "receipt");
                return output[1];
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static JsonObject Success(JsonObject outputs) => new() { ["result"] = "success", ["outputs"] = outputs };

    private static async Task<string> RepositoryAsync()
    {
        var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest(
            "git", ["rev-parse", "--show-toplevel"], AppContext.BaseDirectory));
        return result.Value!.StandardOut.Trim();
    }

    private static JsonObject Preflight(string version) =>
        Success(new() { ["version"] = version, ["commit"] = Commit, ["tag-object"] = Tag });

    private static void SetProducer(Dictionary<string, string?> environment, string directory, string version)
    {
        environment["GITHUB_REPOSITORY"] = "islamu-ngo/sample";
        environment["GITHUB_REF_NAME"] = $"v{version}";
        environment["GITHUB_WORKFLOW_SHA"] = Commit;
        environment["GITHUB_RUN_ID"] = "1234";
        environment["GITHUB_RUN_ATTEMPT"] = "1";
        environment["SEALED_DIRECTORY"] = directory;
        environment["SEAL_ID"] = "101";
        environment["SEAL_DIGEST"] = SealDigest;
        environment["SIGNING_SUBJECTS"] = JsonSerializer.Serialize(Subjects.Select(name =>
            name.Replace("1.2.3", version, StringComparison.Ordinal)));
    }

    private static async Task WriteFixtureAsync(string directory, string version, (string Bytes, string Digest) payload,
        (bool Catalog, string Original, string Replacement)? mutation = null, string? role = null)
    {
        string file = $"ISLAMU.Release.{version}.nupkg";
        await File.WriteAllTextAsync(Path.Combine(directory, file), payload.Bytes);
        string package = $$"""{"fileName":"{{file}}","sha256":"{{payload.Digest}}","sizeBytes":1}""";
        JsonArray entries = new(JsonNode.Parse(package));
        foreach (string reviewed in Subjects.Skip(1))
        {
            string archive = role == "replacement-rid" && reviewed == Subjects[^1]
                ? "islamu-release-cli-1.2.3-win-arm64.zip" : reviewed.Replace("1.2.3", version, StringComparison.Ordinal);
            JsonObject entry = new() { ["fileName"] = archive };
            if (role == "predicate-on-nuget" && reviewed == Subjects[^1])
            {
                entries[0]!["sbomFileName"] = file + ".cdx.json";
            }
            else
            {
                entry["sbomFileName"] = archive + ".cdx.json";
            }

            entries.Add(entry);
        }

        string packages = new JsonObject { ["schemaVersion"] = 1, ["version"] = version, ["commitOid"] = Commit, ["packages"] = entries }.ToJsonString();
        if (mutation is { Catalog: true } catalog)
        {
            packages = Replace(packages, catalog.Original, catalog.Replacement);
        }

        string packageHash = Hash(packages);
        string manifest = $$"""
            {"schemaVersion":1,"repositorySlug":"islamu-ngo/sample","version":"{{version}}","tagName":"v{{version}}","commitOid":"{{Commit}}",
            "artifacts":[{{package}},{"fileName":"release-packages.v1.json","sha256":"{{packageHash}}","sizeBytes":{{Encoding.UTF8.GetByteCount(packages)}}}]}
            """;
        if (mutation is { Catalog: false } seal)
        {
            manifest = Replace(manifest, seal.Original, seal.Replacement);
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "release-packages.v1.json"), packages);
        await File.WriteAllTextAsync(Path.Combine(directory, "release-artifact-manifest.v1.json"), manifest);
        await File.WriteAllTextAsync(Path.Combine(directory, "SHA256SUMS"),
            $"{payload.Digest}  {file}\n{Hash(manifest)}  release-artifact-manifest.v1.json\n{packageHash}  release-packages.v1.json\n");

        static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        static string Replace(string json, string original, string replacement)
        {
            int offset = json.IndexOf(original, StringComparison.Ordinal);
            return json.Remove(offset, original.Length).Insert(offset, replacement);
        }
    }
}
