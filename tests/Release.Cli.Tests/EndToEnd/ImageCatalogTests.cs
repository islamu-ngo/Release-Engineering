using Release.Cli.Tests.Fixtures;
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
