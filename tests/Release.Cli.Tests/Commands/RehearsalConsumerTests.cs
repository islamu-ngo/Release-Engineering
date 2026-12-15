using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Commands;

public sealed class RehearsalConsumerTests
{
    [Test]
    public async Task ConsumerSmoke_WithConflictingParentAndStaleCache_RequiresExactCandidate()
    {
        DirectoryInfo parent = Directory.CreateTempSubdirectory("consumer-test-");
        try
        {
            ProcessRunner runner = new();
            string root = (await RunAsync(new("git", ["rev-parse", "--show-toplevel"], AppContext.BaseDirectory))).StandardOut.Trim();
            string feed = Path.Combine(parent.FullName, "local feed");
            await RunAsync(new("dotnet", ["pack", "src/Release.Cli/Release.Cli.csproj", "--no-build",
                "--configuration", "Release", "-m:1", "-nr:false", "--output", feed], root));
            string package = Directory.GetFiles(feed, "*.nupkg").Single();
            string version = Path.GetFileNameWithoutExtension(package)["ISLAMU.Release.".Length..];
            string digest = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(package)));
            using JsonDocument pin = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "global.json")));
            string? sdk = pin.RootElement.GetProperty("sdk").GetProperty("version").GetString();
            await File.WriteAllTextAsync(Path.Combine(parent.FullName, "global.json"),
                """{"sdk":{"version":"99.0.100","rollForward":"disable"}}""");
            string cache = Path.Combine(parent.FullName, "developer");
            string stale = Directory.CreateDirectory(Path.Combine(cache, "islamu.release", version)).FullName;
            string decoy = Path.Combine(stale, $"islamu.release.{version}.nupkg");
            File.Copy(package, decoy);
            await File.AppendAllTextAsync(decoy, "different build");
            string scratch = Directory.CreateDirectory(Path.Combine(parent.FullName, "scratch")).FullName;
            string temporaryRoot = OperatingSystem.IsWindows()
                ? scratch
                : Directory.CreateSymbolicLink(Path.Combine(parent.FullName, "temporary alias"), scratch).FullName;
            ProcessExecutionRequest smoke = new(
                FileName: "dotnet",
                Arguments: ["eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll", "consumer-smoke", package],
                WorkingDirectory: root,
                EnvironmentVariables: new Dictionary<string, string?>
                {
                    ["TMPDIR"] = temporaryRoot,
                    ["TEMP"] = temporaryRoot,
                    ["TMP"] = temporaryRoot,
                    ["NUGET_PACKAGES"] = cache,
                });

            ProcessExecutionResult positive = await RunAsync(smoke);
            await Assert.That(positive.StandardOut).Contains("resources_ok embedded_lock=verified default_template=rendered usage_exit=64");
            await Assert.That(positive.StandardOut).Contains($"consumer_ok sdk={sdk} id=ISLAMU.Release version={version} sha256={digest} tool={version}");
            File.Delete(package);
            ProcessExecutionResult rejected = await RunAsync(smoke, expectedExit: 1);
            await Assert.That(rejected.StandardOut).DoesNotContain("consumer_ok");
            await using (ZipArchive malformed = await ZipFile.OpenAsync(package, ZipArchiveMode.Create))
            {
                await using Stream spec = await malformed.CreateEntry("ISLAMU.Release.nuspec").OpenAsync();
                await spec.WriteAsync("<package>"u8.ToArray());
            }

            var invalid = await RunAsync(smoke, expectedExit: 1);
            await Assert.That(invalid.StandardError).Contains("Invalid candidate package specification");
            await Assert.That(Directory.GetDirectories(scratch, "release-build-*").Length).IsEqualTo(0);
            await Assert.That(File.Exists(decoy)).IsTrue();

            async Task<ProcessExecutionResult> RunAsync(ProcessExecutionRequest request, int expectedExit = 0)
            {
                var result = await runner.RunAsync(request);
                if (!result.IsSuccess || result.Value!.ExitCode != expectedExit)
                {
                    throw new InvalidOperationException($"{request.FileName}: {result.Message} {result.Value?.StandardError}");
                }

                return result.Value;
            }
        }
        finally
        {
            parent.Delete(recursive: true);
        }
    }
}
