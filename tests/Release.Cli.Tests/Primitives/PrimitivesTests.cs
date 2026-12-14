using System.Text;
using Release.Cli.Abstractions;
using Release.Cli.Primitives;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Primitives;

public sealed class PrimitivesTests
{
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
    [Arguments(" v0.1.0")]
    [Arguments("")]
    public async Task SemVerVersion_WhenTagIsMalformedOrHasTrailingNewline_FailsClosedAsync(string rawTag)
    {
        OperationResult<SemVerVersion> result = SemVerVersion.ParseTag(rawTag);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.Rejected);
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
            await Assert.That(result.ExitCode).IsEqualTo((int)ExitCodeCategory.Rejected);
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
