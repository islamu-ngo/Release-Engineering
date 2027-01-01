using System.Text;
using System.Text.Json;

namespace Release.Infrastructure.FileSystem;

internal sealed class LedgerSnapshot : LedgerLayout
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private const string Begin = "<!-- BEGIN GENERATED RELEASES -->";
    private const string End = "<!-- END GENERATED RELEASES -->";
    public const string Empty = "No verified releases published yet.";

    private LedgerSnapshot(ReleaseConfig config, LedgerPaths paths, string? page, CapturedMetadata? manifest, string template)
        : base(paths.Archive, config.Changelog.ArchiveRoot)
    {
        Repository = config.Repository;
        Paths = paths;
        Page = page;
        CapturedManifest = manifest;
        Template = template;
    }

    public RepositoryConfig Repository { get; }
    public LedgerPaths Paths { get; }
    public string? Page { get; }
    public CapturedMetadata? CapturedManifest { get; }
    public string? Manifest => CapturedManifest?.Text;
    private string Template { get; }
    private int Start => Template.IndexOf(Begin, StringComparison.Ordinal) + Begin.Length;
    private int Finish => Template.IndexOf(End, StringComparison.Ordinal);

    public string Render(string entries) => Template[..Start] + "\n" + entries + Template[Finish..];

    public static async Task<OperationResult<LedgerLayout>> CaptureAsync(
        ReleaseConfig config, LedgerPaths paths, CancellationToken cancellationToken)
    {
        var page = await ReadAsync(paths.Page, cancellationToken);
        if (!page.IsSuccess)
        {
            return OperationResult.FailFrom<LedgerLayout>(page);
        }

        string template = page.Value?.Text ?? $"# {config.Repository.DisplayName} — Public Changelog\n\n{Begin}\n{End}\n";
        int start = template.IndexOf(Begin, StringComparison.Ordinal);
        int end = template.IndexOf(End, StringComparison.Ordinal);
        if (start < 0 || end < start || start != template.LastIndexOf(Begin, StringComparison.Ordinal)
            || end != template.LastIndexOf(End, StringComparison.Ordinal))
        {
            return OperationResult.Fail<LedgerLayout>(DiagnosticCodes.ChangelogLayoutInvalid,
                "The page must contain exactly one ordered pair of generated release markers.");
        }

        var manifest = await ReadAsync(paths.Manifest, cancellationToken);
        return manifest.IsSuccess
            ? OperationResult.Ok<LedgerLayout>(new LedgerSnapshot(config, paths, page.Value?.Text, manifest.Value, template))
            : OperationResult.FailFrom<LedgerLayout>(manifest);
    }

    // Prior projections can veto destructive emptying, never supply trusted release records.
    public bool AllowsEmptyHistory()
    {
        string previous = Template[Start..Finish].Trim();
        if (previous.Length > 0 && previous != Empty)
        {
            return false;
        }

        if (Manifest is null)
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(Manifest, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("releases", out var releases)
                && releases.ValueKind == JsonValueKind.Array && releases.GetArrayLength() == 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool Fits(string content) => Encoding.UTF8.GetByteCount(content) <= MaximumBytes;

    public async Task<OperationResult> CheckCurrentAsync(string? expectedManifest, CancellationToken cancellationToken)
    {
        foreach (var (path, expected) in new[] { (Paths.Page, Page), (Paths.Manifest, expectedManifest) })
        {
            if (!LedgerPaths.ValidChain(path, directory: false))
            {
                return Changed();
            }

            var actual = await ReadAsync(path, cancellationToken);
            if (!actual.IsSuccess)
            {
                return actual;
            }

            if (!string.Equals(actual.Value?.Text, expected, StringComparison.Ordinal))
            {
                return Changed();
            }
        }

        return OperationResult.Ok();
    }

    private static OperationResult Changed() => OperationResult.Fail(DiagnosticCodes.ChangelogChanged,
        "A ledger destination changed. Review both files before retrying.");

    private static async Task<OperationResult<CapturedMetadata?>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (LedgerPaths.Attributes(path) is null)
        {
            return OperationResult.Ok<CapturedMetadata?>(null);
        }

        var captured = await CapturedMetadata.ReadAsync(path, Path.GetDirectoryName(path)!, MaximumBytes, cancellationToken);
        if (captured.IsSuccess)
        {
            return OperationResult.Ok<CapturedMetadata?>(captured.Value);
        }

        return captured.DiagnosticCode == DiagnosticCodes.ArtifactMissing
            ? OperationResult.Fail<CapturedMetadata?>(DiagnosticCodes.ChangelogUnavailable,
                "Cannot read a ledger destination.", FailureKind.NotConfigured)
            : OperationResult.Fail<CapturedMetadata?>(DiagnosticCodes.ChangelogLayoutInvalid,
                "Ledger destinations must be unlinked UTF-8 files within the metadata limit.");
    }
}
