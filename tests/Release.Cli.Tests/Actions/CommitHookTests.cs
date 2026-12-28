using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class CommitHookTests
{
    [Test]
    public async Task Hook_DelegatesPathsWithSpacesWithoutReplacingTheUsersHook()
    {
        using ActionWorkspace work = new();
        string repo = Directory.CreateDirectory(Path.Combine(work.Path, "checkout with spaces")).FullName;
        await work.RunAsync("git", ["init", "--quiet"], repo);
        string hooks = Directory.CreateDirectory(Path.Combine(repo, "my hooks")).FullName;
        File.CreateSymbolicLink(Path.Combine(hooks, "commit-msg"), "/usr/bin/false");
        await work.RunAsync("git", ["config", "core.hooksPath", hooks], repo);
        string message = Path.Combine(repo, "commit message");
        string hook = Path.Combine(work.Root, ".githooks/commit-msg");
        await File.WriteAllTextAsync(message, "feat(cli): validate offline messages\n");
        var missing = await work.RunAsync(hook, [message], repo, expectedExit: 1);
        await Assert.That(missing.StandardError).Contains("Build Release.Cli");

        const string output = "src/Release.Cli/bin/Release/net10.0";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo, output))!);
        Directory.CreateSymbolicLink(Path.Combine(repo, output), Path.Combine(work.Root, output));
        Directory.CreateDirectory(Path.Combine(repo, "eng"));
        await work.RunAsync("cp", ["-R", Path.Combine(work.Root, "eng/release"), "eng/"], repo);
        var valid = await work.RunAsync(hook, [message], repo);
        await Assert.That(valid.StandardOut).Contains("preflight_commit_ok");
        await File.WriteAllTextAsync(message, "not a conventional commit\n");
        var invalid = await work.RunAsync(hook, [message], repo, expectedExit: 2);
        await Assert.That(invalid.StandardError).Contains("commit_format_invalid");
        var configured = await work.RunAsync("git", ["config", "core.hooksPath"], repo);
        await Assert.That(configured.StandardOut.Trim()).IsEqualTo(hooks);
        await work.RunAsync("git", ["hook", "run", "commit-msg", "--", message], repo, expectedExit: 1);
    }
}
