using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Conformance;

namespace Release.Cli.Tests.Commands;

public sealed class RehearsalConsumerTests
{
    [Test]
    [Arguments("01.2.3", "Candidate package identity")]
    [Arguments("1.2.3-a..b", "Candidate package identity")]
    [Arguments("1.2.3+build.7", "Candidate package identity")]
    [Arguments("0.1.0-alpha.0", "independent producer approval")]
    public async Task ConsumerSmoke_ChecksPackageVersionBeforeApproval(string version, string refusal)
    {
        using ActionWorkspace work = new();
        string package = Path.Combine(work.Path, $"ISLAMU.Release.{version}.nupkg");
        await using (var archive = await ZipFile.OpenAsync(package, ZipArchiveMode.Create))
        {
            await using var spec = await archive.CreateEntry("ISLAMU.Release.nuspec").OpenAsync();
            await spec.WriteAsync(Encoding.UTF8.GetBytes($"""
                <package><metadata><id>ISLAMU.Release</id><version>{version}</version>
                <repository commit="{new string('a', 40)}"/></metadata></package>
                """));
        }

        work.Env["ISLAMU_TOOL_APPROVAL"] = "different-producer";
        var result = await work.RunAsync("dotnet", [work.BuildHost, "consumer-smoke", package], expectedExit: 1);
        await Assert.That(result.StandardError).Contains(refusal);
        await Assert.That(result.StandardOut).DoesNotContain("consumer_restore");
        await Assert.That(result.StandardOut).DoesNotContain("consumer_launch");
    }

    [Test]
    [RunOn(TUnit.Core.Enums.OS.Linux)]
    public async Task Package_InvalidVersionStopsBeforeTagLookupOrStaging()
    {
        using ActionWorkspace work = new();
        string trace = Path.Combine(work.Path, "git-trace");
        string stage = Path.Combine(work.Path, "stage");
        work.Env["GIT_TRACE2_EVENT"] = trace;
        await work.RunAsync("git", ["rev-parse", "HEAD"]);
        await Assert.That(await File.ReadAllTextAsync(trace)).Contains("rev-parse");
        File.Delete(trace);
        work.Env["STAGE"] = stage;
        work.Env["RELEASE_VERSION"] = "01.2.3";
        work.Env["GITHUB_REF"] = "refs/tags/v01.2.3";
        work.Env["TAG_OBJECT"] = new string('0', 40);

        var result = await work.RunAsync("dotnet", [work.BuildHost, "package"], expectedExit: 1);
        await Assert.That(File.Exists(trace)).IsFalse();
        await Assert.That(Directory.Exists(stage)).IsFalse();
        await Assert.That(result.StandardError).Contains("version");
    }

    [Test]
    [Arguments("1.2.3-a..b", 0, "approved producer")]
    [Arguments("1.2.3-rc.1\n", 0, "approved producer")]
    [Arguments("1.2.3-", 122, "Missing PRODUCER_PROOF")]
    [Arguments("1.2.3-", 123, "approved producer")]
    [Arguments("1.2.3-", 4096, "approved producer")]
    [Arguments("1.2.3-rc.1", 0, "Missing PRODUCER_PROOF")]
    public async Task DrillLeg_ChecksVersionBeforeProofHandling(string prefix, int padding, string refusal)
    {
        using ActionWorkspace work = new();
        string revision = (await work.RunAsync("git", ["rev-parse", "HEAD"])).StandardOut.Trim();
        work.Env["GITHUB_WORKFLOW_SHA"] = work.Env["GITHUB_SHA"] = work.Env["APPROVED_REVISION"] = revision;
        work.Env["GITHUB_RUN_ATTEMPT"] = "1";
        work.Env["GITHUB_RUN_ID"] = "801";
        work.Env["GITHUB_REPOSITORY"] = "islamu-ngo/fixture";
        work.Env["DRILL_ORDER"] = "files-first";
        work.Env["DRILL_VERSION"] = prefix + new string('a', padding);
        work.Env["PRODUCER_PROOF"] = null;

        var result = await work.RunAsync("dotnet", [work.BuildHost, "drill-leg"], expectedExit: 1);
        await Assert.That(result.StandardError).Contains(refusal);
        await Assert.That(File.Exists(work.Output)).IsFalse();
    }

    [Test]
    [NotInParallel]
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
            byte[] original = await File.ReadAllBytesAsync(package);
            string digest = Convert.ToHexStringLower(SHA256.HashData(original));
            string revision = (await RunAsync(new("git", ["rev-parse", "HEAD"], root))).StandardOut.Trim();
            using JsonDocument pin = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "global.json")));
            string? sdk = pin.RootElement.GetProperty("sdk").GetProperty("version").GetString();
            await File.WriteAllTextAsync(Path.Combine(parent.FullName, "global.json"),
                """{"sdk":{"version":"99.0.100","rollForward":"disable"}}""");
            string cache = Path.Combine(parent.FullName, "developer");
            string stale = Directory.CreateDirectory(Path.Combine(cache, "islamu.release", version)).FullName;
            string decoy = Path.Combine(stale, $"islamu.release.{version}.nupkg");
            File.Copy(package, decoy);
            await using (ZipArchive different = await ZipFile.OpenAsync(decoy, ZipArchiveMode.Update))
            {
                ZipArchiveEntry readme = different.GetEntry("README.md")!;
                readme.LastWriteTime = readme.LastWriteTime.Year == 2001
                    ? new DateTimeOffset(2002, 1, 1, 0, 0, 0, TimeSpan.Zero)
                    : new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);
            }

            string staleDigest = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(decoy)));
            await Assert.That(staleDigest).IsNotEqualTo(digest);
            await Assert.That(new FileInfo(decoy).Length).IsEqualTo((long)original.Length);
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
                    ["ISLAMU_TOOL_APPROVAL"] = null,
                });

            ProcessExecutionResult positive = await RunAsync(smoke);
            await Assert.That(positive.StandardOut).Contains("resources_ok embedded_lock=verified default_template=rendered usage_exit=64");
            await Assert.That(positive.StandardOut.TrimEnd().Split('\n')[^1]).IsEqualTo(
                $"consumer_ok sdk={sdk} id=ISLAMU.Release version={version} sha256={digest} tool={version}+{revision}");
            await Assert.That(positive.StandardOut).Contains("consumer_restore");
            await Assert.That(positive.StandardOut).Contains("consumer_launch");
            await RejectBeforeRestoreAsync(ToolInstall.Approval(version == "0.1.0" ? "0.1.1" : "0.1.0", revision, original));
            await RejectBeforeRestoreAsync(ToolInstall.Approval(version, new string('0', 40), original));
            File.Copy(decoy, package, overwrite: true);
            await File.WriteAllTextAsync(package + ".sha256", $"{staleDigest}  {Path.GetFileName(package)}\n");
            await RejectBeforeRestoreAsync(ToolInstall.Approval(version, revision, original));
            File.Delete(package);
            ProcessExecutionResult rejected = await RunAsync(smoke, expectedExit: 1);
            await Assert.That(rejected.StandardOut).DoesNotContain("consumer_restore");
            await Assert.That(rejected.StandardOut).DoesNotContain("consumer_launch");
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
            await Assert.That(Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(decoy)))).IsEqualTo(staleDigest);

            async Task RejectBeforeRestoreAsync(string approval)
            {
                var environment = new Dictionary<string, string?>(smoke.EnvironmentVariables!)
                {
                    ["ISLAMU_TOOL_APPROVAL"] = approval,
                };
                var refusal = await RunAsync(smoke with { EnvironmentVariables = environment }, expectedExit: 1);
                await Assert.That(refusal.StandardError).Contains("independent producer approval");
                await Assert.That(refusal.StandardOut).DoesNotContain("consumer_restore");
                await Assert.That(refusal.StandardOut).DoesNotContain("consumer_launch");
            }

            async Task<ProcessExecutionResult> RunAsync(ProcessExecutionRequest request, int expectedExit = 0)
            {
                var result = await runner.RunAsync(request);
                if (!result.IsSuccess || result.Value!.ExitCode != expectedExit)
                {
                    throw new InvalidOperationException(result.IsSuccess
                        ? $"Consumer exited {result.Value!.ExitCode}; expected {expectedExit}."
                        : $"Consumer process failed: {result.Failure.Code}.");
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
