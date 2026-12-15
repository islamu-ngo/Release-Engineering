using System.Diagnostics;
using System.IO.Pipes;
using Release.Cli.Abstractions;
using Release.Cli.Toolchain;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Toolchain;

public sealed class ProcessLifetimeTests
{
    private static readonly string Child = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "../../../../TestChild/bin/Release/net10.0/TestChild.dll"));

    [Test]
    public async Task PreCanceledRequest_DoesNotAttemptLaunch()
    {
        ProcessExecutionRequest request = new(FileName: "absent-test-program", Arguments: []);
        await Assert.That(async () => await new ProcessRunner().RunAsync(request, new CancellationToken(canceled: true)))
            .Throws<OperationCanceledException>();
    }

    [Test]
    [Arguments("hold", false)]
    [Arguments("tree", false)]
    [Arguments("hold", true)]
    public async Task StopAfterReadiness_ObservesChildExitBeforeReturning(string mode, bool deadline)
    {
        string channel = $"release-{Guid.NewGuid():N}";
        await using NamedPipeServerStream ready = new(channel, PipeDirection.InOut, maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using CancellationTokenSource caller = new();
        using CancellationTokenSource watchdog = new(TimeSpan.FromSeconds(12));
        ProcessExecutionRequest request = new(FileName: "dotnet", Arguments: [Child, mode, channel],
            Timeout: TimeSpan.FromSeconds(deadline ? 3 : 15));
        var running = new ProcessRunner().RunAsync(request, caller.Token);
        await ready.WaitForConnectionAsync(watchdog.Token);
        byte[] buffer = new byte[sizeof(int)];
        await ready.ReadExactlyAsync(buffer, watchdog.Token);
        using Process child = Process.GetProcessById(BitConverter.ToInt32(buffer));
        await Assert.That(child.HasExited).IsFalse();
        if (deadline)
        {
            var result = await running.WaitAsync(watchdog.Token);
            await Assert.That(result.DiagnosticCode).IsEqualTo("process_timed_out");
        }
        else
        {
            await caller.CancelAsync();
            await Assert.That(async () => await running.WaitAsync(watchdog.Token)).Throws<OperationCanceledException>();
        }

        await Assert.That(child.HasExited).IsTrue();
    }

    [Test]
    [Arguments("stdout")]
    [Arguments("stderr")]
    public async Task Overflow_IdentifiesThePipeThatExceededItsBudget(string pipe)
    {
        var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest(
            FileName: "dotnet", Arguments: [Child, pipe], Timeout: TimeSpan.FromSeconds(10),
            MaximumStandardOutputBytes: pipe == "stdout" ? 256 : 65536,
            MaximumStandardErrorBytes: pipe == "stderr" ? 256 : 65536));
        await Assert.That(result.DiagnosticCode).IsEqualTo("process_output_limit_exceeded");
        await Assert.That(result.Message!).Contains(pipe);
    }
}
