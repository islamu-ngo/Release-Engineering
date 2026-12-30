using System.Diagnostics;
using System.IO.Pipes;

switch (Environment.GetEnvironmentVariable("RELEASE_TEST_TOOL"))
{
    case "curl":
        return await GitHubTransport.RunAsync(args);
    case "gh":
        return TagTransport.Run(args);
    case "ledger":
        int index = Array.IndexOf(args, "--repo");
        if (index < 0 || index + 1 >= args.Length)
        {
            return 64;
        }

        string root = args[index + 1];
        if (args.Contains("verify-checksums"))
        {
            await File.WriteAllTextAsync(Path.Combine(root, "signature-requested"), "");
            return 0;
        }

        if (!args.Contains("sync-public-changelog") || !args.Contains("--check"))
        {
            return 64;
        }

        string format = args.Contains("--json") ? "json" : "human";
        await Console.Out.WriteAsync(await File.ReadAllTextAsync(Path.Combine(root, format)));
        await Console.Out.FlushAsync();
        string replacement = Path.Combine(root, "replacement");
        if (File.Exists(replacement))
        {
            File.Move(replacement, Path.Combine(root, "manifest.json"), overwrite: true);
        }

        await File.WriteAllTextAsync(Path.Combine(root, "delivered"), format);
        return 0;
}

if (args is ["both"])
{
    await Task.WhenAll(Console.Out.WriteAsync(new string('x', 256 * 1024)),
        Console.Error.WriteAsync(new string('y', 256 * 1024)));
    return 0;
}

if (args is ["overflow", var stream])
{
    await (stream == "stdout" ? Console.Out : Console.Error).WriteAsync(new string('z', 1024 * 1024 + 1));
    return 0;
}

if (args is ["diagnostic", var diagnostic])
{
    await Console.Error.WriteLineAsync(diagnostic);
    return 2;
}

if (args is ["stdout"] or ["stderr"])
{
    TextWriter writer = args[0] == "stdout" ? Console.Out : Console.Error;
    await writer.WriteAsync(new string('x', 64 * 1024));
    return 0;
}

if (args is ["tree", var pipeName])
{
    using Process descendant = Process.Start(new ProcessStartInfo
    {
        FileName = "dotnet",
        ArgumentList = { typeof(Program).Assembly.Location, "hold", pipeName },
        UseShellExecute = false,
    }) ?? throw new InvalidOperationException("Failed to start descendant.");
    await descendant.WaitForExitAsync();
    return descendant.ExitCode;
}

if (args is ["hold", var channel])
{
    using CancellationTokenSource watchdog = new(TimeSpan.FromSeconds(20));
    await using NamedPipeClientStream ready = new(".", channel, PipeDirection.InOut, PipeOptions.Asynchronous);
    await ready.ConnectAsync(watchdog.Token);
    await ready.WriteAsync(BitConverter.GetBytes(Environment.ProcessId), watchdog.Token);
    await ready.FlushAsync(watchdog.Token);
    int received = await ready.ReadAsync(new byte[1], watchdog.Token);
    return received == 0 ? 0 : 1;
}

return 64;
