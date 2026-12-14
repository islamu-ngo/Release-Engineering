using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Release.Cli.Abstractions;

namespace Release.Cli.Toolchain;

internal sealed class ProcessRunner : IProcessRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);
    private const int ReadBufferBytes = 16 * 1024;

    public async Task<OperationResult<ProcessExecutionResult>> RunAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            return OperationResult<ProcessExecutionResult>.Fail("process_invalid_request", "Process executable filename must be non-empty.");
        }

        ProcessStartInfo startInfo = new()
        {
            FileName = request.FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = request.StandardInput is not null,
        };

        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
        {
            startInfo.WorkingDirectory = request.WorkingDirectory;
        }

        foreach (string arg in request.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["TZ"] = "UTC";

        if (request.EnvironmentVariables is not null)
        {
            foreach (KeyValuePair<string, string?> kvp in request.EnvironmentVariables)
            {
                if (kvp.Value is null)
                {
                    startInfo.Environment.Remove(kvp.Key);
                }
                else
                {
                    startInfo.Environment[kvp.Key] = kvp.Value;
                }
            }
        }

        using Process process = new() { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return OperationResult<ProcessExecutionResult>.Fail(
                    "process_start_failed",
                    $"Failed to start process '{request.FileName}'.");
            }
        }
        catch (Win32Exception ex)
        {
            return OperationResult<ProcessExecutionResult>.Fail(
                "process_start_failed",
                $"Executable '{request.FileName}' could not be started: {ex.Message}",
                ExitCodeCategory.NotConfigured);
        }

        TimeSpan timeout = request.Timeout ?? DefaultTimeout;
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        using CancellationTokenSource overflowCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);

        Task<StreamCaptureResult> stdoutTask = CaptureStreamBoundedAsync(
            process.StandardOutput.BaseStream,
            request.MaximumOutputBytes,
            overflowCts,
            process);

        Task<StreamCaptureResult> stderrTask = CaptureStreamBoundedAsync(
            process.StandardError.BaseStream,
            request.MaximumOutputBytes,
            overflowCts,
            process);

        if (request.StandardInput is not null)
        {
            try
            {
                byte[] stdinBytes = Encoding.UTF8.GetBytes(request.StandardInput);
                await process.StandardInput.BaseStream.WriteAsync(stdinBytes, overflowCts.Token);
                await process.StandardInput.BaseStream.FlushAsync(overflowCts.Token);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Process exited early before consuming stdin; inspect exit code and streams below.
            }
            catch (OperationCanceledException)
            {
                TryKillTree(process);
            }
        }

        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(overflowCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKillTree(process);
            timedOut = timeoutCts.IsCancellationRequested;
        }

        StreamCaptureResult stdout = await stdoutTask;
        StreamCaptureResult stderr = await stderrTask;

        if (stdout.LimitExceeded || stderr.LimitExceeded)
        {
            TryKillTree(process);
            return OperationResult<ProcessExecutionResult>.Fail(
                "process_output_limit_exceeded",
                $"Process '{request.FileName}' exceeded maximum output ceiling of {request.MaximumOutputBytes} bytes.");
        }

        if (timedOut)
        {
            return OperationResult<ProcessExecutionResult>.Fail(
                "process_timed_out",
                $"Process '{request.FileName}' exceeded timeout of {timeout.TotalSeconds:F1}s.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        return OperationResult<ProcessExecutionResult>.Ok(new ProcessExecutionResult(
            process.ExitCode,
            stdout.Text,
            stderr.Text,
            TimedOut: false,
            OutputLimitExceeded: false));
    }

    private static async Task<StreamCaptureResult> CaptureStreamBoundedAsync(
        Stream stream,
        int maxBytes,
        CancellationTokenSource abortCts,
        Process process)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ReadBufferBytes);
        using MemoryStream accumulator = new();
        bool exceeded = false;

        try
        {
            int totalRead = 0;
            while (true)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(0, ReadBufferBytes), abortCts.Token);
                if (read == 0)
                {
                    break;
                }

                if (totalRead + read > maxBytes)
                {
                    exceeded = true;
                    TryKillTree(process);
                    await abortCts.CancelAsync();
                    break;
                }

                await accumulator.WriteAsync(buffer.AsMemory(0, read), abortCts.Token);
                totalRead += read;
            }
        }
        catch (OperationCanceledException)
        {
            // Stream read aborted due to timeout or output-limit kill.
        }
        catch (IOException)
        {
            // Pipe closed when process terminated.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        string text = Encoding.UTF8.GetString(accumulator.GetBuffer(), 0, (int)accumulator.Length);
        return new StreamCaptureResult(text, exceeded);
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
        catch (Win32Exception)
        {
            // Process terminating or inaccessible.
        }
    }

    private sealed record StreamCaptureResult(string Text, bool LimitExceeded);
}
