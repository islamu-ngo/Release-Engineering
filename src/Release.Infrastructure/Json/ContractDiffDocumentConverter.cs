using System.Text.Json;
using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record ContractDiffWireDocument(
    [property: JsonPropertyOrder(-3)] int SchemaVersion,
    [property: JsonPropertyOrder(-2)] string BaselineStatus,
    string HeadCommitOid,
    IReadOnlyList<ComparisonCoverage> Coverage,
    bool HasBreakingChanges,
    IReadOnlyList<ContractDiffEntry> Changes,
    [property: JsonPropertyOrder(-1)] string? BaseCommitOid = null);

internal sealed class ContractDiffDocumentConverter : JsonConverter<ContractDiffDocument>
{
    public override bool HandleNull => true;

    public override ContractDiffDocument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var wire = JsonSerializer.Deserialize(ref reader, ContractDiffWireFormat.Reader.ContractDiffWireDocument);
        if (wire is not { SchemaVersion: 1 })
        {
            throw new JsonException("Expected a v1 comparison document.");
        }

        var result = ContractDiffDocument.Create(ContractDiffWireFormat.ReadOrigin(wire.BaselineStatus),
            wire.BaseCommitOid is null ? null : ReadOid(wire.BaseCommitOid), ReadOid(wire.HeadCommitOid),
            wire.Coverage, wire.Changes);
        if (!result.IsSuccess || result.Value!.HasBreakingChanges != wire.HasBreakingChanges
            || !result.Value.Changes.SequenceEqual(wire.Changes))
        {
            throw new JsonException("Inconsistent comparison evidence.");
        }

        return result.Value;
    }

    public override void Write(Utf8JsonWriter writer, ContractDiffDocument value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        var wire = new ContractDiffWireDocument(1, ContractDiffVocabulary.OriginName(value.Origin),
            value.HeadCommitOid.Value, value.Coverage, value.HasBreakingChanges, value.Changes, value.BaseCommitOid?.Value);
        JsonSerializer.Serialize(writer, wire, ReleaseJsonContext.Default.ContractDiffWireDocument);
    }

    private static GitOid ReadOid(string text)
    {
        var oid = GitOid.Parse(text);
        return oid.IsSuccess ? oid.Value : throw new JsonException("Invalid comparison endpoint.");
    }
}
