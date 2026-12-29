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

    private static ContractsConfig LoadPlan(string entry) => new ReleaseConfigLoader().Parse($$"""
        schemaVersion: 1
        repository: { slug: sample/app, displayName: Sample, defaultBranch: main, publicationBase: https://example.org/app/ }
        trust: { allowedSignersPath: trust/signers, checksumNamespace: islamu.sample.release-checksums }
        policy: { releasePolicyPath: policy.yaml, scopeRegistryPath: scopes.yaml }
        deliverables: { images: [], packages: [] }
        contracts:
          differs:
            - {{entry}}
        changelog: { publicPage: page.md, manifestPath: manifest.json, archiveRoot: archive }
        """).Value!.Contracts;

    [Test]
    [Arguments("{ kind: configuration }", ".env.example", "DEFAULT_KEY")]
    [Arguments("{ kind: configuration, paths: [settings.env] }", "settings.env", "CUSTOM_KEY")]
    public async Task Configuration_OnlyComparesTheLoadedSelection(string entry, string path, string key)
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, ".env.example", "DEFAULT_KEY=old\n");
        reader.AddFile(HeadOid, ".env.example", "DEFAULT_KEY=new\n");
        reader.AddFile(BaseOid, "settings.env", "CUSTOM_KEY=old\n");
        reader.AddFile(HeadOid, "settings.env", "CUSTOM_KEY=new\n");
        ContractDiffPipeline pipeline = new([new ConfigurationContractDiffer(reader)], reader);

        var result = await pipeline.RunAsync("/virtual", LoadPlan(entry), BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        var change = result.Value!.Changes.Single();
        await Assert.That(change.Path).IsEqualTo(path);
        await Assert.That(change.Target).IsEqualTo(key);
        await Assert.That(change.Kind).IsEqualTo("config-default-changed");
    }

    [Test]
    public async Task MissingRegistration_RejectsAnOtherwiseValidInitialPlan()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(HeadOid, "api.json", "{}");
        ContractDiffPipeline pipeline = new([new ConfigurationContractDiffer(reader)], reader);
        var plan = LoadPlan("{ kind: oasdiff, paths: [api.json] }");

        var result = await pipeline.RunAsync("/virtual", plan, null, HeadOid, ComparisonOrigin.InitialRelease);

        await Assert.That(result.DiagnosticCode).IsEqualTo("config_differ_invalid");
    }

    [Test]
    public async Task ProductionPipeline_RejectsAnIncompleteRegistrationSet()
    {
        InMemoryGitObjectReader reader = new();
        await Assert.That(() => ContractDiffPipeline.CreateComplete([new ConfigurationContractDiffer(reader)], reader))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task UnknownKind_CannotSelectAValidFamilyByDefault()
    {
        var result = ContractDifferConfig.Create(default, [new("settings.env")]);
        await Assert.That(result.DiagnosticCode).IsEqualTo("config_differ_invalid");
    }

    [Test]
    public async Task DuplicateRegistrations_RejectDistinctStrategiesWithTheSameKind()
    {
        InMemoryGitObjectReader reader = new();
        IContractDiffer[] registrations = [new ConfigurationContractDiffer(reader), new ConfigurationContractDiffer(reader)];

        await Assert.That(() => new ContractDiffPipeline(registrations, reader)).Throws<ArgumentException>();
    }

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
        SafeRelativePath[] selectors = reversed ? [child, parent] : [parent, child];
        ContractsConfig config = new([ContractDifferConfig.Create(DifferKind.EfMigrations, selectors).Value!]);
        Array.Clear(selectors);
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
        ContractsConfig config = LoadPlan("{ kind: ef-migrations, paths: [db, db/Migrations] }");
        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);
        await Assert.That(result.DiagnosticCode).IsEqualTo("contract_target_missing");
    }

    [Test]
    public async Task RunAsync_WhenInitialReleaseWithNullBaseOid_EmitsInitialReleaseBaselineAndSkipsDiffingAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(HeadOid, ".env.example", "PORT=8080\n");
        ContractDiffPipeline pipeline = new([new ConfigurationContractDiffer(reader)], reader);
        ContractsConfig config = LoadPlan("{ kind: configuration }");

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
            ContractDifferConfig.Create(DifferKind.EfMigrations, root: new SafeRelativePath("migrations")).Value!,
            ContractDifferConfig.Create(DifferKind.Configuration, [new(".env.example")]).Value!,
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
