using Release.Application.Inputs;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class ConfigurationContractDifferTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    public async Task DiffAsync_WhenEnvKeysRemovedAddedAndChanged_ClassifiesSeveritiesDeterministicallyAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, ".env.example", "# comment\nDB_HOST=localhost\nLEGACY_FLAG=true\nPORT=8080\n");
        reader.AddFile(HeadOid, ".env.example", "DB_HOST=localhost\nPORT=9090\nOTEL_ENDPOINT=http://otel:4317\n");

        ConfigurationContractDiffer differ = new(reader);
        var targets = await PairedTargets.DiscoverAsync(reader, "/virtual",
            ContractDifferConfig.Create(DifferKind.Configuration, [new(".env.example")]).Value!, BaseOid, HeadOid, CancellationToken.None);
        await Assert.That(targets.IsSuccess).IsTrue();
        await Assert.That(targets.Value!.Count).IsEqualTo(1);
        var result = await differ.DiffAsync(new ContractDiffRequest(targets.Value));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Target == "LEGACY_FLAG" && e.Severity == ContractDiffSeverity.Breaking)).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Target == "OTEL_ENDPOINT" && e.Severity == ContractDiffSeverity.Info)).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Target == "PORT" && e.Severity == ContractDiffSeverity.Warning)).IsTrue();
    }
}
