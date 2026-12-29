using System.Text;
using Release.Cli.Commands;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Unit;

public sealed class PrimitivesTests
{
    [Test]
    [Arguments(FailureKind.Rejected, 2)]
    [Arguments(FailureKind.NotConfigured, 1)]
    [Arguments(FailureKind.Usage, 64)]
    public async Task PropagationPreservesTheOriginalFailureAndRejectsValueAccess(FailureKind kind, int exit)
    {
        var first = OperationResult.Fail<string?>("original", "first failure", kind);
        var next = OperationResult.FailFrom<int>(first);
        await Assert.That(ReferenceEquals(first.Failure, next.Failure)).IsTrue();
        var contextual = OperationResult.FailFrom<string>(next, "Commit 123");
        await Assert.That(contextual.Failure.Kind).IsEqualTo(kind);
        await Assert.That(contextual.DiagnosticCode).IsEqualTo("original");
        await Assert.That(contextual.Message).IsEqualTo("Commit 123: first failure");
        await Assert.That(ExitCodes.FromResult(next)).IsEqualTo(exit);
        await Assert.That(() => { _ = next.Value; }).Throws<InvalidOperationException>();
        await Assert.That(() => { _ = first.Value; }).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task OptionalNullIsAValueAndHasNoFailure()
    {
        var result = OperationResult.Ok<string?>(null);
        await Assert.That(result.Value).IsNull();
        await Assert.That(result.TryGetValue(out var optional)).IsTrue();
        await Assert.That(optional).IsNull();
        await Assert.That(() => { _ = result.Failure; }).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task NumericPrerelease_ShuffledWideIdentifiersKeepTotalPrecedenceWithoutSplittingIntoStrings()
    {
        string wide = new('9', 256);
        string wider = "1" + new string('0', 256);
        string[] ordered = ["1.0.0-rc", "1.0.0-rc.2", "1.0.0-rc.10", $"1.0.0-rc.{wide}",
            $"1.0.0-rc.{wider}", "1.0.0-rc.a", "1.0.0"];
        SemVerVersion[] shuffled = [.. ordered.Reverse().Select(text => SemVerVersion.Parse(text).Value)];
        Array.Sort(shuffled);
        await Assert.That(shuffled.Select(version => version.Value).SequenceEqual(ordered)).IsTrue();
        await Assert.That(SemVerVersion.Parse("1.0.0-rc.00").IsSuccess).IsFalse();

        long start = GC.GetAllocatedBytesForCurrentThread();
        int comparison = shuffled[3].CompareTo(shuffled[4]);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        await Assert.That(comparison).IsLessThan(0);
        await Assert.That(allocated).IsEqualTo(0L);
    }

    [Test]
    public async Task Identity_RejectsDefaultsAndBuildMetadataMismatch()
    {
        var version = SemVerVersion.Parse("1.2.3+one").Value;
        var other = SemVerVersion.Parse("1.2.3+two").Value;
        var commit = GitOid.Parse("9d1588801234567890abcdef1234567890abcdef").Value;
        await Assert.That(ReleaseIdentity.Create(default, default, commit).IsSuccess).IsFalse();
        await Assert.That(ReleaseIdentity.Create(version, version, default).IsSuccess).IsFalse();
        await Assert.That(ReleaseIdentity.Create(version, other, commit).IsSuccess).IsFalse();
        await Assert.That(ReleaseIdentity.Create(version, version, commit).IsSuccess).IsTrue();
    }

    [Test]
    public async Task Presentation_MapsFailureKindsToLiteralProcessExits()
    {
        await Assert.That(ExitCodes.FromResult(OperationResult.Ok<string?>(null))).IsEqualTo(0);
        await Assert.That(ExitCodes.FromResult(OperationResult.Fail("absent", "Unavailable", FailureKind.NotConfigured))).IsEqualTo(1);
        await Assert.That(ExitCodes.FromResult(OperationResult.Fail("invalid", "Rejected"))).IsEqualTo(2);
        await Assert.That(ExitCodes.FromResult(OperationResult.Fail("syntax", "Usage", FailureKind.Usage))).IsEqualTo(64);
    }

    [Test]
    public async Task Results_DoNotAllowForgedSuccessOrPropagationOfSuccessAsFailure()
    {
        await Assert.That(typeof(OperationResult).GetConstructors()).IsEmpty();
        await Assert.That(typeof(OperationResult<string>).GetConstructors()).IsEmpty();
        await Assert.That(() => OperationResult.FailFrom<int>(OperationResult.Ok())).Throws<InvalidOperationException>();
        await Assert.That(() => OperationResult.FailFrom<int>(OperationResult.Ok<string?>(null))).Throws<InvalidOperationException>();
        await Assert.That(OperationResult.Ok<string?>(null).IsSuccess).IsTrue();
    }

    [Test]
    public async Task Version_PrecedenceIsIndependentOfBuildIdentityAndNumericWidth()
    {
        var first = SemVerVersion.Parse("1.2.3+build1").Value;
        var second = SemVerVersion.Parse("1.2.3+build2").Value;
        await Assert.That(first.CompareTo(second)).IsEqualTo(0);
        await Assert.That(first == second).IsFalse();
        var numeric = SemVerVersion.Parse("1.2.3-18446744073709551616").Value;
        var larger = SemVerVersion.Parse("1.2.3-100000000000000000000").Value;
        await Assert.That(numeric < larger).IsTrue();
    }

    [Test]
    public async Task Version_OrdersPrereleaseTextByCaseAndKeepsLongNumericIdentifiers()
    {
        var upper = SemVerVersion.Parse("1.0.0-RC").Value;
        var lower = SemVerVersion.Parse("1.0.0-rc").Value;
        await Assert.That(upper < lower).IsTrue();

        string identifier = new('9', 1025);
        var version = SemVerVersion.ParseTag($"v1.2.3-{identifier}");
        await Assert.That(version.IsSuccess).IsTrue();
        await Assert.That(version.Value.Value).IsEqualTo($"1.2.3-{identifier}");
    }

    [Test]
    public async Task SemVerVersion_WhenValidTagAndOrdering_ParsesAndComparesCorrectlyAsync()
    {
        OperationResult<SemVerVersion> alpha = SemVerVersion.ParseTag("v0.1.0-alpha.1");
        OperationResult<SemVerVersion> rc = SemVerVersion.ParseTag("v0.1.0-rc.1");
        OperationResult<SemVerVersion> stable = SemVerVersion.ParseTag("v0.1.0");
        OperationResult<SemVerVersion> minor = SemVerVersion.ParseTag("v0.2.0");

        await Assert.That(alpha.IsSuccess).IsTrue();
        await Assert.That(rc.IsSuccess).IsTrue();
        await Assert.That(stable.IsSuccess).IsTrue();
        await Assert.That(minor.IsSuccess).IsTrue();

        await Assert.That(alpha.Value.Channel).IsEqualTo("alpha");
        await Assert.That(stable.Value.Channel).IsEqualTo("stable");
        await Assert.That(stable.Value.ReleaseLine).IsEqualTo("0.1.x");
        await Assert.That(stable.Value.TagName).IsEqualTo("v0.1.0");

        await Assert.That(alpha.Value.CompareTo(rc.Value)).IsLessThan(0);
        await Assert.That(rc.Value.CompareTo(stable.Value)).IsLessThan(0);
        await Assert.That(stable.Value.CompareTo(minor.Value)).IsLessThan(0);
    }

    [Test]
    [Arguments("v0.1.0\n")]
    [Arguments("0.1.0")]
    [Arguments("v01.0.0")]
    [Arguments("v1.0")]
    [Arguments("v1.2.3.0")]
    [Arguments("V1.2.3")]
    [Arguments("v2147483648.0.0")]
    [Arguments("v0.2147483648.0")]
    [Arguments("v0.0.2147483648")]
    [Arguments(" v0.1.0")]
    [Arguments("")]
    public async Task SemVerVersion_WhenTagIsMalformedOrHasTrailingNewline_FailsClosedAsync(string rawTag)
    {
        OperationResult<SemVerVersion> result = SemVerVersion.ParseTag(rawTag);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
    }

    [Test]
    public async Task GitOid_WhenValidOrInvalid_EnforcesLowercaseHexLengthAndNewlineAnchorAsync()
    {
        const string sha1 = "9d1588801234567890abcdef1234567890abcdef";
        const string sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        OperationResult<GitOid> validSha1 = GitOid.Parse(sha1);
        OperationResult<GitOid> validSha256 = GitOid.Parse(sha256);
        OperationResult<GitOid> trailingNewline = GitOid.Parse(sha1 + "\n");
        OperationResult<GitOid> uppercase = GitOid.Parse(sha1.ToUpperInvariant());
        OperationResult<GitOid> tooShort = GitOid.Parse("9d15888");

        await Assert.That(validSha1.IsSuccess).IsTrue();
        await Assert.That(validSha1.Value.ShortValue).IsEqualTo("9d1588801234");
        await Assert.That(validSha256.IsSuccess).IsTrue();
        await Assert.That(trailingNewline.IsSuccess).IsFalse();
        await Assert.That(uppercase.IsSuccess).IsFalse();
        await Assert.That(tooShort.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Sha256Digest_WhenComputedAndCompared_MatchesIndependentLiteralVectorAsync()
    {
        // Independent SHA-256("hello") vector
        const string expectedHelloHex = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
        const string tamperedHex = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9825";

        Sha256Digest computed = Sha256Digest.Compute(Encoding.UTF8.GetBytes("hello"));
        OperationResult<Sha256Digest> parsedExpected = Sha256Digest.Parse(expectedHelloHex);
        OperationResult<Sha256Digest> parsedTampered = Sha256Digest.Parse(tamperedHex);
        OperationResult<Sha256Digest> withNewline = Sha256Digest.Parse(expectedHelloHex + "\n");

        await Assert.That(computed.Value).IsEqualTo(expectedHelloHex);
        await Assert.That(parsedExpected.IsSuccess).IsTrue();
        await Assert.That(parsedTampered.IsSuccess).IsTrue();
        await Assert.That(computed.FixedTimeEquals(parsedExpected.Value)).IsTrue();
        await Assert.That(computed.FixedTimeEquals(parsedTampered.Value)).IsFalse();
        await Assert.That(withNewline.IsSuccess).IsFalse();
    }

    [Test]
    [Arguments("islamu.release-engineering.release-checksums", true)]
    [Arguments("islamu.alpha.release-checksums", true)]
    [Arguments("islamu.service-01.release-checksums", true)]
    [Arguments("islamu.release-checksums", false)]
    [Arguments("other.repo.release-checksums", false)]
    [Arguments("islamu.Repo.release-checksums", false)]
    [Arguments("islamu.repo.release-checksums\n", false)]
    [Arguments("islamu.-repo.release-checksums", false)]
    [Arguments("islamu.repo-.release-checksums", false)]
    [Arguments("islamu.a.b.release-checksums", false)]
    public async Task OpenSshNamespace_WhenParsed_EnforcesStrictHierarchicalFormatAsync(string raw, bool expectedSuccess)
    {
        OperationResult<OpenSshNamespace> result = OpenSshNamespace.Parse(raw);

        await Assert.That(result.IsSuccess).IsEqualTo(expectedSuccess);
        if (expectedSuccess)
        {
            await Assert.That(result.Value.Value).IsEqualTo(raw);
        }
        else
        {
            await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
        }
    }

    [Test]
    [Arguments("eng/release/release.config.yaml", true)]
    [Arguments("README.md", true)]
    [Arguments("caf\u00e9.txt", true)]
    [Arguments("../escape.txt", false)]
    [Arguments("a/../b.txt", false)]
    [Arguments("/etc/passwd", false)]
    [Arguments("dir\\file.txt", false)]
    [Arguments("C:file.txt", false)]
    [Arguments("a//b.txt", false)]
    [Arguments("dir/", false)]
    [Arguments("bad\nname.txt", false)]
    [Arguments("cafe\u0301.txt", false)]
    [Arguments("", false)]
    public async Task SafeRelativePath_WhenParsed_EnforcesNfcAndRejectsTraversalAsync(string raw, bool expectedSuccess)
    {
        OperationResult<SafeRelativePath> result = SafeRelativePath.Parse(raw);

        await Assert.That(result.IsSuccess).IsEqualTo(expectedSuccess);
    }
}
