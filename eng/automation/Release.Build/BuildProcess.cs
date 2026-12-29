using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Release.Build;

internal sealed partial class BuildProcess(string directory, IReadOnlyDictionary<string, string?> environment)
{
    private const int OutputLimit = 1024 * 1024;

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,47}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Label();

    [GeneratedRegex(@"\berror (?<code>[A-Z]{2,12}[0-9]{3,6})\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex BuildError();

    public Task<string> RunReceiptAsync(string operation, string executable, string[] arguments) =>
        RunCoreAsync(operation, executable, arguments, 0, OutputFormat.Receipt, null, default);

    public Task<string> RunAsync(string operation, string executable, string[] arguments,
        int expectedExit = 0, bool trimOutput = true, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
        RunCoreAsync(operation, executable, arguments, expectedExit, trimOutput ? OutputFormat.Trimmed : OutputFormat.Text, timeout, cancellationToken);

    private async Task<string> RunCoreAsync(string operation, string executable, string[] arguments,
        int expectedExit, OutputFormat format, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        if (!Label().IsMatch(operation))
        {
            throw new InvalidDataException("Invalid build operation label.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using CancellationTokenSource deadline = new(timeout ?? TimeSpan.FromMinutes(15));
        using var child = Start(operation, executable, arguments);
        using CancellationTokenSource cleanup = new();
        TaskCompletionSource<string> stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var caller = cancellationToken.Register(() => stop.TrySetResult("canceled"));
        using var timer = deadline.Token.Register(() => stop.TrySetResult("deadline"));
        // A receipt must not silently lose a BOM or replace malformed UTF-8 before parsing.
        using var wire = format == OutputFormat.Receipt ? new StreamReader(child.StandardOutput.BaseStream,
            new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false, leaveOpen: true) : null;
        var stdout = DrainAsync(wire ?? child.StandardOutput, "stdout", stop, cleanup.Token);
        var stderr = DrainAsync(child.StandardError, "stderr", stop, cleanup.Token);
        Task completed = Task.WhenAll(stdout, stderr, child.WaitForExitAsync(cleanup.Token));
        await Task.WhenAny(completed, stop.Task);
        if (stop.Task.IsCompleted)
        {
            string reason = await stop.Task;
            string cleanupStatus = await StopAsync(child, completed, cleanup) ? "" : " Child cleanup not confirmed.";
            throw reason switch
            {
                "deadline" => new TimeoutException($"{operation} exceeded the build deadline.{cleanupStatus}"),
                "canceled" => new OperationCanceledException($"{operation} canceled.{cleanupStatus}", cancellationToken),
                "read" => new InvalidDataException($"{operation} could not read child output.{cleanupStatus}"),
                _ => new InvalidDataException($"{operation} exceeded the {reason} budget.{cleanupStatus}"),
            };
        }

        await completed;
        string output = await stdout;
        if (child.ExitCode != expectedExit)
        {
            string diagnostic = Diagnostic(operation, output, await stderr);
            throw new InvalidOperationException($"{operation} exited {child.ExitCode}; expected {expectedExit}.{diagnostic}");
        }

        return format == OutputFormat.Trimmed ? output.Trim() : output;
    }

    private enum OutputFormat { Trimmed, Text, Receipt }

    private Process Start(string operation, string executable, string[] arguments)
    {
        try
        {
            ProcessStartInfo start = new(executable)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            foreach ((string name, string? value) in environment)
            {
                start.Environment[name] = value;
            }

            return Process.Start(start) ?? throw new InvalidOperationException();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException
            or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidOperationException($"{operation} could not start.");
        }
    }

    private static async Task<string> DrainAsync(StreamReader stream, string name, TaskCompletionSource<string> stop,
        CancellationToken cancellationToken)
    {
        StringBuilder text = new();
        char[] buffer = new char[4096];
        try
        {
            int count;
            while ((count = await stream.ReadAsync(buffer, cancellationToken)) != 0)
            {
                if (text.Length + count > OutputLimit)
                {
                    stop.TrySetResult(name);
                    return string.Empty;
                }

                text.Append(buffer, 0, count);
            }

            return text.ToString();
        }
        catch (Exception error) when (error is IOException or DecoderFallbackException)
        {
            stop.TrySetResult("read");
            return string.Empty;
        }
    }

    private static async Task<bool> StopAsync(Process child, Task completed, CancellationTokenSource cleanup)
    {
        cleanup.CancelAfter(TimeSpan.FromSeconds(5));
        bool terminated = true;
        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or AggregateException or NotSupportedException)
        {
            terminated = false;
        }

        try
        {
            await completed.WaitAsync(cleanup.Token);
            return terminated && child.HasExited;
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or Win32Exception or IOException)
        {
            return false;
        }
    }

    private static string Diagnostic(string operation, string output, string errors)
    {
        if (operation == "prepare-tools" && errors.StartsWith("[config_yaml_invalid] ", StringComparison.Ordinal))
        {
            return " [config_yaml_invalid]";
        }

        if (operation == "ledger-check" && errors.StartsWith("[public_changelog_out_of_sync] ", StringComparison.Ordinal))
        {
            return " [public_changelog_out_of_sync]";
        }

        if (operation == "ledger-signature" && errors.StartsWith("[checksum_signature_invalid] ", StringComparison.Ordinal))
        {
            return " [checksum_signature_invalid]";
        }

        if (operation is not ("pack" or "publish" or "publish-probe" or "restore" or "tool-restore"))
        {
            return string.Empty;
        }

        try
        {
            string codes = string.Join(", ", BuildError().Matches(output)
                .Select(match => match.Groups["code"].Value).Distinct(StringComparer.Ordinal).Take(5));
            return codes.Length == 0 ? "" : $" Build errors: {codes}.";
        }
        catch (RegexMatchTimeoutException)
        {
            return string.Empty;
        }
    }
}
