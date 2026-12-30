using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Commands;

public sealed class RuntimeProvisioningTests
{
    private const string Manifest = "eng/release/standalone-dependencies.json";
    private const string ProducerAssets = "src/Release.Cli/obj/project.assets.json";
    private static readonly string[] ExpectedRids = ["linux-arm64", "linux-x64", "osx-arm64", "win-x64"];

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [NotInParallel]
    [RunOn(TUnit.Core.Enums.OS.Linux)]
    public async Task WarmRuntimePacks_RequiresReviewedPacksWithoutLeavingCheckoutResidueAsync(bool changePackHash)
    {
        string source = RepositoryLayout.FindRoot();
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("runtime-provisioning-");
        try
        {
            string root = fixture.FullName;
            CopyRestoreInputs(source, root);
            string[] before = CheckoutRestoreState(root);
            string scratch = fixture.CreateSubdirectory("scratch").FullName;
            using var build = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(root, ProducerAssets)));
            string cache = build.RootElement.GetProperty("project").GetProperty("restore").GetProperty("packagesPath")
                .GetString() ?? throw new InvalidDataException("Missing producer cache.");
            string? changedPack = null;
            if (changePackHash)
            {
                string path = Path.Combine(root, Manifest);
                var pins = JsonNode.Parse(await File.ReadAllBytesAsync(path))!;
                var packs = pins["targets"]!["linux-x64"]!.AsObject();
                changedPack = packs.Single(pack => pack.Key.StartsWith("microsoft.netcore.app.runtime.linux-x64/", StringComparison.Ordinal)).Key;
                packs[changedPack] = Convert.ToBase64String(new byte[64]);
                await File.WriteAllTextAsync(path, pins.ToJsonString());
            }

            string host = Path.Combine(source, "eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll");
            var result = await new ProcessRunner().RunAsync(new("dotnet", [host, "warm-runtime-packs"], root,
                EnvironmentVariables: new Dictionary<string, string?> { ["TMPDIR"] = scratch, ["NUGET_PACKAGES"] = cache },
                Timeout: TimeSpan.FromMinutes(10)));

            if (!result.IsSuccess)
            {
                throw new InvalidOperationException(result.Failure.Code);
            }

            var execution = result.Value ?? throw new InvalidOperationException("Missing Build result.");
            await Assert.That(CheckoutRestoreState(root).SequenceEqual(before, StringComparer.Ordinal)).IsTrue();
            await Assert.That(Directory.GetDirectories(scratch, "release-build-*").Length).IsEqualTo(0);
            if (RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            {
                await Assert.That(execution.ExitCode).IsEqualTo(1);
                await Assert.That(execution.StandardError).Contains("The reference cross-restore host is linux-x64.");
                return;
            }

            if (changedPack is not null)
            {
                await Assert.That(execution.ExitCode).IsEqualTo(1);
                await Assert.That(execution.StandardError).Contains($"Changed archive hash: {changedPack}.");
                await Assert.That(execution.StandardOut).DoesNotContain("runtime_packs_warmed");
                return;
            }

            await Assert.That(execution.ExitCode).IsEqualTo(0);
            using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(root, Manifest)));
            var targets = manifest.RootElement.GetProperty("targets");
            await Assert.That(targets.EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal)
                .SequenceEqual(ExpectedRids, StringComparer.Ordinal)).IsTrue();
            string[] rows = await File.ReadAllLinesAsync(Path.Combine(root, "src/Release.Cli/restores.txt"));
            await Assert.That(rows.Select(row => row.Split('|')[0]).Order(StringComparer.Ordinal)
                .SequenceEqual(ExpectedRids, StringComparer.Ordinal)).IsTrue();
            HashSet<string> artifacts = new(StringComparer.Ordinal);
            foreach (string row in rows)
            {
                string[] fields = row.Split('|');
                string rid = fields[0];
                await Assert.That(fields.Length).IsEqualTo(9);
                await Assert.That(fields[1]).IsEqualTo(manifest.RootElement.GetProperty("sdk").GetString());
                await Assert.That(string.Join('|', fields[2..7])).IsEqualTo("false|true|true|true|true");
                string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fields[7]));
                await Assert.That(path.StartsWith(scratch + Path.DirectorySeparatorChar, StringComparison.Ordinal)).IsTrue();
                await Assert.That(artifacts.Add(path)).IsTrue();
                await Assert.That(fields[8]).IsEqualTo("true");
                using var assets = JsonDocument.Parse(await File.ReadAllBytesAsync(
                    Path.Combine(root, $"src/Release.Cli/{rid}.assets.json")));
                await Assert.That(assets.RootElement.GetProperty("targets").TryGetProperty($"net10.0/{rid}", out _)).IsTrue();
                string observed = assets.RootElement.GetProperty("project").GetProperty("restore")
                    .GetProperty("packagesPath").GetString() ?? throw new InvalidDataException("Missing restore cache.");
                await Assert.That(Path.TrimEndingDirectorySeparator(observed)).IsEqualTo(Path.TrimEndingDirectorySeparator(cache));
                await CheckDownloadsAsync(assets.RootElement, targets.GetProperty(rid), cache);
            }
        }
        finally
        {
            fixture.Delete(recursive: true);
        }
    }

    private static async Task CheckDownloadsAsync(JsonElement assets, JsonElement pins, string cache)
    {
        var downloads = assets.GetProperty("project").GetProperty("frameworks").GetProperty("net10.0")
            .GetProperty("downloadDependencies").EnumerateArray().ToDictionary(
                item => item.GetProperty("name").GetString() ?? throw new InvalidDataException("Missing runtime pack."),
                item => item.GetProperty("version").GetString(), StringComparer.OrdinalIgnoreCase);
        await Assert.That(downloads.Count).IsEqualTo(pins.EnumerateObject().Count());
        foreach (var pin in pins.EnumerateObject())
        {
            string[] id = pin.Name.Split('/');
            await Assert.That(downloads[id[0]]).IsEqualTo($"[{id[1]}, {id[1]}]");
            await using var archive = File.OpenRead(Path.Combine(cache, id[0], id[1], $"{id[0]}.{id[1]}.nupkg"));
            await Assert.That(Convert.ToBase64String(await SHA512.HashDataAsync(archive))).IsEqualTo(pin.Value.GetString());
        }
    }

    private static string[] CheckoutRestoreState(string root) =>
        [.. Directory.EnumerateFileSystemEntries(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin")
                || path.EndsWith(".lock.json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(path => Directory.Exists(path)
                ? path : $"{path}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}")];

    private static void CopyRestoreInputs(string source, string root)
    {
        foreach (string file in new[] { "Release.slnx", "Directory.Build.props", "Directory.Packages.props",
            "NuGet.Config", "global.json", Manifest, ProducerAssets })
        {
            Copy(file);
        }

        foreach (string project in new[] { "Release.Cli", "Release.Application", "Release.Core", "Release.Infrastructure" })
        {
            Copy($"src/{project}/{project}.csproj");
            Copy($"src/{project}/packages.lock.json");
        }

        // Observe evaluated values and real NuGet output before BuildWorkspace removes its intermediates.
        File.WriteAllText(Path.Combine(root, "src/Release.Cli/Directory.Build.targets"), """
            <Project>
              <Target Name="ObserveRuntimeRestore" AfterTargets="Restore">
                <WriteLinesToFile File="$(MSBuildProjectDirectory)/restores.txt"
                  Lines="$(RuntimeIdentifier)|$(NETCoreSdkVersion)|$(PackAsTool)|$(SelfContained)|$(PublishTrimmed)|$(PublishSingleFile)|$(ILLinkTreatWarningsAsErrors)|$(ArtifactsPath)|$(RestoreDisableParallel)" />
                <Copy SourceFiles="$(ProjectAssetsFile)" DestinationFiles="$(MSBuildProjectDirectory)/$(RuntimeIdentifier).assets.json" />
              </Target>
            </Project>
            """);

        void Copy(string file)
        {
            string destination = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? throw new InvalidDataException("Missing fixture directory."));
            File.Copy(Path.Combine(source, file), destination);
        }
    }
}
