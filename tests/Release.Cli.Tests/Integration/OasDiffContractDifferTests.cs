using Release.Application.Inputs;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed class OasDiffContractDifferTests
{
    private static readonly GitOid BaseOid = new("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
    private static readonly GitOid HeadOid = new("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");

    [Test]
    public async Task DiffAsync_ReplacedExecutableStopsSecondLaunchAndDiscardsFirstFinding()
    {
        ControlledRunner runner = new(new ProcessExecutionResult(0, "[]", string.Empty),
            executable => File.WriteAllText(executable, "jello"));

        var result = await CompareTwoSpecsAsync(runner);

        await Assert.That(runner.Launches).IsEqualTo(1);
        await Assert.That(result.DiagnosticCode).IsEqualTo("toolchain_sha256_mismatch");
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.TryGetValue(out var findings)).IsFalse();
        await Assert.That(findings).IsNull();
    }

    [Test]
    [Arguments(102, "private-stdout", DiagnosticCodes.OasDiffSpecParseFailed)]
    [Arguments(7, "private-stdout", DiagnosticCodes.OasDiffExecutionFailed)]
    [Arguments(0, """[{"level":"private-stdout"}]""", DiagnosticCodes.OasDiffExecutionFailed)]
    [Arguments(0, """[{"id":"private-stdout","text":""", DiagnosticCodes.OasDiffExecutionFailed)]
    [Arguments(0, """[{"id":"private-stdout","text":"ok","level":1},null]""", DiagnosticCodes.OasDiffExecutionFailed)]
    public async Task DiffAsync_SecondFailurePreservesCategoryWithoutToolOrParserDetails(
        int exitCode, string stdout, string expectedCode)
    {
        ControlledRunner runner = new(new ProcessExecutionResult(exitCode, stdout, "private-stderr"));

        var result = await CompareTwoSpecsAsync(runner);

        await Assert.That(runner.Launches).IsEqualTo(2);
        await Assert.That(result.DiagnosticCode).IsEqualTo(expectedCode);
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.TryGetValue(out var findings)).IsFalse();
        await Assert.That(findings).IsNull();
        await Assert.That(result.Failure.Message).DoesNotContain("private-stderr");
        await Assert.That(result.Failure.Message).DoesNotContain("private-stdout");
        await Assert.That(result.Failure.Message).DoesNotContain("LineNumber:");
        await Assert.That(result.Failure.Message).DoesNotContain("BytePositionInLine:");
    }

    private static async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> CompareTwoSpecsAsync(
        IProcessRunner runner)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("oasdiff-");
        try
        {
            ToolchainStore store = new();
            string platform = store.ResolveCurrentPlatform();
            string directory = Directory.CreateDirectory(Path.Combine(root.FullName, "oasdiff", "1.0.0", platform)).FullName;
            await File.WriteAllTextAsync(Path.Combine(directory, "oasdiff"), "hello");
            string lockPath = Path.Combine(root.FullName, "toolchain.lock.json");
            const string digest = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
            await File.WriteAllTextAsync(lockPath, $$"""
                {"schemaVersion":2,"tools":[{"tool":"oasdiff","version":"1.0.0","platforms":[
                {"platform":"{{platform}}","executable":"oasdiff","executableSha256":"{{digest}}",
                "archive":"tool.zip","archiveSha256":"{{digest}}","source":"https://example.invalid/tool.zip"}]}]}
                """);

            InMemoryGitObjectReader reader = new();
            SafeRelativePath[] paths = [new("first.json"), new("second.json")];
            foreach (string path in paths.Select(path => path.Value))
            {
                reader.AddFile(BaseOid, path, """{"openapi":"3.1.0","paths":{"/removed":{}}}""");
                reader.AddFile(HeadOid, path, """{"openapi":"3.1.0","paths":{}}""");
            }

            OasDiffContractDiffer differ = new(store, runner, reader);
            return await differ.DiffAsync(new ContractDiffRequest(
                root.FullName, BaseOid, HeadOid, false, new FileSelection(paths, null, paths.Length),
                ToolchainCacheDirectory: root.FullName, Pins: ToolchainLockLoader.LoadFromFile(lockPath).Value));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class ControlledRunner(ProcessExecutionResult second, Action<string>? afterFirst = null) : IProcessRunner
    {
        public int Launches { get; private set; }

        public Task<OperationResult<ProcessExecutionResult>> RunAsync(
            ProcessExecutionRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Launches++;
            if (Launches == 1)
            {
                afterFirst?.Invoke(request.FileName);
                const string finding = """
                    [{"id":"removed","text":"Removed operation","level":3,"operation":"GET","path":"/removed","section":"paths"}]
                    """;
                return Task.FromResult(OperationResult.Ok(new ProcessExecutionResult(0, finding, string.Empty)));
            }

            return Task.FromResult(OperationResult.Ok(second));
        }
    }

    [Test]
    public async Task DiffAsync_WithRealPinnedOasDiffOnOpenApi31_DetectsBreakingRemovalAndAdditiveOptionalParamAsync()
    {
        const string baseSpec = """
            {
              "openapi": "3.1.0",
              "info": { "title": "Sample API", "version": "1.0.0" },
              "paths": {
                "/v1/items": {
                  "get": {
                    "responses": {
                      "200": {
                        "description": "OK",
                        "content": {
                          "application/json": {
                            "schema": { "$ref": "#/$defs/ItemName" }
                          }
                        }
                      }
                    }
                  }
                }
              },
              "$defs": {
                "ItemName": { "type": ["string", "null"] }
              }
            }
            """;

        const string headSpec = """
            {
              "openapi": "3.1.0",
              "info": { "title": "Sample API", "version": "1.1.0" },
              "paths": {
                "/v1/items": {
                  "get": {
                    "parameters": [
                      { "name": "tag", "in": "query", "required": false, "schema": { "type": "string" } }
                    ],
                    "responses": {
                      "204": { "description": "No Content" }
                    }
                  }
                }
              },
              "$defs": {
                "ItemName": { "type": ["string", "null"] }
              }
            }
            """;

        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "docs/openapi/v1.json", baseSpec);
        reader.AddFile(HeadOid, "docs/openapi/v1.json", headSpec);

        OasDiffContractDiffer differ = new(new ToolchainStore(), new ProcessRunner(), reader);
        ContractDiffRequest request = new(
            RepositoryRoot: "/virtual",
            BaseCommitOid: BaseOid,
            HeadCommitOid: HeadOid,
            IsInitialRelease: false,
            Targets: new FileSelection([new SafeRelativePath("docs/openapi/v1.json")], null, 1),
            Pins: ToolchainLockLoader.LoadEmbedded().Value);

        OperationResult<IReadOnlyList<ContractDiffEntry>> result = await differ.DiffAsync(request);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Any(e =>
            e.Severity == ContractDiffSeverity.Breaking
            && string.Equals(e.Target, "GET /v1/items", StringComparison.Ordinal)
            && string.Equals(e.RuleId, "response-success-status-removed", StringComparison.Ordinal))).IsTrue();
        await Assert.That(result.Value!.Any(e =>
            e.Severity == ContractDiffSeverity.Info
            && string.Equals(e.RuleId, "new-optional-request-parameter", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task DiffAsync_WithRealPinnedOasDiffOnMalformedSpec_FailsClosedWithExitCode2AndParseDiagnosticAsync()
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "docs/openapi/v1.json", "not a valid openapi document {{{");
        reader.AddFile(HeadOid, "docs/openapi/v1.json", """{"openapi":"3.1.0","info":{"title":"A","version":"1.0.0"},"paths":{}}""");

        OasDiffContractDiffer differ = new(new ToolchainStore(), new ProcessRunner(), reader);
        ContractDiffRequest request = new(
            RepositoryRoot: "/virtual",
            BaseCommitOid: BaseOid,
            HeadCommitOid: HeadOid,
            IsInitialRelease: false,
            Targets: new FileSelection([new SafeRelativePath("docs/openapi/v1.json")], null, 1),
            Pins: ToolchainLockLoader.LoadEmbedded().Value);

        OperationResult<IReadOnlyList<ContractDiffEntry>> result = await differ.DiffAsync(request);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.OasDiffSpecParseFailed);
        await Assert.That(result.TryGetValue(out var changes)).IsFalse();
        await Assert.That(changes).IsNull();
    }
}
