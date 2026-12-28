using System.Text;

namespace Release.Cli.Tests.Architecture;

internal static class ProductImagePolicy
{
    internal const string Lock = "Release.Cli.Resources.toolchain.lock.json";
    internal const string Template = "Release.Cli.Resources.cliff.base.toml";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal sealed record Inputs(byte[] Toolchain, byte[] Cliff)
    {
        internal static Inputs Read(string root) => new(
            File.ReadAllBytes(Path.Combine(root, "eng/release/toolchain.lock.json")),
            File.ReadAllBytes(Path.Combine(root, "src/Release.Infrastructure/Resources/cliff.base.toml")));
    }

    private static readonly string[] ForbiddenConsumerLiterals =
    [
        string.Concat("islamu", ".event"),
        string.Concat("islamu", ".configurator"),
        string.Concat("islamu-ngo/", "Event"),
        string.Concat("islamu-ngo/", "Configurator"),
        string.Concat("Explore.", "Persistence"),
        string.Concat("ISLAMU.", "ReleaseEngineering"),
    ];

    internal static void Verify(string expectedName, AssemblyInspectionResult image, Inputs inputs)
    {
        if (image.AssemblyName != expectedName)
        {
            throw new InvalidDataException("assembly identity");
        }

        if (image.ModuleName != expectedName + ".dll")
        {
            throw new InvalidDataException("module identity");
        }

        if (image.HasEntryPoint != (expectedName == "Release.Cli"))
        {
            throw new InvalidDataException("entry point role");
        }

        if (image.Friends is not ["Release.Cli.Tests"])
        {
            throw new InvalidDataException("friend grant");
        }

        VerifyResource(Lock, inputs.Toolchain);
        VerifyResource(Template, inputs.Cliff);
        VerifyLiterals(image);

        void VerifyResource(string name, byte[] expected)
        {
            var matches = image.Resources.Where(resource => resource.Name == name).ToArray();
            if (expectedName != "Release.Infrastructure" ? matches.Length != 0
                : matches is not [{ Data: { } bytes }] || !bytes.AsSpan().SequenceEqual(expected))
            {
                throw new InvalidDataException($"resource mismatch: {name}");
            }
        }
    }

    internal static void VerifyLiterals(AssemblyInspectionResult image)
    {
        for (int i = 0; i < image.UserStrings.Count; i++)
        {
            Check(image.UserStrings[i], "user string", i);
        }

        foreach (var literal in image.Literals)
        {
            Check(literal.Value, literal.Category, literal.Token);
        }

        foreach (var resource in image.Resources)
        {
            if (resource.Name is Lock or Template && resource.Data is { } bytes)
            {
                try
                {
                    Check(StrictUtf8.GetString(bytes), resource.Name, 0);
                }
                catch (DecoderFallbackException)
                {
                    throw new InvalidDataException("invalid UTF-8 resource");
                }
            }
        }
    }

    internal static string SafeIdentifier(string name) =>
        name.Length > 256 || name.Any(ch => ch is '/' or '\\' || char.IsControl(ch)) || ContainsMarker(name)
            ? "<redacted>" : name;

    private static bool ContainsMarker(string value) =>
        ForbiddenConsumerLiterals.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static void Check(string value, string category, int site)
    {
        if (ContainsMarker(value))
        {
            throw new InvalidDataException($"REL-INV-001: {category} at 0x{site:X8}");
        }
    }
}
