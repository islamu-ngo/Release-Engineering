using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

public sealed partial class PreflightTests
{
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

        string[] output = await fixture.RunAsync();
        await Assert.That(output).Contains("subjects=[\"files\"]");
        const string prefix = "directory=";
        string actual = output.Single(line => line.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..];
        await Assert.That(Inventory(actual)).IsEqualTo(Inventory(expected));
    }

    private static string Inventory(string root) =>
        string.Join('\n', Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path =>
            {
                string name = Path.GetRelativePath(root, path);
                return Directory.Exists(path) ? $"{name}/" : $"{name} {PreflightBinary.Hash(path)}";
            }));
}
