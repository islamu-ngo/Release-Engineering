using System.CommandLine;
using Release.Cli.Commands;
using Release.Infrastructure.FileSystem;
using Release.Infrastructure.Git;
using Release.Infrastructure.Json;
using Release.Infrastructure.OpenSsh;
using Release.Infrastructure.Processes;
using Release.Infrastructure.Tools;
using Release.Infrastructure.Yaml;

namespace Release.Cli.Composition;

internal sealed class CliApplication
{
    private readonly RootCommand _rootCommand;
    private readonly ICommandOutput _output;

    public CliApplication(
        ICommandOutput output,
        IProcessRunner processRunner,
        ToolchainStore toolchainStore,
        IToolchainDownloader toolchainDownloader,
        TimeProvider? timeProvider = null)
    {
        _output = output;
        GlobalCommandOptions globalOptions = new();
        GitRepositoryValidator gitValidator = new(processRunner);
        RepositoryFiles files = new();
        ReleaseWorkspace workspace = new();
        CommandContextLoader contextLoader = new(globalOptions, gitValidator, files, output);
        ChangeFragmentStore changeStore = new(timeProvider ?? TimeProvider.System);
        GitProcessObjectReader gitObjectReader = new(processRunner);
        ContractDiffPipeline diffPipeline = ContractDiffPipeline.CreateComplete(
        [
            new OasDiffContractDiffer(toolchainStore, processRunner, gitObjectReader),
            new ConfigurationContractDiffer(gitObjectReader),
            new JsonSchemaContractDiffer(gitObjectReader),
            new EfMigrationContractDiffer(gitObjectReader),
            new DefinitionStoreContractDiffer(gitObjectReader),
        ], gitObjectReader);
        GitCliffRenderer cliffRenderer = new(toolchainStore, processRunner);
        ReleaseInputs inputs = new();
        PrepareRelease prepare = new(inputs, gitValidator, diffPipeline, cliffRenderer, new PreparedOutput());
        GitTagSignatureVerifier tagVerifier = new(processRunner, gitValidator);
        SshBlobSignatureVerifier blobVerifier = new(processRunner);

        VerifyRelease verify = new(workspace, blobVerifier, files);
        SyncLedger sync = new(workspace, verify, new PublicChangelogSynchronizer());

        _rootCommand = new RootCommand("ISLAMU Release Engineering — offline-first release governance, contract diffing, sealing, and verification CLI.");
        _rootCommand.Options.Add(globalOptions.ConfigPath);
        _rootCommand.Options.Add(globalOptions.RepoPath);

        _rootCommand.Subcommands.Add(new PreflightCommitCommand(contextLoader, files, output).Build());
        _rootCommand.Subcommands.Add(new PreflightRangeCommand(contextLoader, gitValidator, output).Build());
        _rootCommand.Subcommands.Add(new CreateChangeCommand(contextLoader, new CreateChange(inputs, changeStore), output).Build());
        _rootCommand.Subcommands.Add(new EnsureToolsCommand(contextLoader, toolchainDownloader, MachineResultWriter.EnsureTools, output).Build());
        _rootCommand.Subcommands.Add(new VerifyToolsCommand(contextLoader, toolchainStore, output).Build());
        _rootCommand.Subcommands.Add(new VerifyReleaseTagCommand(contextLoader, tagVerifier, output).Build());
        _rootCommand.Subcommands.Add(new DiffContractsCommand(contextLoader, diffPipeline, workspace, output).Build());
        _rootCommand.Subcommands.Add(new BuildPackageManifestCommand(contextLoader, workspace, output).Build());
        _rootCommand.Subcommands.Add(new PrepareCommand(contextLoader, prepare, output).Build());
        _rootCommand.Subcommands.Add(new SealArtifactsCommand(contextLoader, new SealRelease(workspace), output).Build());
        _rootCommand.Subcommands.Add(new VerifyChecksumsCommand(contextLoader, verify, output).Build());
        _rootCommand.Subcommands.Add(new SyncPublicChangelogCommand(contextLoader, sync, MachineResultWriter.SyncPublicChangelog, output).Build());
    }

    public static CliApplication CreateDefault()
    {
        ToolchainStore store = new();
        return new CliApplication(
            new ConsoleCommandOutput(),
            new ProcessRunner(),
            store,
            new ToolchainDownloader(store));
    }

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        ParseResult parseResult = _rootCommand.Parse(args);
        if (parseResult.Errors.Count > 0 || parseResult.UnmatchedTokens.Count > 0)
        {
            foreach (System.CommandLine.Parsing.ParseError error in parseResult.Errors)
            {
                _output.WriteErrorLine(error.Message);
            }

            foreach (string unmatched in parseResult.UnmatchedTokens)
            {
                _output.WriteErrorLine($"Unrecognized command or argument '{unmatched}'.");
            }

            return ExitCodes.Usage;
        }

        InvocationConfiguration invocation = new()
        {
            Output = _output.StandardOut,
            Error = _output.StandardError,
            EnableDefaultExceptionHandler = false,
        };

        return await parseResult.InvokeAsync(invocation, cancellationToken);
    }
}
