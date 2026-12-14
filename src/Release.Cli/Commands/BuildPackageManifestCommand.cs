using System.CommandLine;
using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;
using Release.Cli.Serialization;

namespace Release.Cli.Commands;

internal sealed class BuildPackageManifestCommand(CommandContextLoader contextLoader, ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> dirOption = new("--directory") { Description = "Staging directory containing built package files and SBOMs.", Required = true };
        Option<string> versionOption = new("--version") { Description = "Release SemVer version (X.Y.Z).", Required = true };
        Option<string> commitOption = new("--commit") { Description = "Target Git commit OID.", Required = true };
        Option<string> outputOption = new("--output") { Description = "Output path for release-packages.v1.json.", Required = true };

        Command command = new("build-package-manifest", "Hash staged package deliverables and paired Syft SBOMs into release-packages.v1.json.")
        {
            dirOption,
            versionOption,
            commitOption,
            outputOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            OperationResult<SemVerVersion> version = SemVerVersion.Parse(parseResult.GetValue(versionOption));
            OperationResult<GitOid> commit = GitOid.Parse(parseResult.GetValue(commitOption));
            if (!version.IsSuccess)
            {
                return _contextLoader.EmitFailure(version);
            }

            if (!commit.IsSuccess)
            {
                return _contextLoader.EmitFailure(commit);
            }

            ReleasePackageManifestBuilder builder = new(ctx.Value!.Config.Deliverables);
            OperationResult<ReleasePackageManifestDocument> built = await builder.BuildAsync(
                parseResult.GetValue(dirOption)!,
                version.Value,
                commit.Value,
                cancellationToken);

            if (!built.IsSuccess)
            {
                return _contextLoader.EmitFailure(built);
            }

            string json = JsonSerializer.Serialize(built.Value!, ReleaseJsonContext.Default.ReleasePackageManifestDocument)
                .Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
            string outPath = Path.GetFullPath(parseResult.GetValue(outputOption)!);

            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                outPath, new UTF8Encoding(false).GetBytes(json), overwrite: true, cancellationToken);
            if (!write.IsSuccess)
            {
                return _contextLoader.EmitFailure(write);
            }

            _output.WriteLine($"package_manifest_ok: packages={built.Value!.Packages.Count} output={outPath}");
            return ExitCodes.Success;
        });

        return command;
    }
}
