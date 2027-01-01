using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Release.Build.Operations;

internal sealed record TransferredArchive(string Rid, string ArchiveDigest, string MemberDigest)
{
    private const int Limit = 100 * 1024 * 1024;

    public async Task ExerciseAsync(string root, string scratch, string file, string identity)
    {
        await using var input = File.OpenRead(file);
        byte[] archive = await ReadBoundedAsync(input, input.Length);
        RequireDigest(archive, ArchiveDigest, "archive");
        using MemoryStream payload = new(archive, writable: false);
        bool windows = Rid == "win-x64";
        byte[] member = windows ? await ReadZipAsync(payload) : await ReadTarAsync(payload);
        RequireDigest(member, MemberDigest, "member");
        RuntimeClosure.RequireHost(Rid);

        string binary = Path.Combine(scratch, windows ? "islamu-release.exe" : "islamu-release");
        await using (FileStream destination = new(binary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await destination.WriteAsync(member);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(binary, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        BuildProcess process = new(scratch, new Dictionary<string, string?>());
        if (await process.RunAsync("transfer-version", binary, ["--version"]) != identity)
        {
            throw new InvalidDataException("Transferred executable identity mismatch.");
        }

        await process.RunAsync("transfer-tools", binary, ["ensure-tools", "--tools", "git-cliff,oasdiff"]);
        string consumer = Directory.CreateDirectory(Path.Combine(scratch, "consumer")).FullName;
        await ConsumerSmoke.RunBinaryAsync(root, consumer, binary);
        Console.WriteLine($"transferred_ok rid={Rid} identity={identity} archive={ArchiveDigest} member={MemberDigest} bytes={archive.Length}");
    }

    private static async Task<byte[]> ReadZipAsync(Stream payload)
    {
        await using ZipArchive zip = new(payload, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries is not [{ FullName: "islamu-release.exe" } entry]
            || (entry.ExternalAttributes >> 16 & 0xf000) is not (0 or 0x8000))
        {
            throw new InvalidDataException("Expected one regular Windows executable.");
        }

        await using Stream member = await entry.OpenAsync();
        return await ReadBoundedAsync(member, entry.Length);
    }

    private static async Task<byte[]> ReadTarAsync(Stream payload)
    {
        await using GZipStream gzip = new(payload, CompressionMode.Decompress, leaveOpen: true);
        await using TarReader tar = new(gzip, leaveOpen: true);
        if (await tar.GetNextEntryAsync() is not
            { Name: "islamu-release", EntryType: TarEntryType.RegularFile, DataStream: { } member } entry
            || !entry.Mode.HasFlag(UnixFileMode.UserExecute))
        {
            throw new InvalidDataException("Expected one regular executable with owner execute permission.");
        }

        var bytes = await ReadBoundedAsync(member, entry.Length);
        return await tar.GetNextEntryAsync() is null ? bytes : throw new InvalidDataException("Unexpected additional TAR member.");
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, long length)
    {
        if (length is <= 0 or > Limit)
        {
            throw new InvalidDataException("Transfer exceeds the archive member budget.");
        }

        byte[] bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes);
        return await stream.ReadAsync(new byte[1]) == 0 ? bytes : throw new InvalidDataException("Transfer grew during capture.");
    }

    private static void RequireDigest(byte[] bytes, string expected, string subject)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != expected)
        {
            throw new InvalidDataException($"Transferred {subject} digest mismatch before launch.");
        }
    }
}
