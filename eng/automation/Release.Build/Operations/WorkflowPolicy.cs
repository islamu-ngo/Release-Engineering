using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace Release.Build.Operations;

internal static partial class WorkflowPolicy
{
    private const string Workflows = ".github/workflows";

    public static void Validate(string directory)
    {
        string current = ".";
        try
        {
            DirectoryInfo root = new(directory);
            if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException(".: expected a real checkout directory.");
            }

            bool foundWorkflows = false;
            Stack<DirectoryInfo> pending = new();
            pending.Push(root);
            while (pending.TryPop(out DirectoryInfo? folder))
            {
                current = Path.GetRelativePath(root.FullName, folder.FullName);
                foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
                {
                    current = Path.GetRelativePath(root.FullName, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                    if (current is ".github" or Workflows or "actions" or ".github/actions")
                    {
                        if (entry is not DirectoryInfo || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            throw new InvalidDataException($"{current}: expected a real directory.");
                        }

                        foundWorkflows |= current == Workflows;
                    }

                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry.Name is ".git" or ".worktrees")
                    {
                        continue;
                    }

                    if (entry is DirectoryInfo child)
                    {
                        pending.Push(child);
                    }
                    else
                    {
                        ValidateFile(entry, current);
                    }
                }
            }

            if (!foundWorkflows)
            {
                throw new InvalidDataException($"{Workflows}: missing workflow directory.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or YamlException
            or DecoderFallbackException or RegexMatchTimeoutException)
        {
            throw new InvalidDataException($"{SafePath(current)}: cannot read or parse policy input.", ex);
        }
    }

    private static void ValidateFile(FileSystemInfo file, string path)
    {
        bool workflow = path.StartsWith(Workflows + "/", StringComparison.Ordinal);
        bool action = file.Name is "action.yml" or "action.yaml" &&
            (path.StartsWith("actions/", StringComparison.Ordinal) || path.StartsWith(".github/actions/", StringComparison.Ordinal));
        if (action || (workflow && file.Extension is ".yml" or ".yaml"))
        {
            using StreamReader reader = new(file.FullName, new UTF8Encoding(false, true));
            new PolicyDocument(path, workflow).Inspect(new Parser(reader));
        }
        else if (file.Name == "Dockerfile" || file.Name.StartsWith("Dockerfile.", StringComparison.Ordinal)
            || file.Name.EndsWith(".Dockerfile", StringComparison.Ordinal))
        {
            ValidateStages(File.ReadLines(file.FullName, new UTF8Encoding(false, true)), SafePath(path));
        }
    }

    private static string SafePath(string path) =>
        string.Concat(path.Select(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '-' or '_' or ' ' ? c : '_'));

    [GeneratedRegex(@"\A[^@\s]+@sha256:[0-9a-f]{64}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex ImageDigest();

    [GeneratedRegex(@"\A[a-zA-Z][a-zA-Z0-9_.-]*\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex StageName();

    private static void ValidateStages(IEnumerable<string> lines, string path)
    {
        HashSet<string> stages = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
        {
            string[] fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0 || !fields[0].Equals("FROM", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int index = fields.Length > 1 && fields[1].StartsWith("--platform=", StringComparison.Ordinal) ? 2 : 1;
            if (fields.Length <= index || (fields[index] != "scratch" && !stages.Contains(fields[index])
                && !ImageDigest().IsMatch(fields[index])))
            {
                throw new InvalidDataException($"{path}: external FROM requires a full @sha256 digest.");
            }

            if (fields.Length != index + 1 && (fields.Length != index + 3
                || !fields[index + 1].Equals("AS", StringComparison.OrdinalIgnoreCase)
                || !StageName().IsMatch(fields[index + 2]) || !stages.Add(fields[index + 2])))
            {
                throw new InvalidDataException($"{path}: invalid FROM stage declaration.");
            }
        }
    }
}
