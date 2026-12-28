using System.Diagnostics;
using System.IO.Pipes;

switch (Environment.GetEnvironmentVariable("RELEASE_TEST_TOOL"))
{
    case "curl":
        return await GitHubTransport.RunAsync(args);
    case "gh":
        return TagTransport.Run(args);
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
