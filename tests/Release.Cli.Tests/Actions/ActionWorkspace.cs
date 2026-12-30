using Release.Cli.Tests.Fixtures;
using IOPath = System.IO.Path;

namespace Release.Cli.Tests.Actions;

internal sealed class ActionWorkspace : IDisposable
{
    private readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("action-");
    private readonly ProcessRunner _runner = new();

    public ActionWorkspace()
    {
        Root = RepositoryLayout.FindRoot();
        Env["RUNNER_TEMP"] = Path;
        Env["GITHUB_OUTPUT"] = Output;
    }

    public string Path => _scratch.FullName;
    public string Root { get; }
    public string Output => IOPath.Combine(Path, "output");
    public string BuildHost => IOPath.Combine(Root, "eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll");
    public Dictionary<string, string?> Env { get; } = new(StringComparer.Ordinal)
    {
        ["GH_TOKEN"] = "offline",
        ["GITHUB_TOKEN"] = null,
        ["GIT_CONFIG_GLOBAL"] = "/dev/null",
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["SSH_AUTH_SOCK"] = null,
    };

    public void UsePreparationHost()
    {
        // The project reference builds a framework-dependent apphost. This exercises the
        // fixed launch path without an SDK on PATH, not the runner's self-contained publish.
        string cache = _scratch.CreateSubdirectory("runner tools").FullName;
        string destination = Directory.CreateDirectory(IOPath.Combine(cache, "islamu")).FullName;
        string source = IOPath.GetDirectoryName(BuildHost) ?? throw new DirectoryNotFoundException();
        File.Copy(IOPath.Combine(source, "Release.Build"), IOPath.Combine(destination, "release-build"));
        foreach (string file in new[] { "Release.Build.dll", "Release.Build.deps.json", "Release.Build.runtimeconfig.json", "YamlDotNet.dll" })
        {
            File.Copy(IOPath.Combine(source, file), IOPath.Combine(destination, file));
        }

        Env["RUNNER_TOOL_CACHE"] = cache;
    }

    public void UseTransport(string command)
    {
        string peer = IOPath.Combine(Root, "tests/TestChild/bin/Release/net10.0/TestChild");
        if (!File.Exists(peer) || (OperatingSystem.IsLinux() && !File.GetUnixFileMode(peer).HasFlag(UnixFileMode.UserExecute)))
        {
            throw new FileNotFoundException("Build the offline transport fixture before testing.", peer);
        }

        string bin = _scratch.CreateSubdirectory("bin").FullName;
        File.CreateSymbolicLink(IOPath.Combine(bin, command), peer);
        Env["PATH"] = bin + IOPath.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        Env["RELEASE_TEST_TOOL"] = command;
    }

    public Task<ProcessExecutionResult> RunAsync(string executable, string[] arguments, string? directory = null, int expectedExit = 0) =>
        RunAsync(executable, arguments, ExitExpectation.Exact(expectedExit), directory);

    public async Task<ProcessExecutionResult> RunAsync(string executable, string[] arguments, ExitExpectation expectation, string? directory = null)
    {
        var result = await _runner.RunAsync(new(executable, arguments, directory ?? Root, Env, Timeout: TimeSpan.FromMinutes(5)));
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"Action fixture child failed: {result.Failure.Code}.");
        }

        var process = result.Value ?? throw new InvalidOperationException("Action fixture child returned no process result.");
        expectation.Require(process.ExitCode);
        return process;
    }

    public void Dispose() => _scratch.Delete(recursive: true);
}
