using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Release.Cli.Commands;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.EndToEnd;

public sealed class ToolSelectionTests
{
    private const string HelloDigest = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";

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
                string[] paths = command == "ensure-tools" ? ["--json"] : [];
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
        await RejectAsync(["ensure-tools", "--json", "--tools", "git-cliff,absent"], exit: 2, code: "toolchain_tool_unknown");
    }

    [Test]
    [Arguments("default")]
    [Arguments("requested")]
    [Arguments("obsolete")]
    [Arguments("failed-last")]
    public async Task EnsureTools_MachineOutputBindsTheSelectedCachedExecutables(string selection)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = fixture.RootDirectory;
        await CopyConfigurationAsync(fixture, Path.Combine(repo, "selected.yaml"));
        string release = Directory.CreateDirectory(Path.Combine(repo, "eng", "release")).FullName;
        const string marker = "private marker=cache";
        string cacheDirectory = Path.Combine(repo, marker);
        string[] tools = ["git-cliff", "oasdiff", "nfpm", "syft"];
        List<string> entries = [];
        Dictionary<string, (string Path, string Digest)> expected = [];
        foreach (string tool in tools)
        {
            string directory = Directory.CreateDirectory(Path.Combine(cacheDirectory, tool, "9.0.0", "linux-x64")).FullName;
            string binary = Path.Combine(directory, tool);
            byte[] content = Encoding.UTF8.GetBytes(tool);
            await File.WriteAllBytesAsync(binary, content);
            string digest = Convert.ToHexStringLower(SHA256.HashData(content));
            expected.Add(tool, (binary, digest));
            entries.Add(Entry(tool, "9.0.0", digest));
        }

        entries.Reverse();
        await File.WriteAllTextAsync(Path.Combine(release, "toolchain.lock.json"),
            "{\"schemaVersion\":2,\"tools\":[" + string.Join(',', entries) + "]}");
        string[] options = ["--repo", repo, "--config", "selected.yaml"];
        string[] cache = ["--cache-dir", cacheDirectory, "--platform", "linux-x64"];
        var verified = await InvokeAsync([.. options, "verify-tools", .. cache]);
        await Assert.That(verified.Exit).IsEqualTo(0);
        await Assert.That(verified.Output.TrimEnd()).IsEqualTo(string.Join(Environment.NewLine,
            tools.Select(tool => $"verified_tool: {tool}@9.0.0 (linux-x64) sha256={expected[tool].Digest}")));

        if (selection == "failed-last")
        {
            await File.AppendAllTextAsync(expected["syft"].Path, "changed");
        }

        string[] mode = selection switch
        {
            "requested" => ["--json", "--tools", "syft, git-cliff,syft"],
            "obsolete" => ["--print-paths"],
            _ => ["--json"],
        };
        var process = await new ProcessRunner().RunAsync(new("dotnet",
            [Path.Combine(AppContext.BaseDirectory, "Release.Cli.dll"), .. options, "ensure-tools", .. cache, .. mode], repo));
        await Assert.That(process.IsSuccess).IsTrue();
        var result = process.Value!;
        await Assert.That(result.StandardError.Contains(marker, StringComparison.Ordinal)).IsFalse();
        if (selection is "failed-last" or "obsolete")
        {
            await Assert.That(result.ExitCode).IsEqualTo(selection == "obsolete" ? 64 : 2);
            await Assert.That(result.StandardOut.Length).IsEqualTo(0);
            await Assert.That(result.StandardError).Contains(selection == "obsolete" ? "--print-paths" : "[toolchain_sha256_mismatch]");
            return;
        }

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardError).IsEmpty();
        string[] names = selection == "requested" ? ["syft", "git-cliff"] : tools;
        await CheckReceiptAsync(result.StandardOut, names, expected);
    }

    private static async Task CheckReceiptAsync(string output, string[] names, Dictionary<string, (string Path, string Digest)> expected)
    {
        await Assert.That(output.StartsWith('{') && output.EndsWith("}\n", StringComparison.Ordinal)).IsTrue();
        await Assert.That(output.Count(c => c == '\n')).IsEqualTo(1);
        using var document = JsonDocument.Parse(output);
        var receipt = document.RootElement;
        await Assert.That(PropertyNames(receipt)).IsEqualTo("command,schemaVersion,tools");
        await Assert.That(receipt.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
        await Assert.That(receipt.GetProperty("command").GetString()).IsEqualTo("ensure-tools");
        var received = receipt.GetProperty("tools");
        await Assert.That(received.GetArrayLength()).IsEqualTo(names.Length);
        for (int i = 0; i < names.Length; i++)
        {
            var item = received[i];
            var pin = expected[names[i]];
            await Assert.That(PropertyNames(item)).IsEqualTo("executableSha256,name,path");
            await Assert.That(item.GetProperty("name").GetString()).IsEqualTo(names[i]);
            await Assert.That(item.GetProperty("path").ValueEquals(pin.Path)).IsTrue();
            await Assert.That(item.GetProperty("executableSha256").GetString()).IsEqualTo(pin.Digest);
        }

        static string PropertyNames(JsonElement element) =>
            string.Join(',', element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    private static string Entry(string tool, string version, string digest = HelloDigest) => $$"""
        {"tool":"{{tool}}","version":"{{version}}","platforms":[{"platform":"linux-x64",
        "executable":"{{tool}}","executableSha256":"{{digest}}","archive":"tool.zip",
        "archiveSha256":"{{digest}}","source":"https://example.invalid/tool.zip"}]}
        """;

    [Test]
    public async Task EnsureTools_LockReplacedBetweenToolsTakesEffectOnlyOnNextInvocation()
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string repo = fixture.RootDirectory;
        await CopyConfigurationAsync(fixture, Path.Combine(repo, "selected.yaml"));
        string release = Directory.CreateDirectory(Path.Combine(repo, "eng", "release")).FullName;
        string pins = Path.Combine(release, "toolchain.lock.json");

        string Cache(string tool, string version)
        {
            string directory = Directory.CreateDirectory(Path.Combine(repo, tool, version, "linux-x64")).FullName;
            string binary = Path.Combine(directory, tool);
            File.WriteAllText(binary, "hello");
            return binary;
        }

        void Select(string version) => File.WriteAllText(pins,
            "{\"schemaVersion\":2,\"tools\":[" + Entry("git-cliff", version) + "," + Entry("oasdiff", version) + "]}");

        string first = Cache("oasdiff", "1.0.0");
        string second = Cache("git-cliff", "1.0.0");
        string nextFirst = Cache("oasdiff", "2.0.0");
        string nextSecond = Cache("git-cliff", "2.0.0");
        Select("1.0.0");
        using BufferedCommandOutput output = new();
        using StubHttpMessageHandler http = new([]);
        ToolchainStore store = new();
        CliApplication app = new(output, new ProcessRunner(), store,
            new ReplacingDownloader(new ToolchainDownloader(store, http), () => Select("2.0.0")));
        string[] args = ["--repo", repo, "--config", "selected.yaml", "ensure-tools", "--json",
            "--cache-dir", repo, "--platform", "linux-x64", "--tools", "oasdiff, git-cliff, oasdiff"];

        int initial = await app.RunAsync(args);
        int subsequent = await app.RunAsync(args);

        await Assert.That(initial).IsEqualTo(0);
        await Assert.That(subsequent).IsEqualTo(0);
        string[] receipts = output.OutText.Split('\n');
        await Assert.That(receipts.Length).IsEqualTo(3);
        await Assert.That(receipts[2]).IsEmpty();
        string[] names = ["oasdiff", "git-cliff"];
        await CheckReceiptAsync(receipts[0] + "\n", names, new() { ["oasdiff"] = (first, HelloDigest), ["git-cliff"] = (second, HelloDigest) });
        await CheckReceiptAsync(receipts[1] + "\n", names, new() { ["oasdiff"] = (nextFirst, HelloDigest), ["git-cliff"] = (nextSecond, HelloDigest) });
    }

    private sealed class ReplacingDownloader(IToolchainDownloader inner, Action replace) : IToolchainDownloader
    {
        private bool _replaced;

        public async Task<OperationResult<ToolchainBinaryInfo>> EnsureToolAsync(
            ResolvedToolLockEntry entry, string? cacheDirectory = null, CancellationToken cancellationToken = default)
        {
            var result = await inner.EnsureToolAsync(entry, cacheDirectory, cancellationToken);
            if (result.IsSuccess && !_replaced)
            {
                replace();
                _replaced = true;
            }

            return result;
        }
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
