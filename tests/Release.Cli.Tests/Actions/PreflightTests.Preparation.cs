using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

public sealed partial class PreflightTests
{
    [Test]
    public async Task Preparation_RequiresTrustedCliBeforeValidatingEvent()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UsePreparation();
        work.Env["GITHUB_REF"] = "refs/tags/v0.1.1";
        work.Env["CLI_ARCHIVE_SHA256"] = "";
        await fixture.RunAsync(PinError);
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.Stage).Any()).IsFalse();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Preparation_RejectsWrongEventBeforeBuildingOrProbingTheCli(bool source)
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UsePreparation();
        work.Env["GITHUB_REF"] = "refs/tags/v0.1.1";
        if (source)
        {
            fixture.UseSource();
            // No SDK is on PATH: a premature build would obscure the event failure.
            UsePreparationPath(work);
        }
        else
        {
            // This independently pinned binary would fail the identity probe if started.
            work.Env["CLI_REVISION"] = work.Env["CLI_ACTION_REF"] = Other;
        }

        await fixture.RunAsync("Event tag differs");
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.Stage).Any()).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(fixture.Checkout, "src/Release.Cli/obj"))).IsFalse();
    }

    [Test]
    [Arguments("GITHUB_REF", "refs/tags/v0.1.1", "Event tag differs")]
    [Arguments("GITHUB_SHA", Other, "Checkout or event differs")]
    [Arguments("RELEASE_COMMIT", Other, "Checkout or event differs")]
    [Arguments("NFPM_FORMATS", "deb", "Provide both nFPM")]
    [Arguments("SBOM_FILES", "absent.zip", "Missing SBOM subject")]
    public async Task Preparation_RejectsInvalidInputsBeforeStaging(string variable, string value, string diagnostic)
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UsePreparation();
        work.Env[variable] = value;
        await fixture.RunAsync(diagnostic);
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.Stage).Any()).IsFalse();
    }

    [Test]
    public async Task Preparation_RejectsInvalidConfigWithoutEmittingOutputs()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UsePreparation();
        await File.WriteAllTextAsync(fixture.Config, "invalid: [\n");
        await fixture.RunAsync("config_yaml_invalid");
    }

    [Test]
    public async Task Preparation_SealsTheSameFilesAndBytesAsTheDirectCli()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UsePreparation();
        const string version = PreflightFixture.Version;
        string direct = Directory.CreateDirectory(Path.Combine(work.Path, "direct")).FullName;
        string catalog = Path.Combine(direct, "release-packages.v1.json");
        string prepared = Path.Combine(work.Path, "prepared");
        string expected = Path.Combine(work.Path, "expected");
        string[] identity = ["--version", version, "--commit", fixture.Commit];
        await work.RunAsync(Binary.Executable,
            ["build-package-manifest", "--directory", direct, .. identity, "--output", catalog], fixture.Checkout);
        await work.RunAsync(Binary.Executable,
            ["prepare", "--version", version, "--package-manifest", catalog, "--output-dir", prepared], fixture.Checkout);
        await work.RunAsync(Binary.Executable, ["seal-artifacts", "--directory", direct, "--prepared-dir", prepared,
            .. identity, "--tag", $"v{version}", "--output-dir", expected], fixture.Checkout);

        await ProvisionStandaloneHostAsync(work);
        UsePreparationPath(work);
        string[] output = await fixture.RunAsync();
        await Assert.That(output).Contains("subjects=[\"files\"]");
        const string prefix = "directory=";
        string actual = output.Single(line => line.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..];
        await Assert.That(Inventory(actual)).IsEqualTo(Inventory(expected));
    }

    private static async Task ProvisionStandaloneHostAsync(ActionWorkspace work)
    {
        string publish = Path.Combine(work.Path, "trusted-publish");
        await work.RunAsync("dotnet", ["publish", "eng/automation/Release.Build/Release.Build.csproj", "-c", "Release",
            "-r", new ToolchainStore().ResolveCurrentPlatform(), "--self-contained", "true", "-p:PublishSingleFile=true",
            "-m:1", "-nr:false", "--artifacts-path", Path.Combine(work.Path, "trusted-artifacts"),
            "-p:NuGetLockFilePath=" + Path.Combine(work.Path, "trusted.lock.json"), "--output", publish]);
        string cache = Path.Combine(work.Path, "trusted tools");
        string bin = Directory.CreateDirectory(Path.Combine(cache, "islamu")).FullName;
        File.Copy(Path.Combine(publish, "Release.Build"), Path.Combine(bin, "release-build"));
        work.Env["RUNNER_TOOL_CACHE"] = cache;
        work.Env["DOTNET_ROOT"] = Path.Combine(work.Path, "no-runtime");
    }

    private static void UsePreparationPath(ActionWorkspace work)
    {
        // Restrict only the real Action invocation, not publication or the direct CLI oracle.
        string bin = Directory.CreateDirectory(Path.Combine(work.Path, "prepare-bin")).FullName;
        foreach (string tool in new[] { "bash", "git", "ssh-keygen" })
        {
            File.CreateSymbolicLink(Path.Combine(bin, tool), Path.Combine("/usr/bin", tool));
        }

        work.Env["PATH"] = bin;
    }

    private static string Inventory(string root) =>
        string.Join('\n', Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path =>
            {
                string name = Path.GetRelativePath(root, path);
                return Directory.Exists(path) ? $"{name}/" : $"{name} {PreflightBinary.Hash(path)}";
            }));
}
