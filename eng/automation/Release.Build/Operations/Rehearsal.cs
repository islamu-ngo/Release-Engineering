using System.Text.Json;

namespace Release.Build.Operations;

internal static class Rehearsal
{
    public static async Task<(string Seal, CliPackages Packages)> RunAsync(
        string root, string scratch, string version, bool sourceBootstrap = false)
    {
        string stage = Path.Combine(scratch, "stage");
        string outputs = Path.Combine(scratch, "outputs");
        // Rehearsal owns a private runner cache. Bind the current Build host, never the candidate CLI.
        string cache = Path.Combine(scratch, "runner-tools");
        string host = Path.Combine(Directory.CreateDirectory(Path.Combine(cache, "islamu")).FullName, "release-build");
        File.CreateSymbolicLink(host, Path.Combine(AppContext.BaseDirectory, "Release.Build"));
        Dictionary<string, string?> environment = new()
        {
            ["RUNNER_TEMP"] = scratch,
            ["RUNNER_TOOL_CACHE"] = cache,
            ["STAGE"] = stage,
            ["GITHUB_OUTPUT"] = outputs,
            ["GITHUB_ACTION_PATH"] = Path.Combine(root, "actions", "prepare-and-seal"),
            ["RELEASE_VERSION"] = version,
            ["RELEASE_DIR"] = $"eng/release/inputs/{version}",
            ["CLI_MODE"] = "standalone",
            ["ISLAMU_EXECUTION_PROFILE"] = "constrained",
            ["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["DOTNET_GCConserveMemory"] = "5",
            ["NFPM_CONFIG"] = null,
            ["NFPM_FORMATS"] = null,
            ["MinVerVersionOverride"] = version,
        };
        BuildProcess process = new(root, environment);
        string commit = await process.RunAsync("checkout", "git", ["rev-parse", "HEAD"]);
        environment["RELEASE_COMMIT"] = commit;
        environment["GITHUB_SHA"] = commit;
        environment["GITHUB_REF"] = $"refs/tags/v{version}";
        var packages = await CliPackages.CreateAsync(process, scratch, version);
        await ConsumerSmoke.RunAsync(root, scratch, Path.Combine(stage, $"ISLAMU.Release.{version}.nupkg"));
        string archive = Path.Combine(stage, $"islamu-release-cli-{version}-linux-x64.tar.gz");
        environment["CLI_REVISION"] = commit;
        environment["CLI_ACTION_REF"] = commit;
        environment["CLI_ARCHIVE"] = archive;
        environment["CLI_ARCHIVE_SHA256"] = (await process.RunAsync("archive-digest", "sha256sum", [archive])).Split(' ')[0];
        environment["CLI_SHA256"] = packages.MemberDigests["linux-x64"];
        environment["SBOM_FILES"] = "";
        if (sourceBootstrap)
        {
            string checkout = Path.Combine(scratch, "pristine");
            await process.RunAsync("source-clone", "git", ["clone", "--no-local", "--quiet", root, checkout]);
            environment["CLI_MODE"] = "source";
            environment["CLI_ACTION_REPOSITORY"] = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY");
            environment["MinVerVersionOverride"] = null;
            await new BuildProcess(checkout, environment).RunAsync("source-prepare", "bash", ["actions/prepare-and-seal/prepare.sh"]);
        }
        else
        {
            await process.RunAsync("standalone-prepare", "bash", ["actions/prepare-and-seal/prepare.sh"]);
        }

        Dictionary<string, string> result = File.ReadLines(outputs)
            .Select(line => line.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        if (!result.TryGetValue("directory", out string? directory) || !Directory.Exists(directory)
            || !result.TryGetValue("subjects", out string? subjectsJson))
        {
            throw new InvalidDataException("Preparation did not produce the sealed directory and subject plan.");
        }

        await process.RunAsync("verify-seal", "dotnet", [RuntimeClosure.CliAssembly, "verify-checksums",
            "--directory", directory, "--version", version, "--tag", $"v{version}", "--commit", commit]);
        await new BuildProcess(directory, environment).RunAsync("verify-digests", "sha256sum", ["--strict", "--check", "SHA256SUMS"]);
        var (subjects, packageCount, predicateCount) = ValidateSubjects(directory, subjectsJson, version);
        using JsonDocument seal = ReadDocument(directory, "release-artifact-manifest.v1.json");
        string repository = seal.RootElement.GetProperty("repositorySlug").GetString()
            ?? throw new InvalidDataException("Missing sealed repository identity.");
        environment["GITHUB_REPOSITORY"] = repository;
        environment["GITHUB_REF_TYPE"] = "tag";
        environment["GITHUB_REF_NAME"] = $"v{version}";
        environment["GITHUB_WORKFLOW_REF"] = $"{repository}/.github/workflows/release.yml@refs/tags/v{version}";
        environment["DIRECTORY"] = directory;
        foreach (string subject in subjects)
        {
            environment["SUBJECT"] = subject;
            await process.RunAsync("verify-subject", "bash", ["actions/sign-and-attest/subjects.sh"]);
            Console.WriteLine($"Validated signing subject: {subject}");
        }

        Console.WriteLine($"rehearsal_ok version={version} packages={packageCount} sboms={predicateCount} subjects={subjects.Length}");
        return (directory, packages);
    }

    private static (string[] Subjects, int Packages, int Predicates) ValidateSubjects(string directory, string subjectsJson, string version)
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
        var inventory = SigningSubjects.FromCatalog(packages, version);
        return (SigningSubjects.RequireMatch(inventory.Subjects, subjectsJson), inventory.Packages, inventory.Predicates);
    }

    private static JsonDocument ReadDocument(string directory, string name) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, name)));
}
