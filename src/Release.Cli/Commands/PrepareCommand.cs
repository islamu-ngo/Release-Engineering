using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Differs;
using Release.Cli.Differs.Models;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Core.Values;
using Release.Cli.Sealing;
using Release.Cli.Serialization;
using Release.Cli.Trust;

namespace Release.Cli.Commands;

internal sealed class PrepareCommand(
    CommandContextLoader contextLoader,
    GitRepositoryValidator gitValidator,
    ContractDiffPipeline diffPipeline,
    GitCliffRenderer cliffRenderer,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly GitRepositoryValidator _gitValidator = gitValidator;
    private readonly ContractDiffPipeline _diffPipeline = diffPipeline;
    private readonly GitCliffRenderer _cliffRenderer = cliffRenderer;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> versionOption = new("--version") { Description = "Target SemVer version (X.Y.Z).", Required = true };
        Option<string?> releaseDirOption = new("--release-dir") { Description = "Author inputs (default eng/release/inputs/<version>)." };
        Option<string?> imageManifestOption = new("--image-manifest") { Description = "Optional path to release-images.v1.json." };
        Option<string?> packageManifestOption = new("--package-manifest") { Description = "Optional path to release-packages.v1.json." };
        Option<string?> outputDirOption = new("--output-dir") { Description = "Fresh directory for prepared metadata. Required unless --dry-run is set." };
        Option<bool> dryRunOption = new("--dry-run") { Description = "Write prepared artifacts only to --output-dir or an ephemeral temp directory." };

        Command command = new("prepare", "Validate inputs, diff contracts, synthesize cliff.toml, and render 3-persona release notes offline.")
        {
            versionOption,
            releaseDirOption,
            imageManifestOption,
            packageManifestOption,
            outputDirOption,
            dryRunOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctxResult = await _contextLoader.LoadAsync(parseResult, requireGitRepository: true, cancellationToken);
            if (!ctxResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctxResult);
            }

            LoadedCommandContext ctx = ctxResult.Value!;
            var lockOverride = CommandContextLoader.ResolveToolchainLockOverridePath(ctx);
            if (!lockOverride.IsSuccess)
            {
                return _contextLoader.EmitFailure(lockOverride);
            }

            OperationResult<SemVerVersion> versionResult = SemVerVersion.Parse(parseResult.GetValue(versionOption));
            if (!versionResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(versionResult);
            }

            OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> policies = _contextLoader.LoadPolicies(ctx);
            if (!policies.IsSuccess)
            {
                return _contextLoader.EmitFailure(policies);
            }

            var input = ReleaseInputDirectory.Resolve(ctx, versionResult.Value, parseResult.GetValue(releaseDirOption));
            if (!input.IsSuccess)
            {
                return _contextLoader.EmitFailure(input);
            }

            string releaseDir = input.Value!.Selected;
            ReleaseInputValidator inputValidator = new(policies.Value.Policy);
            OperationResult<ReleaseManifestInput> manifestResult = inputValidator.LoadAndValidate(releaseDir);
            if (!manifestResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(manifestResult);
            }

            if (manifestResult.Value!.Version != versionResult.Value)
            {
                return _contextLoader.EmitFailure(OperationResult.Fail(
                    DiagnosticCodes.ReleaseVersionMismatch,
                    $"release.yaml version '{manifestResult.Value.Version}' does not match --version '{versionResult.Value}'."));
            }

            OperationResult<ReleaseRange> range = await ReleaseRange.ResolveAsync(
                _gitValidator, ctx.RepositoryRoot, manifestResult.Value, cancellationToken);
            if (!range.IsSuccess)
            {
                return _contextLoader.EmitFailure(range);
            }

            ReleaseManifestInput manifest = range.Value!.Manifest;
            GitOid head = range.Value.Head;
            CommitPolicyEvaluator commitEvaluator = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<IReadOnlyList<CommitEvaluation>> evaluatedCommits = commitEvaluator.EvaluateRange(range.Value.Commits);
            if (!evaluatedCommits.IsSuccess)
            {
                return _contextLoader.EmitFailure(evaluatedCommits);
            }

            OperationResult links = ReleaseInputValidator.ValidateLinks(manifest.Fragments, evaluatedCommits.Value!);
            if (!links.IsSuccess)
            {
                return _contextLoader.EmitFailure(links);
            }

            OperationResult<ContractDiffDocument> contractDiff = await _diffPipeline.RunAsync(
                ctx.RepositoryRoot,
                ctx.Config.Contracts,
                manifest.BaseCommitOid,
                head,
                origin: manifest.PreviousPublishedTag is null ? ComparisonOrigin.InitialRelease : ComparisonOrigin.ResolvedTag,
                overrideToolchainLockPath: lockOverride.Value,
                cancellationToken: cancellationToken);
            if (!contractDiff.IsSuccess)
            {
                return _contextLoader.EmitFailure(contractDiff);
            }

            ReleaseContextEvaluator contextEvaluator = new(ctx.Config, policies.Value.Policy);
            OperationResult<ReleaseContextDocument> releaseContext = contextEvaluator.Evaluate(
                manifest, evaluatedCommits.Value!, contractDiff.Value!.Changes);
            if (!releaseContext.IsSuccess)
            {
                return _contextLoader.EmitFailure(releaseContext);
            }

            RenderingManifestLoader manifests = new(ctx.Config.Deliverables, manifest.Version, head);
            OperationResult<IReadOnlyList<RenderingImageEntry>> images = await manifests.LoadImagesAsync(
                parseResult.GetValue(imageManifestOption), cancellationToken);
            if (!images.IsSuccess)
            {
                return _contextLoader.EmitFailure(images);
            }

            OperationResult<IReadOnlyList<RenderingPackageEntry>> packages = await manifests.LoadPackagesAsync(
                parseResult.GetValue(packageManifestOption), cancellationToken);
            if (!packages.IsSuccess)
            {
                return _contextLoader.EmitFailure(packages);
            }

            GitCliffConfigSynthesizer synthesizer = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<string> cliffToml = await ResolveCliffTomlAsync(ctx, synthesizer, cancellationToken);
            if (!cliffToml.IsSuccess)
            {
                return _contextLoader.EmitFailure(cliffToml);
            }

            GitCliffContextEnricher enricher = new(policies.Value.Policy);
            OperationResult<ReleaseRenderingContextEntry[]> renderingContext = enricher.BuildRenderingContext(
                releaseContext.Value!,
                manifest,
                evaluatedCommits.Value!,
                new RenderingContractDiffSummary(contractDiff.Value.BaselineStatus, contractDiff.Value.BaseCommitOid,
                    contractDiff.Value.HeadCommitOid, contractDiff.Value.Coverage, contractDiff.Value.Changes),
                images.Value!,
                packages.Value!);
            if (!renderingContext.IsSuccess)
            {
                return _contextLoader.EmitFailure(renderingContext);
            }

            byte[] contextBytes = SerializeDocument(renderingContext.Value!, ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray);
            OperationResult<string> renderedNotes = await _cliffRenderer.RenderReleaseNotesAsync(
                cliffToml.Value!,
                contextBytes,
                embargoKeywords: policies.Value.Policy.EmbargoKeywords,
                overrideLockPath: lockOverride.Value,
                cancellationToken: cancellationToken);
            if (!renderedNotes.IsSuccess)
            {
                return _contextLoader.EmitFailure(renderedNotes);
            }

            bool dryRun = parseResult.GetValue(dryRunOption);
            string? outputDir = parseResult.GetValue(outputDirOption);
            bool previewOnly = dryRun && outputDir is null;
            if (previewOnly)
            {
                outputDir = Path.Combine(Path.GetTempPath(), $"islamu-preview-{Guid.NewGuid():N}");
            }

            List<string> inputs = [releaseDir];
            string?[] paths = [parseResult.GetValue(packageManifestOption), parseResult.GetValue(imageManifestOption)];
            inputs.AddRange(paths.Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => Path.GetDirectoryName(Path.GetFullPath(path!))!));

            var staged = StagedDirectory.TryCreate(outputDir ?? string.Empty, out var created, [.. inputs]);
            using StagedDirectory? workspace = created;
            if (workspace is null)
            {
                return _contextLoader.EmitFailure(staged);
            }

            OperationResult writeResult = await WritePreparedArtifactsAsync(
                workspace.Scratch,
                contractDiff.Value,
                releaseContext.Value!,
                contextBytes,
                renderedNotes.Value!,
                policies.Value.Policy.EmbargoKeywords,
                cancellationToken);
            if (!writeResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(writeResult);
            }

            if (!previewOnly)
            {
                OperationResult promoted = workspace.Promote(cancellationToken);
                if (!promoted.IsSuccess)
                {
                    return _contextLoader.EmitFailure(promoted);
                }
            }

            string destination = previewOnly ? "preview-only" : workspace.Destination;
            _output.WriteLine($"prepare_ok: version={versionResult.Value.Value} baseline={BaselineStatusFormat.ToWireValue(releaseContext.Value!.BaselineStatus)} dry_run={dryRun} {contractDiff.Value.DescribeRange()} output_dir={destination}");
            return ExitCodes.Success;
        });

        return command;
    }

    private static async Task<OperationResult<string>> ResolveCliffTomlAsync(
        LoadedCommandContext ctx,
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

    private static async Task<OperationResult> WritePreparedArtifactsAsync(
        string outputDir,
        ContractDiffDocument contractDiff,
        ReleaseContextDocument releaseContext,
        byte[] renderingContext,
        string releaseNotesMarkdown,
        IReadOnlyList<string> embargoKeywords,
        CancellationToken cancellationToken)
    {
        byte[] diff = SerializeDocument(contractDiff, ReleaseJsonContext.Default.ContractDiffDocument);
        byte[] context = SerializeDocument(releaseContext, ReleaseJsonContext.Default.ReleaseContextDocument);
        foreach (byte[] document in new[] { diff, context })
        {
            OperationResult safety = Release.Cli.Serialization.PublicJsonSafety.CheckPublicJson(document, embargoKeywords);
            if (!safety.IsSuccess)
            {
                return safety;
            }
        }

        // The renderer validated these exact context bytes and the resulting Markdown.
        (string FileName, byte[] Content)[] files =
        [
            ("contract-diff.v1.json", diff),
            ("release-context.v1.json", context),
            ("release-rendering-context.v1.json", renderingContext),
            ("release-notes.md", Encoding.UTF8.GetBytes(releaseNotesMarkdown.EndsWith('\n') ? releaseNotesMarkdown : releaseNotesMarkdown + "\n")),
        ];
        foreach ((string name, byte[] content) in files)
        {
            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                Path.Combine(outputDir, name), content, overwrite: false, cancellationToken);
            if (!write.IsSuccess)
            {
                return write;
            }
        }

        return OperationResult.Ok();
    }
}
