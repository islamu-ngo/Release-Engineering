using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Commands;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class TransferDrillTests
{
    private const string Version = "0.1.0";
    private const string Files = "files";
    private const string Linux = "linux-x64";

    [Test]
    [Arguments("files-first")]
    [Arguments("files-last")]
    public async Task OriginalTransfers_ResumeOnlyAfterInterruptionInTheSameRun(string order)
    {
        using ActionWorkspace work = new();
        await InitializeAsync(work, order);
        string original = work.Env["PRODUCER_PROOF"]!;
        var reordered = JsonNode.Parse(original)!;
        reordered["Legs"] = new JsonArray("files", "linux-x64", "linux-arm64", "osx-arm64", "linux-x64");
        work.Env["PRODUCER_PROOF"] = reordered.ToJsonString();
        await RunAsync(work, "leg", "incomplete original producer proof");
        await Assert.That(Directory.Exists(work.Env["BUNDLE_DIRECTORY"]!)).IsFalse();
        work.Env["PRODUCER_PROOF"] = original;
        await RunAsync(work, "leg");
        await RunAsync(work, "record");
        string record = (await File.ReadAllTextAsync(work.Output)).TrimEnd();
        await Assert.That(record).StartsWith("record=");
        work.Env["ORIGINAL_RECORD"] = record["record=".Length..];
        await RunAsync(work, "resume", "Intentional interruption");
        work.Env["GITHUB_RUN_ATTEMPT"] = "2";
        await RunAsync(work, "leg", "cannot replace");
        await RunAsync(work, "record", "cannot replace");
        await RunAsync(work, "pack", "cannot replace");

        foreach (var (key, value, reason) in new[]
        {
            ("GITHUB_RUN_ID", "802", "stale"),
            ("GITHUB_WORKFLOW_SHA", new string('0', 40), "approved producer"),
            ("SEAL_ID", "901", "does not bind"),
            ("BOUND_SEAL", "901", "does not bind"),
            ("SEAL_DIGEST", new string('c', 64), "does not bind"),
            ("BUNDLE_ID", "902", "outputs changed"),
            ("BUNDLE_DIGEST", new string('d', 64), "outputs changed"),
            ("ORIGINAL_RECORD", await File.ReadAllTextAsync(Path.Combine(work.Env["BUNDLE_DIRECTORY"]!, "witness.json")), "outputs changed"),
            ("ORIGINAL_RECORD", "", "Missing ORIGINAL_RECORD"),
        })
        {
            string? before = work.Env[key];
            work.Env[key] = value;
            await RunAsync(work, "resume", reason);
            work.Env[key] = before;
        }

        var resumed = await RunAsync(work, "resume");
        await Assert.That(resumed.StandardOut).Contains($"drill_resumed run=801 attempt=2 order={order}");
        await File.AppendAllTextAsync(Path.Combine(work.Env["SEAL_DIRECTORY"]!, "SHA256SUMS"), "altered");
        await RunAsync(work, "resume", "checksum list differs");
        await File.WriteAllTextAsync(Path.Combine(work.Env["BUNDLE_DIRECTORY"]!, "witness.json"), "{}");
        await RunAsync(work, "resume", "does not bind");
    }

    [Test]
    public async Task SubstitutedExecutable_NeverStarts()
    {
        using ActionWorkspace work = new();
        var substitute = await PreflightBinary.PublishAsync(work);
        string trace = Path.Combine(work.Path, "launch");
        work.Env["DOTNET_HOST_TRACE"] = "1";
        work.Env["DOTNET_HOST_TRACEFILE"] = trace;
        var control = await work.RunAsync(substitute.Executable, ["--version"], work.Path);
        await Assert.That(control.StandardOut.Trim()).EndsWith("+" + substitute.Revision);
        await Assert.That(await File.ReadAllTextAsync(trace)).Contains("islamu-release");
        foreach (var (mutation, refusal) in new[]
        {
            ("archive", "archive digest mismatch"),
            ("member", "member digest mismatch"),
            ("mode", "execute permission"),
            ("extra", "additional TAR member"),
        })
        {
            File.Delete(trace);
            string archive = Path.Combine(work.Path, $"islamu-release-cli-{Version}-{Linux}.tar.gz");
            string[] entries = mutation == "extra" ? ["islamu-release", "islamu-release"] : ["islamu-release"];
            await work.RunAsync("tar", [mutation == "mode" ? "--mode=0644" : "--mode=0755", "-czf", archive, .. entries],
                Path.GetDirectoryName(substitute.Executable));
            await InitializeAsync(work, "files-first", mutation == "archive" ? new string('f', 64) : PreflightBinary.Hash(archive));
            File.Move(archive, Path.Combine(work.Env["SEAL_DIRECTORY"]!, Path.GetFileName(archive)), overwrite: true);
            work.Env["DRILL_LEG"] = Linux;
            await RunAsync(work, "leg", refusal);
            await Assert.That(await File.ReadAllTextAsync(trace)).DoesNotContain("islamu-release");
            await Assert.That(Directory.Exists(work.Env["BUNDLE_DIRECTORY"]!)).IsFalse();
        }
    }

    [Test]
    [Arguments("name", "regular Windows executable")]
    [Arguments("extra", "regular Windows executable")]
    [Arguments("link", "regular Windows executable")]
    [Arguments("digest", "member digest mismatch")]
    public async Task WindowsMember_IsValidatedBeforeNativeLaunch(string change, string refusal)
    {
        using ActionWorkspace work = new();
        string path = Path.Combine(work.Path, $"islamu-release-cli-{Version}-win-x64.zip");
        await using (var zip = await ZipFile.OpenAsync(path, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry(change == "name" ? "other.exe" : "islamu-release.exe");
            if (change == "link")
            {
                entry.ExternalAttributes = 0xA000 << 16;
            }

            await using (var stream = await entry.OpenAsync())
            {
                await stream.WriteAsync("substitute"u8.ToArray());
            }

            if (change == "extra")
            {
                zip.CreateEntry("other.exe");
            }
        }

        await InitializeAsync(work, "files-last", PreflightBinary.Hash(path));
        File.Move(path, Path.Combine(work.Env["SEAL_DIRECTORY"]!, Path.GetFileName(path)));
        work.Env["DRILL_LEG"] = "win-x64";
        await RunAsync(work, "leg", refusal);
    }

    private static async Task InitializeAsync(ActionWorkspace work, string order, string? archiveHash = null)
    {
        string revision = (await work.RunAsync("git", ["rev-parse", "HEAD"])).StandardOut.Trim();
        string seal = Directory.CreateDirectory(Path.Combine(work.Path, "seal")).FullName;
        string member = Path.Combine(seal, "test.txt");
        await File.WriteAllTextAsync(member, "A");
        string sums = Path.Combine(seal, "SHA256SUMS");
        await File.WriteAllTextAsync(sums, "559aead08264d5795d3909718cdd05abd49572e84fe55590eef31a88a08fdffd  test.txt\n");
        work.Env["GITHUB_RUN_ID"] = "801";
        work.Env["GITHUB_RUN_ATTEMPT"] = "1";
        work.Env["GITHUB_REPOSITORY"] = "islamu-ngo/fixture";
        work.Env["GITHUB_WORKFLOW_SHA"] = work.Env["GITHUB_SHA"] = work.Env["APPROVED_REVISION"] = revision;
        work.Env["DRILL_VERSION"] = Version;
        work.Env["DRILL_ORDER"] = order;
        work.Env["DRILL_LEG"] = Files;
        work.Env["SEAL_ID"] = work.Env["BOUND_SEAL"] = "501";
        work.Env["BUNDLE_ID"] = "502";
        work.Env["SEAL_DIGEST"] = new string('a', 64);
        work.Env["BUNDLE_DIGEST"] = new string('b', 64);
        work.Env["SEAL_DIRECTORY"] = seal;
        work.Env["BUNDLE_DIRECTORY"] = Path.Combine(work.Path, "bundle");
        work.Env["PRODUCER_PROOF"] = JsonSerializer.Serialize(new
        {
            Producer = new { Repository = "islamu-ngo/fixture", Revision = revision, Run = "801", Attempt = "1", Version, Order = order },
            Legs = order == "files-first"
                ? new[] { Files, Linux, "linux-arm64", "osx-arm64", "win-x64" }
                : new[] { Linux, "linux-arm64", "osx-arm64", "win-x64", Files },
            Checksums = PreflightBinary.Hash(sums),
            Archives = new[] { Linux, "linux-arm64", "osx-arm64", "win-x64" }.Select(rid =>
                new { Rid = rid, ArchiveDigest = archiveHash ?? new string('e', 64), MemberDigest = new string('1', 64) }),
        });
    }

    private static async Task<ProcessExecutionResult> RunAsync(ActionWorkspace work, string step, string? refusal = null)
    {
        var result = await work.RunAsync("dotnet", [work.BuildHost, "drill-" + step], expectedExit: refusal is null ? 0 : 1);
        if (refusal is not null)
        {
            await Assert.That(result.StandardError).Contains(refusal);
        }

        return result;
    }
}
