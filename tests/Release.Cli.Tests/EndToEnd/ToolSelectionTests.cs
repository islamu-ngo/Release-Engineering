using Release.Cli.Commands;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed class ToolSelectionTests
{
    [Test]
    [Arguments("ensure-tools")]
    [Arguments("verify-tools")]
    [Arguments("prepare")]
    [Arguments("diff-contracts")]
    public async Task ExplicitConfiguration_NeverFallsBackToEmbeddedPins(string command)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = fixture.RootDirectory;
        await fixture.RunGitAsync(repo, "init", "--quiet");
        string output = Path.Combine(repo, "result");
        string[] invocation = command switch
        {
            "prepare" => [command, "--version", "0.1.0", "--output-dir", output],
            "diff-contracts" => [command, "--initial-release", "--head", new string('a', 40), "--output", output],
            _ => [command, "--tools", "git-cliff"],
        };
        string config = Path.Combine(repo, "selected.yaml");
        string[] args = ["--repo", repo, "--config", config, .. invocation];
        await RejectAsync(args, exit: 1, code: "config_not_found");
        await File.WriteAllTextAsync(config, "schemaVersion: 999\n");
        await RejectAsync(args, exit: 2, code: "config_schema_unsupported");

        await CopyConfigurationAsync(fixture, config);
        string release = Directory.CreateDirectory(Path.Combine(repo, "eng", "release")).FullName;
        string pins = Path.Combine(release, "toolchain.lock.json");
        File.CreateSymbolicLink(pins, config);
        await RejectAsync(args, exit: 2, code: "path_symlink_rejected");
        File.Delete(pins);
        await RejectAsync(args, exit: 1, code: "toolchain_lock_missing");
        await File.WriteAllBytesAsync(pins, [0xFF]);
        await RejectAsync(args, exit: 2, code: "toolchain_lock_invalid");
        await File.WriteAllTextAsync(pins, "{\"schemaVersion\":2,\"tools\":[null]}");
        await RejectAsync(args, exit: 2, code: "toolchain_lock_invalid");
        await File.WriteAllTextAsync(pins, "{}");
        await RejectAsync(args, exit: 2, code: "toolchain_lock_invalid");
        await Assert.That(Path.Exists(output)).IsFalse();
    }

    [Test]
    [Arguments("verify-tools")]
    [Arguments("ensure-tools")]
    public async Task ToolCommands_RejectBlankOptionsAndHonorStandaloneBootstrap(string command)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = fixture.RootDirectory;
        foreach (string value in new[] { "", "  ", ", ,," })
        {
            await RejectAsync(["--repo", repo, command, "--tools", value], exit: 64, code: "tool_selection_empty");
        }

        await RejectAsync(["--repo", repo, "--config", " ", command, "--tools", "git-cliff"], exit: 64, code: "config_path_invalid");
        foreach (string option in new[] { "--platform", "--cache-dir" })
        {
            foreach (string blank in new[] { "", "  " })
            {
                string[] paths = command == "ensure-tools" ? ["--print-paths"] : [];
                await RejectAsync(["--repo", repo, command, "--tools", "git-cliff", option, blank, .. paths],
                    exit: 64, code: "tool_override_empty");
            }
        }

        var standalone = await InvokeAsync(["--repo", repo, command, "--tools", "git-cliff, git-cliff"]);
        await Assert.That(standalone.Exit).IsEqualTo(0);
        await Assert.That(standalone.Output.Trim().Split('\n').Length).IsEqualTo(1);
        await Assert.That(standalone.Output).Contains("git-cliff@");
        string defaults = Directory.CreateDirectory(Path.Combine(repo, "eng", "release")).FullName;
        await File.WriteAllTextAsync(Path.Combine(defaults, "release.config.yaml"), "schemaVersion: 999\n");
        await RejectAsync(["--repo", repo, command, "--tools", "git-cliff"], exit: 2, code: "config_schema_unsupported");
    }

    [Test]
    public async Task EnsureTools_FailedLastToolDoesNotEmitUsablePaths()
    {
        await RejectAsync(["ensure-tools", "--print-paths", "--tools", "git-cliff,absent"], exit: 2, code: "toolchain_tool_unknown");
    }

    [Test]
    public async Task OmittedTools_SelectFourCustomPinsInDeclarationIndependentOrder()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = fixture.RootDirectory;
        await CopyConfigurationAsync(fixture, Path.Combine(repo, "selected.yaml"));
        string release = Directory.CreateDirectory(Path.Combine(repo, "eng", "release")).FullName;
        const string digest = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
        (string Name, string Key)[] tools =
            [("git-cliff", "GIT_CLIFF_PATH"), ("oasdiff", "OASDIFF_PATH"), ("nfpm", "NFPM_PATH"), ("syft", "SYFT_PATH")];
        List<string> entries = [];
        List<string> paths = [];
        foreach ((string tool, string key) in tools)
        {
            string directory = Directory.CreateDirectory(Path.Combine(repo, tool, "9.0.0", "linux-x64")).FullName;
            string binary = Path.Combine(directory, tool);
            await File.WriteAllTextAsync(binary, "hello");
            paths.Add($"{key}={binary}");
            entries.Add($$"""
                {"tool":"{{tool}}","version":"9.0.0","platforms":[{"platform":"linux-x64",
                "executable":"{{tool}}","executableSha256":"{{digest}}","archive":"tool.zip",
                "archiveSha256":"{{digest}}","source":"https://example.invalid/tool.zip"}]}
                """);
        }

        entries.Reverse();
        await File.WriteAllTextAsync(Path.Combine(release, "toolchain.lock.json"),
            "{\"schemaVersion\":2,\"tools\":[" + string.Join(',', entries) + "]}");
        string[] options = ["--repo", repo, "--config", "selected.yaml"];
        string[] cache = ["--cache-dir", repo, "--platform", "linux-x64"];
        var ensured = await InvokeAsync([.. options, "ensure-tools", .. cache, "--print-paths"]);
        await Assert.That(ensured.Exit).IsEqualTo(0);
        await Assert.That(ensured.Output.TrimEnd()).IsEqualTo(string.Join(Environment.NewLine, paths));
        var verified = await InvokeAsync([.. options, "verify-tools", .. cache]);
        await Assert.That(verified.Exit).IsEqualTo(0);
        await Assert.That(verified.Output.TrimEnd()).IsEqualTo(string.Join(Environment.NewLine,
            tools.Select(tool => $"verified_tool: {tool.Name}@9.0.0 (linux-x64) sha256={digest}")));
    }

    private static async Task CopyConfigurationAsync(EphemeralSshTrustFixture fixture, string destination)
    {
        string root = await fixture.RunGitAsync(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        File.Copy(Path.Combine(root, "eng", "release", "release.config.yaml"), destination, overwrite: true);
    }

    private static async Task RejectAsync(string[] args, int exit, string code)
    {
        var result = await InvokeAsync(args);
        await Assert.That(result.Exit).IsEqualTo(exit);
        await Assert.That(result.Error).Contains($"[{code}]");
        await Assert.That(result.Output).IsEqualTo(string.Empty);
    }

    private static async Task<(int Exit, string Output, string Error)> InvokeAsync(string[] args)
    {
        using BufferedCommandOutput output = new();
        using StubHttpMessageHandler http = new([]);
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store, new ToolchainDownloader(store, http));
        int exit = await app.RunAsync(args);
        return (exit, output.OutText, output.ErrorText);
    }
}
