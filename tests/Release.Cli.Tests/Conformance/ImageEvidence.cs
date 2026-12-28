using System.Text.Json;
using System.Text.Json.Nodes;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;

namespace Release.Cli.Tests.Conformance;

internal sealed record ImageEvidence(string Name, string Digest, string[] References)
{
    public const string Catalog = "release-images.v1.json";

    public static async Task<ImageEvidence[]> StageAsync(FixtureRepository repo)
    {
        if (repo.Shape == "ToolDistribution")
        {
            return [];
        }

        JsonArray images = [];
        foreach (string row in await File.ReadAllLinesAsync(Path.Combine(repo.Data, "inputs", repo.Version, "images.txt")))
        {
            string[] fields = row.Split(' ');
            string digest = "sha256:" + new string(fields[1].Single(), 64);
            images.Add(new JsonObject
            {
                ["imageName"] = fields[0],
                ["digest"] = digest,
                ["canonicalReferences"] = JsonSerializer.SerializeToNode(fields.Skip(2)
                    .Select(host => $"{host}/islamu-ngo/fixture-{fields[0]}@{digest}")),
            });
        }

        JsonObject catalog = new()
        {
            ["schemaVersion"] = 1,
            ["version"] = repo.Version,
            ["commitOid"] = repo.Head,
            ["images"] = images,
        };
        await File.WriteAllTextAsync(Path.Combine(repo.Stage, Catalog), catalog.ToJsonString());

        string[] lines = await File.ReadAllLinesAsync(Path.Combine(repo.Data, "expected", $"{repo.Version}.txt"));
        return lines.Select(row =>
        {
            string name = row.Split(' ')[0];
            string digest = $"sha256:{new string(row[^1], 64)}";
            string path = $"/islamu-ngo/fixture-{name}@{digest}";
            string primary = "ghcr.io" + path;
            return new ImageEvidence(name, digest, repo.Shape == "ContainerPlatform"
                ? [primary, "registry.example.invalid" + path] : [primary]);
        }).ToArray();
    }

    public static async Task VerifyAsync(string seal, ImageEvidence[] expected)
    {
        JsonArray actual = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(seal, Catalog)))!["images"]!.AsArray();
        await Assert.That(Matches(actual)).IsTrue();
        JsonArray trial = actual.DeepClone().AsArray();
        var first = trial[0]!;
        var refs = first["canonicalReferences"]!.AsArray();
        string original = refs[0]!.GetValue<string>();
        refs[0] = original.Split('@')[0] + ":latest";
        await Assert.That(Matches(trial)).IsFalse();
        refs[0] = original.Replace("ghcr.io", "unapproved.invalid", StringComparison.Ordinal);
        await Assert.That(Matches(trial)).IsFalse();
        refs[0] = original;
        refs.Add(original);
        await Assert.That(Matches(trial)).IsFalse();
        refs.RemoveAt(refs.Count - 1);
        ReplaceDigest(first, expected.Length > 1 ? expected[1].Digest : "sha256:" + new string('5', 64));
        if (expected.Length > 1)
        {
            ReplaceDigest(trial[1]!, expected[0].Digest);
        }

        await Assert.That(Matches(trial)).IsFalse();

        bool Matches(JsonArray rows) => rows.Count == expected.Length && rows.Zip(expected).All(pair =>
            (string?)pair.First?["imageName"] == pair.Second.Name && (string?)pair.First?["digest"] == pair.Second.Digest
            && pair.First?["canonicalReferences"]?.AsArray().Select(reference => (string?)reference)
                .SequenceEqual(pair.Second.References, StringComparer.Ordinal) == true);
    }

    private static void ReplaceDigest(JsonNode image, string digest)
    {
        image["digest"] = digest;
        var references = image["canonicalReferences"]!.AsArray();
        for (int i = 0; i < references.Count; i++)
        {
            references[i] = references[i]!.GetValue<string>().Split('@')[0] + "@" + digest;
        }
    }
}
