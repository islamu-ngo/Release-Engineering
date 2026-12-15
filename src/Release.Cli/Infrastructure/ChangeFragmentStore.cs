using System.Globalization;
using System.Text;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Policy;
using Release.Cli.Policy.Models;
using Release.Cli.Primitives;

namespace Release.Cli.Infrastructure;

internal sealed class ChangeFragmentStore(TimeProvider clock)
{
    public async Task<OperationResult<(ChangeId Id, string Path)>> CreateAsync(
        string versionTree, string releaseDirectory, Func<ChangeId, ChangeFragment> createFragment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int year = clock.GetUtcNow().Year;
        try
        {
            ChangeReservation reservation = ChangeReservation.TryAcquire(versionTree, year);
            if (reservation is ChangeReservation.Busy)
            {
                return OperationResult<(ChangeId, string)>.Fail("change_allocation_busy", "Another writer is reserving a change ID for this year.");
            }

            if (reservation is not ChangeReservation.Acquired lease)
            {
                return OperationResult<(ChangeId, string)>.Fail(
                    "change_allocation_failed", "Cannot acquire the change reservation. Check storage, permissions and leftover reservation files.");
            }

            using (lease)
            {
                string changes = Path.Combine(releaseDirectory, "changes");
                var ids = ReadIds(versionTree, changes, year, cancellationToken);
                if (!ids.IsSuccess)
                {
                    return OperationResult<(ChangeId, string)>.FailFrom(ids);
                }

                var allocation = ChangeIdPolicy.AllocateNextId(year, ids.Value!);
                if (!allocation.IsSuccess)
                {
                    return OperationResult<(ChangeId, string)>.FailFrom(allocation);
                }

                ChangeFragment fragment = createFragment(allocation.Value);
                string destination = Path.Combine(changes, $"{fragment.Id.Value}.yaml");
                cancellationToken.ThrowIfCancellationRequested();
                OperationResult write = await PathSafety.WriteFileAtomicallyAsync(
                    destination, Encoding.UTF8.GetBytes(ChangeIdPolicy.FormatFragmentYaml(fragment)),
                    overwrite: false, cancellationToken: cancellationToken);
                return write.IsSuccess
                    ? OperationResult<(ChangeId, string)>.Ok((fragment.Id, destination))
                    : OperationResult<(ChangeId, string)>.FailFrom(write);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult<(ChangeId, string)>.Fail("change_allocation_failed", "Cannot scan or publish change fragments.");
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
                return OperationResult<List<string>>.Fail(DiagnosticCodes.PathSymlinkRejected, "Linked author input directories are not supported.");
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

        return OperationResult<List<string>>.Ok(ids);
    }
}
