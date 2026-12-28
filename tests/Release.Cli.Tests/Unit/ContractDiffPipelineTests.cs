using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class ContractDiffPipelineTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task OverlappingMigrationRoots_CompareTheUnionOncePerOrdinalPath(bool reversed, bool removed)
    {
        InMemoryGitObjectReader reader = new();
        const string migration = "db/Migrations/20261215000000_Index.cs";
        const string sibling = "db/MigrationsOld/20261215000000_Index.cs";
        reader.AddFile(removed ? BaseOid : HeadOid, migration, "index");
        reader.AddFile(removed ? BaseOid : HeadOid, sibling, "another index");
        reader.AddFile(removed ? HeadOid : BaseOid, "readme.md", "other endpoint");
        ContractDiffPipeline pipeline = new([new EfMigrationContractDiffer(reader)], reader);
        SafeRelativePath parent = new("db");
        SafeRelativePath child = new("db/Migrations");
        ContractsConfig config = new([new("ef-migrations", reversed ? [child, parent] : [parent, child])]);
        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Coverage.Single(c => c.Family == "migrations").TargetCount).IsEqualTo(2);
        await Assert.That(result.Value.Changes.Count).IsEqualTo(2);
        await Assert.That(result.Value.Changes[0].Path).IsEqualTo(migration);
        await Assert.That(result.Value.Changes[1].Path).IsEqualTo(sibling);
        await Assert.That(result.Value.Changes.All(c => c.Kind == (removed ? "migration-removed" : "migration-added"))).IsTrue();
    }

    [Test]
    public async Task EmptyNestedSelector_IsNotSatisfiedBySimilarlyNamedSibling()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "readme.md", "base");
        reader.AddFile(HeadOid, "db/MigrationsOld/20261215000000_Index.cs", "not a match");
        ContractDiffPipeline pipeline = new([new EfMigrationContractDiffer(reader)], reader);
        ContractsConfig config = new([new("ef-migrations", [new("db"), new("db/Migrations")])]);
        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);
        await Assert.That(result.DiagnosticCode).IsEqualTo("contract_target_missing");
    }

    [Test]
    public async Task RunAsync_WhenInitialReleaseWithNullBaseOid_EmitsInitialReleaseBaselineAndSkipsDiffingAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(HeadOid, ".env.example", "PORT=8080\n");
        ContractDiffPipeline pipeline = new([new ConfigurationContractDiffer(reader)], reader);
        ContractsConfig config = new([new ContractDifferConfig("configuration", [new SafeRelativePath(".env.example")])]);

        OperationResult<ContractDiffDocument> result = await pipeline.RunAsync(
            repositoryRoot: "/virtual",
            contractsConfig: config,
            baseCommitOid: null,
            headCommitOid: HeadOid,
            origin: ComparisonOrigin.InitialRelease);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.BaselineStatus).IsEqualTo("initial-release");
        await Assert.That(result.Value.Coverage.Single(row => row.Family == "configuration").State).IsEqualTo("no-baseline");
        await Assert.That(result.Value.HasBreakingChanges).IsFalse();
        await Assert.That(result.Value.Changes).IsEmpty();
    }

    [Test]
    public async Task RunAsync_WhenMultipleDiffersConfigured_ExecutesOnlyConfiguredAndSortsBreakingFirstAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, ".env.example", "OLD_KEY=1\nSHARED=a\n");
        reader.AddFile(HeadOid, ".env.example", "NEW_KEY=2\nSHARED=a\n");
        reader.AddFile(BaseOid, "migrations/20260101000000_Init.cs", "class Init {}");
        reader.AddFile(HeadOid, "migrations/20260101000000_Init.cs", "class Init {}");
        reader.AddFile(HeadOid, "migrations/20260201000000_AddIndex.cs", "class AddIndex {}");

        ContractDiffPipeline pipeline = new([
            new ConfigurationContractDiffer(reader),
            new EfMigrationContractDiffer(reader),
        ], reader);

        ContractsConfig config = new([
            new ContractDifferConfig("ef-migrations", [], Root: new SafeRelativePath("migrations")),
            new ContractDifferConfig("configuration", [new SafeRelativePath(".env.example")]),
        ]);

        OperationResult<ContractDiffDocument> result = await pipeline.RunAsync(
            repositoryRoot: "/virtual",
            contractsConfig: config,
            baseCommitOid: BaseOid,
            headCommitOid: HeadOid,
            origin: ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.HasBreakingChanges).IsTrue();
        await Assert.That(result.Value.BaselineStatus).IsEqualTo("explicit-oids");
        await Assert.That(result.Value.Coverage.Single(row => row.Family == "migrations").TargetCount).IsEqualTo(2);
        await Assert.That(result.Value.Changes.Count).IsEqualTo(3);
        await Assert.That(result.Value.Changes[0].Severity).IsEqualTo(ContractDiffSeverity.Breaking);
        await Assert.That(result.Value.Changes[0].Target).IsEqualTo("OLD_KEY");
    }
}
