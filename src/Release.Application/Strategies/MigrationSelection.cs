using System.Text.RegularExpressions;

namespace Release.Application.Strategies;

internal static partial class MigrationSelection
{
    internal static bool HasSource(string[] sortedPaths, string selector)
    {
        string prefix = selector + "/";
        int match = Array.BinarySearch(sortedPaths, prefix, StringComparer.Ordinal);
        int candidate = match < 0 ? ~match : match;
        return candidate < sortedPaths.Length && sortedPaths[candidate].StartsWith(prefix, StringComparison.Ordinal);
    }

    internal static SafeRelativePath[] MinimalRoots(SafeRelativePath[] sorted)
    {
        HashSet<string> required = new(sorted.Select(path => path.Value), StringComparer.Ordinal);
        return sorted.Where(selector => !HasAncestor(selector.Value)).ToArray();

        bool HasAncestor(string selector)
        {
            for (int i = selector.IndexOf('/'); i >= 0; i = selector.IndexOf('/', i + 1))
            {
                if (required.Contains(selector[..i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal static bool IsSource(string path)
    {
        string name = Path.GetFileName(path);
        return !name.EndsWith("ModelSnapshot.cs", StringComparison.OrdinalIgnoreCase)
            && MigrationFileNameRegex().IsMatch(name);
    }

    [GeneratedRegex(@"\A[0-9]{14}_[A-Za-z0-9_]+\.cs\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex MigrationFileNameRegex();
}
