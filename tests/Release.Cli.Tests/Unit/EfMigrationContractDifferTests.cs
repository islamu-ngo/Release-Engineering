using Release.Application.Inputs;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class EfMigrationContractDifferTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    public async Task DiffAsync_WhenMigrationsAddedRemovedAndDesignerPresent_IgnoresDesignerAndDetectsChangesAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "db/Migrations/20260101000000_Initial.cs", "class Initial {}");
        reader.AddFile(BaseOid, "db/Migrations/20260101000000_Initial.Designer.cs", "partial class Initial {}");
        reader.AddFile(BaseOid, "db/Migrations/20260102000000_OldTable.cs", "class OldTable {}");

        reader.AddFile(HeadOid, "db/Migrations/20260101000000_Initial.cs", "class Initial {}");
        reader.AddFile(HeadOid, "db/Migrations/20260201000000_NewAudit.cs", "class NewAudit {}");
        reader.AddFile(HeadOid, "db/Migrations/AppDbContextModelSnapshot.cs", "class Snapshot {}");

        EfMigrationContractDiffer differ = new(reader);
        var targets = await MigrationSelection.DiscoverAsync(reader, "/virtual",
            ContractDifferConfig.Create(DifferKind.EfMigrations, root: new SafeRelativePath("db/Migrations")).Value!,
            BaseOid, HeadOid, CancellationToken.None);
        await Assert.That(targets.IsSuccess).IsTrue();
        await Assert.That(targets.Value!.Count).IsEqualTo(3);
        OperationResult<IReadOnlyList<ContractDiffEntry>> result = await differ.DiffAsync(new ContractDiffRequest(
            "/virtual",
            BaseOid,
            HeadOid,
            false,
            targets.Value));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Count).IsEqualTo(2);
        await Assert.That(result.Value.Any(e => e.Kind == "migration-removed" && e.Severity == ContractDiffSeverity.Breaking && e.Target == "20260102000000_OldTable")).IsTrue();
        await Assert.That(result.Value.Any(e => e.Kind == "migration-added" && e.Severity == ContractDiffSeverity.Info && e.Target == "20260201000000_NewAudit")).IsTrue();
    }
}
