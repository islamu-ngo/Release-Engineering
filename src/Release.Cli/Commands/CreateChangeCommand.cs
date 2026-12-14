using System.CommandLine;
using System.Text;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Commands;

internal sealed class CreateChangeCommand(
    CommandContextLoader contextLoader,
    ChangeIdPolicy changeIdPolicy,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ChangeIdPolicy _changeIdPolicy = changeIdPolicy;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> typeOption = new("--type") { Description = "Conventional commit type.", Required = true };
        Option<string> scopeOption = new("--scope") { Description = "Registered scope name.", Required = true };
        Option<string> titleOption = new("--title") { Description = "Short human-readable change title.", Required = true };
        Option<string> summaryOption = new("--summary") { Description = "Detailed change summary.", Required = true };
        Option<string?> groupOption = new("--group") { Description = "Optional changelog group override." };
        Option<string?> targetOption = new("--target") { Description = "Optional target release ref." };

        Command command = new("create-change", "Allocate a deterministic optional high-impact CHG-YYYY-NNNN release fragment.")
        {
            typeOption,
            scopeOption,
            titleOption,
            summaryOption,
            groupOption,
            targetOption,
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
            string group = parseResult.GetValue(groupOption) ?? "Features";

            CommitPolicyEvaluator evaluator = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<CommitEvaluation> probe = evaluator.EvaluateMessage($"{type}({scope}): {title}");
            if (!probe.IsSuccess)
            {
                return _contextLoader.EmitFailure(probe);
            }

            string changesDir = Path.Combine(ctx.Value!.RepositoryRoot, ctx.Value.Config.Changelog.ArchiveRoot.Value, "changes");
            Directory.CreateDirectory(changesDir);

            OperationResult<ChangeId> allocated = _changeIdPolicy.AllocateNextId(changesDir);
            if (!allocated.IsSuccess)
            {
                return _contextLoader.EmitFailure(allocated);
            }

            ChangeFragment fragment = new(1, allocated.Value, type, scope, group, title, summary, Backport: false, Impacts: []);
            string yaml = ChangeIdPolicy.FormatFragmentYaml(fragment);
            string destPath = Path.Combine(changesDir, $"{allocated.Value.Value}.yaml");

            OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                destPath, new UTF8Encoding(false).GetBytes(yaml), overwrite: false, cancellationToken);
            if (!write.IsSuccess)
            {
                return _contextLoader.EmitFailure(write);
            }

            _output.WriteLine($"created_change: {allocated.Value.Value} path={destPath}");
            return ExitCodes.Success;
        });

        return command;
    }
}
