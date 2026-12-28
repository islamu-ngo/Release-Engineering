using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace Release.Cli.Tests.Architecture;

// State belongs to one source site. A declaring member never propagates into a type argument.
internal sealed class TypeReferenceVisitor(List<IlReference> edges, IlReference site)
    : ITypeSignatureVisitor<string?, bool>
{
    private readonly HashSet<object> active = new(ReferenceEqualityComparer.Instance);

    internal static TypeDefinition Owner(TypeDefinition type)
    {
        int depth = 0;
        while (type.DeclaringType is { } outer)
        {
            if (++depth > 128)
            {
                throw new BadImageFormatException();
            }

            type = outer;
        }

        return type;
    }

    public bool Record(ITypeDescriptor? type, string? member = null)
    {
        if (type is TypeSpecification specification)
        {
            return Visit(specification.Signature, member);
        }

        string name = type switch
        {
            TypeDefinition definition => Owner(definition).FullName,
            TypeReference reference => reference.FullName.Replace('/', '+'),
            _ => throw new BadImageFormatException(),
        };
        edges.Add(site with
        {
            TargetTypeFullName = name,
            TargetMemberName = member ?? "<signature>",
            Kind = member is null && site.Kind is ReferenceKind.MethodUse or ReferenceKind.FieldUse
                ? ReferenceKind.GenericArgument : site.Kind,
        });
        return true;
    }

    public bool Visit(TypeSignature? signature, string? member = null)
    {
        if (signature is null || active.Count >= 128 || !active.Add(signature))
        {
            throw new BadImageFormatException();
        }

        bool result = signature.AcceptVisitor(this, member);
        active.Remove(signature);
        return result;
    }

    public bool Method(MethodSignatureBase? signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        Visit(signature.ReturnType);
        foreach (var parameter in signature.ParameterTypes)
        {
            Visit(parameter);
        }

        if (signature is MethodSignature method)
        {
            foreach (var optional in method.SentinelParameterTypes)
            {
                Visit(optional);
            }
        }

        return true;
    }

    public bool VisitGenericInstanceType(GenericInstanceTypeSignature signature, string? member)
    {
        Record(signature.GenericType, member);
        foreach (var argument in signature.TypeArguments)
        {
            Visit(argument);
        }

        return true;
    }

    public bool VisitCustomModifierType(CustomModifierTypeSignature signature, string? member)
    {
        Record(signature.ModifierType);
        return Visit(signature.BaseType, member);
    }

    public bool VisitArrayType(ArrayTypeSignature signature, string? member) => Visit(signature.BaseType, member);
    public bool VisitSzArrayType(SzArrayTypeSignature signature, string? member) => Visit(signature.BaseType, member);
    public bool VisitBoxedType(BoxedTypeSignature signature, string? member) => Visit(signature.BaseType, member);
    public bool VisitByReferenceType(ByReferenceTypeSignature signature, string? member) => Visit(signature.BaseType, member);
    public bool VisitPinnedType(PinnedTypeSignature signature, string? member) => Visit(signature.BaseType, member);
    public bool VisitPointerType(PointerTypeSignature signature, string? member) => Visit(signature.BaseType, member);
    public bool VisitCorLibType(CorLibTypeSignature signature, string? member) => Record(signature.Type, member);
    public bool VisitTypeDefOrRef(TypeDefOrRefSignature signature, string? member) => Record(signature.Type, member);
    public bool VisitGenericParameter(GenericParameterSignature signature, string? member) => true;
    public bool VisitSentinelType(SentinelTypeSignature signature, string? member) => true;
    public bool VisitFunctionPointerType(FunctionPointerTypeSignature signature, string? member) => Method(signature.Signature);
}
