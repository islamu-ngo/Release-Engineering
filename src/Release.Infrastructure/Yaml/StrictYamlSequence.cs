namespace Release.Infrastructure.Yaml;

internal sealed record StrictYamlSequence(IReadOnlyList<IStrictYamlNode> Items) : IStrictYamlNode;
