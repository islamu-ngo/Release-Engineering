using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Core.Values;
using Release.Cli.Toolchain.Models;

namespace Release.Cli.Toolchain;

internal sealed class ToolchainStore : IToolchainStore
{
    private const int StreamBufferBytes = 80 * 1024;

    public string ResolveDefaultCacheDirectory()
    {
        string? home = Environment.GetEnvironmentVariable("HOME");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return Path.Combine(home, ".cache", "islamu-release", "tools");
    }

    public string ResolveCurrentPlatform()
    {
        Architecture arch = RuntimeInformation.ProcessArchitecture;
        if (OperatingSystem.IsLinux())
        {
            return arch switch
            {
                Architecture.X64 => "linux-x64",
                Architecture.Arm64 => "linux-arm64",
                _ => $"linux-{arch.ToString().ToLowerInvariant()}",
            };
        }

        if (OperatingSystem.IsMacOS())
        {
            return arch switch
            {
                Architecture.Arm64 => "osx-arm64",
                Architecture.X64 => "osx-x64",
                _ => $"osx-{arch.ToString().ToLowerInvariant()}",
            };
        }

        if (OperatingSystem.IsWindows())
        {
            return arch switch
            {
                Architecture.X64 => "windows-x64",
                Architecture.Arm64 => "windows-arm64",
                _ => $"windows-{arch.ToString().ToLowerInvariant()}",
            };
        }

        return $"unknown-{arch.ToString().ToLowerInvariant()}";
    }

    public OperationResult<ToolchainBinaryInfo> VerifyTool(
        string toolName,
        string? cacheDirectory = null,
        string? platform = null,
        string? overrideLockPath = null)
    {
        OperationResult<ResolvedToolLockEntry> lockEntryResult = ResolveLockEntry(toolName, platform, overrideLockPath);
        if (!lockEntryResult.IsSuccess)
        {
            return OperationResult.Fail<ToolchainBinaryInfo>(
                lockEntryResult.DiagnosticCode!,
                lockEntryResult.Message!,
                lockEntryResult.Failure.Kind);
        }

        ResolvedToolLockEntry entry = lockEntryResult.Value!;
        string rootCache = Path.GetFullPath(string.IsNullOrWhiteSpace(cacheDirectory) ? ResolveDefaultCacheDirectory() : cacheDirectory);
        string toolExePath = ResolveExecutablePath(rootCache, entry);

        if (Directory.Exists(rootCache))
        {
            OperationResult symlinkCheck = PathSafety.EnsureNoSymlinkOrReparsePointInChain(toolExePath, rootCache);
            if (!symlinkCheck.IsSuccess)
            {
                return OperationResult.Fail<ToolchainBinaryInfo>(symlinkCheck.DiagnosticCode!, symlinkCheck.Message!);
            }
        }

        if (!File.Exists(toolExePath))
        {
            return OperationResult.Fail<ToolchainBinaryInfo>(
                "toolchain_binary_missing",
                $"Pinned tool '{entry.ToolName}' ({entry.Version}, {entry.Platform}) is not cached at '{toolExePath}'. Run 'islamu-release ensure-tools --tools {entry.ToolName}' to provision it.",
                FailureKind.NotConfigured);
        }

        OperationResult<Sha256Digest> actualHash = ComputeFileSha256(toolExePath);
        if (!actualHash.IsSuccess)
        {
            return OperationResult.Fail<ToolchainBinaryInfo>(actualHash.DiagnosticCode!, actualHash.Message!);
        }

        if (!actualHash.Value.FixedTimeEquals(entry.ExecutableSha256))
        {
            return OperationResult.Fail<ToolchainBinaryInfo>(
                "toolchain_sha256_mismatch",
                $"SHA-256 verification failed for '{entry.ToolName}' at '{toolExePath}': expected '{entry.ExecutableSha256.Value}', got '{actualHash.Value.Value}'.");
        }

        return OperationResult.Ok<ToolchainBinaryInfo>(new ToolchainBinaryInfo(
            entry.ToolName,
            entry.Version,
            entry.Platform,
            toolExePath,
            actualHash.Value));
    }

    internal OperationResult<ResolvedToolLockEntry> ResolveLockEntry(
        string toolName,
        string? platform,
        string? overrideLockPath)
    {
        OperationResult<ToolchainLockDocument> lockResult = string.IsNullOrWhiteSpace(overrideLockPath)
            ? ToolchainLockLoader.LoadEmbedded()
            : ToolchainLockLoader.LoadFromFile(overrideLockPath);

        if (!lockResult.IsSuccess)
        {
            return OperationResult.Fail<ResolvedToolLockEntry>(
                lockResult.DiagnosticCode!,
                lockResult.Message!,
                lockResult.Failure.Kind);
        }

        string effectivePlatform = string.IsNullOrWhiteSpace(platform) ? ResolveCurrentPlatform() : platform;
        return ToolchainLockLoader.ResolveEntry(lockResult.Value!, toolName, effectivePlatform);
    }

    internal static string ResolveExecutablePath(string cacheDirectory, ResolvedToolLockEntry entry) =>
        Path.Combine(cacheDirectory, entry.ToolName, entry.Version, entry.Platform, entry.ExecutableName);

    internal static OperationResult<Sha256Digest> ComputeFileSha256(string path)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferBytes, FileOptions.SequentialScan);
            using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int bytesRead;
            while ((bytesRead = stream.Read(buffer, 0, StreamBufferBytes)) > 0)
            {
                hasher.AppendData(buffer, 0, bytesRead);
            }

            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            hasher.GetHashAndReset(hash);
            return OperationResult.Ok<Sha256Digest>(Sha256Digest.FromHashBytes(hash));
        }
        catch (IOException ex)
        {
            return OperationResult.Fail<Sha256Digest>("toolchain_io_error", $"Failed reading '{path}': {ex.Message}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
