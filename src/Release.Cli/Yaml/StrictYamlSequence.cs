namespace Release.Cli.Yaml;

internal sealed record StrictYamlSequence(IReadOnlyList<IStrictYamlNode> Items) : IStrictYamlNode;
