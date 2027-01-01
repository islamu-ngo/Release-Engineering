using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Contracts;

public sealed class InterruptedWriteTests
{
    [Test]
    public async Task CancellationAtPromotionCleansScratchAndPreservesCompetingFile()
    {
        using ActionWorkspace work = new();
        string destination = Path.Combine(work.Path, "output.txt");
        using CancellationTokenSource caller = new();
        async Task<OperationResult> CancelAsync(string staged)
        {
            await Assert.That(await File.ReadAllTextAsync(staged)).IsEqualTo("candidate");
            await File.WriteAllTextAsync(destination, "winner");
            await caller.CancelAsync();
            caller.Token.ThrowIfCancellationRequested();
            return OperationResult.Ok();
        }

        await Assert.That(async () =>
        {
            await PathSafety.StageFileAsync(destination, "candidate"u8.ToArray(), CancelAsync, caller.Token);
        }).Throws<OperationCanceledException>();
        await Assert.That(await File.ReadAllTextAsync(destination)).IsEqualTo("winner");
        await Assert.That(Directory.GetFiles(work.Path, ".islamu-tmp-*")).IsEmpty();
    }

    [Test]
    public async Task BlockedParentIsUnavailableNotContentRejection()
    {
        using ActionWorkspace work = new();
        string parent = Path.Combine(work.Path, "blocked");
        await File.WriteAllTextAsync(parent, "winner");
        var result = await PathSafety.WriteFileAtomicallyAsync(Path.Combine(parent, "new"), "data"u8.ToArray(), false);
        await Assert.That(result.DiagnosticCode).IsEqualTo("io_write_failed");
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.NotConfigured);
        await Assert.That(await File.ReadAllTextAsync(parent)).IsEqualTo("winner");
    }

    [Test]
    public async Task DirectoryWinnerRemainsUntouchedWhenPromotionFails()
    {
        using ActionWorkspace work = new();
        string destination = Path.Combine(work.Path, "published");
        var created = StagedDirectory.TryCreate(destination, out var workspace);
        await Assert.That(created.IsSuccess).IsTrue();
        using (workspace)
        {
            await File.WriteAllTextAsync(Path.Combine(workspace!.Scratch, "candidate"), "data");
            Directory.CreateDirectory(destination);
            await File.WriteAllTextAsync(Path.Combine(destination, "winner"), "original");
            var result = workspace.Promote(CancellationToken.None);
            await Assert.That(result.DiagnosticCode).IsEqualTo("output_exists_no_clobber");
        }

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(destination, "winner"))).IsEqualTo("original");
        await Assert.That(File.Exists(Path.Combine(destination, "candidate"))).IsFalse();
        await Assert.That(Directory.GetDirectories(work.Path, ".islamu-stage-*")).IsEmpty();
    }

    [Test]
    public async Task VanishedScratchDoesNotReplaceCancellation()
    {
        using ActionWorkspace work = new();
        string destination = Path.Combine(work.Path, "published");
        using CancellationTokenSource caller = new();
        await caller.CancelAsync();
        void Publish()
        {
            StagedDirectory.TryCreate(destination, out var workspace);
            using (workspace)
            {
                Directory.Delete(workspace!.Scratch);
                workspace.Promote(caller.Token);
            }
        }

        await Assert.That(Publish).Throws<OperationCanceledException>();
        await Assert.That(Path.Exists(destination)).IsFalse();
    }
}
