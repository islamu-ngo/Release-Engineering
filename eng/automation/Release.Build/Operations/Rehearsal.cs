using System.Text.Json;

namespace Release.Build.Operations;

internal static class Rehearsal
{
    public static async Task RunAsync(string root, string scratch, string version)
    {
        if (!ConsumerSmoke.PackageVersion().IsMatch(version))
        {
            throw new InvalidDataException("Expected a release version without build metadata.");
        }

        string stage = Path.Combine(scratch, "stage");
        string outputs = Path.Combine(scratch, "outputs");
        Dictionary<string, string?> environment = new()
        {
            ["RUNNER_TEMP"] = scratch,
            ["STAGE"] = stage,
            ["GITHUB_OUTPUT"] = outputs,
            ["GITHUB_ACTION_PATH"] = Path.Combine(root, "actions", "prepare-and-seal"),
            ["RELEASE_VERSION"] = version,
            ["RELEASE_DIR"] = $"eng/release/inputs/{version}",
            ["CLI_MODE"] = "source",
            ["DRY_RUN"] = "true",
            ["NFPM_CONFIG"] = null,
            ["NFPM_FORMATS"] = null,
            ["MinVerVersionOverride"] = version,
        };
        BuildProcess process = new(root, environment);
        string commit = await process.RunAsync("git", ["rev-parse", "HEAD"]);
        environment["RELEASE_COMMIT"] = commit;
        await process.RunAsync("bash", ["eng/release/package-cli.sh"]);
        await ConsumerSmoke.RunAsync(root, scratch, Path.Combine(stage, $"ISLAMU.Release.{version}.nupkg"));
        environment["SBOM_FILES"] = await File.ReadAllTextAsync(Path.Combine(scratch, "sbom-files"));
        await process.RunAsync("bash", ["actions/prepare-and-seal/prepare.sh"]);

        Dictionary<string, string> result = File.ReadLines(outputs)
            .Select(line => line.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        if (!result.TryGetValue("directory", out string? directory) || !Directory.Exists(directory)
            || !result.TryGetValue("subjects", out string? subjectsJson))
        {
            throw new InvalidDataException("Preparation did not produce the sealed directory and subject plan.");
        }

        await process.RunAsync("dotnet", ["src/Release.Cli/bin/Release/net10.0/Release.Cli.dll", "verify-checksums",
            "--directory", directory, "--version", version, "--tag", $"v{version}", "--commit", commit]);
        await new BuildProcess(directory, environment).RunAsync("sha256sum", ["--strict", "--check", "SHA256SUMS"]);
        string[] subjects = ValidateSubjects(directory, subjectsJson, version);
        using JsonDocument seal = ReadDocument(directory, "release-artifact-manifest.v1.json");
        string repository = seal.RootElement.GetProperty("repositorySlug").GetString()
            ?? throw new InvalidDataException("Missing sealed repository identity.");
        environment["GITHUB_REPOSITORY"] = repository;
        environment["GITHUB_SHA"] = commit;
        environment["GITHUB_REF_TYPE"] = "tag";
        environment["GITHUB_REF_NAME"] = $"v{version}";
        environment["GITHUB_REF"] = $"refs/tags/v{version}";
        environment["GITHUB_WORKFLOW_REF"] = $"{repository}/.github/workflows/release.yml@refs/tags/v{version}";
        environment["DIRECTORY"] = directory;
        foreach (string subject in subjects)
        {
            environment["SUBJECT"] = subject;
            await process.RunAsync("bash", ["actions/sign-and-attest/subjects.sh"]);
            Console.WriteLine($"Validated signing subject: {subject}");
        }

        Console.WriteLine($"rehearsal_ok version={version} packages=5 sboms=4 subjects={subjects.Length}");
    }

    private static string[] ValidateSubjects(string directory, string subjectsJson, string version)
    {
        using JsonDocument context = ReadDocument(directory, "release-context.v1.json");
        if (context.RootElement.GetProperty("version").GetString() != version
            || string.IsNullOrWhiteSpace(context.RootElement.GetProperty("baselineStatus").GetString())
            || new FileInfo(Path.Combine(directory, "release-notes.md")).Length == 0)
        {
            throw new InvalidDataException("Missing release notes or invalid release context.");
        }

        using JsonDocument manifest = ReadDocument(directory, "release-packages.v1.json");
        JsonElement packages = manifest.RootElement.GetProperty("packages");
        HashSet<string> expected = new(StringComparer.Ordinal) { "files" };
        foreach (JsonElement package in packages.EnumerateArray())
        {
            if (package.TryGetProperty("sbomFileName", out JsonElement sbom) && sbom.ValueKind == JsonValueKind.String)
            {
                expected.Add(package.GetProperty("fileName").GetString() ?? throw new InvalidDataException("Missing package name."));
            }
        }

        string[] subjects = JsonSerializer.Deserialize<string[]>(subjectsJson) ?? [];
        if (packages.GetArrayLength() != 5 || expected.Count != 5 || subjects.Length != 5
            || subjects[0] != "files" || !expected.SetEquals(subjects))
        {
            throw new InvalidDataException("Expected five packages, four paired SBOMs and five distinct signing subjects.");
        }

        return subjects;
    }

    private static JsonDocument ReadDocument(string directory, string name) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, name)));
}
