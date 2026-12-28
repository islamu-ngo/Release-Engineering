using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Release.Cli.Tests.Architecture;

internal static class SelectedAttributes
{
    private const string Friend = "System.Runtime.CompilerServices.InternalsVisibleToAttribute";
    private const string Metadata = "System.Reflection.AssemblyMetadataAttribute";
    private const string Json = "System.Text.Json.Serialization.";
    private const string Serializable = Json + "JsonSerializableAttribute";
    private const string Options = Json + "JsonSourceGenerationOptionsAttribute";
    private const string Naming = Json + "JsonKnownNamingPolicy";
    private const string Ignore = Json + "JsonIgnoreCondition";
    private const string Mode = Json + "JsonSourceGenerationMode";

    internal static void Read(MetadataReader reader, List<IlReference> edges,
        List<AssemblyInspectionResult.Literal> literals, List<string> friends)
    {
        Provider provider = new();
        foreach (var handle in reader.CustomAttributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            var constructor = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
            if (constructor.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            var type = reader.GetTypeReference((TypeReferenceHandle)constructor.Parent);
            string name = reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
            if (name is not (Friend or Metadata or Serializable or Options))
            {
                continue;
            }

            bool assembly = name is Friend or Metadata;
            if (attribute.Parent.IsNil || attribute.Parent.Kind != (assembly ? HandleKind.AssemblyDefinition : HandleKind.TypeDefinition)
                || !reader.StringComparer.Equals(constructor.Name, ".ctor")
                || !InScope(reader, type, assembly ? "System.Runtime" : "System.Text.Json"))
            {
                throw new BadImageFormatException();
            }

            int token = MetadataTokens.GetToken(handle);
            var value = Decode(reader, attribute, constructor, name, provider);
            if (assembly)
            {
                if (!value.NamedArguments.IsEmpty || value.FixedArguments[0].Value is not string key
                    || (name == Friend && string.IsNullOrWhiteSpace(key)))
                {
                    throw new BadImageFormatException();
                }

                if (name == Friend)
                {
                    friends.Add(key);
                }

                literals.Add(new("attribute argument", token, key));
                if (name == Metadata && value.FixedArguments[1].Value is string text)
                {
                    literals.Add(new("attribute argument", token, text));
                }

                continue;
            }

            ReadJson(Owner(reader, (TypeDefinitionHandle)attribute.Parent, token), name, value);
        }

        void ReadJson(IlReference site, string name, CustomAttributeValue<TypeName> value)
        {
            if (name == Serializable)
            {
                Record(value.FixedArguments[0].Value as TypeName ?? throw new BadImageFormatException());
            }

            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (var argument in value.NamedArguments)
            {
                if (argument.Kind != CustomAttributeNamedArgumentKind.Property
                    || argument.Name is null || !seen.Add(argument.Name))
                {
                    throw new BadImageFormatException();
                }

                switch (name, argument.Name, argument.Type.FullName, argument.Value)
                {
                    case (Options, "Converters", "System.Type[]", ImmutableArray<CustomAttributeTypedArgument<TypeName>> converters):
                        foreach (var converter in converters)
                        {
                            Record(converter.Value as TypeName ?? throw new BadImageFormatException());
                        }

                        break;
                    case (Options, "PropertyNamingPolicy", Naming, int):
                    case (Options, "DefaultIgnoreCondition", Ignore, int):
                    case (_, "GenerationMode", Mode, int):
                        Record(argument.Type);
                        break;
                    case (Options, "WriteIndented", "System.Boolean", bool):
                        break;
                    case (Serializable, "TypeInfoPropertyName", "System.String", string text):
                        literals.Add(new("attribute argument", site.Token, text));
                        break;
                    default:
                        throw new BadImageFormatException();
                }
            }

            void Record(TypeName target)
            {
                while (target.IsArray || target.IsByRef || target.IsPointer)
                {
                    target = target.GetElementType();
                }

                var definition = target.IsConstructedGenericType ? target.GetGenericTypeDefinition() : target;
                edges.Add(site with { TargetTypeFullName = definition.FullName });
                if (target.IsConstructedGenericType)
                {
                    foreach (var argument in target.GetGenericArguments())
                    {
                        Record(argument);
                    }
                }
            }
        }
    }

    private static IlReference Owner(MetadataReader reader, TypeDefinitionHandle handle, int token)
    {
        var owner = reader.GetTypeDefinition(handle);
        int depth = 0;
        while (owner.IsNested)
        {
            if (++depth > 128)
            {
                throw new BadImageFormatException();
            }

            owner = reader.GetTypeDefinition(owner.GetDeclaringType());
        }

        string ns = reader.GetString(owner.Namespace);
        string source = reader.GetString(owner.Name);
        return new(ns, ns.Length == 0 ? source : $"{ns}.{source}", "<attribute>",
            "", "<signature>", ReferenceKind.AttributeArgument, token, null);
    }

    private static bool InScope(MetadataReader reader, TypeReference type, string assembly) =>
        type.ResolutionScope.Kind == HandleKind.AssemblyReference
        && reader.StringComparer.Equals(reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name, assembly);

    private static CustomAttributeValue<TypeName> Decode(MetadataReader reader, CustomAttribute attribute,
        MemberReference constructor, string name, Provider provider)
    {
        var signature = reader.GetBlobReader(constructor.Signature);
        int count = name switch { Options => 0, Metadata => 2, _ => 1 };
        if (signature.ReadSignatureHeader().RawValue != (byte)SignatureAttributes.Instance
            || signature.ReadCompressedInteger() != count || signature.ReadSignatureTypeCode() != SignatureTypeCode.Void)
        {
            throw new BadImageFormatException();
        }

        if (name == Serializable)
        {
            // DecodeValue asks the provider to verify that this class is System.Type.
            if (signature.ReadByte() != (byte)SignatureTypeKind.Class || signature.ReadTypeHandle().Kind != HandleKind.TypeReference)
            {
                throw new BadImageFormatException();
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                if (signature.ReadSignatureTypeCode() != SignatureTypeCode.String)
                {
                    throw new BadImageFormatException();
                }
            }
        }

        if (signature.RemainingBytes != 0)
        {
            throw new BadImageFormatException();
        }

        try
        {
            return attribute.DecodeValue(provider);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new BadImageFormatException();
        }
    }

    private sealed class Provider : ICustomAttributeTypeProvider<TypeName>
    {
        public TypeName GetSystemType() => TypeName.Parse("System.Type");
        public bool IsSystemType(TypeName type) => type.FullName == "System.Type";
        public TypeName GetSZArrayType(TypeName elementType) => elementType.MakeSZArrayTypeName();
        public TypeName GetTypeFromSerializedName(string name) => TypeName.Parse(name);
        public TypeName GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Boolean => TypeName.Parse("System.Boolean"),
            PrimitiveTypeCode.String => TypeName.Parse("System.String"),
            _ => throw new BadImageFormatException(),
        };

        public TypeName GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
            throw new BadImageFormatException();

        public TypeName GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var type = reader.GetTypeReference(handle);
            return InScope(reader, type, "System.Runtime") && reader.StringComparer.Equals(type.Namespace, "System")
                && reader.StringComparer.Equals(type.Name, "Type") ? GetSystemType() : throw new BadImageFormatException();
        }

        public PrimitiveTypeCode GetUnderlyingEnumType(TypeName type) =>
            type.AssemblyName?.Name is null or "System.Text.Json"
            && type.FullName is Naming or Ignore or Mode
                ? PrimitiveTypeCode.Int32 : throw new BadImageFormatException();
    }
}
