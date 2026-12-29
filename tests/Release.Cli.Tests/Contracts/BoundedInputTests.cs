using System.Globalization;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;

namespace Release.Cli.Tests.Contracts;

public sealed class BoundedInputTests
{
    private const int MiB = 1048576;

    private sealed class ChangingStream(int length) : MemoryStream("abc"u8.ToArray())
    {
        public override long Length => length;
    }

    [Test]
    [Arguments(2)]
    [Arguments(4)]
    public async Task ChangedLengthNeverReturnsPartialText(int advertised)
    {
        await using var stream = new ChangingStream(advertised);
        var result = BoundedText.Read(stream);
        await Assert.That(result.DiagnosticCode).IsEqualTo("input_changed");
        await Assert.That(result.TryGetValue(out _)).IsFalse();
    }

    private const string Manifest = "schemaVersion: 1\nversion: 0.1.0\nreleaseDate: 2026-12-15\nbaseCommitOid: 5250ba301234567890abcdef1234567890abcdef\n";

    [Test]
    public async Task ParserCeilingsCountBytesNotCharacters()
    {
        using ActionWorkspace work = new();
        string config = await File.ReadAllTextAsync(Path.Combine(work.Root, "eng/release/release.config.yaml"));
        string atLimit = config + "\n# aa";
        string over = config + "\n# aé";
        var loader = new ReleaseConfigLoader(System.Text.Encoding.UTF8.GetByteCount(atLimit));
        await Assert.That(loader.Parse(atLimit).IsSuccess).IsTrue();
        await Assert.That(loader.Parse(over).DiagnosticCode).IsEqualTo("config_too_large");
        var policy = new ReleasePolicyLoader(5);
        await Assert.That(policy.ParsePolicy("# aéx").DiagnosticCode).IsEqualTo("config_too_large");
        await Assert.That(policy.ParseScopeRegistry("# aéx").DiagnosticCode).IsEqualTo("config_too_large");
    }

    [Test]
    public async Task OptionalSummaryMayBeAbsentButNotUnreadableOrMalformed()
    {
        using ActionWorkspace work = new();
        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());
        await File.WriteAllTextAsync(Path.Combine(work.Path, "release.yaml"), Manifest);
        await Assert.That(validator.LoadAndValidate(work.Path).IsSuccess).IsTrue();
        string summary = Path.Combine(work.Path, "summary.md");
        await File.WriteAllBytesAsync(summary, [0xC3, 0x28]);
        await Assert.That(validator.LoadAndValidate(work.Path).DiagnosticCode).IsEqualTo("input_invalid_utf8");
        File.Delete(summary);
        Directory.CreateDirectory(summary);
        await Assert.That(validator.LoadAndValidate(work.Path).Failure.Kind).IsEqualTo(FailureKind.NotConfigured);
        await Assert.That(new ReleasePolicyLoader().LoadPolicyFromFile(summary).DiagnosticCode).IsEqualTo("config_unreadable");
    }

    [Test]
    public async Task AuthorBudgetIncludesSummaryAndAllFragmentsBeforeTrimming()
    {
        using ActionWorkspace work = new();
        ReleaseInputValidator validator = new(PolicyTestFixtures.CreateStandardPolicy());
        string manifest = Path.Combine(work.Path, "release.yaml");
        string summary = Path.Combine(work.Path, "summary.md");
        await File.WriteAllTextAsync(manifest, (Manifest + "#").PadRight(MiB));
        await File.WriteAllTextAsync(summary, new string(' ', MiB));
        string changes = Directory.CreateDirectory(Path.Combine(work.Path, "changes")).FullName;
        for (int i = 1; i <= 14; i++)
        {
            string id = string.Create(CultureInfo.InvariantCulture, $"CHG-2026-{i:D4}");
            string text = $"schemaVersion: 1\nid: {id}\ntype: fix\nscope: cli\ngroup: Changes\ntitle: Fix\nsummary: Detail\n#";
            await File.WriteAllTextAsync(Path.Combine(changes, id + ".yaml"), text.PadRight(MiB));
        }

        await Assert.That(validator.LoadAndValidate(work.Path).IsSuccess).IsTrue();
        await File.WriteAllTextAsync(Path.Combine(changes, "CHG-2026-0015.yaml"), "x");
        await Assert.That(validator.LoadAndValidate(work.Path).DiagnosticCode).IsEqualTo("config_too_large");
        await File.AppendAllTextAsync(summary, "x");
        await Assert.That(validator.LoadAndValidate(work.Path).DiagnosticCode).IsEqualTo("config_too_large");
    }

    [Test]
    public async Task ExcessiveFragmentCountIsRejectedBeforeParsing()
    {
        using ActionWorkspace work = new();
        await File.WriteAllTextAsync(Path.Combine(work.Path, "release.yaml"), Manifest);
        string changes = Directory.CreateDirectory(Path.Combine(work.Path, "changes")).FullName;
        for (int i = 1; i <= 4097; i++)
        {
            await using var empty = File.Create(Path.Combine(changes, string.Create(CultureInfo.InvariantCulture, $"CHG-2026-{i:D4}.yaml")));
        }

        var validator = new ReleaseInputValidator(PolicyTestFixtures.CreateStandardPolicy());
        await Assert.That(validator.LoadAndValidate(work.Path).DiagnosticCode).IsEqualTo("config_too_large");
    }

    [Test]
    [Arguments("\"tool\":\"syft\"", "\"tool\":\"..\"")]
    [Arguments("\"version\":\"1.0.0\"", "\"version\":\"1.0.0/../bad\"")]
    [Arguments("\"platform\":\"linux-x64\"", "\"platform\":\"..\"")]
    [Arguments("\"tools\":", "\"extra\":true,\"tools\":")]
    [Arguments("\"platforms\":", "\"extra\":true,\"platforms\":")]
    [Arguments("\"archive\":", "\"extra\":true,\"archive\":")]
    [Arguments("\"schemaVersion\":", "\"schema\\u0056ersion\":2,\"schemaVersion\":")]
    [Arguments("\"tools\":[", "\"tools\":[null,")]
    [Arguments("\"platforms\":[", "\"platforms\":[null,")]
    public async Task LockRefusesAmbiguousOrUnsafeComponents(string field, string replacement)
    {
        const string valid = """
            {"schemaVersion":2,"tools":[{"tool":"syft","version":"1.0.0","platforms":[{"platform":"linux-x64",
            "archive":"syft.zip","executable":"syft","source":"https://example.invalid/syft.zip",
            "archiveSha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "executableSha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]}]}
            """;
        await Assert.That(ToolchainLockLoader.Parse(valid).IsSuccess).IsTrue();
        var result = ToolchainLockLoader.Parse(valid.Replace(field, replacement, StringComparison.Ordinal));
        await Assert.That(result.DiagnosticCode).IsEqualTo("toolchain_lock_invalid");
    }
}
