using System.Diagnostics;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static Release.Cli.Tests.Conformance.FixtureRepository;

namespace Release.Cli.Tests.Conformance;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
[ClassDataSource<HistoryRun>(Shared = SharedType.PerClass)]
public sealed class ReleaseHistoryTests(HistoryRun run)
{
    private static bool Full => TestSuite.Level == "full";

    [Test]
    public async Task ToolDistribution() => await ObserveAsync(nameof(ToolDistribution), "correct verification output");

    [Test]
    public async Task ContainerPlatform() => await ObserveAsync(nameof(ContainerPlatform), "restore health checks");

    [Test]
    public async Task HybridApplication() => await ObserveAsync(nameof(HybridApplication), "allow fractional delays");

    private async Task ObserveAsync(string shape, string fix)
    {
        using ActionWorkspace work = new();
        work.UsePreparationHost();
        using var signer = await EphemeralSshTrustFixture.CreateAsync();
        FixtureRepository repo = new(work, shape);
        await repo.InitializeAsync(signer);
        await work.RunAsync(repo.Cli, ["verify-tools", "--tools", "git-cliff,oasdiff,nfpm,syft"], repo.Root);
        ArchiveReplay replay = new(work, repo);
        string trust = Path.Combine(signer.RootDirectory, "allowed");
        string[] versions = [First, Next];
        List<string> observed = [];
        foreach (string version in versions)
        {
            var timer = Stopwatch.StartNew();
            await repo.TagAsync(version, version == First ? "feat(cli): add local verification" : $"fix(cli): {fix}", signer);
            PreflightBinary binary;
            if (shape == nameof(ToolDistribution) && Full)
            {
                binary = await ToolPayload.PublishAsync(work, repo);
            }
            else
            {
                binary = await run.ProducerAsync();
                Directory.CreateDirectory(repo.Stage);
                if (shape == nameof(ToolDistribution))
                {
                    await ToolPayload.CompactAsync(work, repo);
                }
                else if (shape == nameof(HybridApplication))
                {
                    string sboms = Path.Combine(repo.Output, "sboms");
                    await HybridPayload.CreateAsync(work, repo.Stage, sboms, version, repo.Head);
                    CopyTree(sboms, repo.Stage);
                }
            }

            var images = await ImageEvidence.StageAsync(repo);
            string seal = await new ReleaseActions(work, repo).PrepareAsync(binary, images);
            await replay.VerifyAsync(seal, signer);
            if (version == Next)
            {
                await work.RunAsync("dotnet", [work.BuildHost, "ledger-update",
                    "--baseline", Path.Combine(work.Path, First, "export"), "--candidate", repo.Export,
                    "--version", version, "--commit", repo.Head, "--cli", repo.Cli,
                    "--history-signers", trust, "--current-signers", trust]);
            }

            string id = $"{repo.Shape}/{repo.Version}";
            long elapsed = timer.ElapsedMilliseconds;
            timer.Restart();
            string clone = Path.Combine(repo.Output, "clone");
            await work.RunAsync("git", ["clone", "--no-local", "--quiet", repo.Root, clone]);
            long cloneTime = timer.ElapsedMilliseconds;
            await Assert.That(Inventory(Path.Combine(clone, Archive))).IsEqualTo(Inventory(Path.Combine(repo.Export, Archive)));
            timer.Restart();
            await work.RunAsync(repo.Cli, ["sync-public-changelog", "--check"], clone);
            await run.RecordAsync(id, $"verified={id} producer={binary.Revision} consumer={repo.Head} full={Full} " +
                $"stage={Bytes(repo.Stage)} archive={Bytes(seal)} git={Bytes(Path.Combine(repo.Root, ".git"))} " +
                $"elapsed={elapsed}ms clone={cloneTime}ms replay={timer.ElapsedMilliseconds}ms",
                Full ? HistoryCensus.Current.Pending : null);
            observed.Add(id);
        }

        await Assert.That(string.Join(',', observed)).IsEqualTo($"{shape}/0.1.0,{shape}/0.1.1");
    }

    private static long Bytes(string path) =>
        new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
}
