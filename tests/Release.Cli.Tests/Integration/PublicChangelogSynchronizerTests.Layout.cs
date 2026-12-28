using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed partial class PublicChangelogSynchronizerTests
{
    private const string Begin = "<!-- BEGIN GENERATED RELEASES -->";
    private const string End = "<!-- END GENERATED RELEASES -->";
    private const string EmptyPage = "Introduction\n" + Begin + "\n" + End + "\nContact\n";

    private static ReleaseConfig Layout(string page = "page.md", string manifest = "manifest.json") =>
        PolicyTestFixtures.CreateSampleReleaseConfig("islamu-ngo/sample", "Sample", "islamu.sample.release-checksums")
        with
        {
            Changelog = new(new(page), new(manifest), new("archives")),
        };

    private static SyncLedger Ledger(ILedgerWriter? writer = null)
    {
        ReleaseWorkspace workspace = new();
        RepositoryFiles files = new();
        return new(workspace, new VerifyRelease(workspace, new SshBlobSignatureVerifier(new ProcessRunner()), files),
            writer ?? new PublicChangelogSynchronizer());
    }

    [Test]
    [Arguments("page.md", "page.md")]
    [Arguments("docs/page.md", "DOCS/Page.md")]
    [Arguments("docs", "docs/manifest.json")]
    [Arguments("docs/page.md", "Docs")]
    [Arguments("archives/page.md", "inventory")]
    [Arguments("page.md", "ARCHIVES")]
    [Arguments("mirror/page.md", "inventory")]
    [Arguments("page.md", "MIRROR/inventory")]
    public async Task OverlappingLayout_RejectsBeforeReadingInvalidArchive(string page, string manifest)
    {
        using var root = new LedgerDirectory();
        string mirror = Path.Combine(root.Path, "mirror");
        Directory.CreateDirectory(Path.Combine(mirror, "1.0.0"));
        string before = Snapshot(root.Path);

        var result = await Ledger().SynchronizeAsync(Layout(page, manifest), root.Path, mirror);

        await Assert.That(result.DiagnosticCode).IsEqualTo("public_changelog_layout_invalid");
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    [Test]
    [Arguments(Begin + Begin + End)]
    [Arguments(Begin + End + End)]
    [Arguments(End + Begin)]
    [Arguments("manual text")]
    [Arguments(Begin)]
    [Arguments(End)]
    public async Task AmbiguousMarkers_LeaveBothFilesUntouched(string page)
    {
        using var root = new LedgerDirectory();
        await File.WriteAllTextAsync(root.Page, page);
        string before = Snapshot(root.Path);

        var result = await Ledger().SynchronizeAsync(Layout(), root.Path);

        await Assert.That(result.DiagnosticCode).IsEqualTo("public_changelog_layout_invalid");
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    [Test]
    public async Task LinkedOutputAncestor_RejectsWithoutWritingToTarget()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Creating a directory link requires privileges on some Windows runners.
        }

        using var root = new LedgerDirectory();
        string target = Directory.CreateDirectory(Path.Combine(root.Path, "real")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(root.Path, "alias"), target);
        string before = Snapshot(root.Path);

        var result = await Ledger().SynchronizeAsync(Layout("alias/page.md"), root.Path);

        await Assert.That(result.DiagnosticCode).IsEqualTo("public_changelog_layout_invalid");
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    [Test]
    [Arguments("docs/..page.md", "docs/inventory.json")]
    [Arguments("docs/page.md", "docs/..manifest.json")]
    public async Task DotPrefixedFile_CanBeCreatedAndCheckedWithoutReplacement(string page, string manifest)
    {
        using var root = new LedgerDirectory();
        var config = Layout(page, manifest);
        var sync = Ledger();
        var update = await sync.SynchronizeAsync(config, root.Path);
        await Assert.That(update.IsSuccess).IsTrue();
        string before = Snapshot(root.Path);
        var check = await sync.SynchronizeAsync(config, root.Path, checkOnly: true);
        await Assert.That(check.IsSuccess).IsTrue();
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    [Test]
    [Arguments("..")]
    [Arguments("../other/..page.md")]
    public async Task ParentDirectoryComponent_StillRejectsTraversal(string relative)
    {
        using var root = new LedgerDirectory();
        string docs = Directory.CreateDirectory(Path.Combine(root.Path, "docs")).FullName;
        var result = PathSafety.EnsureNoSymlinkOrReparsePointInChain(Path.Combine(docs, relative), docs);
        await Assert.That(result.DiagnosticCode).IsEqualTo("path_escape_rejected");
    }

    [Test]
    public async Task EmptyBootstrap_PreservesManualSectionsAndSkipsUnchangedReplacements()
    {
        using var root = new LedgerDirectory();
        var config = Layout("docs/a", "docs/ab");
        string page = Path.Combine(root.Path, "docs/a");
        Directory.CreateDirectory(Path.Combine(root.Path, "docs"));
        await File.WriteAllTextAsync(page, EmptyPage);
        var sync = Ledger();
        var result = await sync.SynchronizeAsync(config, root.Path);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(page)).IsEqualTo(
            $"Introduction\n{Begin}\nNo verified releases published yet.\n{End}\nContact\n");
        DateTime stamp = DateTime.UnixEpoch.AddDays(20000);
        File.SetLastWriteTimeUtc(page, stamp);
        File.SetLastWriteTimeUtc(result.Value!.ManifestPath, stamp);
        string initial = Snapshot(root.Path);

        foreach (bool check in new[] { true, true, false })
        {
            var repeated = await sync.SynchronizeAsync(config, root.Path, checkOnly: check);
            await Assert.That(repeated.IsSuccess).IsTrue();
            await Assert.That(Snapshot(root.Path)).IsEqualTo(initial);
        }
    }

    [Test]
    [Arguments("failure", "public_changelog_unavailable")]
    [Arguments("edit", "public_changelog_changed")]
    [Arguments("cancel", "public_changelog_partial")]
    public async Task InterruptedPair_PreservesFirstReplacementAndCanBeRepaired(string interruption, string cause)
    {
        using var root = new LedgerDirectory();
        using CancellationTokenSource cancellation = new();
        await File.WriteAllTextAsync(root.Page, EmptyPage);
        string manifest = Path.Combine(root.Path, "manifest.json");
        const string edited = "Another author\n" + EmptyPage;

        void Move(string source, string destination, bool overwrite)
        {
            if (destination == root.Page && interruption == "failure")
            {
                throw new IOException("private-storage-marker");
            }

            File.Move(source, destination, overwrite);
            if (destination == manifest)
            {
                if (interruption == "edit")
                {
                    File.WriteAllText(root.Page, edited);
                }
                else if (interruption == "cancel")
                {
                    cancellation.Cancel();
                }
            }
        }

        var sync = Ledger(new PublicChangelogSynchronizer(Move));
        try
        {
            var result = await sync.SynchronizeAsync(Layout(), root.Path, cancellationToken: cancellation.Token);
            await Assert.That(interruption).IsNotEqualTo("cancel");
            await Assert.That(result.DiagnosticCode).IsEqualTo("public_changelog_partial");
            await Assert.That(result.Message!).Contains(cause);
            await Assert.That(result.Message!).DoesNotContain("private-storage-marker");
            await Assert.That(result.Failure.Kind).IsEqualTo(interruption == "failure" ? FailureKind.NotConfigured : FailureKind.Rejected);
        }
        catch (OperationCanceledException ex) when (interruption == "cancel")
        {
            await Assert.That(ex.CancellationToken).IsEqualTo(cancellation.Token);
            await Assert.That(ex.Message).Contains(cause);
            await Assert.That(ex.InnerException is OperationCanceledException).IsTrue();
        }

        await Assert.That(await File.ReadAllTextAsync(root.Page)).IsEqualTo(interruption == "edit" ? edited : EmptyPage);
        using var inventory = System.Text.Json.JsonDocument.Parse(await File.ReadAllBytesAsync(manifest));
        await Assert.That(inventory.RootElement.GetProperty("releases").GetArrayLength()).IsEqualTo(0);
        await Assert.That(Directory.GetFiles(root.Path, ".islamu-tmp-*")).IsEmpty();
        var fresh = Ledger();
        var stale = await fresh.SynchronizeAsync(Layout(), root.Path, checkOnly: true);
        await Assert.That(stale.DiagnosticCode).IsEqualTo("public_changelog_out_of_sync");
        await Assert.That((await fresh.SynchronizeAsync(Layout(), root.Path)).IsSuccess).IsTrue();
        await Assert.That((await fresh.SynchronizeAsync(Layout(), root.Path, checkOnly: true)).IsSuccess).IsTrue();
        if (interruption == "edit")
        {
            await Assert.That(await File.ReadAllTextAsync(root.Page)).StartsWith("Another author\n");
        }
    }

    [Test]
    public async Task EditAfterPlanning_StopsBeforeEitherReplacement()
    {
        using var root = new LedgerDirectory();
        await File.WriteAllTextAsync(root.Page, EmptyPage);
        var writer = new PublicChangelogSynchronizer();
        var config = Layout();
        var layout = await writer.ResolveAsync(config, root.Path, null, CancellationToken.None);
        await Assert.That(layout.IsSuccess).IsTrue();
        await File.AppendAllTextAsync(root.Page, "More details\n");
        string before = Snapshot(root.Path);
        PublicationManifestDocument manifest = new(1, config.Repository.Slug, config.Trust.ChecksumNamespace.Value, []);

        var result = await writer.WriteAsync(layout.Value!, manifest, false, CancellationToken.None);

        await Assert.That(result.DiagnosticCode).IsEqualTo("public_changelog_changed");
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    [Test]
    [Arguments("manifest.json", "{\"releases\":[{\"version\":\"1.0.0\"}]}")]
    [Arguments("manifest.json", "{\"releases\":[1],\"releases\":[]}")]
    [Arguments("page.md", Begin + "\n- **[v1.0.0](notes)**\n" + End)]
    public async Task EmptyDiscovery_WithOnePriorRecord_RefusesToEraseHistory(string name, string content)
    {
        using var root = new LedgerDirectory();
        await File.WriteAllTextAsync(Path.Combine(root.Path, name), content);
        Directory.CreateDirectory(Path.Combine(root.Path, "archives"));
        string before = Snapshot(root.Path);

        var result = await Ledger().SynchronizeAsync(Layout(), root.Path);

        await Assert.That(result.DiagnosticCode).IsEqualTo("public_changelog_layout_invalid");
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    [Test]
    public async Task ManifestWithChangedLineEndings_IsStaleAndNotRewrittenByCheck()
    {
        using var root = new LedgerDirectory();
        var sync = Ledger();
        var generated = await sync.SynchronizeAsync(Layout(), root.Path);
        await Assert.That(generated.IsSuccess).IsTrue();
        string manifest = generated.Value!.ManifestPath;
        string json = await File.ReadAllTextAsync(manifest);
        await File.WriteAllTextAsync(manifest, json.ReplaceLineEndings("\r\n"));
        string before = Snapshot(root.Path);

        var check = await sync.SynchronizeAsync(Layout(), root.Path, checkOnly: true);

        await Assert.That(check.DiagnosticCode).IsEqualTo("public_changelog_out_of_sync");
        await Assert.That(Snapshot(root.Path)).IsEqualTo(before);
    }

    private sealed class LedgerDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("ledger-").FullName;
        public string Page => System.IO.Path.Combine(Path, "page.md");
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
