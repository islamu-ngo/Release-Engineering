namespace Release.Cli.Yaml;

internal sealed record StrictYamlMapping(IReadOnlyDictionary<string, IStrictYamlNode> Entries) : IStrictYamlNode;
