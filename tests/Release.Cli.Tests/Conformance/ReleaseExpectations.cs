using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;

namespace Release.Cli.Tests.Conformance;

internal sealed class ReleaseExpectations(FixtureRepository repo, ImageEvidence[] images)
{
    private bool First => repo.Version == FixtureRepository.First;
    private bool Changed => !First && repo.Shape != "ToolDistribution";
    private string Expected => Path.Combine(repo.Data, "expected");
    private readonly List<string> _packages = [];
    public List<string> Predicates { get; } = [];
    public string[] Subjects => ["files", .. Predicates, .. images.SelectMany(image => image.References)];

    public async Task CheckAsync(string seal)
    {
        await CheckPackagesAsync(seal);
        if (images.Length != 0)
        {
            await ImageEvidence.VerifyAsync(seal, images);
        }

        string[] families = ["configuration", "definition-store", "json-schemas", "migrations", "openapi"];
        int[] counts = repo.Shape switch
        {
            "ContainerPlatform" => [1, 0, 0, First ? 1 : 2, 1],
            "HybridApplication" => [0, First ? 1 : 2, 1, 0, 0],
            "ToolDistribution" => [0, 0, 0, 0, 0],
            _ => throw new InvalidDataException(repo.Shape),
        };
        JsonArray coverage = [];
        List<string> lines = [];
        foreach (var (family, count) in families.Zip(counts))
        {
            string state = count == 0 ? "disabled" : "compared";
            coverage.Add(new JsonObject { ["family"] = family, ["state"] = state, ["targetCount"] = count });
            lines.Add($"- `{family}={state}:{count}`" + (First && count == 1 ? " — unchanged" : ""));
        }

        JsonObject comparison = new()
        {
            ["schemaVersion"] = 1,
            ["baselineStatus"] = First ? "initial-release" : "tag-anchored",
            ["baseCommitOid"] = repo.Base,
            ["headCommitOid"] = repo.Head,
            ["hasBreakingChanges"] = false,
            ["coverage"] = coverage,
            ["changes"] = Changed ? JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Expected, "changes.json"))) : new JsonArray(),
        };
        var actual = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(seal, "contract-diff.v1.json")));
        await Assert.That(JsonNode.DeepEquals(actual, comparison)).IsTrue();
        await CheckNotesAsync(seal, string.Join('\n', lines));
    }

    private async Task CheckPackagesAsync(string seal)
    {
        string catalog = Path.Combine(seal, "release-packages.v1.json");
        var document = JsonNode.Parse(await File.ReadAllTextAsync(catalog))!;
        await Assert.That((string?)document["version"]).IsEqualTo(repo.Version);
        await Assert.That((string?)document["commitOid"]).IsEqualTo(repo.Head);
        var packages = document["packages"]!.AsArray();
        string[] rows = repo.Shape == "ContainerPlatform" ? [] : await File.ReadAllLinesAsync(Path.Combine(Expected, "packages.txt"));
        await Assert.That(packages.Count).IsEqualTo(rows.Length);
        foreach (var (line, package) in rows.Zip(packages))
        {
            string[] fields = line.Replace("{version}", repo.Version, StringComparison.Ordinal).Split(' ');
            string name = fields[4];
            string source = Path.Combine(repo.Stage, name);
            string hash = PreflightBinary.Hash(source);
            string[] keys = ["id", "surface", "rid", "format", "fileName", "sha256"];
            await Assert.That(string.Join(' ', keys.Select(key => (string?)package![key])))
                .IsEqualTo(string.Join(' ', fields) + " " + hash);
            await Assert.That((long)package!["sizeBytes"]!).IsEqualTo(new FileInfo(source).Length);
            _packages.Add("|`" + string.Join("`|`", fields) + $"`|`{hash}`|");
            if (fields[0] == "nuget-tool")
            {
                await Assert.That(package["sbomFileName"]).IsNull();
                continue;
            }

            Predicates.Add(name);
            await Assert.That((string?)package["sbomFileName"]).IsEqualTo(name + ".cdx.json");
            await Assert.That((string?)package["sbomSha256"]).IsEqualTo(PreflightBinary.Hash(source + ".cdx.json"));
            await Assert.That((long)package["sbomSizeBytes"]!).IsEqualTo(new FileInfo(source + ".cdx.json").Length);
        }
    }

    private async Task CheckNotesAsync(string seal, string coverage)
    {
        List<string> sections = [];
        if (Changed)
        {
            sections.Add((await File.ReadAllTextAsync(Path.Combine(Expected, "operator.md"))).TrimEnd());
            coverage += "\n\n" + (await File.ReadAllTextAsync(Path.Combine(Expected, "developer.md"))).TrimEnd();
        }

        if (images.Length != 0)
        {
            List<string> lines = [];
            foreach (var image in images)
            {
                lines.Add($"- **{image.Name}** (`{image.Digest}`)");
                lines.AddRange(image.References.Select(reference => $"- `{reference}`"));
            }

            sections.Add("### Verified Container Images\n\n" + string.Join('\n', lines));
        }

        if (_packages.Count != 0)
        {
            sections.Add("### Verified Packages\n\n|Package|Surface|RID|Format|File|SHA-256|\n|-------|-------|---|------|----|-------|\n"
                + string.Join('\n', _packages));
        }

        string fix = repo.Shape switch
        {
            "HybridApplication" => "allow fractional delays",
            "ContainerPlatform" => "restore health checks",
            _ => "correct verification output",
        };
        string summary = await File.ReadAllTextAsync(Path.Combine(repo.Data, "inputs", repo.Version, "summary.md"));
        string template = await File.ReadAllTextAsync(Path.Combine(repo.Data, "..", First ? "initial.md" : "subsequent.md"));
        string parent = await repo.GitAsync("rev-parse", "HEAD^");
        string expected = template.Replace("{shape}", repo.Shape, StringComparison.Ordinal)
            .Replace("{summary}", summary.Trim(), StringComparison.Ordinal)
            .Replace("{fix}", fix, StringComparison.Ordinal)
            .Replace("{base}", repo.Base, StringComparison.Ordinal)
            .Replace("{head}", repo.Head, StringComparison.Ordinal)
            .Replace("{short}", repo.Head[..12], StringComparison.Ordinal)
            .Replace("{archive}", parent[..12], StringComparison.Ordinal)
            .Replace("{assets}", string.Join("\n\n", sections), StringComparison.Ordinal)
            .Replace("{coverage}", coverage, StringComparison.Ordinal);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(seal, "release-notes.md"))).IsEqualTo(expected);
    }
}
