using System.Text.RegularExpressions;

namespace Release.Infrastructure.Yaml;

internal static partial class DeliverableSectionReader
{
    private const string PackageSection = "deliverables.packages[]";
    private static readonly HashSet<string> DeliverablesKeys = ["images", "packages"];
    private static readonly HashSet<string> PackageKeys = ["id", "surface", "rid", "format", "sbom", "filePattern"];

    internal static OperationResult<DeliverablesConfig> Read(StrictYamlMapping root)
    {
        var mapping = StrictYamlParser.GetRequiredMapping(root, "deliverables", "root");
        if (!mapping.IsSuccess)
        {
            return OperationResult.FailFrom<DeliverablesConfig>(mapping);
        }

        var section = mapping.Value!;
        var keys = StrictYamlParser.ValidateAllowedKeys(section, "deliverables", DeliverablesKeys);
        if (!keys.IsSuccess)
        {
            return OperationResult.FailFrom<DeliverablesConfig>(keys);
        }

        var images = StrictYamlParser.GetStringList(section, "images", "deliverables", required: false);
        if (!images.IsSuccess)
        {
            return OperationResult.FailFrom<DeliverablesConfig>(images);
        }

        HashSet<string> seenImages = new(StringComparer.Ordinal);
        foreach (string image in images.Value!)
        {
            if (!IdentifierRegex().IsMatch(image))
            {
                return OperationResult.Fail<DeliverablesConfig>("config_identifier_invalid", $"Deliverable image id '{image}' is invalid.");
            }

            if (!seenImages.Add(image))
            {
                return OperationResult.Fail<DeliverablesConfig>("config_duplicate_value", $"Duplicate deliverable image id '{image}'.");
            }
        }

        List<PackageDeliverableConfig> packages = [];
        if (section.Entries.TryGetValue("packages", out var node))
        {
            if (node is not StrictYamlSequence sequence)
            {
                return OperationResult.Fail<DeliverablesConfig>("config_invalid_type", "deliverables.packages must be a sequence.");
            }

            HashSet<string> ids = new(StringComparer.Ordinal);
            foreach (var item in sequence.Items)
            {
                var package = ReadPackage(item, ids);
                if (!package.IsSuccess)
                {
                    return OperationResult.FailFrom<DeliverablesConfig>(package);
                }

                packages.Add(package.Value!);
            }
        }

        return OperationResult.Ok(new DeliverablesConfig(images.Value, packages.AsReadOnly()));
    }

    private static OperationResult<PackageDeliverableConfig> ReadPackage(IStrictYamlNode item, HashSet<string> ids)
    {
        if (item is not StrictYamlMapping map)
        {
            return OperationResult.Fail<PackageDeliverableConfig>("config_invalid_type", "Each deliverables.packages item must be a mapping.");
        }

        var keys = StrictYamlParser.ValidateAllowedKeys(map, PackageSection, PackageKeys);
        if (!keys.IsSuccess)
        {
            return OperationResult.FailFrom<PackageDeliverableConfig>(keys);
        }

        var id = StrictYamlParser.GetRequiredString(map, "id", PackageSection);
        if (!id.IsSuccess)
        {
            return OperationResult.FailFrom<PackageDeliverableConfig>(id);
        }

        string packageId = id.Value!;
        if (!IdentifierRegex().IsMatch(packageId))
        {
            return OperationResult.Fail<PackageDeliverableConfig>("config_identifier_invalid", $"Package id '{id.Value}' is invalid.");
        }

        if (!ids.Add(packageId))
        {
            return OperationResult.Fail<PackageDeliverableConfig>("config_duplicate_value", $"Duplicate package id '{id.Value}'.");
        }

        var surface = StrictYamlParser.GetRequiredString(map, "surface", PackageSection);
        if (!surface.IsSuccess)
        {
            return OperationResult.FailFrom<PackageDeliverableConfig>(surface);
        }

        var rid = StrictYamlParser.GetRequiredString(map, "rid", PackageSection);
        if (!rid.IsSuccess)
        {
            return OperationResult.FailFrom<PackageDeliverableConfig>(rid);
        }

        var format = StrictYamlParser.GetRequiredString(map, "format", PackageSection);
        if (!format.IsSuccess)
        {
            return OperationResult.FailFrom<PackageDeliverableConfig>(format);
        }

        var sbom = StrictYamlParser.GetRequiredString(map, "sbom", PackageSection);
        if (!sbom.IsSuccess)
        {
            return OperationResult.FailFrom<PackageDeliverableConfig>(sbom);
        }

        SbomMode? mode = sbom.Value switch
        {
            "none" => SbomMode.None,
            "cyclonedx-json" => SbomMode.CycloneDxJson,
            _ => null,
        };
        if (mode is null)
        {
            return OperationResult.Fail<PackageDeliverableConfig>("config_value_invalid",
                $"Package '{id.Value}' has unsupported sbom value. Allowed: cyclonedx-json, none.");
        }

        var pattern = StrictYamlParser.GetOptionalString(map, "filePattern", PackageSection);
        return pattern.IsSuccess
            ? OperationResult.Ok(new PackageDeliverableConfig(packageId, surface.Value!, rid.Value!, format.Value!, mode.Value, pattern.Value))
            : OperationResult.FailFrom<PackageDeliverableConfig>(pattern);
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]*\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex IdentifierRegex();
}
