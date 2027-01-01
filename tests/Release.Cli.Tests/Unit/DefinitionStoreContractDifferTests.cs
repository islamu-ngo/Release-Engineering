using Release.Application.Inputs;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class DefinitionStoreContractDifferTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    public async Task DiffAsync_WhenStoreRevisionRemovedAddedAndCurationUpdated_DetectsAllChangesAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "store/sample-app/v1/definition.json", "{}");
        reader.AddFile(BaseOid, "store/curation/index.json", "{\"v\":1}");

        reader.AddFile(HeadOid, "store/sample-app/v2/definition.json", "{}");
        reader.AddFile(HeadOid, "store/curation/index.json", "{\"v\":2}");

        DefinitionStoreContractDiffer differ = new(reader);
        var targets = await PairedTargets.DiscoverAsync(reader, "/virtual",
            ContractDifferConfig.Create(DifferKind.DefinitionStore, root: new("store")).Value!, BaseOid, HeadOid, CancellationToken.None);
        await Assert.That(targets.IsSuccess).IsTrue();
        await Assert.That(targets.Value!.Count).IsEqualTo(3);
        var result = await differ.DiffAsync(new ContractDiffRequest(targets.Value));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "store-entry-removed" && e.Severity == ContractDiffSeverity.Breaking && e.Target == "sample-app/v1")).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "store-entry-added" && e.Severity == ContractDiffSeverity.Info && e.Target == "sample-app/v2")).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "store-curation-changed" && e.Severity == ContractDiffSeverity.Warning)).IsTrue();
    }
}
