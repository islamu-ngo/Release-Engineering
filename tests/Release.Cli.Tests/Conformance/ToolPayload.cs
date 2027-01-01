using System.IO.Compression;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Architecture;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;

namespace Release.Cli.Tests.Conformance;

internal static class ToolPayload
{
    public static async Task<PreflightBinary> PublishAsync(ActionWorkspace work, FixtureRepository repo)
    {
        string version = repo.Version;
        string source = Path.Combine(repo.Output, "producer");
        using ActionWorkspace producer = new();
        string revision = (await producer.RunAsync("git", ["rev-parse", "--verify", "HEAD"], work.Root)).StandardOut.Trim();
        await Assert.That((await producer.RunAsync("git", ["status", "--porcelain", "--untracked-files=all"], work.Root)).StandardOut).IsEmpty();
        await producer.RunAsync("git", ["clone", "--quiet", "--no-local", "--no-tags", "--no-checkout", work.Root, source]);
        await producer.RunAsync("git", ["checkout", "--detach", revision], source);
        if ((await producer.RunAsync("git", ["rev-parse", "--verify", "HEAD"], source)).StandardOut.Trim() != revision)
        {
            throw new InvalidDataException("producer revision");
        }

        var inputs = ProductImagePolicy.Inputs.Read(source);
        await producer.RunAsync("git", ["-c", "user.name=Publisher", "-c", "user.email=producer@example.invalid",
            "tag", "-a", $"v{version}", "-m", "Private build context"], source);
        string tag = $"refs/tags/v{version}";
        producer.Env["GITHUB_REF"] = tag;
        producer.Env["TAG_OBJECT"] = (await producer.RunAsync("git", ["rev-parse", tag], source)).StandardOut.Trim();
        producer.Env["RELEASE_VERSION"] = version;
        producer.Env["STAGE"] = repo.Stage;
        string cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } configured
            ? Path.GetFullPath(configured, work.Root)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        if (!Directory.Exists(cache))
        {
            throw new InvalidDataException("Provision the producer's NuGet cache before full conformance.");
        }

        // Use the pre-provisioned cache for this build and the host's nested pack/publish restores.
        // RID-specific restore keeps its separate lock file and property override from Directory.Build.props.
        producer.Env["NUGET_PACKAGES"] = producer.Env["RestoreSources"] = cache;
        producer.Env["RestoreLockedMode"] = "true";
        const string hostProject = "eng/automation/Release.Build/Release.Build.csproj";
        string host = Path.Combine(source, "eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll");
        await producer.RunAsync("dotnet", ["build", hostProject, "-c", "Release", "-m:1", "-nr:false",
            "-p:RestoreLockedMode=true", "--verbosity", "quiet"], source);
        await producer.RunAsync("dotnet", [host, "package"], source);
        var expected = PackageCensus.Expectations.Read(source, inputs);
        await StandaloneInventory.VerifyAsync(repo.Stage, repo.Stage, version, revision);
        if (version == FixtureRepository.Next)
        {
            await StandaloneInventory.VerifyTransitionAsync(repo.Stage, repo.Stage,
                Path.Combine(work.Path, FixtureRepository.First, "stage"), revision);
        }

        string package = Path.Combine(repo.Stage, $"ISLAMU.Release.{version}.nupkg");
        await ToolInstall.VerifyAsync(package, version, revision, expected);
        await Assert.That((await producer.RunAsync("git", ["status", "--porcelain"], source)).StandardOut).IsEmpty();
        string archive = Path.Combine(repo.Stage, $"islamu-release-cli-{version}-linux-x64.tar.gz");
        await producer.RunAsync("tar", ["-xzf", archive], repo.Output);
        string executable = Path.Combine(repo.Output, "islamu-release");
        await Assert.That((await producer.RunAsync(executable, ["--version"])).StandardOut.Trim()).IsEqualTo($"{version}+{revision}");
        await producer.RunAsync("dotnet", [host, "binary-smoke", executable], source);
        return new(executable, archive, revision, PreflightBinary.Hash(executable), PreflightBinary.Hash(archive));
    }

    public static async Task CompactAsync(ActionWorkspace work, FixtureRepository repo)
    {
        Directory.CreateDirectory(repo.Stage);
        string file = Path.Combine(repo.Output, "fixture.txt");
        await File.WriteAllTextAsync(file, $"Transport fixture {repo.Version}\n");
        List<string> predicates = [];
        foreach (string rid in new[] { "linux-arm64", "linux-x64", "osx-arm64" })
        {
            string name = $"islamu-release-cli-{repo.Version}-{rid}.tar.gz";
            await work.RunAsync("tar", ["-czf", Path.Combine(repo.Stage, name), "fixture.txt"], repo.Output);
            predicates.Add(name);
        }

        string windows = $"islamu-release-cli-{repo.Version}-win-x64.zip";
        predicates.Add(windows);
        foreach (string name in new[] { windows, $"ISLAMU.Release.{repo.Version}.nupkg" })
        {
            await using var zip = await ZipFile.OpenAsync(Path.Combine(repo.Stage, name), ZipArchiveMode.Create);
            await zip.CreateEntryFromFileAsync(file, "fixture.txt");
        }

        work.Env["SBOM_FILES"] = string.Join('\n', predicates);
    }
}
