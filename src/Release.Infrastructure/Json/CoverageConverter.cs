using System.Text.Json;
using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record CoverageRow(ContractDiffFamily Family, string State, int TargetCount);

internal sealed class CoverageConverter : JsonConverter<ComparisonCoverage>
{
    public override bool HandleNull => true;

    public override ComparisonCoverage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var row = JsonSerializer.Deserialize(ref reader, ContractDiffWireFormat.Reader.CoverageRow)
            ?? throw new JsonException("Expected a comparison row.");
        try
        {
            return new ComparisonCoverage(row.Family, ContractDiffWireFormat.ReadState(row.State), row.TargetCount);
        }
        catch (ArgumentOutOfRangeException error)
        {
            throw new JsonException("Invalid comparison count.", error);
        }
    }

    public override void Write(Utf8JsonWriter writer, ComparisonCoverage value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        var row = new CoverageRow(value.Family, ContractDiffVocabulary.StateName(value.State), value.TargetCount);
        JsonSerializer.Serialize(writer, row, ReleaseJsonContext.Default.CoverageRow);
    }
}
