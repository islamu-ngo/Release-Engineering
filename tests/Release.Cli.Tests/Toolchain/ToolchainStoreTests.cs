using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Primitives;
using Release.Cli.Serialization;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using Release.Cli.Toolchain.Models;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Toolchain;

public sealed class ToolchainStoreTests
{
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

            var result = await downloader.EnsureToolAsync("demo-tool", cache, "linux-x64", path, watchdog.Token);
            await Assert.That(body.ReadStarted).IsTrue();
            await Assert.That(result.DiagnosticCode).IsEqualTo(diagnostic);
            await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.NotConfigured);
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
            var result = await downloader.EnsureToolAsync("demo-tool", cache, "linux-x64", path);
            await Assert.That(result.DiagnosticCode).IsEqualTo(diagnostic);
            await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.Rejected);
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

        ToolchainStore store = new();
        var windows = store.ResolveLockEntry("git-cliff", platform: "windows-x64", overrideLockPath: null);
        await Assert.That(windows.IsSuccess).IsTrue();
        await Assert.That(windows.Value!.ExecutableName).IsEqualTo("git-cliff.exe");
        var publishingRid = store.ResolveLockEntry("git-cliff", platform: "win-x64", overrideLockPath: null);
        await Assert.That(publishingRid.DiagnosticCode).IsEqualTo("toolchain_platform_unsupported");
    }

    [Test]
    public async Task EmbeddedLock_WhenLoaded_ContainsAllFourPinnedToolsAcrossFourPlatformsAsync()
    {
        OperationResult<ToolchainLockDocument> loaded = ToolchainLockLoader.LoadEmbedded();

        await Assert.That(loaded.IsSuccess).IsTrue();
        ToolchainLockDocument doc = loaded.Value!;
        await Assert.That(doc.SchemaVersion).IsEqualTo(2);

        string[] expectedTools = ["git-cliff", "oasdiff", "nfpm", "syft"];
        string[] expectedPlatforms = ["linux-x64", "linux-arm64", "osx-arm64", "windows-x64"];

        foreach (string tool in expectedTools)
        {
            foreach (string platform in expectedPlatforms)
            {
                OperationResult<ResolvedToolLockEntry> entry = ToolchainLockLoader.ResolveEntry(doc, tool, platform);
                await Assert.That(entry.IsSuccess).IsTrue();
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
            OperationResult<ToolchainBinaryInfo> result = store.VerifyTool("demo-tool", cacheDir, "linux-x64", lockPath);

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.Rejected);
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
            OperationResult<ToolchainBinaryInfo> missingBin = store.VerifyTool("demo-tool", cacheDir, "linux-x64", lockPath);
            OperationResult<ToolchainBinaryInfo> missingPlat = store.VerifyTool("demo-tool", cacheDir, "freebsd-x64", lockPath);

            await Assert.That(missingBin.IsSuccess).IsFalse();
            await Assert.That(missingBin.ExitCode).IsEqualTo((int)ExitCodeCategory.NotConfigured);
            await Assert.That(missingBin.DiagnosticCode).IsEqualTo("toolchain_binary_missing");

            await Assert.That(missingPlat.IsSuccess).IsFalse();
            await Assert.That(missingPlat.ExitCode).IsEqualTo((int)ExitCodeCategory.Rejected);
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

            OperationResult<ToolchainBinaryInfo> result = await downloader.EnsureToolAsync("demo-tool", cacheDir, "windows-x64", lockPath);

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

            OperationResult<ToolchainBinaryInfo> result = await downloader.EnsureToolAsync("demo-tool", cacheDir, "linux-x64", lockPath);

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

            OperationResult<ToolchainBinaryInfo> downloaded = await downloader.EnsureToolAsync("demo-tool", cacheDir, "linux-x64", lockPath);
            await Assert.That(downloaded.IsSuccess).IsTrue();

            OperationResult<ToolchainBinaryInfo> verified = store.VerifyTool("demo-tool", cacheDir, "linux-x64", lockPath);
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
