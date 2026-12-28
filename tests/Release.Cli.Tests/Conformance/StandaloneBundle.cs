using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using AsmResolver.DotNet.Bundles;

namespace Release.Cli.Tests.Conformance;

internal static class StandaloneBundle
{
    internal const string Stale = "Publish metadata differs from the executable.";
    private const string Deps = "Release.Cli.deps.json";
    private const string Config = "Release.Cli.runtimeconfig.json";
    private const string Missing = "Missing bundle entry.";
    private const string Duplicate = "Duplicate bundle path.";
    private const string Ambiguous = "Ambiguous bundle role.";
    private const string WrongRole = "Wrong bundle role.";
    private const string WrongPath = "Wrong bundle path.";
    private const string Unexpected = "Unexpected bundled assembly.";
    private const string Unreadable = "Unreadable bundle directory.";
    private const string Identity = "Wrong bundled product identity.";
    private static readonly string[] Products =
        ["Release.Cli.dll", "Release.Application.dll", "Release.Core.dll", "Release.Infrastructure.dll"];

    public static void Verify(byte[] member, byte[] manifest, string version, string rid, bool checkControls)
    {
        var files = ReadDirectory(member);
        SelectManifest(files, member.Length, manifest);
        var deps = JsonNode.Parse(manifest, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        string targetName = $".NETCoreApp,Version=v10.0/{rid}";
        if ((string?)deps?["runtimeTarget"]?["name"] != targetName || deps?["libraries"]?[$"Release.Cli/{version}"] is null)
        {
            throw new InvalidDataException("Wrong SDK publish target.");
        }

        var target = deps["targets"]?[targetName]?.AsObject() ?? throw new InvalidDataException(Missing);
        CheckProducts(files, member.Length);
        CheckInventory(files, target);
        if (checkControls)
        {
            CheckStructureControls(files, member);
        }
    }

    public static void CheckDecoy(byte[] original, byte[] designated, byte[] incidental)
    {
        byte[] copy = [.. original, .. incidental];
        var files = ReadDirectory(copy);
        SelectManifest(files, original.Length, designated);
        Refuse(() => SelectManifest(files, original.Length, incidental), Stale);
    }

    private static BundleFile[] ReadDirectory(byte[] member)
    {
        try
        {
            return [.. BundleManifest.FromBytes(member).Files];
        }
        catch (Exception error) when (error is BadImageFormatException or ArgumentException or FormatException
            or InvalidOperationException or EndOfStreamException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException(Unreadable);
        }
    }

    private static BundleFile RequireRole(BundleFile[] files, string path, BundleFileType role)
    {
        var named = files.SingleOrDefault(file => file.RelativePath == path);
        int count = files.Count(file => file.Type == role);
        if (named is null)
        {
            throw new InvalidDataException(count == 0 ? Missing : WrongPath);
        }

        if (named.Type != role)
        {
            throw new InvalidDataException(WrongRole);
        }

        return count == 1 ? named : throw new InvalidDataException(Ambiguous);
    }

    private static byte[] ReadEntry(BundleFile file, int length, int? expectedLength = null)
    {
        // Only controlled, uncompressed SDK entries. Never let GetData inflate a payload.
        if (file.IsCompressed || !file.CanRead || !file.TryGetReader(out var reader)
            || reader.Length == 0 || reader.Length > length || reader.StartOffset > (ulong)(length - reader.Length))
        {
            throw new InvalidDataException("Invalid or compressed bundle entry.");
        }

        if (expectedLength.HasValue && reader.Length != expectedLength.Value)
        {
            throw new InvalidDataException(Stale);
        }

        return file.GetData(false);
    }

    private static void SelectManifest(BundleFile[] files, int length, byte[] expected)
    {
        if (files.Select(file => file.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Length)
        {
            throw new InvalidDataException(Duplicate);
        }

        var deps = RequireRole(files, Deps, BundleFileType.DepsJson);
        var config = RequireRole(files, Config, BundleFileType.RuntimeConfigJson);
        if (!ReadEntry(deps, length, expected.Length).AsSpan().SequenceEqual(expected))
        {
            throw new InvalidDataException(Stale);
        }

        var runtime = JsonNode.Parse(ReadEntry(config, length),
            documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })?["runtimeOptions"];
        if ((string?)runtime?["tfm"] != "net10.0" || runtime?["includedFrameworks"] is not JsonArray { Count: 1 } frameworks
            || (string?)frameworks[0]?["name"] != "Microsoft.NETCore.App" || (string?)frameworks[0]?["version"] != "10.0.15")
        {
            throw new InvalidDataException("Wrong bundled runtime.");
        }
    }

    private static void CheckInventory(BundleFile[] files, JsonObject target)
    {
        HashSet<string> expected = new(StringComparer.Ordinal);
        foreach (var library in target.Select(item => item.Value))
        {
            if (library?["runtime"] is JsonObject runtime && runtime.Any(asset => !expected.Add(Path.GetFileName(asset.Key))))
            {
                throw new InvalidDataException(Duplicate);
            }

            if (library?["resources"] is JsonObject resources)
            {
                foreach (var resource in resources)
                {
                    string locale = (string?)resource.Value?["locale"] ?? throw new InvalidDataException(WrongPath);
                    if (!expected.Add($"{locale}/{Path.GetFileName(resource.Key)}"))
                    {
                        throw new InvalidDataException(Duplicate);
                    }
                }
            }
        }

        if (!expected.SetEquals(files.Where(file => file.Type == BundleFileType.Assembly).Select(file => file.RelativePath)))
        {
            throw new InvalidDataException(Unexpected);
        }
    }

    private static void CheckProducts(BundleFile[] files, int length)
    {
        var remaining = Products.ToHashSet(StringComparer.Ordinal);
        foreach (var file in files)
        {
            string path = file.RelativePath ?? throw new InvalidDataException(WrongPath);
            if (path is Deps or Config)
            {
                continue;
            }

            if (file.Type != BundleFileType.Assembly)
            {
                throw new InvalidDataException(WrongRole);
            }

            if (remaining.Remove(path))
            {
                CheckIdentity(ReadEntry(file, length), path);
            }
            else if (path is not ("YamlDotNet.dll" or "Microsoft.Win32.Registry.dll") && !path.StartsWith("System.", StringComparison.Ordinal)
                && !path.EndsWith("/System.CommandLine.resources.dll", StringComparison.Ordinal))
            {
                throw new InvalidDataException(Unexpected);
            }
        }

        if (remaining.Count != 0)
        {
            throw new InvalidDataException(Missing);
        }
    }

    private static void CheckIdentity(byte[] image, string path)
    {
        // Read trimmed metadata directly, without resolving modules or references.
        using MemoryStream stream = new(image, writable: false);
        using PEReader pe = new(stream);
        var reader = pe.GetMetadataReader();
        var header = pe.PEHeaders.CorHeader ?? throw new InvalidDataException(Identity);
        int token = header.EntryPointTokenOrRelativeVirtualAddress;
        if (!reader.IsAssembly || reader.AssemblyFiles.Any(handle => reader.GetAssemblyFile(handle).ContainsMetadata)
            || reader.GetString(reader.GetModuleDefinition().Name) != path
            || reader.GetString(reader.GetAssemblyDefinition().Name) != Path.GetFileNameWithoutExtension(path)
            || header.Flags.HasFlag(CorFlags.NativeEntryPoint) || (token != 0) != (path == "Release.Cli.dll"))
        {
            throw new InvalidDataException(Identity);
        }

        if (token != 0)
        {
            var entry = MetadataTokens.EntityHandle(token);
            if (entry.Kind != HandleKind.MethodDefinition || entry.IsNil || MetadataTokens.GetRowNumber(entry) > reader.MethodDefinitions.Count
                || reader.GetMethodDefinition((MethodDefinitionHandle)entry).RelativeVirtualAddress == 0)
            {
                throw new InvalidDataException(Identity);
            }
        }
    }

    private static void CheckStructureControls(BundleFile[] files, byte[] member)
    {
        var deps = files.Single(file => file.RelativePath == Deps);
        byte[] data = ReadEntry(deps, member.Length);
        void Select(BundleFile[] entries) => SelectManifest(entries, member.Length, data);
        BundleFile[] rest = [.. files.Where(file => file != deps)];
        Refuse(() => Select([.. files, deps]), Duplicate);
        Refuse(() => Select([.. files, new BundleFile("extra.json", BundleFileType.DepsJson, data)]), Ambiguous);
        Refuse(() => Select([.. rest, new BundleFile(Deps, BundleFileType.Unknown, data)]), WrongRole);
        Refuse(() => Select([.. rest, new BundleFile("other.json", BundleFileType.DepsJson, data)]), WrongPath);
        Refuse(() => Select(rest), Missing);
        Refuse(() => Select([.. files.Where(file => file.RelativePath != Config)]), Missing);
        Refuse(() => ReadDirectory(member[..64]), Unreadable);
        var core = files.Single(file => file.RelativePath == "Release.Core.dll");
        var image = ReadEntry(core, member.Length);
        Refuse(() => CheckProducts([.. files, new BundleFile("AsmResolver.dll", BundleFileType.Assembly, image)], member.Length), Unexpected);
        Refuse(() => CheckProducts([.. files.Where(file => file.RelativePath != "Release.Application.dll"),
            new BundleFile("Release.Application.dll", BundleFileType.Assembly, image)], member.Length), Identity);
    }

    internal static void Refuse(Action check, string reason)
    {
        try
        {
            check();
        }
        catch (InvalidDataException error) when (error.Message == reason)
        {
            return;
        }

        throw new InvalidOperationException($"Expected refusal: {reason}");
    }
}
