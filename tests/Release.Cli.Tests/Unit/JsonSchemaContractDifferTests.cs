using System.Text.Json;
using Release.Application.Inputs;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class JsonSchemaContractDifferTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    [Arguments("""{"type":"string"}""", """{"type":"string","enum":["prod"]}""", "breaking:schema-enum-narrowed", "dev")]
    [Arguments("""{"type":"string","enum":["prod"]}""", """{"type":"string"}""", "info:schema-enum-widened", "dev")]
    [Arguments("{}", """{"type":"string"}""", "breaking:schema-type-narrowed", "42")]
    [Arguments("""{"type":"integer"}""", """{"type":"number"}""", "info:schema-type-widened", "1.5")]
    [Arguments("""{"type":"number"}""", """{"type":"integer"}""", "breaking:schema-type-narrowed", "1.5")]
    [Arguments("""{"type":["integer","number"]}""", """{"type":"number"}""", "", "2")]
    [Arguments("""{"enum":["prod"]}""", """{"enum":["pr\u006fd"]}""", "", "prod")]
    [Arguments("""{"enum":[1]}""", """{"enum":[1.0]}""", "", "1")]
    [Arguments("""{"enum":[0.1000000000000000000000000001,0.1]}""", """{"enum":[1e-1]}""", "breaking:schema-enum-removed", "0.1000000000000000000000000001")]
    [Arguments("""{"enum":[]}""", "{}", "info:schema-enum-widened", "null")]
    [Arguments("""{"enum":["prod"]}""", """{"enum":[]}""", "breaking:schema-enum-removed", "prod")]
    [Arguments("""{"enum":[]}""", """{"enum":["prod"]}""", "info:schema-enum-added", "prod")]
    [Arguments("{}", """{"enum":[]}""", "breaking:schema-enum-narrowed", "null")]
    [Arguments("""{"enum":["prod"]}""", """{"enum":["prod"],"type":"string"}""", "", "prod")]
    [Arguments("""{"required":["mode"]}""", """{"required":["mode"],"properties":{"mode":{}}}""", "info:schema-property-added", """{"mode":"dev"}""")]
    [Arguments("""{"required":["mode"]}""", """{"required":["mode"],"properties":{"mode":{"enum":[]}}}""", "info:schema-property-added,breaking:schema-enum-narrowed", """{"mode":null}""")]
    [Arguments("{}", """{"properties":{"mode":{"type":"string"}}}""", "info:schema-property-added,breaking:schema-type-narrowed", """{"mode":42}""")]
    [Arguments("""{"type":"string"}""", """{"type":"string","properties":{"mode":{"type":"string"}}}""", "info:schema-property-added", "dev")]
    public async Task Diff_ReportsOnlyTheExpectedAcceptanceChange(string before, string after, string expected, string witness)
    {
        var result = await CompareAsync(before, after);
        await Assert.That(result.IsSuccess).IsTrue();
        string actual = string.Join(',', result.Value!.Select(entry => $"{ContractDiffWireFormat.ToWireValue(entry.Severity)}:{entry.Kind}"));
        await Assert.That(actual).IsEqualTo(expected).Because($"input witness: {witness}");
    }

    [Test]
    [Arguments("false")]
    [Arguments("""{"$ref":"#/definitions/item"}""")]
    [Arguments("""{"anyOf":[{}]}""")]
    [Arguments("""{"type":[]}""")]
    [Arguments("""{"type":"numeric"}""")]
    [Arguments("""{"enum":[{}]}""")]
    [Arguments("""{"enum":[0.10000000000000000000000000001]}""")]
    [Arguments("""{"properties":{"a.b":{},"a\u002eb":{}}}""")]
    [Arguments("""{"properties":{"nested":{"allOf":[]}}}""")]
    public async Task Diff_RejectsUnsupportedRequiredSemantics(string schema)
    {
        var result = await CompareAsync("{}", schema);
        await Assert.That(result.DiagnosticCode).IsEqualTo("contract_diff_failed");
    }

    [Test]
    public async Task Diff_SeparatesLiteralAndNestedRequiredNamesAndKeepsEachRule()
    {
        const string before = """{"properties":{"a":{"properties":{"b":{}}},"old.key":{}}}""";
        const string after = """
            {
              "required":["a.b"],
              "properties":{
                "a":{"required":["b"],"properties":{"b":{}}},
                "a\u002eb":{"type":"string"}
              }
            }
            """;

        var result = await CompareAsync(before, after);

        await Assert.That(result.IsSuccess).IsTrue();
        var findings = result.Value!.Select(entry => (entry.Kind, entry.Severity, entry.Target)).ToArray();
        await Assert.That(findings.Length).IsEqualTo(5);
        await Assert.That(findings).Contains(("schema-required-added", ContractDiffSeverity.Breaking, "schemas/input.json#$.a.b"));
        await Assert.That(findings).Contains(("schema-required-added", ContractDiffSeverity.Breaking, """schemas/input.json#$["a.b"]"""));
        await Assert.That(findings).Contains(("schema-property-added", ContractDiffSeverity.Info, """schemas/input.json#$["a.b"]"""));
        await Assert.That(findings).Contains(("schema-type-narrowed", ContractDiffSeverity.Breaking, """schemas/input.json#$["a.b"]"""));
        await Assert.That(findings).Contains(("schema-property-removed", ContractDiffSeverity.Breaking, """schemas/input.json#$["old.key"]"""));
    }

    [Test]
    [Arguments("""a/b""", "a/b")]
    [Arguments("""a\"b""", "a\"b")]
    [Arguments("""a\\b""", "a\\b")]
    [Arguments("", "")]
    public async Task Diff_IrregularParentIsOneJsonQuotedSegmentBetweenSimpleNames(string encoded, string name)
    {
        string before = """{"properties":{"outer":{"properties":{"KEY":{"properties":{"mode":{}}}}}}}"""
            .Replace("KEY", encoded, StringComparison.Ordinal);
        string after = before.Replace("\"mode\":{}", "\"mode\":{\"type\":\"integer\"}", StringComparison.Ordinal);

        var result = await CompareAsync(before, after);

        await Assert.That(result.IsSuccess).IsTrue();
        var change = result.Value!.Single();
        await Assert.That(change.Kind).IsEqualTo("schema-type-narrowed");
        const string prefix = "schemas/input.json#$.outer";
        const string suffix = ".mode";
        await Assert.That(change.Target).StartsWith(prefix + "[");
        await Assert.That(change.Target).EndsWith("]" + suffix);
        using var segment = JsonDocument.Parse(change.Target[prefix.Length..^suffix.Length]);
        await Assert.That(segment.RootElement.EnumerateArray().Single().GetString()).IsEqualTo(name);
    }

    private static Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> CompareAsync(string before, string after)
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, "schemas/input.json", before);
        reader.AddFile(HeadOid, "schemas/input.json", after);
        return CompareAsync(reader);
    }

    private static async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> CompareAsync(InMemoryGitObjectReader reader)
    {
        var targets = await PairedTargets.DiscoverAsync(reader, "/virtual",
            ContractDifferConfig.Create(DifferKind.JsonSchemas, root: new("schemas")).Value!, BaseOid, HeadOid, CancellationToken.None);
        await Assert.That(targets.IsSuccess).IsTrue();
        await Assert.That(targets.Value!.Count).IsEqualTo(1);
        return await new JsonSchemaContractDiffer(reader).DiffAsync(new ContractDiffRequest(targets.Value));
    }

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

        var result = await CompareAsync(reader);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-required-added" && e.Severity == ContractDiffSeverity.Breaking)).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-property-removed" && e.Severity == ContractDiffSeverity.Breaking)).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-enum-removed" && e.Severity == ContractDiffSeverity.Breaking)).IsTrue();
        await Assert.That(result.Value!.Any(e => e.Kind == "schema-property-added" && e.Severity == ContractDiffSeverity.Info)).IsTrue();
    }
}
