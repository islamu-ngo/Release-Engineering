using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Commands;

public sealed class ToolReceiptTests
{
    private static string Document(string path, string digest) =>
        $$"""{"schemaVersion":1,"command":"ensure-tools","tools":[{"name":"syft","path":"{{path}}","executableSha256":"{{digest}}"}]}""" + "\n";

    [Test]
    [Arguments("extra")]
    [Arguments("unknown")]
    [Arguments("duplicate")]
    [Arguments("wrong-command")]
    [Arguments("wrong-name")]
    [Arguments("control")]
    [Arguments("missing")]
    [Arguments("relative")]
    [Arguments("bom")]
    [Arguments("no-lf")]
    public async Task ReaderRejectsInvalidReceiptBeforeReturningAnyTool(string fault)
    {
        using ActionWorkspace work = new();
        const string path = "/private folder/tool=1";
        string receipt = Document(path, new string('a', 64));
        string malformed = fault switch
        {
            "extra" => receipt + receipt,
            "unknown" => receipt.Insert(1, "\"private\":1,"),
            "duplicate" => receipt.Insert(1, "\"schema\\u0056ersion\":1,"),
            "wrong-command" => receipt.Replace("ensure-tools", "verify-tools", StringComparison.Ordinal),
            "wrong-name" => receipt.Replace("syft", "nfpm", StringComparison.Ordinal),
            "control" => receipt.Replace(path, "/private\\nfile", StringComparison.Ordinal),
            "missing" => receipt[..receipt.IndexOf('[', StringComparison.Ordinal)] + "[] }\n",
            "relative" => receipt.Replace(path, "private", StringComparison.Ordinal),
            "bom" => "\uFEFF" + receipt,
            "no-lf" => receipt.TrimEnd(),
            _ => throw new ArgumentOutOfRangeException(nameof(fault)),
        };
        var error = await Assert.That(() => { _ = ReadTool(work, malformed); }).Throws<TargetInvocationException>();
        await Assert.That(error?.InnerException?.Message).IsEqualTo("Invalid ensure-tools receipt.");
    }

    [Test]
    [RunOn(TUnit.Core.Enums.OS.Linux)]
    public async Task VerifiedToolIsRecheckedForEveryLaunch()
    {
        using ActionWorkspace work = new();
        string path = Path.Combine(work.Path, "tool with spaces=1");
        File.Copy("/usr/bin/true", path);
        string hash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path)));
        object tool = ReadTool(work, Document(path, hash));
        var type = tool.GetType().Assembly.GetType("Release.Build.BuildProcess", throwOnError: true)!;
        var process = Activator.CreateInstance(type, work.Path, work.Env);
        Task InvokeAsync() => (Task)tool.GetType().GetMethod("RunAsync")!.Invoke(tool, [process, "scan", Array.Empty<string>()])!;
        await InvokeAsync();
        File.Copy("/usr/bin/false", path, overwrite: true);
        var error = await Assert.That(InvokeAsync).Throws<InvalidDataException>();
        await Assert.That(error?.Message).IsEqualTo("Tool executable digest mismatch.");
    }

    [Test]
    public async Task ReorderedReceiptRejectsBeforeReturningTheFirstTool()
    {
        using ActionWorkspace work = new();
        string digest = new('a', 64);
        string syft = Document("/private/tool", digest);
        string entry = syft[(syft.IndexOf('[', StringComparison.Ordinal) + 1)..syft.IndexOf(']', StringComparison.Ordinal)];
        string both = syft.Replace(entry, entry + "," + entry.Replace("syft", "nfpm", StringComparison.Ordinal), StringComparison.Ordinal);
        var host = AssemblyLoadContext.Default.LoadFromAssemblyPath(work.BuildHost);
        var reader = host.GetType("Release.Build.Operations.CliResult", throwOnError: true)!;
        var read = reader.GetMethod("ReadTools")!;
        var error = await Assert.That(() => { read.Invoke(null, [both, new[] { "nfpm", "syft" }]); }).Throws<TargetInvocationException>();
        await Assert.That(error?.InnerException?.Message).IsEqualTo("Invalid ensure-tools receipt.");
    }

    private static object ReadTool(ActionWorkspace work, string receipt)
    {
        var host = AssemblyLoadContext.Default.LoadFromAssemblyPath(work.BuildHost);
        var reader = host.GetType("Release.Build.Operations.CliResult", throwOnError: true)!;
        var tools = (IReadOnlyList<object>)reader.GetMethod("ReadTools")!.Invoke(null, [receipt, new[] { "syft" }])!;
        return tools.Single();
    }
}
