using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Release.Build.Operations;

namespace Release.Build;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            string root = Directory.GetCurrentDirectory();
            if (!File.Exists(Path.Combine(root, "Release.slnx")))
            {
                throw new InvalidOperationException("Run Release.Build from the repository root.");
            }

            using BuildWorkspace workspace = new();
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or InvalidDataException or Win32Exception or JsonException or TimeoutException)
        {
            await Console.Error.WriteLineAsync($"Release.Build: {ex.Message}");
            return 1;
        }
    }
}

internal sealed class BuildWorkspace : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("release-build-");
    public string Path => _directory.FullName;

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            // Git writes read-only loose objects. Windows refuses to delete them even in a private scratch tree.
            EnumerationOptions options = new()
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
            };
            foreach (FileInfo file in _directory.EnumerateFiles("*", options))
            {
                if (file.IsReadOnly && file.FullName.Contains(@"\.git\objects\", StringComparison.OrdinalIgnoreCase))
                {
                    file.IsReadOnly = false;
                }
            }
        }

        _directory.Delete(recursive: true);
    }
}

internal sealed partial class BuildProcess(string directory, IReadOnlyDictionary<string, string?> environment)
{
    // Surface build error codes without copying paths, feeds or caller content into logs.
    [GeneratedRegex(@"\berror (?<code>[A-Z]{2,12}[0-9]{3,6})\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex BuildError();

    public async Task<string> RunAsync(string executable, string[] arguments, int expectedExit = 0, bool trimOutput = true)
    {
        ProcessStartInfo start = new(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in environment)
        {
            start.Environment[name] = value;
        }

        using Process child = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {executable}.");
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(15));
        StringBuilder output = new();
        try
        {
            char[] buffer = new char[4096];
            int count;
            while ((count = await child.StandardOutput.ReadAsync(buffer, deadline.Token)) != 0)
            {
                if (output.Length + count > 1024 * 1024)
                {
                    throw new InvalidDataException($"{executable} exceeded the build output budget.");
                }

                output.Append(buffer, 0, count);
            }

            await child.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException($"{executable} exceeded the build deadline.", ex);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                if (!child.WaitForExit(milliseconds: 5000))
                {
                    await Console.Error.WriteLineAsync($"Failed to confirm {executable} termination.");
                }
            }
        }

        if (child.ExitCode != expectedExit)
        {
            string codes = string.Join(", ", BuildError().Matches(output.ToString())
                .Select(match => match.Groups["code"].Value).Distinct(StringComparer.Ordinal).Take(5));
            string diagnostic = codes.Length == 0 ? "" : $" Build errors: {codes}.";
            throw new InvalidOperationException($"{executable} {arguments[0]} exited {child.ExitCode}; expected {expectedExit}.{diagnostic}");
        }

        return trimOutput ? output.ToString().Trim() : output.ToString();
    }
}
