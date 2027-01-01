using Release.Cli.Tests.Actions;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Conformance;

public sealed class HistoryRunTests
{
    [Test]
    public async Task SetupFailureCannotLeaveAPreviousCensusOrPendingReport()
    {
        using ActionWorkspace work = new();
        string census = Path.Combine(work.Path, "census");
        await File.WriteAllTextAsync(census, "previous");
        await File.WriteAllTextAsync(census + ".pending", "legacy");
        using HistoryCensus invocation = new(census);

        await Assert.That(() => invocation.Begin("invalid"))
            .Throws<InvalidDataException>().WithMessageContaining("RELEASE_CONFORMANCE");
        await Assert.That(File.Exists(census)).IsFalse();
        await Assert.That(File.Exists(census + ".pending")).IsFalse();
    }

    [Test]
    public async Task MissingHistoryCannotBorrowFromAnotherRun()
    {
        using ActionWorkspace work = new();
        string census = Path.Combine(work.Path, "census");
        using HistoryCensus previous = new(census);
        using HistoryRun previousRun = new();
        await RecordFiveAsync(previousRun, previous.Pending);
        await previousRun.RecordAsync("HybridApplication/0.1.1", "verified=HybridApplication/0.1.1 full=True", previous.Pending);

        using HistoryRun current = new();
        using HistoryCensus invocation = new(census);
        invocation.Begin("full");
        await RecordFiveAsync(current, invocation.Pending);
        await Assert.That(async () => await invocation.FinishAsync("full", [], 0))
            .Throws<InvalidDataException>().WithMessageContaining("Incomplete release history");
        await Assert.That(File.Exists(census)).IsFalse();
        await Assert.That(File.Exists(previous.Pending)).IsTrue();
    }

    [Test]
    [Arguments("HybridApplication/0.1.0", "Duplicate release history observation")]
    [Arguments("HybridApplication/0.1.2", "Incomplete release history")]
    public async Task SixthRowCannotReplaceAMissingVersion(string replacement, string reason)
    {
        using ActionWorkspace work = new();
        string census = Path.Combine(work.Path, "census");
        using HistoryCensus invocation = new(census);
        using HistoryRun run = new();
        await RecordFiveAsync(run, invocation.Pending);

        await Assert.That(async () => await run.RecordAsync(replacement, $"verified={replacement} full=True", invocation.Pending))
            .Throws<InvalidDataException>().WithMessageContaining(reason);
        await Assert.That(File.Exists(invocation.Pending)).IsFalse();
        await Assert.That(File.Exists(census)).IsFalse();
    }

    [Test]
    [Arguments("full", null, 0, true)]
    [Arguments("full", "--no-banner", 0, true)]
    [Arguments("full", "--treenode-filter", 0, false)]
    [Arguments("full", "--treenode-filter=/*/*/ReleaseHistoryTests/*", 0, false)]
    [Arguments("full", "@selection.rsp", 0, false)]
    [Arguments("full", null, 2, false)]
    [Arguments("compact", null, 0, false)]
    public async Task SixHistoriesPublishOnlyForASuccessfulUnfilteredFullSuite(
        string level, string? option, int exitCode, bool published)
    {
        using ActionWorkspace work = new();
        string census = Path.Combine(work.Path, "census");
        using HistoryRun run = new();
        string[] transport = ["--server", "dotnettestcli", "--dotnet-test-pipe", "test-pipe"];
        string[] arguments = option switch
        {
            null => transport,
            "--no-banner" => [option, .. transport],
            "--treenode-filter" => [option, "/*/*/ReleaseHistoryTests/*", .. transport],
            _ => [option, .. transport],
        };
        string pending;
        using (HistoryCensus invocation = new(census))
        {
            invocation.Begin(level);
            pending = invocation.Pending;
            await RecordFiveAsync(run, pending);
            await run.RecordAsync("HybridApplication/0.1.1", "verified=HybridApplication/0.1.1 full=True", pending);
            await Assert.That(File.Exists(census)).IsFalse();
            await invocation.FinishAsync(level, arguments, exitCode);
        }

        await Assert.That(File.Exists(pending)).IsFalse();
        await Assert.That(File.Exists(census)).IsEqualTo(published);
        if (published)
        {
            await Assert.That((await File.ReadAllLinesAsync(census)).Length).IsEqualTo(6);
        }
    }

    [Test]
    public async Task FullSuiteRejectsAStagedRowWithCompactEvidence()
    {
        using ActionWorkspace work = new();
        string census = Path.Combine(work.Path, "census");
        using HistoryCensus invocation = new(census);
        using HistoryRun run = new();
        invocation.Begin("full");
        await RecordFiveAsync(run, invocation.Pending);
        await run.RecordAsync("HybridApplication/0.1.1", "verified=HybridApplication/0.1.1 full=False", invocation.Pending);

        await Assert.That(async () => await invocation.FinishAsync("full", [], 0))
            .Throws<InvalidDataException>().WithMessageContaining("Staged census does not match");
        await Assert.That(File.Exists(census)).IsFalse();
    }

    private static async Task RecordFiveAsync(HistoryRun run, string pending)
    {
        string[] ids = ["ToolDistribution/0.1.0", "ToolDistribution/0.1.1", "ContainerPlatform/0.1.0",
            "ContainerPlatform/0.1.1", "HybridApplication/0.1.0"];
        foreach (string id in ids)
        {
            await run.RecordAsync(id, $"verified={id} full=True", pending);
        }
    }
}
