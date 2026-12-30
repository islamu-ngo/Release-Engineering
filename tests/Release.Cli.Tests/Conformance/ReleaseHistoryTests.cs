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
public sealed class ReleaseHistoryTests
{
    private static readonly Lazy<ActionWorkspace> Publisher = new();
    private static PreflightBinary? _binary;
    private static readonly List<string> Observations = [];
    private static readonly List<string> Measurements = [];
    private static bool Full => Environment.GetEnvironmentVariable("RELEASE_CONFORMANCE") switch
    {
        null or "compact" => false,
        "full" => true,
        _ => throw new InvalidDataException("Expected RELEASE_CONFORMANCE=compact or full."),
    };

    [Test]
    public async Task ToolDistribution() => await ObserveAsync(nameof(ToolDistribution), "correct verification output");

    [Test]
    public async Task ContainerPlatform() => await ObserveAsync(nameof(ContainerPlatform), "restore health checks");

    [Test]
    public async Task HybridApplication() => await ObserveAsync(nameof(HybridApplication), "allow fractional delays");

    [After(HookType.Class)]
    public static async Task Complete()
    {
        if (Publisher.IsValueCreated)
        {
            Publisher.Value.Dispose();
        }

        if (OperatingSystem.IsLinux() && (Full || Environment.GetEnvironmentVariable("RELEASE_CONFORMANCE") == "compact"))
        {
            string[] required = ["ContainerPlatform/0.1.0", "ContainerPlatform/0.1.1", "HybridApplication/0.1.0",
                "HybridApplication/0.1.1", "ToolDistribution/0.1.0", "ToolDistribution/0.1.1"];
            if (!Observations.Order(StringComparer.Ordinal).SequenceEqual(required))
            {
                throw new InvalidDataException($"Incomplete full release history: {string.Join(", ", Observations)}");
            }

            await File.WriteAllLinesAsync(Path.Combine(AppContext.BaseDirectory, "conformance-census.txt"), Measurements);
        }
    }

    private static async Task ObserveAsync(string shape, string fix)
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
                binary = _binary ??= await PreflightBinary.PublishAsync(Publisher.Value);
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
            Measurements.Add($"verified={id} producer={binary.Revision} consumer={repo.Head} full={Full} " +
                $"stage={Bytes(repo.Stage)} archive={Bytes(seal)} git={Bytes(Path.Combine(repo.Root, ".git"))} " +
                $"elapsed={elapsed}ms clone={cloneTime}ms replay={timer.ElapsedMilliseconds}ms");
            observed.Add(id);
            Observations.Add(id);
        }

        await Assert.That(string.Join(',', observed)).IsEqualTo($"{shape}/0.1.0,{shape}/0.1.1");
    }

    private static long Bytes(string path) =>
        new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
}
