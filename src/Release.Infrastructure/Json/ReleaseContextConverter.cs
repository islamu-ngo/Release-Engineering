using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed class ReleaseContextConverter : JsonConverter<ReleaseContextDocument>
{
    internal static string FormatDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static IEnumerable<string> DisplayIds(ReleaseContextDocument context) =>
        context.RangeCommits.Select(oid => oid.ShortValue).Distinct(StringComparer.Ordinal);

    public override ReleaseContextDocument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("A public release context cannot establish resolved Git evidence.");

    public override void Write(Utf8JsonWriter writer, ReleaseContextDocument value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("repositorySlug", value.RepositorySlug);
        writer.WriteString("repositoryDisplayName", value.RepositoryDisplayName);
        writer.WriteString("version", value.Version.Value);
        writer.WriteString("tagName", value.Version.TagName);
        writer.WriteString("releaseLine", value.Version.ReleaseLine);
        writer.WriteString("channel", value.Version.Channel);
        writer.WriteString("releaseDate", FormatDate(value.ReleaseDate));
        writer.WriteString("baselineStatus", BaselineStatusFormat.ToWireValue(value.BaselineStatus));
        if (value.PreviousPublishedTag is { } previous)
        {
            writer.WriteString("previousPublishedTag", previous.TagName);
        }

        writer.WriteString("baseCommitOid", value.BaseCommitOid.Value);
        writer.WriteBoolean("hasBreakingChanges", value.HasBreakingChanges);
        writer.WriteBoolean("hasFeatures", value.HasFeatures);
        writer.WriteNumber("publicCommitCount", value.PublicCommitCount);
        writer.WriteNumber("breakingCommitCount", value.BreakingCommitCount);
        writer.WriteNumber("omittedCommitCount", value.OmittedCommitCount);
        writer.WriteStartArray("rangeDisplayIds");
        foreach (string id in DisplayIds(value))
        {
            writer.WriteStringValue(id);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
