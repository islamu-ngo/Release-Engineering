using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed partial class PreflightTests
{
    private const string Other = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string PinError = "Pin the Action revision";
    private const string ReleaseError = "Release already published, incompatible draft or release lookup failed";
    private static readonly Lazy<ActionWorkspace> Publisher = new();
    private static PreflightBinary? _published;
    private static PreflightBinary Binary => _published ?? throw new InvalidOperationException("CLI was not published.");

    [Before(HookType.Class)]
    public static async Task PublishAsync()
    {
        if (OperatingSystem.IsLinux())
        {
            _published = await PreflightBinary.PublishAsync(Publisher.Value);
        }
    }

    [After(HookType.Class)]
    public static void Cleanup()
    {
        if (Publisher.IsValueCreated)
        {
            Publisher.Value.Dispose();
        }
    }

    [Test]
    public async Task TrimmedBinary_ValidatesCommitsToolsAndConsumerSmoke()
    {
        using var work = new ActionWorkspace();
        await work.RunAsync(Binary.Executable, ["--version"]);
        string message = Path.Combine(work.Path, "commit.msg");
        await File.WriteAllTextAsync(message, "feat(cli): verify trimmed single-file binary\n");
        await work.RunAsync(Binary.Executable, ["preflight-commit", message]);
        await File.WriteAllTextAsync(message, "invalid\n");
        var refusal = await work.RunAsync(Binary.Executable, ["preflight-commit", message], expectedExit: 2);
        await Assert.That(refusal.StandardError.StartsWith("[commit_format_invalid] ", StringComparison.Ordinal)).IsTrue();
        await work.RunAsync(Binary.Executable, ["verify-tools", "--tools", "git-cliff,oasdiff"]);
        await work.RunAsync("dotnet", [work.BuildHost, "binary-smoke", Binary.Executable]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SigningRefusal_DoesNotAcceptUnrelatedChildFailure(bool crash)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.Seal();
        await release.RejectAsync("missing.zip", SigningRelease.SubjectRefusal);

        // Fail before subject validation. Both paths leave GITHUB_OUTPUT empty.
        string bin = Directory.CreateDirectory(Path.Combine(work.Path, "bin")).FullName;
        string child = Path.Combine(bin, "mktemp");
        if (crash)
        {
            work.UseTransport("mktemp");
            work.Env["RELEASE_TEST_TOOL"] = "curl";
            work.Env["TAG"] = null; // Unhandled missing fixture input in GitHubTransport.
        }
        else
        {
            File.CreateSymbolicLink(child, "/usr/bin/false");
            work.Env["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        }

        await work.RunAsync(child, ["-d", Path.Combine(work.Path, "sign.XXXXXXXX")], work.Path,
            expectedExit: crash ? 134 : 1);
        await Assert.That(async () => await release.RejectAsync("missing.zip", SigningRelease.SubjectRefusal)).Throws<InvalidOperationException>();
        await Assert.That(new FileInfo(work.Output).Length).IsEqualTo(0L);
    }

    [Test]
    public async Task SigningRefusal_DoesNotAcceptAnotherRefusalCategory()
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.Seal();
        work.Env["GITHUB_REF_TYPE"] = "branch";

        await Assert.That(async () => await release.RejectAsync("missing.zip", SigningRelease.SubjectRefusal))
            .Throws<InvalidOperationException>();
        await release.RejectAsync("missing.zip", SigningRelease.CallerRefusal);
    }

    [Test]
    public async Task UnexpectedChildExit_DoesNotDiscloseDiagnosticPayload()
    {
        using var work = new ActionWorkspace();
        string child = Path.Combine(work.Root, "tests/TestChild/bin/Release/net10.0/TestChild");
        const string marker = "private-child-diagnostic";
        var error = await Assert.That(async () =>
        {
            await work.RunAsync(child, ["diagnostic", marker], expectedExit: 1);
        }).Throws<InvalidOperationException>();
        await Assert.That(error?.Message).DoesNotContain(marker);
    }

    [Test]
    public async Task Standalone_VerifiesSignedTagWithoutSdkOnPath()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        string bin = Path.Combine(work.Path, "bin");
        string[] tools = ["bash", "git", "ssh-keygen", "jq", "mktemp", "tee", "sha256sum", "tar", "gzip", "chmod"];
        foreach (string tool in tools)
        {
            File.CreateSymbolicLink(Path.Combine(bin, tool), Path.Combine("/usr/bin", tool));
        }

        work.Env["PATH"] = bin;
        string[] output = await fixture.RunAsync();
        await Assert.That(output).Contains($"tag-object={fixture.TagObject}");
        await Assert.That(output).Contains($"commit={fixture.Commit}");
        await Assert.That(output).Contains("mirror=false");
    }

    [Test]
    [Arguments("GITHUB_REF", "refs/tags/v1.0.1", "git_tag_not_annotated")]
    [Arguments("GITHUB_REF", "refs/tags/v1.0.2", "git_tag_signature_invalid")]
    [Arguments("RELEASES", """[[],[{"tag_name":"v0.1.0","draft":false}]]""", ReleaseError)]
    [Arguments("RELEASES", """[{"message":"unexpected"}]""", ReleaseError)]
    [Arguments("RELEASES", "[[{\"tag_name\":\"v0.1.0\",\"draft\":false}]]\n[[]]", ReleaseError)]
    [Arguments("CLI_REVISION", "", "reviewed CLI commit")]
    [Arguments("CLI_ARCHIVE_SHA256", "", PinError)]
    [Arguments("CLI_ACTION_REF", Other, PinError)]
    [Arguments("CLI_MODE", "tool", "cli-mode must be source or standalone")]
    [Arguments("REGISTRY", "docker.io", "Provide a valid secondary registry")]
    public async Task Preflight_RejectsInvalidInputsBeforeWritingOutputs(string variable, string value, string diagnostic)
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        work.Env[variable] = value;
        await fixture.RunAsync(diagnostic);
    }

    [Test]
    public async Task Preflight_RejectsRemoteRefMovedToCommit()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        work.Env["REMOTE_TAG"] = fixture.Commit;
        await fixture.RunAsync("Could not confirm the remote tag object");
    }

    [Test]
    public async Task Preflight_EnablesFullyConfiguredMirror()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        work.Env["REGISTRY"] = "docker.io";
        work.Env["REGISTRY_USER"] = "example";
        await Assert.That(await fixture.RunAsync()).Contains("mirror=true");
    }

    [Test]
    public async Task Standalone_RejectsBinaryFromDifferentProducerRevision()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        work.Env["CLI_ACTION_REF"] = Other;
        work.Env["CLI_REVISION"] = Other;
        await fixture.RunAsync("producer revision mismatch");
    }

    [Test]
    [Arguments("CLI_SHA256", "GITHUB_SHA", PinError)]
    [Arguments("CLI_ARCHIVE_SHA256", "CLI_SHA256", "archive digest mismatch")]
    [Arguments("CLI_SHA256", "CLI_ARCHIVE_SHA256", "executable digest mismatch")]
    public async Task Standalone_RequiresIndependentDigests(string target, string replacement, string diagnostic)
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        work.Env[target] = work.Env[replacement];
        await fixture.RunAsync(diagnostic);
    }

    [Test]
    public async Task Standalone_RejectsLostExecutableMode()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        string archive = Path.Combine(work.Path, "lost.tar.gz");
        await work.RunAsync("tar", ["--mode=0644", "-czf", archive, "-C", Path.GetDirectoryName(Binary.Executable)
            ?? throw new InvalidOperationException("Missing publish directory."), "islamu-release"]);
        work.Env["CLI_ARCHIVE"] = archive;
        work.Env["CLI_ARCHIVE_SHA256"] = PreflightBinary.Hash(archive);
        await fixture.RunAsync("single executable");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Standalone_RejectsSubstitutionBeforeStartingTheExecutable(bool prepare)
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        string substitute = Path.Combine(work.Path, "islamu-release");
        File.Copy(Path.Combine(work.Path, "bin", "gh"), substitute);
        string archive = Path.Combine(work.Path, "sub.tar.gz");
        await work.RunAsync("tar", ["-czf", archive, "-C", work.Path, "islamu-release"]);
        work.Env["CLI_ARCHIVE"] = archive;
        work.Env["CLI_ARCHIVE_SHA256"] = PreflightBinary.Hash(archive);

        // The isolated TestChild apphost traces startup even without its adjacent DLL.
        // Prove the witness works before relying on its absence in the rejection path.
        string trace = Path.Combine(work.Path, "executed");
        work.Env["DOTNET_HOST_TRACE"] = "1";
        work.Env["DOTNET_HOST_TRACEFILE"] = trace;
        await work.RunAsync(substitute, ["--version"], ExitExpectation.NonZero);
        await Assert.That(await File.ReadAllTextAsync(trace)).Contains("TestChild.dll");
        File.Delete(trace);
        if (prepare)
        {
            fixture.UsePreparation();
            UsePreparationPath(work);
        }

        await fixture.RunAsync("executable digest mismatch");
        if (prepare)
        {
            string launches = await File.ReadAllTextAsync(trace);
            await Assert.That(launches).Contains("Release.Build.dll");
            await Assert.That(launches).DoesNotContain("TestChild.dll");
            await Assert.That(Directory.EnumerateFileSystemEntries(fixture.Stage).Any()).IsFalse();
        }
        else
        {
            await Assert.That(File.Exists(trace)).IsFalse();
        }
    }

    [Test]
    [Arguments("CLI_ACTION_REPOSITORY", "other/repo")]
    [Arguments("GITHUB_WORKFLOW_SHA", Other)]
    [Arguments("CLI_REVISION", Other)]
    public async Task Source_RequiresMatchingApprovalWorkflowAndRepository(string variable, string value)
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UseSource();
        work.Env[variable] = value;
        await fixture.RunAsync("approved source");
    }

    [Test]
    public async Task Source_RejectsCheckoutDifferentFromApprovedWorkflow()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UseSource();
        work.Env["CLI_REVISION"] = Other;
        work.Env["GITHUB_WORKFLOW_SHA"] = Other;
        await fixture.RunAsync("approved source");
    }

    [Test]
    public async Task Source_RequiresFreshCheckoutBeforeBuildingApprovedRevision()
    {
        using var work = new ActionWorkspace();
        var fixture = await CreateAsync(work);
        fixture.UseSource();
        string targets = Path.Combine(fixture.Checkout, "Directory.Build.targets");
        await File.WriteAllTextAsync(targets, string.Empty);
        await fixture.RunAsync("fresh source checkout");
        File.Delete(targets);
        await Assert.That(await fixture.RunAsync()).Contains($"tag-object={fixture.TagObject}");
    }

    private static async Task<PreflightFixture> CreateAsync(ActionWorkspace work)
    {
        PreflightFixture fixture = new(work);
        await fixture.InitializeAsync(Binary);
        return fixture;
    }
}
