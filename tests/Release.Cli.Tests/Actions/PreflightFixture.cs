using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;

namespace Release.Cli.Tests.Actions;

internal sealed class PreflightFixture(ActionWorkspace work)
{
    public const string Version = "0.1.0";
    private const string ConfigPath = "eng/release/release.config.yaml";
    private const string Repository = "example/fixture";
    public string Checkout { get; } = Path.Combine(work.Path, "repo");
    public string Config => Path.Combine(Checkout, ConfigPath);
    public string Stage { get; } = Path.Combine(work.Path, "stage");
    public string Commit { get; private set; } = string.Empty;
    public string TagObject { get; private set; } = string.Empty;

    public async Task InitializeAsync(PreflightBinary binary)
    {
        await CreateCheckoutAsync();
        work.UseTransport("gh");
        work.Env["GITHUB_REPOSITORY"] = Repository;
        work.Env["GITHUB_REF"] = $"refs/tags/v{Version}";
        work.Env["GITHUB_SHA"] = Commit;
        work.Env["REMOTE_TAG"] = TagObject;
        work.Env["RELEASES"] = "[[]]";
        work.Env["CLI_MODE"] = "standalone";
        work.Env["CLI_REVISION"] = binary.Revision;
        work.Env["CLI_ACTION_REF"] = binary.Revision;
        work.Env["CLI_ARCHIVE"] = binary.Archive;
        work.Env["CLI_ARCHIVE_SHA256"] = binary.ArchiveDigest;
        work.Env["CLI_SHA256"] = binary.Digest;
        work.Env["REGISTRY"] = "";
        work.Env["REGISTRY_USER"] = "";
    }

    public void UseSource()
    {
        work.Env["CLI_MODE"] = "source";
        work.Env["CLI_ACTION_REPOSITORY"] = Repository;
        work.Env["GITHUB_WORKFLOW_SHA"] = Commit;
        work.Env["CLI_REVISION"] = Commit;
    }

    public void UsePreparation()
    {
        work.UsePreparationHost();
        Directory.CreateDirectory(Stage);
        work.Env["STAGE"] = Stage;
        work.Env["RELEASE_VERSION"] = Version;
        work.Env["RELEASE_COMMIT"] = Commit;
        work.Env["NFPM_FORMATS"] = "";
        work.Env["NFPM_CONFIG"] = "";
        work.Env["SBOM_FILES"] = "";
        work.Env["RELEASE_DIR"] = "";
    }

    public async Task<string[]> RunAsync(string? rejection = null)
    {
        bool prepare = work.Env.ContainsKey("STAGE");
        string action = Path.Combine(work.Root, "actions", prepare ? "prepare-and-seal" : "preflight-tag");
        work.Env["GITHUB_ACTION_PATH"] = action;
        await File.WriteAllTextAsync(work.Output, string.Empty);
        bool productRefusal = !prepare && rejection is ("git_tag_not_annotated" or "git_tag_signature_invalid" or "config_yaml_invalid");
        int refused = productRefusal ? 2 : 1;
        var result = await work.RunAsync("bash", [Path.Combine(action, prepare ? "prepare.sh" : "preflight.sh")],
            Checkout, expectedExit: rejection is null ? 0 : refused);
        if (rejection is not null)
        {
            await Assert.That(new FileInfo(work.Output).Length).IsEqualTo(0L);
            bool matches = (prepare, rejection, productRefusal) switch
            {
                (true, "config_yaml_invalid", _) => string.Equals(result.StandardError.TrimEnd(),
                    "Release.Build: prepare-tools exited 2; expected 0. [config_yaml_invalid]", StringComparison.Ordinal),
                (_, _, true) => result.StandardError.StartsWith($"[{rejection}] ", StringComparison.Ordinal),
                _ => result.StandardError.Contains(rejection, StringComparison.Ordinal),
            };
            await Assert.That(matches).IsTrue().Because(rejection);
            return [];
        }

        return await File.ReadAllLinesAsync(work.Output);
    }

    private async Task CreateCheckoutAsync()
    {
        await work.RunAsync("git", ["init", "-q", Checkout]);
        string archive = Path.Combine(work.Path, "source.tar");
        await work.RunAsync("git", ["archive", "--output", archive, "HEAD", "--", "src", "eng/release/policy",
            "eng/release/toolchain.lock.json", "global.json", ".gitignore", ".gitattributes", "Directory.Build.props",
            "Directory.Packages.props", "NuGet.Config", "README.md"]);
        await work.RunAsync("tar", ["-xf", archive], Checkout);
        string config = await File.ReadAllTextAsync(Path.Combine(work.Root, ConfigPath));
        int packages = config.IndexOf("  packages:", StringComparison.Ordinal);
        int contracts = config.IndexOf("contracts:", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Config, config[..packages] + "  packages: []\n" + config[contracts..]);

        using var signer = await EphemeralSshTrustFixture.CreateAsync("fixture@example.invalid");
        string trust = Directory.CreateDirectory(Path.Combine(Checkout, "eng/release/trust")).FullName;
        await signer.WriteAllowedSignersAsync(Path.Combine(trust, "allowed-signers"), "git");
        await GitAsync("config", "user.name", "Fixture");
        await GitAsync("config", "user.email", signer.Principal);
        await GitAsync("config", "gpg.format", "ssh");
        await GitAsync("config", "user.signingkey", signer.PrivateKeyPath);
        await GitAsync("add", ".");
        await GitAsync("commit", "-qm", "chore(build): initialize standalone trial");
        string baseline = await GitAsync("rev-parse", "HEAD");
        string input = Directory.CreateDirectory(Path.Combine(Checkout, "eng/release/inputs", Version)).FullName;
        await File.WriteAllTextAsync(Path.Combine(input, "release.yaml"), $"""
            schemaVersion: 1
            version: {Version}
            releaseDate: 2026-12-15
            previousPublishedTag: null
            baseCommitOid: {baseline}

            """);
        await File.WriteAllTextAsync(Path.Combine(input, "summary.md"), "Standalone preparation trial\n");
        await GitAsync("add", input);
        await GitAsync("commit", "-qm", "feat(cli): demonstrate standalone preparation");
        Commit = await GitAsync("rev-parse", "HEAD");
        await GitAsync("tag", "-s", $"v{Version}", "-m", "fixture");
        await GitAsync("tag", "v1.0.1");
        await GitAsync("tag", "-a", "v1.0.2", "-m", "unsigned");
        TagObject = await GitAsync("rev-parse", $"refs/tags/v{Version}");
    }

    private async Task<string> GitAsync(params string[] args) =>
        (await work.RunAsync("git", args, Checkout)).StandardOut.Trim();
}
