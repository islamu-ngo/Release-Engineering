using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;

namespace Release.Cli.Tests.Actions;

internal sealed class PublicationFixture
{
    internal const string Tag = "v1.0.0-rc.1";
    internal const string BundleName = "SHA256SUMS.sigstore.json";
    internal const string Patch = "PATCH releases/42\n";
    internal static readonly string Commit = new('b', 40);
    internal static readonly string TagObject = new('a', 40);
    private const string Repository = "example/project";
    private readonly ActionWorkspace _work;

    internal PublicationFixture(ActionWorkspace work, string tag = Tag)
    {
        _work = work;
        work.UseTransport("curl");
        work.Env["PUBLICATION_STATE"] = Directory.CreateDirectory(Path.Combine(work.Path, "api")).FullName;
        work.Env["GITHUB_REPOSITORY"] = Repository;
        work.Env["GITHUB_STEP_SUMMARY"] = Path.Combine(work.Path, "summary");
        work.Env["TAG"] = tag;
        work.Env["TAG_OBJECT"] = TagObject;
        work.Env["COMMIT"] = Commit;
        work.Env["RELEASE_ID"] = "42";
        work.Env["GH_TOKEN"] = "offline";
        string bundle = Directory.CreateDirectory(Path.Combine(work.Path, "102")).FullName;
        File.WriteAllText(Path.Combine(bundle, BundleName), "bundle");
        Reset();
    }

    internal string State(string file) => Path.Combine(_work.Env["PUBLICATION_STATE"]!, file);
    internal string Writes => File.ReadAllText(State("writes"));
    internal JsonObject Release => JsonNode.Parse(File.ReadAllText(State("release")))!.AsObject();
    internal JsonObject LastPatch => JsonNode.Parse(File.ReadAllText(State("patch")))!.AsObject();
    internal string Output => File.ReadAllText(_work.Output);

    internal void Reset()
    {
        File.WriteAllText(State("writes"), "");
        File.WriteAllText(State("downloads"), "");
        File.WriteAllText(_work.Output, "");
    }

    internal string Prepare()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_work.Path, "sealed files")).FullName;
        File.WriteAllText(Path.Combine(directory, "package.zip"), "binary\0bytes");
        foreach (string file in new[] { "contract-diff.v1.json", "release-context.v1.json", "package.zip.cdx.json", "release-packages.v1.json" })
        {
            File.WriteAllText(Path.Combine(directory, file), "{}\n");
        }

        var context = new
        {
            version = _work.Env["TAG"],
            extra = new { repositorySlug = Repository },
            commits = "abcd".Select(c => new { id = new string(c, 40) }),
        };
        File.WriteAllText(Path.Combine(directory, "release-rendering-context.v1.json"), JsonSerializer.Serialize(new[] { context }));
        Seal(directory);
        SelectArtifacts("sealed files", "102");
        return directory;
    }

    internal void SelectArtifacts(string sealId, string bundleId)
    {
        _work.Env["DIRECTORY"] = Path.Combine(_work.Path, sealId);
        _work.Env["BUNDLE"] = Path.Combine(_work.Path, bundleId, BundleName);
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // Minimal wire inventory for the action, independent of the CLI sealer.
    internal void Seal(string directory)
    {
        File.WriteAllText(Path.Combine(directory, "release-notes.md"), "Notes\n");
        var artifacts = Directory.GetFiles(directory).Order(StringComparer.Ordinal).Select(path =>
        {
            byte[] bytes = File.ReadAllBytes(path);
            return new { fileName = Path.GetFileName(path), sha256 = Hash(bytes), sizeBytes = bytes.Length };
        }).ToArray();
        string tag = _work.Env["TAG"]!;
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            tagName = tag,
            version = tag[1..],
            commitOid = Commit,
            repositorySlug = Repository,
            artifacts,
        });
        const string name = "release-artifact-manifest.v1.json";
        File.WriteAllBytes(Path.Combine(directory, name), manifest);
        var sums = artifacts.ToDictionary(a => a.fileName, a => a.sha256, StringComparer.Ordinal);
        sums.Add(name, Hash(manifest));
        File.WriteAllLines(Path.Combine(directory, "SHA256SUMS"),
            sums.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Value}  {pair.Key}"));
    }

    internal Task PublishAsync(string scenario = "create", int expectedExit = 0) =>
        PublishAsync(scenario, ExitExpectation.Exact(expectedExit));

    internal async Task PublishAsync(string scenario, ExitExpectation expectation)
    {
        _work.Env["PUBLICATION_SCENARIO"] = scenario;
        var result = await _work.RunAsync("bash", [Path.Combine(_work.Root, "actions/publish-release/publish.sh")], expectation);
        if (result.ExitCode != 0)
        {
            // jq, cmp and the offline curl peer can refuse independently. A missing
            // executable, signal or unexpected transport route isn't such a refusal.
            if (scenario is "collision" or "published")
            {
                await Assert.That(result.StandardError.Contains("Published or ambiguous release", StringComparison.Ordinal))
                    .IsTrue().Because(scenario);
            }
            await Assert.That(result.ExitCode is 1 or 4 or 5 or 22).IsTrue().Because(scenario);
        }
    }

    internal async Task CreditAsync(string scenario)
    {
        _work.Env["PUBLICATION_SCENARIO"] = scenario;
        var result = await _work.RunAsync("bash", [Path.Combine(_work.Root, "actions/append-contributors/append.sh")]);
        string log = result.StandardOut + result.StandardError;
        await Assert.That(log).DoesNotContain("secret");
        await Assert.That(log).DoesNotContain("example.invalid");
        await Assert.That(log).DoesNotContain("injected");
    }

    internal async Task CheckAssetsAsync(bool created, bool published)
    {
        var files = Directory.GetFiles(_work.Env["DIRECTORY"]!).Order(StringComparer.Ordinal).Append(_work.Env["BUNDLE"]!).ToArray();
        string writes = created ? "POST releases\n" + string.Concat(files.Select(path =>
            $"POST releases/42/assets?name={Path.GetFileName(path)}\n")) : "";
        await Assert.That(Writes).IsEqualTo(published ? writes + Patch : writes);
        await Assert.That(Release["draft"]!.GetValue<bool>()).IsEqualTo(!published);
        string[] downloaded = await File.ReadAllLinesAsync(State("downloads"));
        await Assert.That(downloaded.Order(StringComparer.Ordinal).SequenceEqual(
            files.Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal))).IsTrue();
        foreach (string file in files)
        {
            byte[] expected = await File.ReadAllBytesAsync(file);
            byte[] stored = await File.ReadAllBytesAsync(State(Path.GetFileName(file)));
            await Assert.That(stored.SequenceEqual(expected)).IsTrue();
        }
    }
}
