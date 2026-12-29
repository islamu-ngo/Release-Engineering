using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed class ToolchainStoreTests
{
    [Test]
    [Arguments("missing", 1, null)]
    [Arguments("valid", 0, null)]
    [Arguments("corrupt", 0, "toolchain_sha256_mismatch")]
    [Arguments("directory", 0, "toolchain_io_error")]
    [Arguments("link", 0, "path_symlink_rejected")]
    [Arguments("blocked", 0, "toolchain_io_error")]
    [Arguments("linked-parent", 0, "path_symlink_rejected")]
    public async Task EnsureOnlyDownloadsAfterAGenuineMiss(string state, int requests, string? failure)
    {
        using Actions.ActionWorkspace work = new();
        byte[] binary = "verified"u8.ToArray();
        byte[] archive = CreateValidTarGz("probe", binary);
        string pin = WriteSyntheticLockfile(work.Path, "probe", "1.0.0", "linux-x64", "probe", binary, archive, "probe.tgz");
        string cache = Path.Combine(work.Path, "cache");
        string directory = Path.Combine(cache, "probe", "1.0.0", "linux-x64");
        string path = Path.Combine(directory, "probe");
        string target = Path.Combine(work.Path, "original");
        await File.WriteAllBytesAsync(target, binary);
        switch (state)
        {
            case "valid" or "corrupt":
                Directory.CreateDirectory(directory);
                await File.WriteAllTextAsync(path, state == "valid" ? "verified" : "evidence");
                break;
            case "link":
                Directory.CreateDirectory(directory);
                File.CreateSymbolicLink(path, target);
                break;
            case "linked-parent":
                Directory.CreateSymbolicLink(cache, Directory.CreateDirectory(target + "-dir").FullName);
                break;
            case "directory":
                Directory.CreateDirectory(path);
                break;
            case "blocked":
                await File.WriteAllTextAsync(cache, "occupied");
                break;
        }

        using StubHttpMessageHandler handler = new(archive);
        ToolchainStore store = new();
        var entry = LoadPin(pin, "probe", "linux-x64");
        var result = await new ToolchainDownloader(store, handler).EnsureToolAsync(entry, cache);
        await Assert.That(handler.Requests).IsEqualTo(requests);
        await Assert.That(result.DiagnosticCode).IsEqualTo(failure);
        await Assert.That(result.TryGetValue(out _)).IsEqualTo(failure is null);
        await Assert.That(store.VerifyTool(entry, cache).DiagnosticCode).IsEqualTo(failure);
        if (state == "corrupt")
        {
            await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo("evidence");
        }
        else if (state == "link")
        {
            await Assert.That(new FileInfo(path).LinkTarget).IsEqualTo(target);
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ConcurrentInstallerKeepsAndChecksTheFirstWriter(bool matching)
    {
        using Actions.ActionWorkspace work = new();
        byte[] binary = "verified"u8.ToArray();
        byte[] archive = CreateValidTarGz("probe", binary);
        string pin = WriteSyntheticLockfile(work.Path, "probe", "1.0.0", "linux-x64", "probe", binary, archive, "probe.tgz");
        string cache = Path.Combine(work.Path, "cache");
        string directory = Path.Combine(cache, "probe", "1.0.0", "linux-x64");
        string path = Path.Combine(directory, "probe");
        TaskCompletionSource arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource watchdog = new(TimeSpan.FromSeconds(10));
        using StubHttpMessageHandler handler = new(archive)
        {
            BeforeResponse = token =>
            {
                arrived.SetResult();
                return resume.Task.WaitAsync(token);
            },
        };
        var pending = new ToolchainDownloader(new ToolchainStore(), handler)
            .EnsureToolAsync(LoadPin(pin, "probe", "linux-x64"), cache, watchdog.Token);
        await arrived.Task.WaitAsync(watchdog.Token);
        Directory.CreateDirectory(directory);
        string winner = matching ? "verified" : "evidence";
        await File.WriteAllTextAsync(path, winner);
        File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch.AddDays(10000));
        var written = File.GetLastWriteTimeUtc(path);
        resume.SetResult();
        var result = await pending;
        await Assert.That(handler.Requests).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(winner);
        await Assert.That(File.GetLastWriteTimeUtc(path)).IsEqualTo(written);
        await Assert.That(result.IsSuccess).IsEqualTo(matching);
        await Assert.That(result.DiagnosticCode).IsEqualTo(matching ? null : "toolchain_sha256_mismatch");
        await Assert.That(Directory.GetDirectories(cache, ".staging-*")).IsEmpty();
    }

    [Test]
    [Arguments(false, "toolchain_download_timed_out")]
    [Arguments(true, "toolchain_download_failed")]
    public async Task EnsureTool_InterruptedBodyLeavesNoCacheEntry(bool disconnect, string diagnostic)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("download-");
        try
        {
            string cache = Path.Combine(root.FullName, "cache");
            string path = WriteSyntheticLockfile(root.FullName, "demo-tool", "1.0.0", "linux-x64",
                "demo-tool", [1], [2], "demo.tar.gz");
            using CancellationTokenSource watchdog = new(TimeSpan.FromSeconds(5));
            await using ControlledBody body = new(disconnect);
            using StubHttpMessageHandler handler = new(() => new StreamContent(body));
            ToolchainDownloader downloader = new(new ToolchainStore(), handler, downloadTimeout: TimeSpan.FromMilliseconds(500));

            var result = await downloader.EnsureToolAsync(LoadPin(path, "demo-tool", "linux-x64"), cache, watchdog.Token);
            await Assert.That(body.ReadStarted).IsTrue();
            await Assert.That(result.DiagnosticCode).IsEqualTo(diagnostic);
            await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.NotConfigured);
            await Assert.That(Directory.GetFileSystemEntries(cache).Length).IsEqualTo(0);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    [Arguments(true, "toolchain_archive_sha256_mismatch")]
    [Arguments(false, "toolchain_sha256_mismatch")]
    public async Task EnsureTool_RejectsEachIndependentDigestBeforePromotion(bool wrongArchive, string diagnostic)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("digest-");
        try
        {
            string cache = Path.Combine(root.FullName, "cache");
            byte[] binary = "candidate"u8.ToArray();
            byte[] archive = CreateValidTarGz("demo-tool", binary);
            string path = WriteSyntheticLockfile(root.FullName, "demo-tool", "1.0.0", "linux-x64",
                "demo-tool", wrongArchive ? binary : [1], wrongArchive ? [2] : archive, "demo.tar.gz");
            using StubHttpMessageHandler handler = new(archive);
            ToolchainDownloader downloader = new(new ToolchainStore(), handler);
            var result = await downloader.EnsureToolAsync(LoadPin(path, "demo-tool", "linux-x64"), cache);
            await Assert.That(result.DiagnosticCode).IsEqualTo(diagnostic);
            await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
            await Assert.That(Directory.GetFileSystemEntries(cache).Length).IsEqualTo(0);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class ControlledBody(bool disconnect) : MemoryStream
    {
        public bool ReadStarted { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted = true;
            if (disconnect)
            {
                throw new IOException("Stream interrupted after response headers.");
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    [Test]
    public async Task EmbeddedLock_MatchesRepositoryBytesAndUsesWindowsPlatformName()
    {
        ProcessRunner runner = new();
        var root = await runner.RunAsync(new ProcessExecutionRequest(
            FileName: "git", Arguments: ["rev-parse", "--show-toplevel"], WorkingDirectory: AppContext.BaseDirectory));
        await Assert.That(root.IsSuccess).IsTrue();
        await Assert.That(root.Value!.ExitCode).IsEqualTo(0);
        byte[] expected = await File.ReadAllBytesAsync(
            Path.Combine(root.Value.StandardOut.Trim(), "eng", "release", "toolchain.lock.json"));
        using Stream embedded = typeof(ToolchainStore).Assembly.GetManifestResourceStream("Release.Cli.Resources.toolchain.lock.json")
            ?? throw new InvalidDataException("Missing embedded lock.");
        using MemoryStream actual = new();
        await embedded.CopyToAsync(actual);
        await Assert.That(actual.ToArray().SequenceEqual(expected)).IsTrue();

        using JsonDocument document = JsonDocument.Parse(expected);
        await Assert.That(document.RootElement.GetProperty("schemaVersion").GetInt32()).IsEqualTo(2);
        var windows = ToolchainLockLoader.LoadEmbedded("windows-x64").Value!.Resolve("git-cliff");
        await Assert.That(windows.IsSuccess).IsTrue();
        await Assert.That(windows.Value!.ExecutableName).IsEqualTo("git-cliff.exe");
        var publishingRid = ToolchainLockLoader.LoadEmbedded("win-x64").Value!.Resolve("git-cliff");
        await Assert.That(publishingRid.DiagnosticCode).IsEqualTo("toolchain_platform_unsupported");
    }

    [Test]
    public async Task EmbeddedLock_WhenLoaded_ContainsAllFourPinnedToolsAcrossFourPlatformsAsync()
    {
        string[] expectedTools = ["git-cliff", "oasdiff", "nfpm", "syft"];
        string[] expectedPlatforms = ["linux-x64", "linux-arm64", "osx-arm64", "windows-x64"];

        foreach (string platform in expectedPlatforms)
        {
            var loaded = ToolchainLockLoader.LoadEmbedded(platform);
            await Assert.That(loaded.IsSuccess).IsTrue();
            await Assert.That(loaded.Value!.Count).IsEqualTo(expectedTools.Length);
            foreach (string tool in expectedTools)
            {
                var entry = loaded.Value.Resolve(tool);
                await Assert.That(entry.IsSuccess).IsTrue();
                await Assert.That(entry.Value!.ToolName).IsEqualTo(tool);
                await Assert.That(entry.Value.Platform).IsEqualTo(platform);
            }
        }
    }

    [Test]
    public async Task VerifyTool_WhenBinaryIsTamperedByOneByte_RejectsPreSpawnAsync()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            byte[] validBytes = "verified tool bytes"u8.ToArray();
            byte[] tamperedBytes = [.. validBytes];
            tamperedBytes[^1] = (byte)'!';

            string lockPath = WriteSyntheticLockfile(tempRoot, "demo-tool", "1.0.0", "linux-x64", "demo-tool", validBytes, validBytes, "demo.tar.gz");
            string cacheDir = Path.Combine(tempRoot, "cache");
            string exeDir = Path.Combine(cacheDir, "demo-tool", "1.0.0", "linux-x64");
            Directory.CreateDirectory(exeDir);
            string exePath = Path.Combine(exeDir, "demo-tool");
            await File.WriteAllBytesAsync(exePath, tamperedBytes);

            ToolchainStore store = new();
            var result = store.VerifyTool(LoadPin(lockPath, "demo-tool", "linux-x64"), cacheDir);

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
            await Assert.That(result.DiagnosticCode).IsEqualTo("toolchain_sha256_mismatch");
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task VerifyTool_WhenPlatformMissingOrBinaryMissing_FailsClosedOfflineAsync()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            byte[] validBytes = Encoding.UTF8.GetBytes("binary-payload");
            string lockPath = WriteSyntheticLockfile(tempRoot, "demo-tool", "1.0.0", "linux-x64", "demo-tool", validBytes, validBytes, "demo.tar.gz");
            string cacheDir = Path.Combine(tempRoot, "empty-cache");

            ToolchainStore store = new();
            var missingBin = store.VerifyTool(LoadPin(lockPath, "demo-tool", "linux-x64"), cacheDir);
            var missingPlat = ToolchainLockLoader.LoadFromFile(lockPath, "freebsd-x64").Value!.Resolve("demo-tool");

            await Assert.That(missingBin.IsSuccess).IsFalse();
            await Assert.That(missingBin.Failure.Kind).IsEqualTo(FailureKind.NotConfigured);
            await Assert.That(missingBin.DiagnosticCode).IsEqualTo("toolchain_binary_missing");

            await Assert.That(missingPlat.IsSuccess).IsFalse();
            await Assert.That(missingPlat.Failure.Kind).IsEqualTo(FailureKind.Rejected);
            await Assert.That(missingPlat.DiagnosticCode).IsEqualTo("toolchain_platform_unsupported");
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task EnsureToolAsync_WhenZipContainsZipSlipEntry_RejectsExtractionAsync()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            byte[] exeBytes = Encoding.UTF8.GetBytes("synthetic-exe");
            byte[] zipBytes = CreateZipArchive(("../escaped.txt", Encoding.UTF8.GetBytes("pwned")), ("demo-tool.exe", exeBytes));

            string lockPath = WriteSyntheticLockfile(tempRoot, "demo-tool", "1.0.0", "windows-x64", "demo-tool.exe", exeBytes, zipBytes, "demo.zip");
            string cacheDir = Path.Combine(tempRoot, "cache");

            using StubHttpMessageHandler handler = new(zipBytes);
            ToolchainStore store = new();
            ToolchainDownloader downloader = new(store, handler);

            var result = await downloader.EnsureToolAsync(LoadPin(lockPath, "demo-tool", "windows-x64"), cacheDir);

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.DiagnosticCode).IsEqualTo("toolchain_archive_unsafe_entry");
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task EnsureToolAsync_WhenTarGzContainsSymlinkEntry_RejectsExtractionAsync()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            byte[] exeBytes = Encoding.UTF8.GetBytes("synthetic-exe");
            byte[] tarGzBytes = CreateTarGzWithSymlink("demo-tool", exeBytes);

            string lockPath = WriteSyntheticLockfile(tempRoot, "demo-tool", "1.0.0", "linux-x64", "demo-tool", exeBytes, tarGzBytes, "demo.tar.gz");
            string cacheDir = Path.Combine(tempRoot, "cache");

            using StubHttpMessageHandler handler = new(tarGzBytes);
            ToolchainStore store = new();
            ToolchainDownloader downloader = new(store, handler);

            var result = await downloader.EnsureToolAsync(LoadPin(lockPath, "demo-tool", "linux-x64"), cacheDir);

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.DiagnosticCode).IsEqualTo("toolchain_archive_unsafe_entry");
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task EnsureToolAsync_WhenValidTarGzServed_VerifiesExtractsAndPassesOfflineVerifyAsync()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            byte[] exeBytes = "verified archive member"u8.ToArray();
            byte[] tarGzBytes = CreateValidTarGz("nested/demo-tool", exeBytes);

            string lockPath = WriteSyntheticLockfile(tempRoot, "demo-tool", "1.0.0", "linux-x64", "demo-tool", exeBytes, tarGzBytes, "demo.tar.gz");
            string cacheDir = Path.Combine(tempRoot, "cache");

            using StubHttpMessageHandler handler = new(tarGzBytes);
            ToolchainStore store = new();
            ToolchainDownloader downloader = new(store, handler);

            var entry = LoadPin(lockPath, "demo-tool", "linux-x64");
            var downloaded = await downloader.EnsureToolAsync(entry, cacheDir);
            await Assert.That(downloaded.IsSuccess).IsTrue();

            var verified = store.VerifyTool(entry, cacheDir);
            await Assert.That(verified.IsSuccess).IsTrue();
            await Assert.That(verified.Value!.ExecutablePath).IsEqualTo(downloaded.Value!.ExecutablePath);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task ProcessRunner_WhenStdoutExceedsByteCeiling_KillsProcessTreeAndFailsClosedAsync()
    {
        ProcessRunner runner = new();
        OperationResult<ProcessExecutionResult> result = await runner.RunAsync(new ProcessExecutionRequest(
            FileName: "dotnet",
            Arguments: [Path.Combine(AppContext.BaseDirectory, "../../../../TestChild/bin/Release/net10.0/TestChild.dll"), "stdout"],
            Timeout: TimeSpan.FromSeconds(10),
            MaximumStandardOutputBytes: 256));

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo("process_output_limit_exceeded");
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"islamu-toolchain-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static ResolvedToolLockEntry LoadPin(string path, string tool, string platform) =>
        ToolchainLockLoader.LoadFromFile(path, platform).Value!.Resolve(tool).Value!;

    private static string WriteSyntheticLockfile(
        string rootDir,
        string tool,
        string version,
        string platform,
        string executable,
        byte[] exeBytes,
        byte[] archiveBytes,
        string archiveName)
    {
        ToolchainLockDocument doc = new(
            SchemaVersion: 2,
            Tools:
            [
                new ToolchainToolEntry(
                    Tool: tool,
                    Version: version,
                    Platforms:
                    [
                        new ToolchainPlatformEntry(
                            Platform: platform,
                            Executable: executable,
                            ExecutableSha256: Sha256Digest.Compute(exeBytes).Value,
                            Archive: archiveName,
                            ArchiveSha256: Sha256Digest.Compute(archiveBytes).Value,
                            Source: $"https://example.invalid/{archiveName}"),
                    ]),
            ]);

        string lockPath = Path.Combine(rootDir, "toolchain.lock.json");
        string json = JsonSerializer.Serialize(doc, ReleaseJsonContext.Default.ToolchainLockDocument);
        File.WriteAllText(lockPath, json);
        return lockPath;
    }

    private static byte[] CreateZipArchive(params (string Name, byte[] Data)[] entries)
    {
        using MemoryStream memory = new();
        using (ZipArchive archive = new(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] data) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name);
                using Stream entryStream = entry.Open();
                entryStream.Write(data, 0, data.Length);
            }
        }

        return memory.ToArray();
    }

    private static byte[] CreateValidTarGz(string entryPath, byte[] data)
    {
        using MemoryStream memory = new();
        using (GZipStream gzip = new(memory, CompressionMode.Compress, leaveOpen: true))
        using (TarWriter writer = new(gzip, TarEntryFormat.Pax, leaveOpen: false))
        {
            PaxTarEntry entry = new(TarEntryType.RegularFile, entryPath)
            {
                DataStream = new MemoryStream(data),
            };
            writer.WriteEntry(entry);
        }

        return memory.ToArray();
    }

    private static byte[] CreateTarGzWithSymlink(string exeName, byte[] data)
    {
        using MemoryStream memory = new();
        using (GZipStream gzip = new(memory, CompressionMode.Compress, leaveOpen: true))
        using (TarWriter writer = new(gzip, TarEntryFormat.Pax, leaveOpen: false))
        {
            PaxTarEntry link = new(TarEntryType.SymbolicLink, "evil-link")
            {
                LinkName = "/etc/passwd",
            };
            writer.WriteEntry(link);

            PaxTarEntry entry = new(TarEntryType.RegularFile, exeName)
            {
                DataStream = new MemoryStream(data),
            };
            writer.WriteEntry(entry);
        }

        return memory.ToArray();
    }
}
