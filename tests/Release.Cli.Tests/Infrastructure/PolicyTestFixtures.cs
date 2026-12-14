using Release.Cli.Configuration.Models;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Tests.Infrastructure;

internal static class PolicyTestFixtures
{
    public static ReleasePolicy CreateStandardPolicy(IReadOnlyList<string>? requiredBreakingImpacts = null) =>
        new(
            SchemaVersion: 1,
            MaximumCommitMessageBytes: 8192,
            ReleaseVisibleTypes: ["feat", "fix", "perf", "revert", "docs"],
            InternalTypes: ["test", "refactor", "style", "build", "ci", "chore"],
            RequiredBreakingSignals: new BreakingSignalsPolicy(Bang: true, Footer: "BREAKING CHANGE"),
            SkipTrailer: "Changelog",
            SkipValue: "skip",
            SkipReasonTrailer: "Changelog-Reason",
            EmbargoKeywords: ["EMBARGOED", "DO-NOT-PUBLISH", "CONFIDENTIAL-ADVISORY"],
            RequiredBreakingImpacts: requiredBreakingImpacts ?? []);

    public static ScopeRegistry CreateCliScopeRegistry() =>
        new(
            SchemaVersion: 1,
            PublicScopes: ["cli", "desktop", "browser", "security"],
            EngineeringScopes: ["ci", "dependencies", "architecture", "documentation", "release", "testing", "build"]);

    public static ScopeRegistry CreatePlatformScopeRegistry() =>
        new(
            SchemaVersion: 1,
            PublicScopes: ["events", "ticketing", "discovery", "self-hosting"],
            EngineeringScopes: ["ci", "database", "documentation", "testing", "build"]);

    public static ReleaseConfig CreateSampleReleaseConfig(string slug, string displayName, string checksumNamespace) =>
        new(
            SchemaVersion: 1,
            Repository: new RepositoryConfig(slug, displayName, "main", $"https://github.com/{slug}/blob/"),
            Trust: new TrustConfig(
                new SafeRelativePath("eng/release/trust/allowed-signers"),
                new OpenSshNamespace(checksumNamespace)),
            Policy: new PolicyPathsConfig(
                new SafeRelativePath("eng/release/policy/release-policy.yaml"),
                new SafeRelativePath("eng/release/policy/scope-registry.yaml"),
                null,
                null),
            Deliverables: new DeliverablesConfig([], []),
            Contracts: new ContractsConfig([]),
            Changelog: new ChangelogConfig(
                new SafeRelativePath("docs/public/changelog/README.md"),
                new SafeRelativePath("docs/public/changelog/publication-manifest.v1.json"),
                new SafeRelativePath("docs/internal/releases")));
}
