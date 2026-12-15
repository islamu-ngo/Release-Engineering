namespace Release.Infrastructure.Yaml;

internal sealed record StrictYamlScalar(string? Value, bool IsNullLiteral) : IStrictYamlNode;
