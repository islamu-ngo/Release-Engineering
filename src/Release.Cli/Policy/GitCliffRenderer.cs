using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Release.Cli.Configuration;
using Release.Cli.Policy.Models;
using Release.Cli.Sealing;
using Release.Cli.Serialization;

namespace Release.Cli.Policy;

internal sealed class GitCliffRenderer(IToolchainStore toolchainStore, IProcessRunner processRunner) : IReleaseRenderer
{
    private readonly IToolchainStore _toolchainStore = toolchainStore;
    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<OperationResult<RenderedPublication>> RenderAsync(
        PreparationRequest request, PublicationProjection projection, CancellationToken cancellationToken)
    {
        var template = await ResolveCliffTomlAsync(request,
            new GitCliffConfigSynthesizer(request.Policy, request.Scopes), cancellationToken);
        if (!template.IsSuccess)
        {
            return OperationResult.FailFrom<RenderedPublication>(template);
        }

        byte[] context = SerializeDocument(Map(projection), ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray);
        var notes = await RenderReleaseNotesAsync(template.Value!, context, request.Policy.EmbargoKeywords,
            overrideLockPath: request.ToolchainLock, cancellationToken: cancellationToken);
        return notes.IsSuccess
            ? OperationResult.Ok(new RenderedPublication(context, notes.Value!))
            : OperationResult.FailFrom<RenderedPublication>(notes);
    }

    internal static ReleaseRenderingContextEntry[] Map(PublicationProjection projection)
    {
        var release = projection.Context;
        var commits = projection.Commits.Select(commit => new RenderingCommit(
            Id: commit.Id,
            Message: commit.Message,
            RawMessage: commit.Header,
            Footers: [],
            Group: commit.Group,
            Scope: commit.Scope,
            Breaking: commit.Breaking,
            BreakingDescription: commit.BreakingDescription,
            Conventional: true,
            MergeCommit: false,
            Extra: new RenderingCommitExtra(commit.DisplayId, commit.Title, commit.Summary, commit.Backport),
            Links: [],
            Author: RenderingSignature.Neutral,
            Committer: RenderingSignature.Neutral,
            GitHub: RenderingCommitRemote.Empty,
            GitLab: RenderingCommitRemote.Empty,
            Gitea: RenderingCommitRemote.Empty,
            Bitbucket: RenderingCommitRemote.Empty,
            AzureDevOps: RenderingCommitRemote.Empty)).ToArray();
        var diff = projection.ContractDiff;
        RenderingExtraContext extra = new(
            RepositoryDisplayName: release.RepositoryDisplayName,
            RepositorySlug: release.RepositorySlug,
            Version: release.Version,
            Line: release.ReleaseLine,
            ReleaseDate: release.ReleaseDate,
            Channel: release.Channel,
            PreviousPublishedTag: release.PreviousPublishedTag ?? "initial release",
            MaintainerSummary: projection.Summary,
            ImpactEntries: projection.Impacts,
            ContractDiff: diff is null ? null : new RenderingContractDiffSummary(
                diff.BaselineStatus, diff.BaseCommitOid, diff.HeadCommitOid, diff.Coverage, diff.Changes),
            Images: projection.Images.Select(image => new RenderingImageEntry(
                image.ImageName, image.Digest, image.CanonicalReferences)).ToArray(),
            Packages: projection.Packages.Select(package => new RenderingPackageEntry(
                package.Id, package.Surface, package.Rid, package.Format, package.FileName,
                package.Sha256, package.SizeBytes, package.SbomFileName)).ToArray(),
            RangeDisplayIds: release.RangeDisplayIds);
        return [new ReleaseRenderingContextEntry(release.TagName, commits, extra,
            new Dictionary<string, IReadOnlyList<RenderingCommit>>(StringComparer.Ordinal),
            RenderingReleaseRemote.Empty, RenderingReleaseRemote.Empty, RenderingReleaseRemote.Empty,
            RenderingReleaseRemote.Empty, RenderingReleaseRemote.Empty)];
    }

    private static async Task<OperationResult<string>> ResolveCliffTomlAsync(
        PreparationRequest ctx,
        GitCliffConfigSynthesizer synthesizer,
        CancellationToken cancellationToken)
    {
        if (ctx.Config.Policy.CliffConfigPath is not { } customRel)
        {
            return synthesizer.SynthesizeDefaultConfig();
        }

        OperationResult<string> customPath = PathSafety.ResolveContainedPath(ctx.RepositoryRoot, customRel);
        if (!customPath.IsSuccess)
        {
            return customPath;
        }

        const long maximumTemplateBytes = 1024 * 1024;
        var template = await CapturedMetadata.ReadAsync(
            customPath.Value!, ctx.RepositoryRoot, maximumTemplateBytes, cancellationToken);
        if (!template.IsSuccess)
        {
            return template.DiagnosticCode == DiagnosticCodes.ArtifactMissing
                ? OperationResult.Fail<string>("cliff_config_unreadable",
                    "Cannot read the configured git-cliff template.", FailureKind.NotConfigured)
                : OperationResult.FailFrom<string>(template);
        }

        return synthesizer.ValidateCustomConfig(template.Value!.Text, customPath.Value!);
    }

    private static byte[] SerializeDocument<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, typeInfo).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");

    public async Task<OperationResult<string>> RenderReleaseNotesAsync(
        string synthesizedCliffToml,
        byte[] contextBytes,
        IReadOnlyList<string> embargoKeywords,
        string? cacheDirectory = null,
        string? overrideLockPath = null,
        CancellationToken cancellationToken = default)
    {
        OperationResult<ToolchainBinaryInfo> binaryResult = _toolchainStore.VerifyTool(
            "git-cliff",
            cacheDirectory,
            platform: null,
            overrideLockPath);

        if (!binaryResult.IsSuccess)
        {
            return OperationResult.FailFrom<string>(binaryResult);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"islamu-cliff-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string configPath = Path.Combine(tempDir, "cliff.toml");
            string contextPath = Path.Combine(tempDir, "rendering-context.json");
            string outputPath = Path.Combine(tempDir, "release-notes.md");

            await File.WriteAllTextAsync(configPath, synthesizedCliffToml, new UTF8Encoding(false), cancellationToken);
            OperationResult projection = Release.Cli.Serialization.PublicJsonSafety.CheckPublicJson(contextBytes, embargoKeywords);
            if (!projection.IsSuccess)
            {
                return OperationResult.FailFrom<string>(projection);
            }

            await File.WriteAllBytesAsync(contextPath, contextBytes, cancellationToken);

            ProcessExecutionRequest request = new(
                FileName: binaryResult.Value!.ExecutablePath,
                Arguments:
                [
                    "--config", configPath,
                    "--no-exec",
                    "--offline",
                    "--from-context", contextPath,
                    "--output", outputPath,
                ],
                WorkingDirectory: tempDir,
                Timeout: TimeSpan.FromSeconds(60));

            OperationResult<ProcessExecutionResult> execResult = await _processRunner.RunAsync(request, cancellationToken);
            if (!execResult.IsSuccess)
            {
                return OperationResult.FailFrom<string>(execResult);
            }

            if (execResult.Value!.ExitCode != 0 || !File.Exists(outputPath))
            {
                return OperationResult.Fail<string>(
                    DiagnosticCodes.CliffExecutionFailed,
                    $"git-cliff failed with exit code {execResult.Value.ExitCode}.");
            }

            string markdown = (await File.ReadAllTextAsync(outputPath, cancellationToken))
                .Replace("\r\n", "\n", StringComparison.Ordinal);

            OperationResult rendered = ContentSafetyScanner.CheckContent(markdown, embargoKeywords, "rendered notes");
            if (!rendered.IsSuccess)
            {
                return OperationResult.FailFrom<string>(rendered);
            }

            if (ContentSafetyScanner.ContainsEmail(markdown))
            {
                return OperationResult.Fail<string>(
                    DiagnosticCodes.CliffOutputEmailLeaked,
                    "Rendered release notes contained an email address after sanitization; output blocked.");
            }

            return OperationResult.Ok<string>(markdown);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of ephemeral git-cliff scratch directory.
        }
    }
}
