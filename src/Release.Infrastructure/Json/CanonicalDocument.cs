using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Release.Infrastructure.Json;

internal static class CanonicalDocument
{
    internal static byte[] Serialize<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, typeInfo).ReplaceLineEndings("\n") + "\n");
}
