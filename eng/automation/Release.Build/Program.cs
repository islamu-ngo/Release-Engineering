using System.ComponentModel;
using System.Text.Json;
using Release.Build.Operations;

namespace Release.Build;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            string root = Directory.GetCurrentDirectory();
            if (args is ["prepare-and-seal"])
            {
                await PrepareAndSeal.RunAsync(root);
                return 0;
            }

            if (!File.Exists(Path.Combine(root, "Release.slnx")))
            {
                throw new InvalidOperationException("Run Release.Build from the repository root.");
            }

            return await DispatchAsync(args, root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or JsonException)
        {
            await Console.Error.WriteLineAsync("Release.Build: Cannot access or decode build inputs or outputs.");
            return 1;
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or TimeoutException)
        {
            await Console.Error.WriteLineAsync($"Release.Build: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> DispatchAsync(string[] args, string root)
    {
        Func<string, Task> run;
        switch (args)
        {
            case ["ledger-update", ..] when LedgerRequest.Parse(args.AsSpan(1)) is { } request:
                await LedgerUpdate.CheckAsync(request);
                return 0;
            case ["validate", var caller]:
                WorkflowPolicy.Validate(caller);
                return 0;
            case ["package"]:
                run = path => CliPackages.PackageReleaseAsync(root, path);
                break;
            case ["runtime-closure"]:
                run = path => RuntimeClosure.VerifyAsync(root, path);
                break;
            case ["warm-runtime-packs"]:
                run = path => RuntimeClosure.WarmAsync(root, path);
                break;
            case ["native-smoke", var rid]:
                run = path => RuntimeClosure.RunNativeAsync(root, path, rid);
                break;
            case ["rehearse", var version]:
                run = path => Rehearsal.RunAsync(root, path, version);
                break;
            case ["drill-pack"]:
                run = path => TransferDrill.RunAsync(TransferDrill.Step.Pack, root, path);
                break;
            case ["drill-leg"]:
                run = path => TransferDrill.RunAsync(TransferDrill.Step.Leg, root, path);
                break;
            case ["drill-record"]:
                run = path => TransferDrill.RunAsync(TransferDrill.Step.Record, root, path);
                break;
            case ["drill-resume"]:
                run = path => TransferDrill.RunAsync(TransferDrill.Step.Resume, root, path);
                break;
            case ["consumer-smoke", var package]:
                run = path => ConsumerSmoke.RunAsync(root, path, Path.GetFullPath(package));
                break;
            case ["binary-smoke", var binary]:
                run = path => ConsumerSmoke.RunBinaryAsync(root, path, Path.GetFullPath(binary));
                break;
            case ["registry-candidate"]:
                await RegistryRecovery.RunAsync(RegistryRecovery.Step.Candidate);
                return 0;
            case ["registry-ready"]:
                await RegistryRecovery.RunAsync(RegistryRecovery.Step.Ready);
                return 0;
            case ["registry-confirm"]:
                await RegistryRecovery.RunAsync(RegistryRecovery.Step.Confirm);
                return 0;
            default:
                await Console.Error.WriteLineAsync("Usage: Release.Build ledger-update --baseline ROOT --candidate ROOT --version VERSION --commit OID --cli CLI --history-signers FILE --current-signers FILE [--bootstrap] | validate DIRECTORY | package | rehearse VERSION | drill-pack | drill-leg | drill-record | drill-resume | consumer-smoke PACKAGE | binary-smoke BINARY | runtime-closure | warm-runtime-packs | native-smoke RID | registry-candidate | registry-ready | registry-confirm");
                return 64;
        }

        BuildWorkspace workspace = new();
        using (workspace)
        {
            await run(workspace.Path);
        }

        return workspace.CleanupFailed ? 1 : 0;
    }
}
