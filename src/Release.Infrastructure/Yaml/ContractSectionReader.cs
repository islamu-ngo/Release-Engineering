namespace Release.Infrastructure.Yaml;

internal static class ContractSectionReader
{
    private const string Entry = "contracts.differs[]";
    private static readonly HashSet<string> SectionKeys = ["differs"];
    private static readonly HashSet<string> DifferKeys = ["kind", "paths", "root"];

    internal static OperationResult<ContractsConfig> Read(StrictYamlMapping root)
    {
        var section = StrictYamlParser.GetRequiredMapping(root, "contracts", "root");
        if (!section.IsSuccess)
        {
            return OperationResult.FailFrom<ContractsConfig>(section);
        }

        var keys = StrictYamlParser.ValidateAllowedKeys(section.Value!, "contracts", SectionKeys);
        if (!keys.IsSuccess)
        {
            return OperationResult.FailFrom<ContractsConfig>(keys);
        }

        if (!section.Value!.Entries.TryGetValue("differs", out var node))
        {
            return OperationResult.Ok(new ContractsConfig([]));
        }

        if (node is not StrictYamlSequence sequence)
        {
            return OperationResult.Fail<ContractsConfig>(DiagnosticCodes.ConfigInvalidType, "contracts.differs must be a sequence.");
        }

        List<ContractDifferConfig> differs = [];
        HashSet<DifferKind> kinds = [];
        foreach (var item in sequence.Items)
        {
            var differ = ReadDiffer(item);
            if (!differ.IsSuccess)
            {
                return OperationResult.FailFrom<ContractsConfig>(differ);
            }

            if (!kinds.Add(differ.Value!.Kind))
            {
                return OperationResult.Fail<ContractsConfig>(DiagnosticCodes.ConfigDifferInvalid, "Specify each differ kind only once.");
            }

            differs.Add(differ.Value);
        }

        return OperationResult.Ok(new ContractsConfig(differs.AsReadOnly()));
    }

    private static OperationResult<ContractDifferConfig> ReadDiffer(IStrictYamlNode item)
    {
        if (item is not StrictYamlMapping map)
        {
            return OperationResult.Fail<ContractDifferConfig>(DiagnosticCodes.ConfigDifferInvalid, "Each contracts.differs entry must be a mapping.");
        }

        var keys = StrictYamlParser.ValidateAllowedKeys(map, Entry, DifferKeys);
        if (!keys.IsSuccess)
        {
            return OperationResult.FailFrom<ContractDifferConfig>(keys);
        }

        var name = StrictYamlParser.GetRequiredString(map, "kind", Entry);
        if (!name.IsSuccess)
        {
            return OperationResult.FailFrom<ContractDifferConfig>(name);
        }

        DifferKind? kind = name.Value switch
        {
            "configuration" => DifferKind.Configuration,
            "oasdiff" => DifferKind.OasDiff,
            "ef-migrations" => DifferKind.EfMigrations,
            "json-schemas" => DifferKind.JsonSchemas,
            "definition-store" => DifferKind.DefinitionStore,
            _ => null,
        };
        if (kind is not { } selected)
        {
            return OperationResult.Fail<ContractDifferConfig>(DiagnosticCodes.ConfigDifferInvalid, "Unknown contract differ kind.");
        }

        SafeRelativePath? root = null;
        if (map.Entries.ContainsKey("root"))
        {
            var raw = StrictYamlParser.GetOptionalString(map, "root", Entry);
            if (!raw.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDifferConfig>(raw);
            }

            if (raw.Value is null)
            {
                return OperationResult.Fail<ContractDifferConfig>(DiagnosticCodes.ConfigDifferInvalid, "A declared root cannot be null.");
            }

            var parsed = SafeRelativePath.Parse(raw.Value);
            if (!parsed.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDifferConfig>(parsed);
            }

            root = parsed.Value;
        }

        if (!map.Entries.ContainsKey("paths"))
        {
            return selected == DifferKind.Configuration && root is null
                ? ContractDifferConfig.Create(selected, [SafeRelativePath.Parse(".env.example").Value])
                : ContractDifferConfig.Create(selected, root: root);
        }

        var values = StrictYamlParser.GetStringList(map, "paths", Entry, required: true);
        if (!values.IsSuccess)
        {
            return OperationResult.FailFrom<ContractDifferConfig>(values);
        }

        List<SafeRelativePath> paths = [];
        foreach (string value in values.Value!)
        {
            var path = SafeRelativePath.Parse(value);
            if (!path.IsSuccess)
            {
                return OperationResult.FailFrom<ContractDifferConfig>(path);
            }

            paths.Add(path.Value);
        }

        return ContractDifferConfig.Create(selected, paths, root);
    }
}
