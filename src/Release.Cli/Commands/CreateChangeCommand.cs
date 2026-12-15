using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Infrastructure;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Core.Values;

namespace Release.Cli.Commands;

internal sealed class CreateChangeCommand(
    CommandContextLoader contextLoader,
    ChangeFragmentStore changeStore,
    IReleaseInputs inputs,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ChangeFragmentStore _changeStore = changeStore;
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

            CommitPolicyEvaluator evaluator = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<CommitEvaluation> probe = evaluator.EvaluateMessage($"{type}({scope}): {title}");
            if (!probe.IsSuccess)
            {
                return _contextLoader.EmitFailure(probe);
            }

            var version = SemVerVersion.Parse(parseResult.GetValue(versionOption));
            if (!version.IsSuccess)
            {
                return _contextLoader.EmitFailure(version);
            }

            var input = inputs.Resolve(ctx.Value!.RepositoryRoot, ctx.Value.Config, version.Value, parseResult.GetValue(directoryOption));
            if (!input.IsSuccess)
            {
                return _contextLoader.EmitFailure(input);
            }

            string group = parseResult.GetValue(groupOption) ?? probe.Value!.Group ?? "Changes";
            if (probe.Value!.Visibility != CommitVisibility.Public || probe.Value.Type != type || probe.Value.Scope != scope
                || string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(summary) || title.Any(char.IsControl))
            {
                return _contextLoader.EmitFailure(OperationResult.Fail(
                    "change_fragment_invalid", "Provide a visible type and scope, a single-line title and nonempty guidance."));
            }

            var safety = ContentSafetyScanner.CheckPublicText($"{group}\n{title}\n{summary}", policies.Value.Policy.EmbargoKeywords, "change fragment");
            if (!safety.IsSuccess)
            {
                return _contextLoader.EmitFailure(safety);
            }

            var created = await _changeStore.CreateAsync(
                versionTree: input.Value!.VersionTree, releaseDirectory: input.Value.Selected,
                createFragment: id => new ChangeFragment(1, id, type, scope, group, title, summary, Backport: false, Impacts: []),
                cancellationToken: cancellationToken);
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
