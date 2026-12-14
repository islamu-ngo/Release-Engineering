using System.Collections.Immutable;
using System.Reflection.Metadata;

namespace Release.Cli.Tests.Infrastructure;

internal sealed class TypeNameSignatureProvider : ISignatureTypeProvider<string, object?>
{
    public static readonly TypeNameSignatureProvider Instance = new();

    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => $"System.{typeCode}";

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        => AssemblyIlInspector.ResolveEnclosingType(reader, handle).RootFullTypeName;

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        => AssemblyIlInspector.ResolveTypeReferenceFullName(reader, handle);

    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public string GetSZArrayType(string elementType) => elementType;

    public string GetArrayType(string elementType, ArrayShape shape) => elementType;

    public string GetByReferenceType(string elementType) => elementType;

    public string GetPointerType(string elementType) => elementType;

    public string GetPinnedType(string elementType) => elementType;

    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired)
        => $"{modifier}|{unmodifiedType}";

    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
        => $"{genericType}|{string.Join('|', typeArguments)}";

    public string GetGenericTypeParameter(object? genericContext, int index) => string.Empty;

    public string GetGenericMethodParameter(object? genericContext, int index) => string.Empty;

    public string GetFunctionPointerType(MethodSignature<string> signature)
        => $"{signature.ReturnType}|{string.Join('|', signature.ParameterTypes)}";
}
