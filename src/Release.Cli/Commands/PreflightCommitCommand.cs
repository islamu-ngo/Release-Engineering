using System.CommandLine;
using Release.Cli.Abstractions;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;

namespace Release.Cli.Commands;

internal sealed class PreflightCommitCommand(CommandContextLoader contextLoader, ICommandOutput output)
{
    private readonly CommandContextLoader _contextLoader = contextLoader;
    private readonly ICommandOutput _output = output;

    public Command Build()
    {
        Argument<string> messageFileArg = new("message-file")
        {
            Description = "Path to the Git commit message file to validate.",
        };
        messageFileArg.Validators.Add(result =>
        {
            string? value = result.GetValueOrDefault<string>();
            if (!string.IsNullOrEmpty(value) && value.StartsWith('-'))
            {
                result.AddError($"Unrecognized option '{value}'.");
            }
        });
        Option<string?> targetOption = new("--target")
        {
            Description = "Optional target ref for context.",
        };

        Command command = new("preflight-commit", "Validate a single commit message against release policy and scope registry.")
        {
            messageFileArg,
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

            string messageFile = Path.GetFullPath(parseResult.GetValue(messageFileArg)!);
            if (!File.Exists(messageFile))
            {
                return _contextLoader.EmitFailure(OperationResult.Fail(
                    DiagnosticCodes.CommitMessageEmpty,
                    $"Commit message file not found at '{messageFile}'."));
            }

            string rawMessage = await File.ReadAllTextAsync(messageFile, cancellationToken);
            CommitPolicyEvaluator evaluator = new(policies.Value.Policy, policies.Value.Scopes);
            OperationResult<CommitEvaluation> evaluated = evaluator.EvaluateMessage(rawMessage);
            if (!evaluated.IsSuccess)
            {
                return _contextLoader.EmitFailure(evaluated);
            }

            _output.WriteLine($"preflight_commit_ok: {evaluated.Value!.Type}({evaluated.Value.Scope}) visibility={evaluated.Value.Visibility}");
            return ExitCodes.Success;
        });

        return command;
    }
}
