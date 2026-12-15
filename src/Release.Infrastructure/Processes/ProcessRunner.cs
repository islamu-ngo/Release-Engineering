using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Release.Infrastructure.Processes;

public sealed class ProcessRunner : IProcessRunner
{
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);
    private const int ReadBufferBytes = 16 * 1024;

    public async Task<OperationResult<ProcessExecutionResult>> RunAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.MaximumStandardOutputBytes < 0 || request.MaximumStandardErrorBytes < 0
            || request.Timeout is { } timeout && (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > uint.MaxValue - 1))
        {
            return OperationResult.Fail<ProcessExecutionResult>("process_invalid_request", "Invalid process timeout or output budget.");
        }

        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            return OperationResult.Fail<ProcessExecutionResult>("process_invalid_request", "Process executable filename must be non-empty.");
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
                return OperationResult.Fail<ProcessExecutionResult>(
                    "process_start_failed",
                    $"Failed to start process '{request.FileName}'.");
            }
        }
        catch (Win32Exception ex)
        {
            return OperationResult.Fail<ProcessExecutionResult>(
                "process_start_failed",
                $"Executable '{request.FileName}' could not be started: {ex.Message}",
                FailureKind.NotConfigured);
        }

        using CancellationTokenSource deadline = new(request.Timeout ?? DefaultTimeout);
        using CancellationTokenSource cleanup = new();
        TaskCompletionSource<StopReason> stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callerRegistration = cancellationToken.Register(() => stop.TrySetResult(StopReason.Canceled));
        using var timeoutRegistration = deadline.Token.Register(() => stop.TrySetResult(StopReason.Timeout));

        Task<string> stdout = CaptureAsync(process.StandardOutput.BaseStream, request.MaximumStandardOutputBytes,
            StopReason.StandardOutputLimit, stop, cleanup.Token, request.Output);
        Task<string> stderr = CaptureAsync(process.StandardError.BaseStream, request.MaximumStandardErrorBytes,
            StopReason.StandardErrorLimit, stop, cleanup.Token);
        Task input = WriteInputAsync(process, request.StandardInput, cleanup.Token);
        Task exit = process.WaitForExitAsync(cleanup.Token);
        Task completed = Task.WhenAll(exit, input, stdout, stderr);
        await Task.WhenAny(completed, stop.Task);
        if (!stop.Task.IsCompleted)
        {
            await completed;
            return OperationResult.Ok<ProcessExecutionResult>(new ProcessExecutionResult(
                ExitCode: process.ExitCode, StandardOut: await stdout, StandardError: await stderr));
        }

        StopReason cause = await stop.Task;
        bool joined = await TerminateAndJoinAsync(process, completed, cleanup);
        if (cause == StopReason.Canceled && joined)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        return Failure(request, cause, joined);
    }

    private static OperationResult<ProcessExecutionResult> Failure(ProcessExecutionRequest request, StopReason cause, bool joined)
    {
        (string code, string message) = cause switch
        {
            StopReason.Timeout => ("process_timed_out", $"exceeded its deadline of {request.Timeout ?? DefaultTimeout}"),
            StopReason.StandardOutputLimit => ("process_output_limit_exceeded", $"exceeded stdout limit of {request.MaximumStandardOutputBytes} bytes"),
            StopReason.StandardErrorLimit => ("process_output_limit_exceeded", $"exceeded stderr limit of {request.MaximumStandardErrorBytes} bytes"),
            StopReason.Canceled => ("process_canceled", "was canceled"),
            _ => ("process_read_failed", "could not read a redirected pipe"),
        };
        string cleanup = joined ? string.Empty : " [process_cleanup_incomplete] Exit or pipe completion could not be confirmed.";
        return OperationResult.Fail<ProcessExecutionResult>(code, $"Process '{request.FileName}' {message}.{cleanup}");
    }

    private static async Task<bool> TerminateAndJoinAsync(Process process, Task completed, CancellationTokenSource cleanup)
    {
        cleanup.CancelAfter(CleanupTimeout);
        bool terminated = true;
        IReadOnlyList<Task> descendants = [];
        try
        {
            descendants = await DescendantExit.ObserveAsync(process, cleanup.Token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            terminated = false;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            // Exit raced the termination request; the join below still owns the drains.
        }
        catch (Exception ex) when (ex is Win32Exception or AggregateException or InvalidOperationException)
        {
            terminated = false;
        }

        try
        {
            await Task.WhenAll(descendants.Append(completed)).WaitAsync(cleanup.Token);
            return terminated && process.HasExited;
        }
        catch (OperationCanceledException) when (cleanup.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task WriteInputAsync(Process process, string? text, CancellationToken cleanup)
    {
        if (text is null)
        {
            return;
        }

        try
        {
            await using Stream input = process.StandardInput.BaseStream;
            await input.WriteAsync(Encoding.UTF8.GetBytes(text), cleanup);
            await input.FlushAsync(cleanup);
        }
        catch (IOException)
        {
            // A child can close stdin early; its exit code and diagnostics are authoritative.
        }
    }

    private static async Task<string> CaptureAsync(
        Stream stream, int maximumBytes, StopReason overflow,
        TaskCompletionSource<StopReason> stop, CancellationToken cleanup, IProcessOutput? output = null)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ReadBufferBytes);
        using MemoryStream? capture = output is null ? new() : null;
        long received = 0;
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, ReadBufferBytes), cleanup)) != 0)
            {
                received += read;
                if (received > maximumBytes)
                {
                    stop.TrySetResult(overflow);
                    return string.Empty;
                }

                if (capture is not null)
                {
                    await capture.WriteAsync(buffer.AsMemory(0, read), cleanup);
                }
                else if (output is null || !output.Append(buffer.AsSpan(0, read)))
                {
                    stop.TrySetResult(StopReason.ReadFailed);
                    return string.Empty;
                }
            }

            return capture is null ? string.Empty : Encoding.UTF8.GetString(capture.GetBuffer(), 0, (int)capture.Length);
        }
        catch (IOException)
        {
            stop.TrySetResult(StopReason.ReadFailed);
            return string.Empty;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private enum StopReason
    {
        Canceled,
        Timeout,
        StandardOutputLimit,
        StandardErrorLimit,
        ReadFailed,
    }
}
