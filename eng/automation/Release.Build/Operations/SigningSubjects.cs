using System.Text.Json;

namespace Release.Build.Operations;

internal static class SigningSubjects
{
    internal static string[] Expected(string version)
    {
        string prefix = $"islamu-release-cli-{version}-";
        return ["files", prefix + "linux-arm64.tar.gz", prefix + "linux-x64.tar.gz", prefix + "osx-arm64.tar.gz", prefix + "win-x64.zip"];
    }

    public static (string[] Subjects, int Packages, int Predicates) FromCatalog(JsonElement packages, string version)
    {
        string nuget = $"ISLAMU.Release.{version}.nupkg";
        List<string> predicates = [];
        bool foundNuget = false;
        foreach (JsonElement package in packages.EnumerateArray())
        {
            string? name = package.GetProperty("fileName").GetString();
            bool paired = package.TryGetProperty("sbomFileName", out JsonElement sbom) && sbom.ValueKind != JsonValueKind.Null;
            if (name == nuget && !paired && !foundNuget)
            {
                foundNuget = true;
                continue;
            }

            if (string.IsNullOrEmpty(name) || !paired || sbom.GetString() != name + ".cdx.json")
            {
                throw new InvalidDataException("Expected a standalone archive and its paired SBOM.");
            }

            predicates.Add(name);
        }

        string[] subjects = ["files", .. predicates.Order(StringComparer.Ordinal)];
        if (!foundNuget || !subjects.SequenceEqual(Expected(version), StringComparer.Ordinal))
        {
            throw new InvalidDataException("Package and predicate roles differ from the reviewed distribution.");
        }

        return (subjects, packages.GetArrayLength(), predicates.Count);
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
