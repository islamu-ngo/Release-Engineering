using Release.Application.Inputs;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class ConfigurationContractDifferTests
{
    private static readonly GitOid BaseOid = new("1111111111111111111111111111111111111111");
    private static readonly GitOid HeadOid = new("2222222222222222222222222222222222222222");

    [Test]
    public async Task DiffAsync_WhenEnvKeysRemovedAddedAndChanged_ClassifiesSeveritiesDeterministicallyAsync()
    {
        var result = await CompareAsync(
            "# comment\nDB_HOST=localhost\nLEGACY_FLAG=true\nPORT=8080\n",
            "DB_HOST=localhost\nPORT=9090\nOTEL_ENDPOINT=http://otel:4317\n");

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Count).IsEqualTo(3);
        await Assert.That(result.Value.Any(e => e.Target == "LEGACY_FLAG" && e.Severity == ContractDiffSeverity.Breaking)).IsTrue();
        await Assert.That(result.Value.Any(e => e.Target == "OTEL_ENDPOINT" && e.Severity == ContractDiffSeverity.Info)).IsTrue();
        await Assert.That(result.Value.Any(e => e.Target == "PORT" && e.Severity == ContractDiffSeverity.Warning)).IsTrue();
    }

    [Test]
    public async Task Diff_NormalizesHorizontalSpacingAndExportWithoutFoldingKeyCase()
    {
        var result = await CompareAsync(
            "_Mode2=on\n_mode2=off\nexported=keep\n",
            "\t # guidance=ignored\r\n \t\r\n export\t_Mode2 \t= on\t\r\nexport  _mode2=off\r\nexported=keep\r\n");

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments("", "set")]
    [Arguments("a=b", "a=c")]
    [Arguments("a #first", "a #second")]
    [Arguments("\"text\"", "text")]
    [Arguments("'text'", "text")]
    [Arguments("${SOURCE}", "literal")]
    [Arguments("\u00a0text", "text")]
    public async Task Diff_ChangesToLiteralDefaultsProduceOnlyOneWarning(string before, string after)
    {
        var result = await CompareAsync($"SOURCE=literal\nMODE={before}\n", $"SOURCE=literal\nMODE={after}\n");

        await Assert.That(result.IsSuccess).IsTrue();
        var change = result.Value!.Single();
        await Assert.That(change.Target).IsEqualTo("MODE");
        await Assert.That(change.Kind).IsEqualTo("config-default-changed");
        await Assert.That(change.Severity).IsEqualTo(ContractDiffSeverity.Warning);
    }

    [Test]
    [Arguments("PRIVATE_KEY=privateFirst", "duplicate")]
    [Arguments("export PRIVATE_KEY = privateSecond", "duplicate")]
    [Arguments("privateGuidance", "invalid")]
    [Arguments("=privateValue", "invalid")]
    [Arguments("9PRIVATE=privateValue", "invalid")]
    [Arguments("PRIVATÉ=privateValue", "invalid")]
    [Arguments("PRIVATE-NAME=privateValue", "invalid")]
    [Arguments("PRIVATE NAME=privateValue", "invalid")]
    [Arguments("export\u00a0PRIVATE=privateValue", "invalid")]
    public async Task Diff_RejectsAmbiguousHeadWithOnlySafeCategoryAndPhysicalLine(string line, string category)
    {
        const string valid = "# privateComment\r\n\r\nPRIVATE_KEY=privateFirst\r\n";
        var result = await CompareAsync(valid, valid + line);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.DiagnosticCode).IsEqualTo("contract_diff_failed");
        string message = result.Failure.Message.ToLowerInvariant();
        await Assert.That(message).Contains("line 4");
        await Assert.That(message).Contains(category);
        await Assert.That(message).DoesNotContain("privat");
        await Assert.That(message).DoesNotContain(".env.example");
    }

    [Test]
    public async Task Diff_InvalidBaseCannotBecomeAnUnchangedComparison()
    {
        var result = await CompareAsync("MODE=on\nprivateGuidance\n", "MODE=on\n");

        await Assert.That(result.DiagnosticCode).IsEqualTo("contract_diff_failed");
        await Assert.That(result.Failure.Message).Contains("line 2");
        await Assert.That(result.Failure.Message).DoesNotContain("privateGuidance");
    }

    private static async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> CompareAsync(string before, string after)
    {
        InMemoryGitObjectReader reader = new();
        reader.AddFile(BaseOid, ".env.example", before);
        reader.AddFile(HeadOid, ".env.example", after);
        var targets = await PairedTargets.DiscoverAsync(reader, "/virtual",
            ContractDifferConfig.Create(DifferKind.Configuration, [new(".env.example")]).Value!, BaseOid, HeadOid, CancellationToken.None);
        await Assert.That(targets.IsSuccess).IsTrue();
        await Assert.That(targets.Value!.Count).IsEqualTo(1);
        return await new ConfigurationContractDiffer(reader).DiffAsync(new ContractDiffRequest(targets.Value));
    }
}
