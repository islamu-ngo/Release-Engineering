using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Contracts;

public sealed class ReleaseConfigLoaderTests
{
    [Test]
    [Arguments("oasdiff")]
    [Arguments("kind: oasdiff")]
    [Arguments("kind: oasdiff\n      path: spec.json")]
    [Arguments("kind: configuration\n      path: settings.env")]
    [Arguments("kind: ef-migrations\n      path: db")]
    [Arguments("kind: json-schemas\n      path: schema.json")]
    [Arguments("kind: configuration\n      path: first.env\n      paths: [second.env]")]
    [Arguments("kind: oasdiff\n      root: api\n      paths: [spec.json]")]
    [Arguments("kind: ef-migrations\n      root: db\n      paths: [other]")]
    [Arguments("kind: json-schemas\n      root: schema\n      paths: [other.json]")]
    [Arguments("kind: definition-store\n      paths: [definitions]")]
    [Arguments("kind: definition-store\n      root: definitions\n      paths: []")]
    [Arguments("kind: json-schemas")]
    [Arguments("kind: definition-store")]
    [Arguments("kind: configuration\n      root: null")]
    [Arguments("kind: configuration\n      paths: [a.env, a.env]")]
    [Arguments("kind: oasdiff\n      path: spec.json\n      baselineArchiveFile: old.json")]
    [Arguments("kind: json-schemas\n      root: schema\n      path: other.json")]
    [Arguments("kind: definition-store\n      path: definitions")]
    [Arguments("kind: configuration\n      root: config")]
    [Arguments("kind: ef-migrations")]
    [Arguments("kind: configuration\n      paths: []")]
    [Arguments("kind: configuration\n    - kind: configuration")]
    [Arguments("kind: openapi\n      paths: [spec.json]")]
    [Arguments("kind: migrations\n      root: db")]
    [Arguments("kind: unknown\n      paths: [spec.json]")]
    [Arguments("kind: json-schemas\n      root: schema\n    - kind: json-schemas\n      paths: [other.json]")]
    public async Task DifferPlan_RejectsInertOrAmbiguousSettings(string entry)
    {
        var runner = new ProcessRunner();
        var source = await runner.RunAsync(new ProcessExecutionRequest(
            "git", ["rev-parse", "--show-toplevel"], AppContext.BaseDirectory));
        string config = await File.ReadAllTextAsync(Path.Combine(source.Value!.StandardOut.Trim(), "eng/release/release.config.yaml"));
        var result = new ReleaseConfigLoader().Parse(config.Replace("differs: []", $"differs:\n    - {entry}", StringComparison.Ordinal));
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode is "config_differ_invalid" or "config_unknown_key").IsTrue();
    }

    private readonly ReleaseConfigLoader _loader = new();

    [Test]
    public async Task Parse_WhenGivenTwoDistinctMultiRepoConfigurations_LoadsEachIndependentlyAsync()
    {
        const string containerPlatformYaml = """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample-platform
              displayName: Sample Container Platform
              defaultBranch: develop
              publicationBase: https://github.com/islamu-ngo/sample-platform/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample-platform.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
              toolchainLockPath: null
              cliffConfigPath: null
            deliverables:
              images:
                - api
                - web
                - standalone
                - migration
              packages: []
            contracts:
              differs:
                - kind: oasdiff
                  paths:
                    - docs/openapi/v1.json
                - kind: configuration
                  paths:
                    - .env.example
                - kind: ef-migrations
                  root: src/Sample.Persistence/Migrations
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """;

        const string hybridToolYaml = """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample-desktop-tool
              displayName: Sample Desktop Tool
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample-desktop-tool/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample-desktop-tool.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images:
                - browser
              packages:
                - id: cli-linux-x64
                  surface: cli
                  rid: linux-x64
                  format: tar.gz
                  sbom: cyclonedx-json
                - id: desktop-arch-x64
                  surface: desktop
                  rid: linux-x64
                  format: pkg.tar.zst
                  sbom: cyclonedx-json
                - id: nuget-tool
                  surface: nuget
                  rid: any
                  format: nupkg
                  sbom: none
            contracts:
              differs:
                - kind: json-schemas
                  root: schemas
                - kind: definition-store
                  root: store
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """;

        OperationResult<ReleaseConfig> platformResult = _loader.Parse(containerPlatformYaml, "platform.yaml");
        OperationResult<ReleaseConfig> toolResult = _loader.Parse(hybridToolYaml, "tool.yaml");

        await Assert.That(platformResult.IsSuccess).IsTrue();
        await Assert.That(toolResult.IsSuccess).IsTrue();

        ReleaseConfig platform = platformResult.Value!;
        ReleaseConfig tool = toolResult.Value!;

        await Assert.That(platform.Trust.ChecksumNamespace.Value).IsEqualTo("islamu.sample-platform.release-checksums");
        await Assert.That(platform.Deliverables.Images.Count).IsEqualTo(4);
        await Assert.That(platform.Deliverables.Packages.Count).IsEqualTo(0);
        await Assert.That(platform.Contracts.Differs.Count).IsEqualTo(3);

        await Assert.That(tool.Trust.ChecksumNamespace.Value).IsEqualTo("islamu.sample-desktop-tool.release-checksums");
        await Assert.That(tool.Deliverables.Images.Count).IsEqualTo(1);
        await Assert.That(tool.Deliverables.Packages.Count).IsEqualTo(3);
        await Assert.That(tool.Deliverables.Packages[1].Format).IsEqualTo("pkg.tar.zst");
        await Assert.That(tool.Deliverables.Packages[0].Sbom).IsEqualTo(SbomMode.CycloneDxJson);
        await Assert.That(tool.Deliverables.Packages[2].Sbom).IsEqualTo(SbomMode.None);
        await Assert.That(tool.Contracts.Differs.Count).IsEqualTo(2);

        var invalid = _loader.Parse(hybridToolYaml.Replace("sbom: none", "sbom: None", StringComparison.Ordinal));
        await Assert.That(invalid.DiagnosticCode).IsEqualTo("config_value_invalid");
    }

    [Test]
    public async Task Parse_WhenNamespaceIsMalformedOrHasTrailingNewline_FailsClosedWithExitCode2Async()
    {
        const string badNamespaceYaml = """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample
              displayName: Sample
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: "islamu.sample.release-checksums\n"
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images: []
              packages: []
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """;

        OperationResult<ReleaseConfig> result = _loader.Parse(badNamespaceYaml);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.DiagnosticCode).IsEqualTo("config_namespace_invalid");
    }

    [Test]
    public async Task Parse_WhenYamlContainsDuplicateKey_FailsClosedWithExitCode2Async()
    {
        const string duplicateKeyYaml = """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample
              displayName: Sample
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample/blob/
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample.release-checksums
              checksumNamespace: islamu.other.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images: []
              packages: []
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """;

        OperationResult<ReleaseConfig> result = _loader.Parse(duplicateKeyYaml);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.DiagnosticCode).IsEqualTo("config_duplicate_key");
    }

    [Test]
    public async Task Parse_WhenYamlContainsUnknownKey_FailsClosedWithExitCode2Async()
    {
        const string unknownKeyYaml = """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample
              displayName: Sample
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample/blob/
              unexpectedField: sneaky
            trust:
              allowedSignersPath: eng/release/trust/allowed-signers
              checksumNamespace: islamu.sample.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images: []
              packages: []
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """;

        OperationResult<ReleaseConfig> result = _loader.Parse(unknownKeyYaml);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.DiagnosticCode).IsEqualTo("config_unknown_key");
    }

    [Test]
    public async Task Parse_WhenPathContainsTraversalOrNonNfc_FailsClosedWithExitCode2Async()
    {
        const string traversalYaml = """
            schemaVersion: 1
            repository:
              slug: islamu-ngo/sample
              displayName: Sample
              defaultBranch: main
              publicationBase: https://github.com/islamu-ngo/sample/blob/
            trust:
              allowedSignersPath: ../outside/allowed-signers
              checksumNamespace: islamu.sample.release-checksums
            policy:
              releasePolicyPath: eng/release/policy/release-policy.yaml
              scopeRegistryPath: eng/release/policy/scope-registry.yaml
            deliverables:
              images: []
              packages: []
            contracts:
              differs: []
            changelog:
              publicPage: docs/public/changelog/README.md
              manifestPath: docs/public/changelog/publication-manifest.v1.json
              archiveRoot: docs/internal/releases
            """;

        OperationResult<ReleaseConfig> result = _loader.Parse(traversalYaml);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.DiagnosticCode).IsEqualTo("config_path_invalid");
    }

    [Test]
    public async Task PathSafety_WhenTargetIsSymlinkEscapingRoot_FailsClosedAsync()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"islamu-path-safety-{Guid.NewGuid():N}");
        string outsideFile = Path.Combine(Path.GetTempPath(), $"islamu-outside-{Guid.NewGuid():N}.txt");
        Directory.CreateDirectory(tempRoot);
        await File.WriteAllTextAsync(outsideFile, "secret");

        try
        {
            string linkPath = Path.Combine(tempRoot, "escaped.txt");
            File.CreateSymbolicLink(linkPath, outsideFile);

            OperationResult<SafeRelativePath> relPath = SafeRelativePath.Parse("escaped.txt");
            await Assert.That(relPath.IsSuccess).IsTrue();

            OperationResult<string> resolved = PathSafety.ResolveContainedPath(tempRoot, relPath.Value);
            await Assert.That(resolved.IsSuccess).IsFalse();
            await Assert.That(resolved.DiagnosticCode).IsEqualTo("path_symlink_rejected");
        }
        finally
        {
            if (File.Exists(outsideFile))
            {
                File.Delete(outsideFile);
            }

            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
