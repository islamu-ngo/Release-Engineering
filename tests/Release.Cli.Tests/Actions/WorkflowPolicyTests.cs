using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

[NotInParallel]
public sealed class WorkflowPolicyTests
{
    private const string Ci = ".github/workflows/ci.yml";
    private const string Container = ".github/workflows/_container-build.yml";
    private const string Audit = ".github/workflows/_workflow-security.yml";
    private const string Checkout = "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
    private const string Digest = "sha256:4cf58f1dfa57c73bc66db3e23b2890582243f1eb234a5621487d659225f1614f";
    private const string Job = "on: push\njobs:\n  check:\n    ";
    private const string Step = Job + "runs-on: ubuntu-latest\n    steps:\n      - ";
    private const string Run = Step + "run: echo ok";
    private const string Composite = "name: Check\ndescription: Check pins\nruns:\n  using: composite\n  steps:\n    - ";

    [Test]
    [Arguments(Ci, Step + "uses: " + Checkout + " # v7.0.1")]
    [Arguments(Ci, Step + "{uses: " + Checkout + "}")]
    [Arguments(Ci, Job + "uses: ./.github/workflows/_workflow-security.yml")]
    [Arguments(Ci, Job + "uses: $/.github/workflows/_workflow-security.yml")]
    [Arguments(Ci, Step + "uses: docker://ubuntu@" + Digest)]
    [Arguments("actions/test/nested/action.yaml", Composite + "uses: " + Checkout)]
    [Arguments(".github/actions/local/nested/action.yml", Composite + "uses: ./actions/test")]
    [Arguments("actions/local/data.yml", "- setting: value")]
    [Arguments(Container, "permissions: { contents: read, packages: write }\n" + Run)]
    [Arguments(Container, "permissions: {}\n" + Job + "permissions: {packages: write}\n    uses: ./.github/workflows/build.yml")]
    [Arguments(".github/workflows/release.yml", "permissions: { id-token: write }\n" + Run)]
    [Arguments(Audit, "permissions: { contents: read }\n" + Run)]
    [Arguments(Ci, "# python3 -m pip\n" + Step + "run: echo pipefail")]
    [Arguments("Dockerfile", "FROM --platform=linux/amd64 ubuntu@" + Digest + " AS build\nFROM build AS final")]
    [Arguments("Dockerfile", "FROM scratch")]
    public async Task Validate_AcceptsPolicyCompliantFiles(string path, string content)
    {
        using var work = new ActionWorkspace();
        Write(work, path, content);
        await work.RunAsync("dotnet", [work.BuildHost, "validate", work.Path]);
    }

    [Test]
    [Arguments(Ci, Job + "uses: $/../foreign")]
    [Arguments(Ci, Step + "uses: ./actions/../foreign")]
    [Arguments("actions/test/action.yml", Composite + "uses: actions/checkout@v4")]
    [Arguments("actions/test/nested/action.yaml", Composite + "\"uses\": \"actions/checkout@main\"")]
    [Arguments(".github/actions/local/nested/action.yml", Composite + "uses: actions/checkout@main")]
    [Arguments(Ci, Step + "uses: docker://ubuntu@sha256:abc")]
    [Arguments(Ci, Step + "uses: " + Checkout + "0")]
    [Arguments(Ci, Step + "{uses: actions/checkout@v4}")]
    [Arguments(Ci, Step + "uses: docker://ubuntu:latest")]
    [Arguments(Ci, Step + "uses: [" + Checkout + "]")]
    [Arguments(Ci, Step + "uses: \"" + Checkout + "\\n\"")]
    public Task Validate_RejectsUnsafeReferences(string path, string content) =>
        RejectAsync(path, content, "full commit SHA");

    [Test]
    [Arguments(Container, "permissions:\n  id-token: write")]
    [Arguments(Container, "permissions:\n  attestations: write")]
    [Arguments(Container, "permissions:\n  artifact-metadata: write")]
    [Arguments(Container, "permissions:\n  contents: write")]
    [Arguments(Container, "permissions: { \"id-token\": \"write\" }")]
    [Arguments(Container, "permissions: write-all")]
    [Arguments(Audit, "permissions: { id-token: write }")]
    [Arguments(Audit, "permissions: { packages: write }")]
    [Arguments(".github/workflows/workflow-security.yml", "permissions: write-all")]
    [Arguments(Audit, "")]
    [Arguments(Audit, "permissions: null")]
    public Task Validate_RestrictsAuditAndContainerDefaults(string path, string permissions) =>
        RejectAsync(path, permissions + "\n" + Run, permissions switch
        {
            "" => "missing explicit permissions",
            "permissions: null" or "permissions: write-all" => "expected a mapping",
            _ => "unsupported permission",
        });

    [Test]
    public Task Validate_RejectsJobEscalationDespiteSafeDefaults() =>
        RejectAsync(Container, "permissions: {}\n" + Job + "permissions: {id-token: write}\n    uses: ./.github/workflows/build.yml",
            "unsupported permission");

    [Test]
    [Arguments("run: pip install zizmor")]
    [Arguments("shell: python3\n        run: print(1)")]
    [Arguments("run: python3 -m pip install example")]
    [Arguments("run: |\n          python3.12 --version")]
    public Task Validate_RejectsPythonAndPipInWorkflows(string step) =>
        RejectAsync(Ci, Step + step, "Python or pip");

    [Test]
    [Arguments("Dockerfile", "FROM ubuntu:latest")]
    [Arguments("folder with spaces/app.Dockerfile", "from alpine@sha256:abc")]
    [Arguments("src/Dockerfile.dev", "FROM --platform=linux/amd64 ubuntu:24.04")]
    [Arguments("Dockerfile", "FROM build\nFROM scratch AS build")]
    public Task Validate_RejectsUnpinnedDockerBases(string path, string content) =>
        RejectAsync(path, content, "external FROM");

    [Test]
    [Arguments(Step + "uses: [DO-NOT-PRINT")]
    [Arguments(Run + "\n---\n" + Run)]
    [Arguments(Step + "uses: " + Checkout + "\n        uses: actions/checkout@main")]
    [Arguments(Step + "<<: {uses: " + Checkout + "}")]
    [Arguments(Step + "uses: *unknown")]
    [Arguments("- uses: " + Checkout)]
    public Task Validate_FailsClosedOnInvalidOrAmbiguousYaml(string content) =>
        RejectAsync(Ci, content);

    [Test]
    [Arguments("actions")]
    [Arguments(".github/actions")]
    [Arguments(".github/workflows")]
    [Arguments(".github")]
    [ExcludeOn(TUnit.Core.Enums.OS.Windows)]
    public async Task Validate_RejectsLinkedPolicyRoots(string path)
    {
        using var work = new ActionWorkspace();
        string link = Path.Combine(work.Path, path);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Directory.CreateSymbolicLink(link, Directory.CreateDirectory(Path.Combine(work.Path, "target")).FullName);
        var result = await work.RunAsync("dotnet", [work.BuildHost, "validate", work.Path], expectedExit: 1);
        await Assert.That(result.StandardError).Contains(path + ": expected a real directory");
    }

    [Test]
    [ExcludeOn(TUnit.Core.Enums.OS.Windows)]
    public async Task Validate_SkipsLinkedFilesAndNestedDirectories()
    {
        using var work = new ActionWorkspace();
        Write(work, Ci, Run);
        Write(work, "other/untrusted.yml", Step + "uses: actions/checkout@main");
        string workflows = Path.Combine(work.Path, ".github/workflows");
        File.CreateSymbolicLink(Path.Combine(workflows, "link.yml"), Path.Combine(work.Path, "other/untrusted.yml"));
        Directory.CreateSymbolicLink(Path.Combine(workflows, "nested"), Path.Combine(work.Path, "other"));
        await work.RunAsync("dotnet", [work.BuildHost, "validate", work.Path]);
    }

    private static async Task RejectAsync(string path, string content, string? reason = null)
    {
        using var work = new ActionWorkspace();
        Write(work, path, content);
        var result = await work.RunAsync("dotnet", [work.BuildHost, "validate", work.Path], expectedExit: 1);
        await Assert.That(result.StandardError).Contains(path + ": ");
        if (reason is not null)
        {
            await Assert.That(result.StandardError).Contains(reason);
        }

        await Assert.That(result.StandardError).DoesNotContain(work.Path);
        await Assert.That(result.StandardError).DoesNotContain("DO-NOT-PRINT");
    }

    private static void Write(ActionWorkspace work, string path, string content)
    {
        Directory.CreateDirectory(Path.Combine(work.Path, ".github/workflows"));
        string file = Path.Combine(work.Path, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }
}
