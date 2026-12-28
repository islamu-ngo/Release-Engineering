using System.Security.Cryptography;
using System.Text;
using Release.Cli.Tests.Fixtures;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed class ImageCatalogTests
{
    private const string Digest = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Reference = "ghcr.io/sample/app@" + Digest;
    private const string Marker = "private-catalog-marker";

    [Test]
    [Arguments("ghcr.io/sample/app", true)]
    [Arguments("reg.example/a_b/name-1.0", true)]
    [Arguments("ghcr.io/aa__app", true)]
    [Arguments("ghcr.io/aa___app", false)]
    [Arguments("ghcr.io//app", false)]
    [Arguments("ghcr.io/a/../app", false)]
    [Arguments("ghcr.io/aa--app", true)]
    [Arguments("ghcr.io/sample/App", false)]
    [Arguments("ghcr.io/a/猫", false)]
    [Arguments("ghcr.io:5000/a/app", false)]
    [Arguments("ghcr.io/a/app:canary", false)]
    [Arguments("ghcr.io/a/app@@other", false)]
    [Arguments("ghcr.io/a/app\n", false)]
    [Arguments("ghcr.io/.", false)]
    [Arguments("ghcr.io/a.-b", false)]
    [Arguments("ghcr.io/app.", false)]
    [Arguments("ghcr.io/a app", false)]
    [Arguments("ghcr.io/", false)]
    [Arguments("ghcr.io/a/_app", false)]
    public async Task CatalogAndIndependentSigner_AgreeOnImmutableNames(string image, bool accepted)
    {
        const string head = "2222222222222222222222222222222222222222";
        string catalog = $$"""
            {"schemaVersion":1,"version":"0.1.1","commitOid":"{{head}}","images":[
                {"imageName":"app","digest":"{{Digest}}","canonicalReferences":["{{image.Replace("\n", "\\n", StringComparison.Ordinal)}}@{{Digest}}"]}
            ]}
            """;
        if (OperatingSystem.IsLinux())
        {
            await CheckSignerAsync(image, accepted, catalog, head);
        }

        ReleaseImageManifestValidator validator = new(new(["app"], []));
        var result = validator.ParseAndValidate(catalog, SemVerVersion.Parse("0.1.1").Value, new GitOid(head));
        await Assert.That(result.IsSuccess).IsEqualTo(accepted);
        if (!accepted)
        {
            await Assert.That(result.DiagnosticCode).IsEqualTo("image_manifest_invalid");
        }
    }

    private static async Task CheckSignerAsync(string name, bool accepted, string catalog, string head)
    {
        string root = Directory.CreateTempSubdirectory("image-sign-").FullName;
        try
        {
            DirectoryInfo? repo = new(AppContext.BaseDirectory);
            while (repo is not null && !File.Exists(Path.Combine(repo.FullName, "Release.slnx")))
            {
                repo = repo.Parent;
            }

            string script = Path.Combine(repo!.FullName, "actions/sign-and-attest/subjects.sh");
            string stage = Directory.CreateDirectory(Path.Combine(root, "sealed")).FullName;
            string output = Path.Combine(root, "output");
            SortedDictionary<string, string> files = new(StringComparer.Ordinal)
            {
                ["contract-diff.v1.json"] = "{}",
                ["release-context.v1.json"] = "{}",
                ["release-images.v1.json"] = catalog,
                ["release-notes.md"] = "Example",
                ["release-rendering-context.v1.json"] = "{}",
            };
            static string Hash(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
            var inventory = files.Select(pair =>
                $$"""{"fileName":"{{pair.Key}}","tier":"metadata","sizeBytes":{{Encoding.UTF8.GetByteCount(pair.Value)}},"sha256":"{{Hash(pair.Value)}}"}""");
            string evidence = $$"""
                {"schemaVersion":1,"repositorySlug":"islamu-ngo/sample","version":"0.1.1","tagName":"v0.1.1","commitOid":"{{head}}",
                "artifacts":[{{string.Join(',', inventory)}}]}
                """;
            files.Add("release-artifact-manifest.v1.json", evidence);
            foreach (var (file, content) in files)
            {
                await File.WriteAllTextAsync(Path.Combine(stage, file), content);
            }

            await File.WriteAllTextAsync(Path.Combine(stage, "SHA256SUMS"), string.Concat(
                files.Select(pair => $"{Hash(pair.Value)}  {pair.Key}\n")));
            await File.WriteAllTextAsync(output, "");
            var environment = new Dictionary<string, string?>
            {
                ["GITHUB_REF_TYPE"] = "tag",
                ["GITHUB_REF_NAME"] = "v0.1.1",
                ["GITHUB_REF"] = "refs/tags/v0.1.1",
                ["GITHUB_WORKFLOW_REF"] = "islamu-ngo/sample/.github/workflows/release.yml@refs/tags/v0.1.1",
                ["GITHUB_REPOSITORY"] = "islamu-ngo/sample",
                ["GITHUB_SHA"] = head,
                ["GITHUB_OUTPUT"] = output,
                ["RUNNER_TEMP"] = root,
                ["DIRECTORY"] = stage,
                ["SUBJECT"] = $"{name}@{Digest}",
            };
            var result = await new ProcessRunner().RunAsync(new("bash", [script], root, environment));
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.Value!.ExitCode).IsEqualTo(accepted ? 0 : 1);
            string receipt = await File.ReadAllTextAsync(output);
            if (accepted)
            {
                await Assert.That(receipt).Contains($"mode=image\nname={name}\ndigest={Digest}\n");
            }
            else
            {
                string[] errors = result.Value.StandardError.TrimEnd().Split('\n');
                await Assert.That(errors.Length).IsEqualTo(2);
                await Assert.That(errors[0]).EndsWith(": Invalid immutable image reference");
                await Assert.That(errors[1]).IsEqualTo("sign-and-attest: Release identity, inventory or signing subject mismatch");
                await Assert.That(receipt).IsEmpty();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    [Arguments("prepare")]
    [Arguments("seal-artifacts")]
    public async Task MalformedCatalog_RefusesWithoutPromotionOrDisclosure(string command)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string root = steward.RootDirectory;
        string repo = Directory.CreateDirectory(Path.Combine(root, "repo")).FullName;
        await CliEndToEndTests.InitializeSyntheticRepoAsync(steward, repo);
        string config = Path.Combine(repo, "eng/release/release.config.yaml");
        string yaml = await File.ReadAllTextAsync(config);
        await File.WriteAllTextAsync(config, yaml[..yaml.IndexOf("  images:", StringComparison.Ordinal)]
            + "  images: [app]\n  packages: []\n" + yaml[yaml.IndexOf("contracts:", StringComparison.Ordinal)..]);
        await steward.RunGitAsync(repo, "commit", "-S", "-am", "fix(cli): use the image catalog");
        string head = await steward.RunGitAsync(repo, "rev-parse", "HEAD");
        await File.WriteAllTextAsync(Path.Combine(repo, "release.yaml"),
            "schemaVersion: 1\nversion: 0.1.1\nreleaseDate: 2026-12-14\npreviousPublishedTag: v0.1.0\n");
        string stage = Directory.CreateDirectory(Path.Combine(root, "stage")).FullName;
        foreach (string name in new[] { "release-context.v1.json", "release-rendering-context.v1.json", "contract-diff.v1.json", "release-notes.md" })
        {
            await File.WriteAllTextAsync(Path.Combine(stage, name), "{}\n");
        }

        string catalog = Path.Combine(stage, "release-images.v1.json");
        string destination = Path.Combine(root, "output");
        string[] options = command == "prepare"
            ? ["--release-dir", repo, "--image-manifest", catalog]
            : ["--directory", stage, "--tag", "v0.1.1", "--commit", head];
        string[] args = ["--repo", repo, command, "--version", "0.1.1", "--output-dir", destination, .. options];
        string entry = $$"""{"imageName":"app","digest":"{{Digest}}","canonicalReferences":["{{Reference}}"]}""";
        string[] invalid =
        [
            "null",
            $$"""{"imageName":"app","canonicalReferences":["{{Reference}}"]}""",
            $$"""{"imageName":"app","digest":null,"canonicalReferences":["{{Reference}}"]}""",
            $$"""{"imageName":"app","digest":"{{Digest}}"}""",
            $$"""{"imageName":"app","digest":"{{Digest}}","canonicalReferences":null}""",
            $$"""{"imageName":"app","digest":"{{Digest}}","canonicalReferences":[null]}""",
            entry.Replace("\"app\"", "42", StringComparison.Ordinal),
            entry.Replace("\"app\"", $"\"{Marker}\"", StringComparison.Ordinal),
            entry.Replace(Digest, Marker, StringComparison.Ordinal),
            entry.Replace(Reference, Marker, StringComparison.Ordinal),
            entry.Replace(Reference, $"ghcr.io/sample/App@{Digest}", StringComparison.Ordinal),
            entry.Replace(Reference, $"ghcr.io/a/../app@{Digest}", StringComparison.Ordinal),
            entry.Replace(Reference, $"ghcr.io//app@{Digest}", StringComparison.Ordinal),
            entry.Replace(Reference, $"ghcr.io:5000/a/app@{Digest}", StringComparison.Ordinal),
            entry.Replace("\"app\"", "\"app\",\"imageName\":\"app\"", StringComparison.Ordinal),
            entry.Replace("\"app\"", "\"app\",\"image\\u004eame\":\"app\"", StringComparison.Ordinal),
            entry.Replace("\"app\"", $"\"app\",\"{Marker}\":true", StringComparison.Ordinal),
        ];
        foreach (string malformed in invalid)
        {
            var failure = await RunAsync(malformed);
            await Assert.That(failure.ExitCode).IsEqualTo(2);
            await Assert.That(failure.StandardOut).IsEmpty();
            await Assert.That(failure.StandardError.Contains(Marker, StringComparison.Ordinal)).IsFalse();
            await Assert.That(failure.StandardError).StartsWith("[image_manifest_invalid]");
            await Assert.That(failure.StandardError.TrimEnd().Contains('\n')).IsFalse();
            await Assert.That(Directory.Exists(destination)).IsFalse();
            await Assert.That(Directory.GetDirectories(root, ".islamu-stage-*")).IsEmpty();
        }

        var success = await RunAsync(entry);
        await Assert.That(success.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(destination, "release-notes.md"))).IsTrue();

        async Task<ProcessExecutionResult> RunAsync(string image)
        {
            await File.WriteAllTextAsync(catalog,
                $$"""{"schemaVersion":1,"version":"0.1.1","commitOid":"{{head}}","images":[{{image}}]}""");
            var result = await new ProcessRunner().RunAsync(new("dotnet",
                [Path.Combine(AppContext.BaseDirectory, "Release.Cli.dll"), .. args], repo));
            await Assert.That(result.IsSuccess).IsTrue();
            return result.Value!;
        }
    }
}
