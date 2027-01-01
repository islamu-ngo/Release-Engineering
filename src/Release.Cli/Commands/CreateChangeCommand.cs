using System.CommandLine;
using Release.Core.Values;

namespace Release.Cli.Commands;

internal sealed class CreateChangeCommand(
    CommandContextLoader contextLoader,
    CreateChange createChange,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> typeOption = new("--type") { Description = "Conventional commit type.", Required = true };
        Option<string> scopeOption = new("--scope") { Description = "Registered scope name.", Required = true };
        Option<string> titleOption = new("--title") { Description = "Short human-readable change title.", Required = true };
        Option<string> summaryOption = new("--summary") { Description = "Detailed change summary.", Required = true };
        Option<string?> groupOption = new("--group") { Description = "Optional changelog group override." };
        Option<string> versionOption = new("--version") { Description = "Target release version.", Required = true };
        Option<string?> directoryOption = new("--release-dir") { Description = "Override the versioned author input directory." };

        Command command = new("create-change", "Allocate a deterministic optional high-impact CHG-YYYY-NNNN release fragment.")
        {
            typeOption,
            scopeOption,
            titleOption,
            summaryOption,
            groupOption,
            versionOption,
            directoryOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: false, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> policies = _contextLoader.LoadPolicies(ctx.Value!);
            if (!policies.IsSuccess)
            {
                return _contextLoader.EmitFailure(policies);
            }

            string type = parseResult.GetValue(typeOption)!;
            string scope = parseResult.GetValue(scopeOption)!;
            string title = parseResult.GetValue(titleOption)!;
            string summary = parseResult.GetValue(summaryOption)!;

            var draft = ChangeDraft.Create(policies.Value.Policy, policies.Value.Scopes, type, scope,
                title, summary, parseResult.GetValue(groupOption));
            if (!draft.IsSuccess)
            {
                return _contextLoader.EmitFailure(draft);
            }

            var version = SemVerVersion.Parse(parseResult.GetValue(versionOption));
            if (!version.IsSuccess)
            {
                return _contextLoader.EmitFailure(version);
            }

            var created = await createChange.RunAsync(ctx.Value!.RepositoryRoot, ctx.Value.Config, version.Value,
                parseResult.GetValue(directoryOption), draft.Value!, cancellationToken);
            if (!created.IsSuccess)
            {
                return _contextLoader.EmitFailure(created);
            }

            _output.WriteLine($"created_change: {created.Value.Id.Value} path={created.Value.Path}");
            return ExitCodes.Success;
        });

        return command;
    }
}
