using System.Text.Json;
using System.Text.Json.Nodes;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Commands;

public sealed partial class RegistryRecoveryTests
{
    [Test]
    [Arguments("intact", "")]
    [Arguments("matrix-only", "Signing subjects differ from the sealed package catalog.")]
    [Arguments("replacement-rid", "Package and predicate roles differ from the reviewed distribution.")]
    [Arguments("predicate-on-nuget", "Expected a standalone archive and its paired SBOM.")]
    public async Task RegistryCandidate_RequiresReviewedRolesAndMatchingPreparationSubjects(string scenario, string refusal)
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("registry-roles-");
        try
        {
            string output = Path.Combine(temp.FullName, "output");
            await WriteFixtureAsync(temp.FullName, "1.2.3", ("A", DigestA), role: scenario);
            string[] subjects = scenario == "matrix-only"
                ? [.. Subjects.SkipLast(1), "islamu-release-cli-1.2.3-win-arm64.zip"] : Subjects;
            await Assert.That(subjects.Length).IsEqualTo(5);
            JsonObject needs = new() { ["preflight"] = Success(new() { ["version"] = "1.2.3", ["commit"] = Commit, ["tag-object"] = Tag }) };
            var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest("dotnet",
                ["eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll", "registry-candidate"],
                await RepositoryAsync(), EnvironmentVariables: new Dictionary<string, string?>
                {
                    ["GITHUB_REPOSITORY"] = "islamu-ngo/sample",
                    ["GITHUB_REF_NAME"] = "v1.2.3",
                    ["GITHUB_WORKFLOW_SHA"] = Commit,
                    ["GITHUB_RUN_ID"] = "1234",
                    ["GITHUB_RUN_ATTEMPT"] = "1",
                    ["SEALED_DIRECTORY"] = temp.FullName,
                    ["SEAL_ID"] = "101",
                    ["SEAL_DIGEST"] = SealDigest,
                    ["SIGNING_SUBJECTS"] = JsonSerializer.Serialize(subjects),
                    ["GITHUB_OUTPUT"] = output,
                    ["RELEASE_NEEDS"] = needs.ToJsonString(),
                }));
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.Value!.ExitCode).IsEqualTo(refusal.Length == 0 ? 0 : 1);
            await Assert.That(result.Value.StandardOut).IsEmpty();
            await Assert.That(result.Value.StandardError.TrimEnd('\r', '\n'))
                .IsEqualTo(refusal.Length == 0 ? "" : "Release.Build: " + refusal);
            if (refusal.Length != 0)
            {
                await Assert.That(File.Exists(output)).IsFalse();
                return;
            }

            string candidate = await File.ReadAllTextAsync(output);
            await Assert.That(candidate).StartsWith("candidate=");
            using JsonDocument document = JsonDocument.Parse(candidate["candidate=".Length..]);
            await Assert.That(document.RootElement.GetProperty("subjects").EnumerateArray().Select(value => value.GetString())
                .SequenceEqual(Subjects.Order(StringComparer.Ordinal), StringComparer.Ordinal)).IsTrue();
            await Assert.That(document.RootElement.GetProperty("packageSha256").GetString()).IsEqualTo(DigestA);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
