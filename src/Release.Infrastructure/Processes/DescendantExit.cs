using System.Diagnostics;
using System.Globalization;

namespace Release.Infrastructure.Processes;

internal static class DescendantExit
{
    public static async Task<IReadOnlyList<Task>> ObserveAsync(Process root, CancellationToken deadline)
    {
        List<Task> waits = [];
        if (!OperatingSystem.IsLinux() || root.HasExited)
        {
            return waits;
        }

        Queue<int> pending = new();
        pending.Enqueue(root.Id);
        HashSet<int> seen = [root.Id];
        while (pending.TryDequeue(out int parent))
        {
            deadline.ThrowIfCancellationRequested();
            var children = await ReadChildrenAsync(parent, deadline);
            foreach (int child in children.Where(seen.Add))
            {
                waits.Add(WaitForExitAsync(child, deadline));
                pending.Enqueue(child);
            }
        }

        return waits;
    }

    private static async Task<List<int>> ReadChildrenAsync(int parent, CancellationToken deadline)
    {
        List<int> children = [];
        try
        {
            foreach (string thread in Directory.EnumerateDirectories($"/proc/{parent}/task"))
            {
                string text = await File.ReadAllTextAsync(Path.Combine(thread, "children"), deadline);
                foreach (string id in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    children.Add(int.Parse(id, CultureInfo.InvariantCulture));
                }
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // A thread can exit while its child list is being read.
        }

        return children;
    }

    private static async Task WaitForExitAsync(int id, CancellationToken deadline)
    {
        try
        {
            using Process child = Process.GetProcessById(id);
            await child.WaitForExitAsync(deadline);
        }
        catch (ArgumentException)
        {
            // The observed child already exited before a process handle could be opened.
        }
    }
}
