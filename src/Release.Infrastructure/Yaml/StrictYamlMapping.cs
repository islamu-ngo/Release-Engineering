namespace Release.Infrastructure.Yaml;

internal sealed record StrictYamlMapping(IReadOnlyDictionary<string, IStrictYamlNode> Entries) : IStrictYamlNode;
