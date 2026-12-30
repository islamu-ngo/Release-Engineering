using System.Text;
using Release.Cli.Tests.Fixtures;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Contracts;

public sealed class CanonicalDocumentTests
{
    [Test]
    public async Task Preparation_FormatsGeneratedContextButPreservesRenderedContextBytes()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("canonical-");
        try
        {
            string release = root.CreateSubdirectory("release").FullName;
            string output = Path.Combine(root.FullName, "prepared");
            var pin = ResolvedToolLockEntry.Create("git-cliff", "1.0.0", "linux-x64",
                ("git-cliff", new string('a', 64)), ("archive.tar.gz", new string('b', 64)), "https://example.invalid/tool");
            PreparationRequest request = new(root.FullName,
                PolicyTestFixtures.CreateSampleReleaseConfig("sample/tool", "Café", "sample.checksums"),
                PolicyTestFixtures.CreateStandardPolicy(), PolicyTestFixtures.CreateCliScopeRegistry(),
                SemVerVersion.Parse("1.0.0").Value, release, null, null,
                PreparationDestination.Create(false, output).Value!, ToolPins.Create("linux-x64", [pin.Value!]).Value!);
            GitOid start = new(new string('a', 40));
            var manifest = ReleaseManifestInput.Create(request.Version, new DateOnly(2026, 1, 1), null, start, "Summary", [], []);
            var baseline = ReleaseBaseline.Resolve(manifest.Value!, null);
            var context = new ReleaseContextEvaluator(request.Config).Evaluate(baseline.Value!, [], []).Value!;
            var coverage = Enum.GetValues<ContractDiffFamily>().OrderBy(ContractDiffVocabulary.FamilyName, StringComparer.Ordinal)
                .Select(family => new ComparisonCoverage(family, CoverageState.Disabled, 0));
            var diff = ContractDiffDocument.Create(ComparisonOrigin.InitialRelease, null, start, coverage, []).Value!;
            byte[] rendered = "[ \r\n\t]"u8.ToArray();

            var result = await new PreparedOutput().WriteAsync(request, release, diff, context,
                new RenderedPublication(rendered, "Notes\n"), CancellationToken.None);

            await Assert.That(result.IsSuccess).IsTrue();
            const string expected = "{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"repositorySlug\": \"sample/tool\",\n" +
                "  \"repositoryDisplayName\": \"Caf\\u00E9\",\n" +
                "  \"version\": \"1.0.0\",\n" +
                "  \"tagName\": \"v1.0.0\",\n" +
                "  \"releaseLine\": \"1.0.x\",\n" +
                "  \"channel\": \"stable\",\n" +
                "  \"releaseDate\": \"2026-01-01\",\n" +
                "  \"baselineStatus\": \"initial-release\",\n" +
                "  \"baseCommitOid\": \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\n" +
                "  \"hasBreakingChanges\": false,\n" +
                "  \"hasFeatures\": false,\n" +
                "  \"publicCommitCount\": 0,\n" +
                "  \"breakingCommitCount\": 0,\n" +
                "  \"omittedCommitCount\": 0,\n" +
                "  \"rangeDisplayIds\": []\n}\n";
            byte[] generated = await File.ReadAllBytesAsync(Path.Combine(output, "release-context.v1.json"));
            await Assert.That(generated.SequenceEqual(Encoding.UTF8.GetBytes(expected))).IsTrue();
            byte[] captured = await File.ReadAllBytesAsync(Path.Combine(output, "release-rendering-context.v1.json"));
            await Assert.That(captured.SequenceEqual("[ \r\n\t]"u8.ToArray())).IsTrue();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
