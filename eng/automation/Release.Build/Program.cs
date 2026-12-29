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

            BuildWorkspace workspace = new();
            int exit;
            using (workspace)
            {
                exit = await DispatchAsync(args, root, workspace);
            }

            return workspace.CleanupFailed && exit == 0 ? 1 : exit;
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

    private static async Task<int> DispatchAsync(string[] args, string root, BuildWorkspace workspace)
    {
        switch (args)
        {
            case ["ledger-update", _, _, _, _, _, _, _] or ["ledger-update", _, _, _, _, _, _, _, "--bootstrap"]:
                await LedgerUpdate.CheckAsync(args);
                break;
            case ["validate", var caller]:
                WorkflowPolicy.Validate(caller);
                break;
            case ["package"]:
                await CliPackages.PackageReleaseAsync(root, workspace.Path);
                break;
            case ["runtime-closure"]:
                await RuntimeClosure.VerifyAsync(root, workspace.Path);
                break;
            case ["native-smoke", var rid]:
                await RuntimeClosure.RunNativeAsync(root, workspace.Path, rid);
                break;
            case ["rehearse", var version]:
                await Rehearsal.RunAsync(root, workspace.Path, version);
                break;
            case ["drill-pack" or "drill-leg" or "drill-record" or "drill-resume"]:
                await TransferDrill.RunAsync(args[0], root, workspace.Path);
                break;
            case ["consumer-smoke", var package]:
                await ConsumerSmoke.RunAsync(root, workspace.Path, Path.GetFullPath(package));
                break;
            case ["binary-smoke", var binary]:
                await ConsumerSmoke.RunBinaryAsync(root, workspace.Path, Path.GetFullPath(binary));
                break;
            case ["registry-candidate" or "registry-ready" or "registry-confirm"]:
                await RegistryRecovery.RunAsync(args[0]);
                break;
            default:
                await Console.Error.WriteLineAsync("Usage: Release.Build ledger-update BASELINE_ROOT CANDIDATE_ROOT VERSION COMMIT CLI HISTORY_SIGNERS CURRENT_SIGNERS [--bootstrap] | validate DIRECTORY | package | rehearse VERSION | drill-pack | drill-leg | drill-record | drill-resume | consumer-smoke PACKAGE | binary-smoke BINARY | runtime-closure | native-smoke RID | registry-candidate | registry-ready | registry-confirm");
                return 64;
        }

        return 0;
    }
}
