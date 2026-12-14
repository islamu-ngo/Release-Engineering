namespace Release.Cli.Yaml;

internal sealed record StrictYamlScalar(string? Value, bool IsNullLiteral) : IStrictYamlNode;
