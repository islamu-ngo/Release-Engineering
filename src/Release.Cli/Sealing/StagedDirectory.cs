using Release.Cli.Abstractions;
using Release.Cli.Configuration;

namespace Release.Cli.Sealing;

internal sealed class StagedDirectory : IDisposable
{
    private bool _finished;

    private StagedDirectory(string destination, string scratch)
    {
        Destination = destination;
        Scratch = scratch;
    }

    public string Destination { get; }
    public string Scratch { get; }

    public static OperationResult TryCreate(string destination, out StagedDirectory? workspace, params string[] inputs)
    {
        workspace = null;
        if (string.IsNullOrWhiteSpace(destination))
        {
            return OperationResult.Fail(DiagnosticCodes.ConfigPathInvalid,
                "Provide a fresh --output-dir.", ExitCodeCategory.Usage);
        }

        try
        {
            string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
            string? parent = Path.GetDirectoryName(target);
            if (parent is null || inputs.Any(input => PathSafety.Overlap(input, target)))
            {
                return OperationResult.Fail(DiagnosticCodes.ConfigPathInvalid,
                    "Output must be separate from every input directory.");
            }

            foreach (string path in inputs.Append(target))
            {
                OperationResult safe = PathSafety.EnsureNoLinkedAncestor(path);
                if (!safe.IsSuccess)
                {
                    return safe;
                }
            }

            if (Path.Exists(target))
            {
                return OperationResult.Fail(DiagnosticCodes.OutputExistsNoClobber,
                    $"Output destination '{target}' already exists.");
            }

            Directory.CreateDirectory(parent);
            string scratch = Path.Combine(parent, $".islamu-stage-{Guid.NewGuid():N}");
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(scratch);
            }
            else
            {
                Directory.CreateDirectory(scratch, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            workspace = new StagedDirectory(target, scratch);
            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail("output_staging_failed", $"Cannot stage output: {ex.Message}");
        }
    }

    public OperationResult Promote(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_finished, this);
        try
        {
            OperationResult safe = PathSafety.EnsureNoLinkedAncestor(Destination);
            if (!safe.IsSuccess)
            {
                return safe;
            }

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(Scratch, Destination);
            _finished = true;
            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail("output_promotion_failed", $"Cannot promote completed output: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (!_finished)
        {
            _finished = true;
            Directory.Delete(Scratch, recursive: true);
        }
    }
}
