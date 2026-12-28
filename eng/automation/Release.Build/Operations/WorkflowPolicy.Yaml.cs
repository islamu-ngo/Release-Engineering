using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Release.Build.Operations;

internal static partial class WorkflowPolicy
{
    [GeneratedRegex(@"\A[.$]/[a-zA-Z0-9_./-]+\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex LocalReference();

    [GeneratedRegex(@"\A[a-zA-Z0-9_-][a-zA-Z0-9_.-]*/[a-zA-Z0-9_-][a-zA-Z0-9_./-]*@[0-9a-f]{40}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex CommitReference();

    [GeneratedRegex(@"\b(?:pip|python)(?:[0-9]+(?:\.[0-9]+)*)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex PythonTool();

    private static bool Pinned(string value)
    {
        const string docker = "docker://";
        if (value.StartsWith(docker, StringComparison.Ordinal))
        {
            return ImageDigest().IsMatch(value[docker.Length..]);
        }

        return (LocalReference().IsMatch(value) || CommitReference().IsMatch(value))
            && !value.Contains("//", StringComparison.Ordinal)
            && !value.Split('/').Contains("..", StringComparer.Ordinal);
    }

    // Inspect parser events before aliases can expand or duplicate keys can hide earlier values.
    private sealed class PolicyDocument(string path, bool workflow)
    {
        private readonly bool _container = workflow && Path.GetFileNameWithoutExtension(path) == "_container-build";
        private readonly bool _restricted = workflow && Path.GetFileNameWithoutExtension(path)
            is "_container-build" or "_workflow-security" or "workflow-security";
        private bool _defaults;
        private bool _inherits;

        public void Inspect(Parser parser)
        {
            if (!parser.MoveNext() || parser.Current is not StreamStart
                || !parser.MoveNext() || parser.Current is not DocumentStart
                || !parser.MoveNext() || parser.Current is not MappingStart)
            {
                throw Reject("expected one YAML mapping");
            }

            ReadNode(parser, 0, Scope.Root);
            if (!parser.MoveNext() || parser.Current is not DocumentEnd
                || !parser.MoveNext() || parser.Current is not StreamEnd)
            {
                throw Reject("expected exactly one YAML document");
            }

            if (_restricted && !_defaults && _inherits)
            {
                throw Reject("missing explicit permissions");
            }
        }

        private void ReadNode(Parser parser, int depth, Scope scope)
        {
            if (depth > 64 || parser.Current is not NodeEvent node || !node.Anchor.IsEmpty || !node.Tag.IsEmpty)
            {
                throw Reject("unsupported YAML node, anchor, alias, tag or depth");
            }

            if (scope != Scope.Other && node is not MappingStart)
            {
                throw Reject("expected a mapping");
            }

            switch (node)
            {
                case MappingStart:
                    ReadMapping(parser, depth, scope);
                    break;
                case SequenceStart:
                    while (parser.MoveNext() && parser.Current is not SequenceEnd)
                    {
                        ReadNode(parser, depth + 1, Scope.Other);
                    }

                    break;
                case Scalar scalar:
                    CheckLanguage(scalar.Value);
                    break;
                default:
                    throw Reject("unexpected YAML node");
            }
        }

        private void ReadMapping(Parser parser, int depth, Scope scope)
        {
            HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
            while (parser.MoveNext() && parser.Current is not MappingEnd)
            {
                if (parser.Current is not Scalar key || !key.Anchor.IsEmpty || !key.Tag.IsEmpty
                    || key.Value is "" or "<<" || !keys.Add(key.Value) || !parser.MoveNext())
                {
                    throw Reject("invalid, merged or duplicate YAML key");
                }

                CheckLanguage(key.Value);
                Scope child = CheckEntry(scope, key.Value.ToLowerInvariant(), parser.Current);
                ReadNode(parser, depth + 1, child);
            }

            if (scope == Scope.Root)
            {
                _defaults = keys.Contains("permissions");
                _inherits |= !keys.Contains("jobs");
            }
            else if (scope == Scope.Job)
            {
                _inherits |= !keys.Contains("permissions");
            }
            else if (scope == Scope.Jobs && keys.Count == 0)
            {
                throw Reject("expected at least one job");
            }
        }

        private Scope CheckEntry(Scope scope, string key, ParsingEvent? value)
        {
            if (scope == Scope.Jobs)
            {
                return Scope.Job;
            }

            if (key == "uses" && (value is not Scalar reference || !Pinned(reference.Value)))
            {
                throw Reject("expected a local action, full commit SHA or image digest");
            }

            if (scope == Scope.Grants)
            {
                bool allowed = value is Scalar grant && key switch
                {
                    "contents" => grant.Value is "read" or "none",
                    "packages" => _container && grant.Value is "read" or "write" or "none",
                    _ => false,
                };
                if (!allowed)
                {
                    throw Reject("unsupported permission grant");
                }
            }

            if (_restricted && key == "permissions")
            {
                return scope is Scope.Root or Scope.Job ? Scope.Grants : throw Reject("misplaced permissions");
            }

            return workflow && scope == Scope.Root && key == "jobs" ? Scope.Jobs : Scope.Other;
        }

        private void CheckLanguage(string text)
        {
            if (workflow && PythonTool().IsMatch(text))
            {
                throw Reject("workflow must not use Python or pip");
            }
        }

        private InvalidDataException Reject(string reason) => new($"{SafePath(path)}: {reason}.");

        private enum Scope { Root, Jobs, Job, Grants, Other }
    }
}
