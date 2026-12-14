using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Differs;
using Release.Cli.Primitives;
using Release.Cli.Tests.Infrastructure;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Differs;

public sealed class JsonSchemaContractDifferTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    public async Task DiffAsync_WhenSchemaTightensRequiredAndRemovesEnumWhileAddingOptionalProp_DetectsBothAsync()
    {
        const string baseSchema = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "type": "object",
              "required": ["mode"],
              "properties": {
                "mode": { "type": "string", "enum": ["dev", "prod"] },
                "legacy": { "type": "string" }
              }
            }
            """;

        const string headSchema = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "type": "object",
              "required": ["mode", "region"],
              "properties": {
                "mode": { "type": "string", "enum": ["prod", "staging"] },
                "region": { "type": "string" }
              }
            }
            """;

        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "schemas/sample.schema.json", baseSchema);
        reader.AddFile(HeadOid, "schemas/sample.schema.json", headSchema);

        JsonSchemaContractDiffer differ = new(reader);
        OperationResult<IReadOnlyList<ContractDiffEntry>> result = await differ.DiffAsync(new ContractDiffRequest(
            "/virtual",
            BaseOid,
            HeadOid,
            false,
            new ContractDifferConfig("json-schemas", [], Root: new SafeRelativePath("schemas"))));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-required-added" && e.Severity == "breaking")).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-property-removed" && e.Severity == "breaking")).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-enum-removed" && e.Severity == "breaking")).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-property-added" && e.Severity == "info")).IsTrue();
    }
}
