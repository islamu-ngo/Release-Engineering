using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed partial class CliEndToEndTests
{
    [Test]
    [Arguments("alias", 2, "public_changelog_layout_invalid")]
    [Arguments("missing-override", 1, "public_changelog_unavailable")]
    [Arguments("file-override", 2, "public_changelog_layout_invalid")]
    [Arguments("stale", 2, "public_changelog_out_of_sync")]
    public async Task LedgerFailure_LeavesPageIntactWithoutSuccessReceipt(string scenario, int expected, string code)
    {
        using var steward = await EphemeralSshTrustFixture.CreateAsync();
        string root = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "repo")).FullName;
        await InitializeSyntheticRepoAsync(steward, root);
        string config = Path.Combine(root, "eng/release/release.config.yaml");
        if (scenario == "alias")
        {
            string yaml = await File.ReadAllTextAsync(config);
            await File.WriteAllTextAsync(config, yaml.Replace("publication-manifest.v1.json", "README.md", StringComparison.Ordinal));
        }

        string page = Path.Combine(root, "docs/public/changelog/README.md");
        string before = await File.ReadAllTextAsync(page);
        string[] options = scenario switch
        {
            "missing-override" => ["--sealed-artifacts-root", Path.Combine(root, "absent")],
            "file-override" => ["--sealed-artifacts-root", config],
            "stale" => ["--check"],
            _ => [],
        };
        using BufferedCommandOutput output = new();
        int exit = await CreateApp(output).RunAsync(["--repo", root, "sync-public-changelog", .. options]);

        await Assert.That(exit).IsEqualTo(expected);
        await Assert.That(output.ErrorText).Contains($"[{code}]");
        await Assert.That(output.OutText).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(page)).IsEqualTo(before);
        await Assert.That(File.Exists(Path.Combine(root, "docs/public/changelog/publication-manifest.v1.json"))).IsFalse();
    }
}
