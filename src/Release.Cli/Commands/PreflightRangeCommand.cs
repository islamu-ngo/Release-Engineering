using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Trust;

namespace Release.Cli.Commands;

internal sealed class PreflightRangeCommand(
    CommandContextLoader contextLoader,
    GitRepositoryValidator gitValidator,
    ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly GitRepositoryValidator _gitValidator = gitValidator;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Option<string> targetOption = new("--target")
        {
            Description = "Base Git ref or commit OID (exclusive).",
            Required = true,
        };
        Option<string> headOption = new("--head")
        {
            Description = "Head Git ref or commit OID (defaults to HEAD).",
            DefaultValueFactory = _ => "HEAD",
        };

        Command command = new("preflight-range", "Validate every commit in a Git commit range against release policy and scope registry.")
        {
            targetOption,
            headOption,
        };

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            OperationResult<LoadedCommandContext> ctx = await _contextLoader.LoadAsync(parseResult, requireGitRepository: true, cancellationToken);
            if (!ctx.IsSuccess)
            {
                return _contextLoader.EmitFailure(ctx);
            }

            OperationResult<(ReleasePolicy Policy, ScopeRegistry Scopes)> policies = _contextLoader.LoadPolicies(ctx.Value!);
            if (!policies.IsSuccess)
            {
                return _contextLoader.EmitFailure(policies);
            }

            string target = parseResult.GetValue(targetOption)!;
            string head = parseResult.GetValue(headOption) ?? "HEAD";
            OperationResult<IReadOnlyList<GitCommitRecord>> commits = await _gitValidator.ReadCommitRangeAsync(
                ctx.Value!.RepositoryRoot,
                $"{target}..{head}",
                cancellationToken);

            if (!commits.IsSuccess)
            {
                return _contextLoader.EmitFailure(commits);
            }

            CommitPolicyEvaluator evaluator = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<IReadOnlyList<CommitEvaluation>> evaluated = evaluator.EvaluateRange(commits.Value!);
            if (!evaluated.IsSuccess)
            {
                return _contextLoader.EmitFailure(evaluated);
            }

            _output.WriteLine($"preflight_range_ok: validated={evaluated.Value!.Count} range={target}..{head}");
            return ExitCodes.Success;
        });

        return command;
    }
}
