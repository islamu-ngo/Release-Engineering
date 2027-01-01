using System.Text.Json;
using System.Text.Json.Nodes;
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
    public async Task Configuration_CountsFilesAndComparesTheSameKeySeparatelyPerSelectedFile()
    {
        InMemoryGitObjectReader git = new();
        git.AddFile(BaseOid, "old.env", "PORT=1");
        git.AddFile(HeadOid, "new.env", "PORT=1");
        git.AddFile(BaseOid, "shared.env", "PORT=2");
        git.AddFile(HeadOid, "shared.env", "PORT=3");
        git.AddFile(HeadOid, ".env.example", "DECOY=1");
        SingleDiscoveryReader reader = new(git);
        ContractDiffPipeline pipeline = new([new ConfigurationContractDiffer(reader)], reader);
        ContractsConfig config = new([ContractDifferConfig.Create(DifferKind.Configuration, [new("shared.env"), new("old.env"), new("new.env")]).Value!]);

        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        var document = result.Value ?? throw new InvalidOperationException("Missing configuration comparison.");
        await Assert.That(document.Coverage.Single(c => c.Family == ContractDiffFamily.Configuration).TargetCount).IsEqualTo(3);
        await Assert.That(document.Changes.Select(c => $"{c.Kind}:{c.Path}:{c.Target}").SequenceEqual([
            "config-key-removed:old.env:PORT",
            "config-default-changed:shared.env:PORT",
            "config-key-added:new.env:PORT",
        ])).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Schemas_CompareTheOrdinalUnionIncludingSharedPathsWithoutBlobIds(bool root)
    {
        InMemoryGitObjectReader git = new();
        git.AddFile(BaseOid, "schemas/A.json", "{}");
        git.AddFile(HeadOid, "schemas/a.json", "{}");
        git.AddFile(BaseOid, "schemas/input.json", "{}");
        git.AddFile(HeadOid, "schemas/input.json", """{"required":["mode"]}""");
        git.AddFile(HeadOid, "schemas/readme.md", "not a schema");
        SingleDiscoveryReader reader = new(git);
        ContractDiffPipeline pipeline = new([new JsonSchemaContractDiffer(reader)], reader);
        ContractDifferConfig selection = root
            ? ContractDifferConfig.Create(DifferKind.JsonSchemas, root: new("schemas")).Value!
            : ContractDifferConfig.Create(DifferKind.JsonSchemas, [new("schemas/A.json"), new("schemas/a.json"), new("schemas/input.json")]).Value!;

        var result = await pipeline.RunAsync("/virtual", new([selection]), BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        var document = result.Value ?? throw new InvalidOperationException("Missing schema comparison.");
        await Assert.That(document.Coverage.Single(c => c.Family == ContractDiffFamily.JsonSchemas).TargetCount).IsEqualTo(3);
        await Assert.That(document.Changes.Select(c => $"{c.Kind}:{c.Target}").SequenceEqual([
            "schema-removed:schemas/A.json",
            "schema-required-added:schemas/input.json#$.mode",
            "schema-added:schemas/a.json",
        ])).IsTrue();
    }

    [Test]
    public async Task Store_CountsLogicalKeysButComparesEverySharedCurationPath()
    {
        InMemoryGitObjectReader git = new();
        git.AddFile(BaseOid, "store/app/v1/a.json", "{}");
        git.AddFile(BaseOid, "store/app/v1/b.json", "{}");
        git.AddFile(HeadOid, "store/app/v2/a.json", "{}");
        git.AddFile(HeadOid, "store/ignored/v3/readme.md", "documentation");
        foreach (string path in new[] { "store/curation/group/a.json", "store/curation/group/b.json" })
        {
            git.AddFile(BaseOid, path, "1");
            git.AddFile(HeadOid, path, "2");
        }

        SingleDiscoveryReader reader = new(git);
        ContractDiffPipeline pipeline = new([new DefinitionStoreContractDiffer(reader)], reader);
        ContractsConfig config = new([ContractDifferConfig.Create(DifferKind.DefinitionStore, root: new("store")).Value!]);

        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        var document = result.Value ?? throw new InvalidOperationException("Missing store comparison.");
        await Assert.That(document.Coverage.Single(c => c.Family == ContractDiffFamily.DefinitionStore).TargetCount).IsEqualTo(3);
        await Assert.That(document.Changes.Select(c => $"{c.Kind}:{c.Target}").SequenceEqual([
            "store-entry-removed:app/v1",
            "store-curation-changed:curation/group/a.json",
            "store-curation-changed:curation/group/b.json",
            "store-entry-added:app/v2",
        ])).IsTrue();
    }

    [Test]
    public async Task OpenApi_ReportsBothOneSidedTargetsWithoutLaunchingTheTool()
    {
        InMemoryGitObjectReader git = new();
        git.AddFile(BaseOid, "old.json", "{}");
        git.AddFile(HeadOid, "new.json", "{}");
        SingleDiscoveryReader reader = new(git);
        UnusedOasDiff tool = new();
        ContractDiffPipeline pipeline = new([new OasDiffContractDiffer(tool, tool, reader)], reader);
        ContractsConfig config = new([ContractDifferConfig.Create(DifferKind.OasDiff, [new("new.json"), new("old.json")]).Value!]);

        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);

        await Assert.That(result.IsSuccess).IsTrue();
        var document = result.Value ?? throw new InvalidOperationException("Missing OpenAPI comparison.");
        await Assert.That(document.Coverage.Single(c => c.Family == ContractDiffFamily.OpenApi).TargetCount).IsEqualTo(2);
        await Assert.That(document.Changes.Select(c => $"{c.Kind}:{c.Path}").SequenceEqual([
            "spec-removed:old.json",
            "spec-added:new.json",
        ])).IsTrue();
    }

    [Test]
    [Arguments("configuration", "unchanged", 1)]
    [Arguments("configuration", "Compared", 1)]
    [Arguments("configuration", "compared", 0)]
    [Arguments("configuration", "compared", -1)]
    [Arguments("configuration", "disabled", 1)]
    [Arguments("configuration", "disabled", -1)]
    [Arguments("configuration", "no-baseline", 1)]
    [Arguments("configuration", "no-baseline", -1)]
    [Arguments("oasdiff", "compared", 1)]
    public async Task CoverageJson_RejectsUnsupportedRows(string family, string state, int count)
    {
        string json = $$"""
            {"family":"{{family}}","state":"{{state}}","targetCount":{{count}}}
            """;

        await Assert.That(() => JsonSerializer.Deserialize(json, ReleaseJsonContext.Default.ComparisonCoverage))
            .Throws<JsonException>();
    }

    [Test]
    [Arguments("unknown-origin")]
    [Arguments("missing-base")]
    [Arguments("compared-without-base")]
    [Arguments("no-baseline-with-base")]
    [Arguments("missing-family")]
    [Arguments("duplicate-family")]
    [Arguments("out-of-order")]
    [Arguments("disabled-finding")]
    [Arguments("breaking-flag")]
    public async Task ComparisonJson_RejectsMisalignedEvidence(string scenario)
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, ".env.example", "OLD=1\n");
        reader.AddFile(HeadOid, ".env.example", scenario is "missing-base" or "no-baseline-with-base" ? "OLD=1\n" : "NEW=1\n");
        ContractDiffPipeline pipeline = new([new ConfigurationContractDiffer(reader)], reader);
        ContractsConfig config = new([ContractDifferConfig.Create(DifferKind.Configuration, [new(".env.example")]).Value!]);
        var result = await pipeline.RunAsync("/virtual", config, BaseOid, HeadOid, ComparisonOrigin.ExplicitOids);
        await Assert.That(result.IsSuccess).IsTrue();
        var metadata = ReleaseJsonContext.Default.ContractDiffDocument;
        var document = JsonSerializer.SerializeToNode(result.Value!, metadata)!.AsObject();
        await Assert.That(document.Deserialize(metadata)).IsNotNull();
        var rows = document["coverage"]!.AsArray();
        switch (scenario)
        {
            case "unknown-origin":
                document["baselineStatus"] = "unknown";
                break;
            case "missing-base":
                document.Remove("baseCommitOid");
                rows[0]!["state"] = "disabled";
                rows[0]!["targetCount"] = 0;
                break;
            case "compared-without-base":
                document["baselineStatus"] = "initial-release";
                document.Remove("baseCommitOid");
                break;
            case "no-baseline-with-base":
                rows[0]!["state"] = "no-baseline";
                rows[0]!["targetCount"] = 0;
                break;
            case "missing-family":
                rows.RemoveAt(4);
                break;
            case "duplicate-family":
                rows[4]!["family"] = "migrations";
                break;
            case "out-of-order":
                rows[3]!["family"] = "openapi";
                rows[4]!["family"] = "migrations";
                break;
            case "disabled-finding":
                document["changes"]![0]!["family"] = "openapi";
                break;
            case "breaking-flag":
                document["hasBreakingChanges"] = false;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        await Assert.That(() => document.Deserialize(metadata)).Throws<JsonException>();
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
        await Assert.That(result.Value!.Coverage.Single(c => c.Family == ContractDiffFamily.Migrations).TargetCount).IsEqualTo(2);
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
        await Assert.That(result.Value!.Origin).IsEqualTo(ComparisonOrigin.InitialRelease);
        await Assert.That(result.Value.Coverage.Single(row => row.Family == ContractDiffFamily.Configuration).State)
            .IsEqualTo(CoverageState.NoBaseline);
        using var json = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(
            result.Value, ReleaseJsonContext.Default.ContractDiffDocument));
        await Assert.That(json.RootElement.GetProperty("baselineStatus").GetString()).IsEqualTo("initial-release");
        await Assert.That(json.RootElement.TryGetProperty("baseCommitOid", out _)).IsFalse();
        var first = json.RootElement.GetProperty("coverage")[0];
        await Assert.That(first.GetProperty("family").GetString()).IsEqualTo("configuration");
        await Assert.That(first.GetProperty("state").GetString()).IsEqualTo("no-baseline");
        await Assert.That(first.GetProperty("targetCount").GetInt32()).IsEqualTo(0);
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
        await Assert.That(result.Value.Origin).IsEqualTo(ComparisonOrigin.ExplicitOids);
        await Assert.That(result.Value.Coverage.Single(row => row.Family == ContractDiffFamily.Migrations).TargetCount).IsEqualTo(2);
        await Assert.That(result.Value.Changes.Count).IsEqualTo(3);
        await Assert.That(result.Value.Changes[0].Severity).IsEqualTo(ContractDiffSeverity.Breaking);
        await Assert.That(result.Value.Changes[0].Target).IsEqualTo("OLD_KEY");

        using var json = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(
            result.Value, ReleaseJsonContext.Default.ContractDiffDocument));
        await Assert.That(json.RootElement.GetProperty("baselineStatus").GetString()).IsEqualTo("explicit-oids");
        var migrations = json.RootElement.GetProperty("coverage")[3];
        await Assert.That(migrations.GetProperty("family").GetString()).IsEqualTo("migrations");
        await Assert.That(migrations.GetProperty("state").GetString()).IsEqualTo("compared");
        await Assert.That(migrations.GetProperty("targetCount").GetInt32()).IsEqualTo(2);
        var changes = json.RootElement.GetProperty("changes");
        await Assert.That(changes.GetArrayLength()).IsEqualTo(3);
        await Assert.That(changes[0].GetProperty("severity").GetString()).IsEqualTo("breaking");
        await Assert.That(changes[0].GetProperty("target").GetString()).IsEqualTo("OLD_KEY");
        await Assert.That(changes[1].GetProperty("target").GetString()).IsEqualTo("NEW_KEY");
        await Assert.That(changes[2].GetProperty("family").GetString()).IsEqualTo("migrations");
        await Assert.That(changes[2].GetProperty("target").GetString()).IsEqualTo("20260201000000_AddIndex");
    }

    private sealed class SingleDiscoveryReader(InMemoryGitObjectReader git) : IGitObjectReader
    {
        private readonly HashSet<(GitOid Endpoint, string? Selector)> _seen = [];

        public Task<OperationResult> RequireCommitAsync(string repositoryRoot, GitOid commitOid, CancellationToken cancellationToken) =>
            git.RequireCommitAsync(repositoryRoot, commitOid, cancellationToken);

        public Task<OperationResult<string>> ReadBlobTextAsync(
            string repositoryRoot, GitOid commitOid, SafeRelativePath path, CancellationToken cancellationToken = default) =>
            git.ReadBlobTextAsync(repositoryRoot, commitOid, path, cancellationToken);

        public Task<OperationResult<bool>> FileExistsAtCommitAsync(
            string repositoryRoot, GitOid commitOid, SafeRelativePath path, CancellationToken cancellationToken = default)
        {
            Record(commitOid, path.Value);
            return git.FileExistsAtCommitAsync(repositoryRoot, commitOid, path, cancellationToken);
        }

        public Task<OperationResult<IReadOnlyList<GitTreeFile>>> ListTreeFilesAsync(
            string repositoryRoot, GitOid commitOid, string? pathPrefix = null, CancellationToken cancellationToken = default)
        {
            Record(commitOid, pathPrefix);
            return git.ListTreeFilesAsync(repositoryRoot, commitOid, pathPrefix, cancellationToken);
        }

        private void Record(GitOid endpoint, string? selector)
        {
            if (!_seen.Add((endpoint, selector)))
            {
                throw new InvalidOperationException($"Repeated Git discovery for {endpoint.Value}:{selector}");
            }
        }
    }

    private sealed class UnusedOasDiff : IToolchainStore, IProcessRunner
    {
        public string ResolveDefaultCacheDirectory() => "/virtual";
        public string ResolveCurrentPlatform() => "linux-x64";

        public OperationResult<ToolchainBinaryInfo> VerifyTool(
            ResolvedToolLockEntry entry, string? cacheDirectory = null) =>
            OperationResult.Ok(new ToolchainBinaryInfo("oasdiff", "1.0", "linux-x64", "/virtual/oasdiff", Sha256Digest.Compute("fixture"u8)));

        public Task<OperationResult<ProcessExecutionResult>> RunAsync(
            ProcessExecutionRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("No shared OpenAPI specification to compare.");
    }
}
