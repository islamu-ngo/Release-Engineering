using System.Globalization;
using System.Text;

namespace Release.Infrastructure.FileSystem;

public sealed class ChangeFragmentStore : IChangeFragmentStore
{
    private readonly TimeProvider _clock;
    private readonly Func<string, ReadOnlyMemory<byte>, bool, CancellationToken, Task<OperationResult>> _write;

    public ChangeFragmentStore(TimeProvider clock) : this(clock, PathSafety.WriteFileAtomicallyAsync) { }

    internal ChangeFragmentStore(TimeProvider clock, Func<string, ReadOnlyMemory<byte>, bool, CancellationToken, Task<OperationResult>> write) =>
        (_clock, _write) = (clock, write);

    public async Task<OperationResult<(ChangeId Id, string Path)>> CreateAsync(
        string versionTree, string releaseDirectory, ChangeDraft draft, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int year = _clock.GetUtcNow().Year;
        try
        {
            ChangeReservation reservation = ChangeReservation.TryAcquire(versionTree, year);
            if (reservation is ChangeReservation.Busy)
            {
                return OperationResult.Fail<(ChangeId, string)>("change_allocation_busy", "Another writer is reserving a change ID for this year.");
            }

            if (reservation is not ChangeReservation.Acquired lease)
            {
                return OperationResult.Fail<(ChangeId, string)>(
                    "change_allocation_failed", "Cannot acquire the change reservation. Check storage, permissions and leftover reservation files.");
            }

            using (lease)
            {
                string changes = Path.Combine(releaseDirectory, "changes");
                var ids = ReadIds(versionTree, changes, year, cancellationToken);
                if (!ids.IsSuccess)
                {
                    return OperationResult.FailFrom<(ChangeId, string)>(ids);
                }

                var allocation = ChangeId.AllocateNext(year, ids.Value!);
                if (!allocation.IsSuccess)
                {
                    return OperationResult.FailFrom<(ChangeId, string)>(allocation);
                }

                ChangeId id = allocation.Value;
                string destination = Path.Combine(changes, $"{id.Value}.yaml");
                cancellationToken.ThrowIfCancellationRequested();
                OperationResult write = await _write(destination, Encoding.UTF8.GetBytes(ChangeIdPolicy.FormatFragmentYaml(id, draft)),
                    false, cancellationToken);
                return write.IsSuccess
                    ? OperationResult.Ok<(ChangeId, string)>((id, destination))
                    : OperationResult.FailFrom<(ChangeId, string)>(write);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail<(ChangeId, string)>("change_allocation_failed", "Cannot scan or publish change fragments.");
        }
    }

    private static OperationResult<List<string>> ReadIds(
        string versionTree, string changesDirectory, int year, CancellationToken cancellationToken)
    {
        string pattern = string.Create(CultureInfo.InvariantCulture, $"CHG-{year:D4}-*.yaml");
        IEnumerable<string> directories = Directory.EnumerateDirectories(versionTree)
            .Select(directory => Path.Combine(directory, "changes")).Append(changesDirectory).Distinct(StringComparer.Ordinal);
        List<string> ids = [];
        foreach (string directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PathSafety.IsSymlinkOrReparsePoint(Path.GetDirectoryName(directory)!) || PathSafety.IsSymlinkOrReparsePoint(directory))
            {
                return OperationResult.Fail<List<string>>(DiagnosticCodes.PathSymlinkRejected, "Linked author input directories are not supported.");
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, pattern))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ids.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            catch (DirectoryNotFoundException) when (!Path.Exists(directory))
            {
                // A version need not have any change fragments.
            }
        }

        return OperationResult.Ok<List<string>>(ids);
    }
}
