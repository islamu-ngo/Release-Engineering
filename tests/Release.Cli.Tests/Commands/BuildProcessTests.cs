using System.Diagnostics;
using System.IO.Pipes;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Commands;

public sealed class BuildProcessTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChildFailureIdentifiesOperationNotArguments(bool privateArgument)
    {
        using ActionWorkspace work = new();
        string[] arguments = privateArgument ? ["private-marker"] : [];
        var error = await Assert.That(async () => { await RunAsync(work, arguments); }).Throws<InvalidOperationException>();
        await Assert.That(error?.Message).IsEqualTo("trim-probe exited 64; expected 0.");
    }

    [Test]
    public async Task BothPipesDrainWithoutMixingTheirContents()
    {
        using ActionWorkspace work = new();
        string output = await RunAsync(work, ["both"]);
        await Assert.That(output.Length).IsEqualTo(262144);
        await Assert.That(output.All(c => c == 'x')).IsTrue();
    }

    [Test]
    [Arguments("stdout")]
    [Arguments("stderr")]
    public async Task OverflowReportsOnlyThePipe(string pipe)
    {
        using ActionWorkspace work = new();
        var error = await Assert.That(async () => { await RunAsync(work, ["overflow", pipe]); }).Throws<InvalidDataException>();
        await Assert.That(error?.Message).IsEqualTo($"trim-probe exceeded the {pipe} budget.");
    }

    [Test]
    [Arguments("ledger-check", "private [public_changelog_out_of_sync] private")]
    [Arguments("ledger-check", "[checksum_signature_invalid] private")]
    [Arguments("trim-probe", "[public_changelog_out_of_sync] private")]
    public async Task UnrelatedOrEmbeddedCodesAreNotForwarded(string label, string diagnostic)
    {
        using ActionWorkspace work = new();
        var error = await Assert.That(async () =>
        {
            await RunAsync(work, ["diagnostic", diagnostic], label);
        }).Throws<InvalidOperationException>();
        await Assert.That(error?.Message).IsEqualTo($"{label} exited 2; expected 0.");
    }

    [Test]
    public async Task StartFailureDoesNotRetainTheExecutablePath()
    {
        using ActionWorkspace work = new();
        var error = await Assert.That(async () =>
        {
            await RunAsync(work, [], executable: Path.Combine(work.Path, "private-marker"));
        }).Throws<InvalidOperationException>();
        await Assert.That(error?.Message).IsEqualTo("trim-probe could not start.");
        await Assert.That(error?.InnerException).IsNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task StopAfterChildReadinessWaitsForExit(bool timeout)
    {
        using ActionWorkspace work = new();
        using CancellationTokenSource caller = new();
        using CancellationTokenSource watchdog = new(TimeSpan.FromSeconds(15));
        string channel = $"build-{Guid.NewGuid():N}";
        await using NamedPipeServerStream ready = new(channel, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var running = RunAsync(work, ["hold", channel], token: caller.Token, seconds: timeout ? 3 : 12);
        await ready.WaitForConnectionAsync(watchdog.Token);
        byte[] pid = new byte[sizeof(int)];
        await ready.ReadExactlyAsync(pid, watchdog.Token);
        using Process child = Process.GetProcessById(BitConverter.ToInt32(pid));
        await Assert.That(child.HasExited).IsFalse();
        if (timeout)
        {
            var error = await Assert.That(async () => { await running.WaitAsync(watchdog.Token); }).Throws<TimeoutException>();
            await Assert.That(error?.Message).IsEqualTo("trim-probe exceeded the build deadline.");
        }
        else
        {
            await caller.CancelAsync();
            await Assert.That(async () => { await running.WaitAsync(watchdog.Token); }).Throws<OperationCanceledException>();
        }

        await Assert.That(child.HasExited).IsTrue();
    }

    [Test]
    public async Task FailedWorkspaceCleanupDoesNotMaskTheOriginalFailure()
    {
        using ActionWorkspace work = new();
        var host = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(work.BuildHost);
        var type = host.GetType("Release.Build.BuildWorkspace", throwOnError: true)!;
        var workspace = (IDisposable)Activator.CreateInstance(type)!;
        string path = (string)type.GetProperty("Path")!.GetValue(workspace)!;
        InvalidOperationException primary = new("primary");
        void Fail()
        {
            using (workspace)
            {
                Directory.Delete(path);
                throw primary;
            }
        }

        var error = await Assert.That(Fail).Throws<InvalidOperationException>();
        await Assert.That(ReferenceEquals(error, primary)).IsTrue();
        await Assert.That((bool)type.GetProperty("CleanupFailed")!.GetValue(workspace)!).IsTrue();
    }

    private static Task<string> RunAsync(ActionWorkspace work, string[] arguments, string operation = "trim-probe",
        string? executable = null, int seconds = 10, CancellationToken token = default)
    {
        string peer = Path.Combine(work.Root, "tests/TestChild/bin/Release/net10.0/TestChild")
            + (OperatingSystem.IsWindows() ? ".exe" : "");
        var host = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(work.BuildHost);
        var type = host.GetType("Release.Build.BuildProcess", throwOnError: true)!;
        var instance = Activator.CreateInstance(type, work.Path, work.Env);
        return (Task<string>)type.GetMethod("RunAsync")!.Invoke(instance,
            [operation, executable ?? peer, arguments, 0, true, TimeSpan.FromSeconds(seconds), token])!;
    }
}
