using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Differs;
using Release.Cli.Infrastructure;
using Release.Cli.Policy;
using Release.Cli.Sealing;
using Release.Cli.Toolchain;
using Release.Cli.Trust;

namespace Release.Cli.Commands;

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
        ReleaseConfigLoader configLoader = new();
        ReleasePolicyLoader policyLoader = new();
        CommandContextLoader contextLoader = new(globalOptions, gitValidator, configLoader, policyLoader, output);
        ChangeFragmentStore changeStore = new(timeProvider ?? TimeProvider.System);
        GitProcessObjectReader gitObjectReader = new(processRunner);
        ContractDiffPipeline diffPipeline = new(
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

        _rootCommand = new RootCommand("ISLAMU Release Engineering — offline-first release governance, contract diffing, sealing, and verification CLI.");
        _rootCommand.Options.Add(globalOptions.ConfigPath);
        _rootCommand.Options.Add(globalOptions.RepoPath);

        _rootCommand.Subcommands.Add(new PreflightCommitCommand(contextLoader, output).Build());
        _rootCommand.Subcommands.Add(new PreflightRangeCommand(contextLoader, gitValidator, output).Build());
        _rootCommand.Subcommands.Add(new CreateChangeCommand(contextLoader, changeStore, inputs, output).Build());
        _rootCommand.Subcommands.Add(new EnsureToolsCommand(contextLoader, toolchainDownloader, output).Build());
        _rootCommand.Subcommands.Add(new VerifyToolsCommand(contextLoader, toolchainStore, output).Build());
        _rootCommand.Subcommands.Add(new VerifyReleaseTagCommand(contextLoader, tagVerifier, output).Build());
        _rootCommand.Subcommands.Add(new DiffContractsCommand(contextLoader, diffPipeline, output).Build());
        _rootCommand.Subcommands.Add(new BuildPackageManifestCommand(contextLoader, output).Build());
        _rootCommand.Subcommands.Add(new PrepareCommand(contextLoader, prepare, output).Build());
        _rootCommand.Subcommands.Add(new SealArtifactsCommand(contextLoader, output).Build());
        _rootCommand.Subcommands.Add(new VerifyChecksumsCommand(contextLoader, blobVerifier, output).Build());
        _rootCommand.Subcommands.Add(new SyncPublicChangelogCommand(contextLoader, blobVerifier, output).Build());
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
