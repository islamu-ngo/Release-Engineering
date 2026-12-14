using System.CommandLine;
using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Differs;
using Release.Cli.Differs.Models;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;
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
        Option<string?> releaseDirOption = new("--release-dir") { Description = "Directory containing release.yaml and summary.md." };
        Option<string?> imageManifestOption = new("--image-manifest") { Description = "Optional path to release-images.v1.json." };
        Option<string?> packageManifestOption = new("--package-manifest") { Description = "Optional path to release-packages.v1.json." };
        Option<string?> outputDirOption = new("--output-dir") { Description = "Directory for prepared release artifacts." };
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

            OperationResult<GitOid> headOid = await _gitValidator.ResolveCommitOidAsync(ctx.RepositoryRoot, "HEAD", cancellationToken);
            if (!headOid.IsSuccess)
            {
                return _contextLoader.EmitFailure(headOid);
            }

            string releaseDir = ResolveReleaseDirectory(ctx, parseResult.GetValue(releaseDirOption), versionResult.Value);
            OperationResult<ReleaseManifestInput> manifestResult = await LoadAndValidateInputsAsync(
                ctx.RepositoryRoot, releaseDir, policies.Value.Policy, cancellationToken);
            if (!manifestResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(manifestResult);
            }

            ReleaseManifestInput manifest = manifestResult.Value!;
            string rangeSpec = manifest.PreviousPublishedTag is { } prevTag
                ? $"{prevTag.TagName}..HEAD"
                : $"{manifest.BaseCommitOid!.Value.Value}..HEAD";

            OperationResult<IReadOnlyList<GitCommitRecord>> commits = await _gitValidator.ReadCommitRangeAsync(
                ctx.RepositoryRoot, rangeSpec, cancellationToken);
            if (!commits.IsSuccess)
            {
                return _contextLoader.EmitFailure(commits);
            }

            CommitPolicyEvaluator commitEvaluator = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<IReadOnlyList<CommitEvaluation>> evaluatedCommits = commitEvaluator.EvaluateRange(commits.Value!);
            if (!evaluatedCommits.IsSuccess)
            {
                return _contextLoader.EmitFailure(evaluatedCommits);
            }

            string? lockOverride = CommandContextLoader.ResolveToolchainLockOverridePath(ctx);
            OperationResult<ContractDiffDocument> contractDiff = await _diffPipeline.RunAsync(
                ctx.RepositoryRoot,
                ctx.Config.Contracts,
                manifest.BaseCommitOid,
                headOid.Value,
                manifest.BaselineStatus == BaselineStatus.InitialRelease,
                overrideToolchainLockPath: lockOverride,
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

            OperationResult<IReadOnlyList<RenderingImageEntry>> images = await LoadOptionalImagesAsync(
                ctx, parseResult.GetValue(imageManifestOption), versionResult.Value, headOid.Value, cancellationToken);
            if (!images.IsSuccess)
            {
                return _contextLoader.EmitFailure(images);
            }

            OperationResult<IReadOnlyList<RenderingPackageEntry>> packages = await LoadOptionalPackagesAsync(
                ctx, parseResult.GetValue(packageManifestOption), versionResult.Value, headOid.Value, cancellationToken);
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
                new RenderingContractDiffSummary(contractDiff.Value.BaselineStatus, contractDiff.Value.Changes),
                images.Value!,
                packages.Value!);
            if (!renderingContext.IsSuccess)
            {
                return _contextLoader.EmitFailure(renderingContext);
            }

            OperationResult<string> renderedNotes = await _cliffRenderer.RenderReleaseNotesAsync(
                cliffToml.Value!,
                renderingContext.Value!,
                overrideLockPath: lockOverride,
                cancellationToken: cancellationToken);
            if (!renderedNotes.IsSuccess)
            {
                return _contextLoader.EmitFailure(renderedNotes);
            }

            bool dryRun = parseResult.GetValue(dryRunOption);
            string outputDir = ResolveOutputDirectory(parseResult.GetValue(outputDirOption), releaseDir, dryRun);
            OperationResult writeResult = await WritePreparedArtifactsAsync(
                outputDir,
                contractDiff.Value,
                releaseContext.Value!,
                renderingContext.Value!,
                renderedNotes.Value!,
                cancellationToken);
            if (!writeResult.IsSuccess)
            {
                return _contextLoader.EmitFailure(writeResult);
            }

            _output.WriteLine($"prepare_ok: version={versionResult.Value.Value} baseline={releaseContext.Value!.BaselineStatus} dry_run={dryRun} output_dir={outputDir}");
            return ExitCodes.Success;
        });

        return command;
    }

    private async Task<OperationResult<ReleaseManifestInput>> LoadAndValidateInputsAsync(
        string repoRoot,
        string releaseDir,
        ReleasePolicy policy,
        CancellationToken cancellationToken)
    {
        ReleaseInputValidator inputValidator = new(policy);
        OperationResult<ReleaseManifestInput> initial = inputValidator.LoadAndValidate(releaseDir, []);
        if (!initial.IsSuccess)
        {
            return initial;
        }

        string range = initial.Value!.PreviousPublishedTag is { } prev
            ? $"{prev.TagName}..HEAD"
            : $"{initial.Value.BaseCommitOid!.Value.Value}..HEAD";

        OperationResult<IReadOnlyList<GitCommitRecord>> commits = await _gitValidator.ReadCommitRangeAsync(repoRoot, range, cancellationToken);
        if (!commits.IsSuccess)
        {
            return OperationResult<ReleaseManifestInput>.FailFrom(commits);
        }

        return inputValidator.LoadAndValidate(releaseDir, commits.Value!);
    }

    private static async Task<OperationResult<IReadOnlyList<RenderingImageEntry>>> LoadOptionalImagesAsync(
        LoadedCommandContext ctx,
        string? imageManifestPath,
        SemVerVersion version,
        GitOid commitOid,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imageManifestPath))
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.Ok([]);
        }

        string fullPath = Path.GetFullPath(imageManifestPath);
        if (!File.Exists(fullPath))
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.Fail(
                DiagnosticCodes.ImageManifestInvalid,
                $"Image manifest not found at '{fullPath}'.");
        }

        string json = await File.ReadAllTextAsync(fullPath, cancellationToken);
        ReleaseImageManifestValidator validator = new(ctx.Config.Deliverables);
        OperationResult<ReleaseImageManifestDocument> validated = validator.ParseAndValidate(json, version, commitOid);
        if (!validated.IsSuccess)
        {
            return OperationResult<IReadOnlyList<RenderingImageEntry>>.FailFrom(validated);
        }

        IReadOnlyList<RenderingImageEntry> projected = validated.Value!.Images
            .Select(i => new RenderingImageEntry(i.ImageName, i.Digest, i.CanonicalReferences))
            .ToList();
        return OperationResult<IReadOnlyList<RenderingImageEntry>>.Ok(projected);
    }

    private static async Task<OperationResult<IReadOnlyList<RenderingPackageEntry>>> LoadOptionalPackagesAsync(
        LoadedCommandContext ctx,
        string? packageManifestPath,
        SemVerVersion version,
        GitOid commitOid,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(packageManifestPath))
        {
            return OperationResult<IReadOnlyList<RenderingPackageEntry>>.Ok([]);
        }

        string fullPath = Path.GetFullPath(packageManifestPath);
        if (!File.Exists(fullPath))
        {
            return OperationResult<IReadOnlyList<RenderingPackageEntry>>.Fail(
                DiagnosticCodes.PackageManifestInvalid,
                $"Package manifest not found at '{fullPath}'.");
        }

        string json = await File.ReadAllTextAsync(fullPath, cancellationToken);
        ReleasePackageManifestBuilder builder = new(ctx.Config.Deliverables);
        OperationResult<ReleasePackageManifestDocument> validated = builder.ParseAndValidateSchema(json, version, commitOid);
        if (!validated.IsSuccess)
        {
            return OperationResult<IReadOnlyList<RenderingPackageEntry>>.FailFrom(validated);
        }

        IReadOnlyList<RenderingPackageEntry> projected = validated.Value!.Packages
            .Select(p => new RenderingPackageEntry(p.Id, p.Surface, p.Rid, p.Format, p.FileName, p.Sha256, p.SizeBytes, p.SbomFileName))
            .ToList();
        return OperationResult<IReadOnlyList<RenderingPackageEntry>>.Ok(projected);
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

        string content = await File.ReadAllTextAsync(customPath.Value!, cancellationToken);
        return synthesizer.ValidateCustomConfig(content, customPath.Value!);
    }

    private static async Task<OperationResult> WritePreparedArtifactsAsync(
        string outputDir,
        ContractDiffDocument contractDiff,
        ReleaseContextDocument releaseContext,
        ReleaseRenderingContextEntry[] renderingContext,
        string releaseNotesMarkdown,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDir);
        UTF8Encoding utf8 = new(false);

        (string FileName, string Content)[] files =
        [
            ("contract-diff.v1.json", JsonSerializer.Serialize(contractDiff, ReleaseJsonContext.Default.ContractDiffDocument).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n"),
            ("release-context.v1.json", JsonSerializer.Serialize(releaseContext, ReleaseJsonContext.Default.ReleaseContextDocument).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n"),
            ("release-rendering-context.v1.json", JsonSerializer.Serialize(renderingContext, ReleaseJsonContext.Default.ReleaseRenderingContextEntryArray).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n"),
            ("release-notes.md", releaseNotesMarkdown.EndsWith('\n') ? releaseNotesMarkdown : releaseNotesMarkdown + "\n"),
        ];

        foreach ((string name, string content) in files)
        {
            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                Path.Combine(outputDir, name), utf8.GetBytes(content), overwrite: true, cancellationToken);
            if (!write.IsSuccess)
            {
                return write;
            }
        }

        return OperationResult.Ok();
    }

    private static string ResolveReleaseDirectory(LoadedCommandContext ctx, string? explicitDir, SemVerVersion version) =>
        string.IsNullOrWhiteSpace(explicitDir)
            ? Path.Combine(ctx.RepositoryRoot, ctx.Config.Changelog.ArchiveRoot.Value, version.Value)
            : Path.GetFullPath(explicitDir);

    private static string ResolveOutputDirectory(string? explicitOutput, string releaseDir, bool dryRun)
    {
        if (!string.IsNullOrWhiteSpace(explicitOutput))
        {
            return Path.GetFullPath(explicitOutput);
        }

        return dryRun
            ? Path.Combine(Path.GetTempPath(), $"islamu-prepare-dryrun-{Guid.NewGuid():N}")
            : releaseDir;
    }
}
