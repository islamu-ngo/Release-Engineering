using System.Text.Json;
using Release.Cli.Commands;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Differs;

public sealed class ComparisonCoverageTests
{
    [Test]
    [Arguments("absent", "contract_target_missing")]
    [Arguments("empty-root", "contract_target_missing")]
    [Arguments("unknown-base", "contract_diff_failed")]
    [Arguments("unknown-head", "contract_diff_failed")]
    [Arguments("wrong-type", "contract_diff_failed")]
    public async Task Diff_RejectsUnusableInputsWithoutEvidence(string scenario, string diagnostic)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string config = scenario switch
        {
            "absent" => "\n    - kind: configuration\n      path: missing.env",
            "empty-root" => "\n    - kind: json-schemas\n      root: docs",
            "wrong-type" => "\n    - kind: configuration\n      path: docs",
            _ => " []",
        };
        var (repo, baseline, head) = await InitializeAsync(fixture, config);
        string output = Path.Combine(repo, "evidence.json");
        string unknown = new('f', 40);
        var result = await InvokeAsync(repo, ["diff-contracts", "--base", scenario == "unknown-base" ? unknown : baseline,
            "--head", scenario == "unknown-head" ? unknown : head, "--output", output]);
        await Assert.That(result.Error).Contains($"[{diagnostic}]");
        await Assert.That(result.Exit).IsEqualTo(2);
        await Assert.That(result.Output).IsEqualTo(string.Empty);
        await Assert.That(File.Exists(output)).IsFalse();
    }

    internal static async Task<(string Repo, string Baseline, string Head)> InitializeAsync(
        EphemeralSshTrustFixture fixture, string differs)
    {
        string source = await fixture.RunGitAsync(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        string repo = Directory.CreateDirectory(Path.Combine(fixture.RootDirectory, "repo")).FullName;
        Directory.CreateDirectory(Path.Combine(repo, "eng/release/policy"));
        foreach (string name in new[] { "policy/release-policy.yaml", "policy/scope-registry.yaml", "toolchain.lock.json" })
        {
            File.Copy(Path.Combine(source, "eng/release", name), Path.Combine(repo, "eng/release", name));
        }

        string config = await File.ReadAllTextAsync(Path.Combine(source, "eng/release/release.config.yaml"));
        await File.WriteAllTextAsync(Path.Combine(repo, "eng/release/release.config.yaml"),
            config.Replace("differs: []", $"differs:{differs}", StringComparison.Ordinal));
        await fixture.RunGitAsync(repo, "init", "--quiet");
        await fixture.RunGitAsync(repo, "config", "user.name", "Sample");
        await fixture.RunGitAsync(repo, "config", "user.email", "sample@example.invalid");
        await fixture.RunGitAsync(repo, "config", "commit.gpgSign", "false");
        Directory.CreateDirectory(Path.Combine(repo, "docs"));
        await File.WriteAllTextAsync(Path.Combine(repo, "docs/readme.md"), "No schemas");
        await File.WriteAllTextAsync(Path.Combine(repo, ".env.example"), "PORT=8080\n");
        await fixture.RunGitAsync(repo, "add", ".");
        await fixture.RunGitAsync(repo, "commit", "-m", "chore(build): baseline");
        string baseline = await fixture.RunGitAsync(repo, "rev-parse", "HEAD");
        await fixture.RunGitAsync(repo, "tag", "v1.1.0");
        await File.WriteAllTextAsync(Path.Combine(repo, ".env.example"), "PORT=8080\nKEY=value\n");
        await fixture.RunGitAsync(repo, "commit", "-am", "fix(cli): settings");
        return (repo, baseline, await fixture.RunGitAsync(repo, "rev-parse", "HEAD"));
    }

    internal static async Task<(int Exit, string Output, string Error)> InvokeAsync(string repo, string[] arguments)
    {
        using BufferedCommandOutput output = new();
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store));
        int exit = await app.RunAsync(["--repo", repo, .. arguments]);
        return (exit, output.OutText, output.ErrorText);
    }
}
