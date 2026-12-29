using System.Text.Json;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

public sealed partial class PreflightTests
{
    [Test]
    public async Task Preparation_SealsGeneratedDebAndBindsSyftPredicateToSigningSubject()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UsePreparation();
        const string version = PreflightFixture.Version;
        const string package = $"fixture-desktop_{version}_all.deb";
        const string predicate = package + ".cdx.json";
        string config = await File.ReadAllTextAsync(fixture.Config);
        await File.WriteAllTextAsync(fixture.Config, config.Replace("  packages: []", """
              packages:
                - id: desktop-linux-deb
                  surface: desktop
                  rid: linux-x64
                  format: deb
                  sbom: cyclonedx-json
                  filePattern: fixture-desktop_*.deb
            """, StringComparison.Ordinal));
        string recipe = Path.Combine(fixture.Checkout, "nfpm.yaml");
        await File.WriteAllTextAsync(recipe, $"""
            name: fixture-desktop
            version: "{version}"
            arch: all
            platform: linux
            description: Offline fixture
            maintainer: Fixture <fixture@example.invalid>
            deb:
              compression: gzip
            contents:
              - src: README.md
                dst: /usr/share/doc/fixture-desktop/README.md
            """);
        work.Env["NFPM_CONFIG"] = recipe;
        work.Env["NFPM_FORMATS"] = "deb";
        work.Env["SBOM_FILES"] = package;
        work.Env["SYFT_JAVASCRIPT_SEARCH_REMOTE_LICENSES"] = "false";
        work.Env["GH_TOKEN"] = null;
        UsePreparationPath(work);
        // Fail before ensure-tools can attempt a download on a cold cache.
        await work.RunAsync(Binary.Executable, ["verify-tools", "--tools", "git-cliff,oasdiff,nfpm,syft"], fixture.Checkout);

        string[] output = await fixture.RunAsync();

        var results = output.Select(line => line.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        await Assert.That(results["subjects"]).IsEqualTo($"[\"files\",\"{package}\"]");
        string seal = results["directory"];
        string deb = Path.Combine(seal, package);
        string sbom = Path.Combine(seal, predicate);
        string digest = PreflightBinary.Hash(deb);
        string sbomDigest = PreflightBinary.Hash(sbom);
        await Assert.That(digest).IsEqualTo(PreflightBinary.Hash(Path.Combine(fixture.Stage, package)));
        await Assert.That(sbomDigest).IsEqualTo(PreflightBinary.Hash(Path.Combine(fixture.Stage, predicate)));

        using var catalog = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(seal, "release-packages.v1.json")));
        var claim = catalog.RootElement.GetProperty("packages").EnumerateArray().Single();
        await Assert.That(claim.GetProperty("fileName").GetString()).IsEqualTo(package);
        await Assert.That(claim.GetProperty("sha256").GetString()).IsEqualTo(digest);
        await Assert.That(claim.GetProperty("sbomFileName").GetString()).IsEqualTo(predicate);
        await Assert.That(claim.GetProperty("sbomSha256").GetString()).IsEqualTo(sbomDigest);

        using var report = JsonDocument.Parse(await File.ReadAllBytesAsync(sbom));
        await Assert.That(report.RootElement.GetProperty("bomFormat").GetString()).IsEqualTo("CycloneDX");
        var metadata = report.RootElement.GetProperty("metadata");
        var scanner = metadata.GetProperty("tools").GetProperty("components").EnumerateArray().Single();
        await Assert.That(scanner.GetProperty("name").GetString()).IsEqualTo("syft");
        var owner = metadata.GetProperty("component");
        await Assert.That(owner.GetProperty("type").GetString()).IsEqualTo("file");
        await Assert.That(owner.GetProperty("name").GetString()).IsEqualTo(package);
        await Assert.That(owner.GetProperty("version").GetString()).IsEqualTo("sha256:" + digest);
        var component = report.RootElement.GetProperty("components").EnumerateArray()
            .Single(item => item.GetProperty("type").GetString() != "file");
        await Assert.That(component.GetProperty("purl").GetString()).IsEqualTo($"pkg:deb/fixture-desktop@{version}?arch=all");

        await work.RunAsync(Binary.Executable, ["verify-checksums", "--directory", seal,
            "--version", version, "--tag", $"v{version}", "--commit", fixture.Commit], fixture.Checkout);
    }
}
