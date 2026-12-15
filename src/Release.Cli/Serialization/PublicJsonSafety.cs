using System.Text.Json;
using Release.Core.Rules;

namespace Release.Cli.Serialization;

internal static class PublicJsonSafety
{
    public static OperationResult CheckPublicJson(ReadOnlySpan<byte> json, IReadOnlyList<string> embargoKeywords)
    {
        // Inspect decoded values: the serializer may escape characters in a restricted string.
        Utf8JsonReader reader = new(json);
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
            {
                OperationResult check = ContentSafetyScanner.CheckPublicText(reader.GetString()!, embargoKeywords, "public JSON");
                if (!check.IsSuccess)
                {
                    return check;
                }
            }
        }

        return OperationResult.Ok();
    }
}
