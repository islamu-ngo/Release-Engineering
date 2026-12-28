using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Architecture;

namespace Release.Cli.Tests.Conformance;

internal static class ToolInstall
{
    internal static async Task VerifyAsync(string package, string version, string revision, PackageCensus.Expectations expected)
    {
        using ActionWorkspace work = new();
        byte[] original = await File.ReadAllBytesAsync(package);
        using (MemoryStream data = new(original, writable: false))
        await using (ZipArchive archive = new(data, ZipArchiveMode.Read))
        {
            PackageCensus.Verify(archive, version, expected);
            await using var readme = await archive.GetEntry("README.md")!.OpenAsync();
            using StreamReader text = new(readme);
            var source = await work.RunAsync("git", ["show", $"{revision}:README.md"]);
            await Assert.That(await text.ReadToEndAsync()).IsEqualTo(source.StandardOut);
        }

        string digest = Convert.ToHexStringLower(SHA256.HashData(original));
        work.Env["ISLAMU_TOOL_APPROVAL"] = Approval(version, revision, original);
        string copy = Path.Combine(work.Path, Path.GetFileName(package));
        await using (FileStream destination = new(copy, FileMode.CreateNew, FileAccess.Write))
        {
            await destination.WriteAsync(original);
        }

        using var pin = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(work.Root, "global.json")));
        string? sdk = pin.RootElement.GetProperty("sdk").GetProperty("version").GetString();
        var result = await work.RunAsync("dotnet", [work.BuildHost, "consumer-smoke", copy]);
        await Assert.That(result.StandardOut).Contains("resources_ok embedded_lock=verified default_template=rendered usage_exit=64");
        await Assert.That(result.StandardOut.TrimEnd().Split('\n')[^1]).IsEqualTo(
            $"consumer_ok sdk={sdk} id=ISLAMU.Release version={version} sha256={digest} tool={version}+{revision}");
        await Assert.That((await File.ReadAllBytesAsync(package)).SequenceEqual(original)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(copy)).SequenceEqual(original)).IsTrue();
    }

    internal static string Approval(string version, string revision, byte[] original) =>
        string.Create(CultureInfo.InvariantCulture,
            $"ISLAMU.Release:{version}:{revision}:{original.Length}:{Convert.ToHexStringLower(SHA256.HashData(original))}");
}
