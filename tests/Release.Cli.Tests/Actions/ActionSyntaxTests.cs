using TUnit.Core;

namespace Release.Cli.Tests.Actions;

[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class ActionSyntaxTests
{
    [Test]
    public async Task RunnerEntrypoints_ParseWithBash()
    {
        using var work = new ActionWorkspace();
        var scripts = Directory.EnumerateFiles(Path.Combine(work.Root, "actions"), "*.sh", SearchOption.AllDirectories);
        foreach (string script in scripts.Append(Path.Combine(work.Root, ".githooks/commit-msg")))
        {
            await work.RunAsync("bash", ["-n", script]);
        }
    }
}
