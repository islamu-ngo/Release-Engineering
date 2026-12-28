using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;

namespace Release.Cli.Tests.Conformance;

internal sealed class FixtureRepository(ActionWorkspace work, string shape)
{
    public const string First = "0.1.0";
    public const string Next = "0.1.1";
    public const string Archive = "docs/internal/releases";
    public const string Public = "docs/public/changelog";
    public string Shape => shape;
    public string Namespace => $"islamu.{shape.ToLowerInvariant()}.release-checksums";
    public string Data => Path.Combine(work.Root, "tests/fixtures", shape);
    public string Root => Path.Combine(work.Path, "repository");
    public string Cli => Path.Combine(work.Root, "src/Release.Cli/bin/Release/net10.0/Release.Cli");
    public string Base { get; private set; } = "";
    public string Head { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string Output => Path.Combine(work.Path, Version);
    public string Stage => Path.Combine(Output, "stage");
    public string Export => Path.Combine(Output, "export");
    public string[] Identity => ["--version", Version, "--commit", Head, "--tag", $"v{Version}"];

    public async Task InitializeAsync(EphemeralSshTrustFixture signer)
    {
        foreach (string key in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_CONFIG_COUNT",
            "NFPM_CONFIG", "NFPM_FORMATS", "SBOM_FILES", "RELEASE_DIR", "DRY_RUN" })
        {
            work.Env[key] = null;
        }

        work.Env["GIT_AUTHOR_DATE"] = work.Env["GIT_COMMITTER_DATE"] = "2026-12-19T10:00:00Z";
        Directory.CreateDirectory(Root);
        await GitAsync("init", "--initial-branch=main");
        await GitAsync("config", "user.name", "Fixture");
        await GitAsync("config", "user.email", signer.Principal);
        await GitAsync("config", "gpg.format", "ssh");
        string release = Path.Combine(Root, "eng/release");
        Directory.CreateDirectory(Path.Combine(release, "trust"));
        File.Copy(Path.Combine(work.Root, ".gitattributes"), Path.Combine(Root, ".gitattributes"));
        File.Copy(Path.Combine(work.Root, ".gitignore"), Path.Combine(Root, ".gitignore"));
        CopyTree(Path.Combine(work.Root, "eng/release/policy"), Path.Combine(release, "policy"));
        File.Copy(Path.Combine(work.Root, "eng/release/toolchain.lock.json"), Path.Combine(release, "toolchain.lock.json"));
        File.Copy(Path.Combine(Data, "release.config.yaml"), Path.Combine(release, "release.config.yaml"));
        File.Copy(await signer.WriteAllowedSignersAsync("allowed", $"git,{Namespace}"), Path.Combine(release, "trust/allowed-signers"));
        Directory.CreateDirectory(Path.Combine(Root, Public));
        await File.WriteAllTextAsync(Path.Combine(Root, Public, "README.md"),
            "<!-- BEGIN GENERATED RELEASES -->\nNo verified releases published yet.\n<!-- END GENERATED RELEASES -->\n");
        if (Directory.Exists(Path.Combine(Data, "baseline")))
        {
            CopyTree(Path.Combine(Data, "baseline"), Root);
        }

        await CommitAsync("chore(release): seed offline inputs");
        await work.RunAsync(Cli, ["verify-tools", "--tools", "git-cliff,oasdiff"], Root);
    }

    public async Task TagAsync(string version, string message, EphemeralSshTrustFixture signer)
    {
        Version = version;
        bool first = version == First;
        Base = await GitAsync("rev-parse", first ? "HEAD" : "v0.1.0^{commit}");
        string input = Path.Combine(Root, "eng/release/inputs", version);
        Directory.CreateDirectory(input);
        File.Copy(Path.Combine(Data, "inputs", version, "summary.md"), Path.Combine(input, "summary.md"));
        string spec = await File.ReadAllTextAsync(Path.Combine(Data, "..", first ? "initial.yaml" : "subsequent.yaml"));
        await File.WriteAllTextAsync(Path.Combine(input, "release.yaml"), spec.Replace("{base}", Base, StringComparison.Ordinal));
        if (!first && Directory.Exists(Path.Combine(Data, "changes")))
        {
            CopyTree(Path.Combine(Data, "changes"), Root);
        }

        work.Env["GIT_AUTHOR_DATE"] = work.Env["GIT_COMMITTER_DATE"] = first ? "2026-12-20T10:00:00Z" : "2026-12-21T10:00:00Z";
        await CommitAsync(message);
        Head = await GitAsync("rev-parse", "HEAD");
        await GitAsync("-c", $"user.signingkey={signer.PrivateKeyPath}", "tag", "-s", $"v{version}", "-m", $"Fixture {version}");
        await work.RunAsync(Cli, ["verify-release-tag", "--tag", $"v{version}", "--event-sha", Head, "--signer", signer.Principal], Root);
        Directory.CreateDirectory(Output);
    }

    public async Task<string> GitAsync(params string[] args) =>
        (await work.RunAsync("git", args, Root)).StandardOut.Trim();

    public async Task CommitAsync(string message)
    {
        await GitAsync("add", ".");
        await GitAsync("commit", "-m", message);
    }

    public static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
        }
    }

    public static string Inventory(string directory) =>
        string.Join('\n', Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path => $"{PreflightBinary.Hash(path)}  {Path.GetRelativePath(directory, path)}"));
}
