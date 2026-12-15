using Release.Application.Inputs;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Differs;
using Release.Cli.Primitives;
using Release.Cli.Tests.Infrastructure;
using Release.Cli.Toolchain;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Differs;

public sealed class OasDiffContractDifferTests
{
    private static readonly GitOid BaseOid = new("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
    private static readonly GitOid HeadOid = new("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");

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
            DifferConfig: new ContractDifferConfig("oasdiff", [new SafeRelativePath("docs/openapi/v1.json")]));

        OperationResult<IReadOnlyList<ContractDiffEntry>> result = await differ.DiffAsync(request);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Any(e =>
            string.Equals(e.Severity, "breaking", StringComparison.Ordinal)
            && string.Equals(e.Target, "GET /v1/items", StringComparison.Ordinal)
            && string.Equals(e.RuleId, "response-success-status-removed", StringComparison.Ordinal))).IsTrue();
        await Assert.That(result.Value!.Any(e =>
            string.Equals(e.Severity, "info", StringComparison.Ordinal)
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
            DifferConfig: new ContractDifferConfig("oasdiff", [new SafeRelativePath("docs/openapi/v1.json")]));

        OperationResult<IReadOnlyList<ContractDiffEntry>> result = await differ.DiffAsync(request);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.Rejected);
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.OasDiffSpecParseFailed);
        await Assert.That(result.Value).IsNull();
    }
}
