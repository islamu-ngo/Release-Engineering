using System.Text.Json;

namespace Release.Build.Operations;

internal static class SigningSubjects
{
    public static string[] FromCatalog(JsonElement packages)
    {
        HashSet<string> expected = new(StringComparer.Ordinal) { "files" };
        foreach (JsonElement package in packages.EnumerateArray())
        {
            if (!package.TryGetProperty("sbomFileName", out JsonElement sbom) || sbom.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            string? name = package.GetProperty("fileName").GetString();
            if (string.IsNullOrWhiteSpace(name) || sbom.GetString() != name + ".cdx.json" || !expected.Add(name))
            {
                throw new InvalidDataException("Expected a distinct package and its paired SBOM.");
            }
        }

        if (packages.GetArrayLength() != 5 || expected.Count != 5)
        {
            throw new InvalidDataException("Expected five packages and four paired SBOMs.");
        }

        return expected.Order(StringComparer.Ordinal).ToArray();
    }

    public static string[] RequireMatch(string[]? expected, string subjectsJson)
    {
        string[] actual = JsonSerializer.Deserialize<string[]>(subjectsJson) ?? [];
        if (expected is not { Length: 5 } || actual.Length != expected.Length || actual[0] != "files"
            || actual.Any(string.IsNullOrWhiteSpace) || actual.Distinct(StringComparer.Ordinal).Count() != actual.Length
            || !actual.Order(StringComparer.Ordinal).SequenceEqual(expected, StringComparer.Ordinal))
        {
            throw new InvalidDataException("Signing subjects differ from the sealed package catalog.");
        }

        return actual;
    }
}
