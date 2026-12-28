using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace Release.Cli.Tests.Architecture;

internal sealed class CompiledReferences(ModuleDefinition module)
{
    private readonly List<IlReference> edges = [];

    public string Stage { get; private set; } = "declarations";

    public List<IlReference> Read()
    {
        foreach (var type in module.GetAllTypes())
        {
            Stage = $"type 0x{type.MetadataToken.ToInt32():X8}";
            Attributes(type, type, "<attribute>");
            Constraints(type, type, "<type-constraint>");
            if (type.BaseType is { } parent)
            {
                At(type, type, "<type-base>", ReferenceKind.Base).Record(parent);
            }

            foreach (var item in type.Interfaces)
            {
                Attributes(type, item, "<type-interface>");
                At(type, item, "<type-interface>", ReferenceKind.Interface).Record(item.Interface);
            }

            foreach (var field in type.Fields)
            {
                Attributes(type, field, $"<field:{field.Name}>");
                At(type, field, $"<field:{field.Name}>", ReferenceKind.Field).Visit(field.Signature?.FieldType);
            }

            foreach (var property in type.Properties)
            {
                string name = $"<property:{property.Name}>";
                Attributes(type, property, name);
                At(type, property, name, ReferenceKind.Property).Method(property.Signature);
            }

            foreach (var item in type.Events)
            {
                string name = $"<event:{item.Name}>";
                Attributes(type, item, name);
                At(type, item, name, ReferenceKind.Event).Record(item.EventType);
            }

            foreach (var method in type.Methods)
            {
                ReadMethod(type, method);
            }
        }

        return edges;
    }

    private void Attributes(TypeDefinition type, IHasCustomAttribute declaration, string name)
    {
        foreach (var attribute in declaration.CustomAttributes)
        {
            if (attribute.Constructor is not IMethodDescriptor constructor || constructor.Name?.ToString() != ".ctor")
            {
                throw new BadImageFormatException();
            }

            At(type, attribute, name, ReferenceKind.AttributeConstructor).Record(constructor.DeclaringType, ".ctor");
            At(type, attribute, name, ReferenceKind.ReferencedSignature).Method(constructor.Signature);
        }
    }

    private void Constraints(TypeDefinition type, IHasGenericParameters declaration, string name)
    {
        foreach (var parameter in declaration.GenericParameters)
        {
            Attributes(type, parameter, name);
            foreach (var constraint in parameter.Constraints)
            {
                Attributes(type, constraint, name);
                At(type, constraint, name, ReferenceKind.Constraint).Record(constraint.Constraint);
            }
        }
    }

    private TypeReferenceVisitor At(TypeDefinition type, IMetadataMember origin, string name, ReferenceKind kind)
    {
        var owner = TypeReferenceVisitor.Owner(type);
        return new(edges, new(owner.Namespace?.ToString() ?? "", owner.FullName, name, "", "",
            kind, origin.MetadataToken.ToInt32(), null));
    }

    private void ReadMethod(TypeDefinition type, MethodDefinition method)
    {
        int token = method.MetadataToken.ToInt32();
        Stage = $"method 0x{token:X8}";
        string name = method.Name?.ToString() ?? throw new BadImageFormatException();
        Attributes(type, method, name);
        Constraints(type, method, name);
        foreach (var parameter in method.ParameterDefinitions)
        {
            Attributes(type, parameter, name);
        }

        At(type, method, name, ReferenceKind.Signature).Method(method.Signature);
        if (method.IsAbstract || method.IsRuntime || method.IsPInvokeImpl || method.IsInternalCall)
        {
            return;
        }

        Stage = $"body 0x{token:X8}";
        var body = method.CilMethodBody ?? throw new BadImageFormatException();
        foreach (var handler in body.ExceptionHandlers.Where(h => h.HandlerType == CilExceptionHandlerType.Exception))
        {
            At(type, method, name, ReferenceKind.Catch).Record(handler.ExceptionType);
        }

        foreach (var local in body.LocalVariables)
        {
            At(type, method, name, ReferenceKind.Local).Visit(local.VariableType);
        }

        var owner = TypeReferenceVisitor.Owner(type);
        foreach (var instruction in body.Instructions)
        {
            var operand = instruction.OpCode.OperandType;
            if (operand is not (CilOperandType.InlineType or CilOperandType.InlineField or CilOperandType.InlineMethod
                or CilOperandType.InlineTok or CilOperandType.InlineSig))
            {
                continue;
            }

            Stage = $"body 0x{token:X8} IL_{instruction.Offset:X4}";
            var target = instruction.Operand is MetadataToken raw ? module.LookupMember(raw) : instruction.Operand;
            ReadOperand(new(owner.Namespace?.ToString() ?? "", owner.FullName, name, "", "",
                ReferenceKind.TypeOperand, token, instruction.Offset), operand, target);
        }
    }

    private void ReadOperand(IlReference site, CilOperandType operand, object? target)
    {
        TypeReferenceVisitor Visit(ReferenceKind kind) => new(edges, site with { Kind = kind });

        switch (target)
        {
            case ITypeDefOrRef type when operand is CilOperandType.InlineType or CilOperandType.InlineTok:
                Visit(ReferenceKind.TypeOperand).Record(type);
                break;
            case MethodSpecification spec when operand is CilOperandType.InlineMethod or CilOperandType.InlineTok:
                ReadOperand(site, operand, spec.Method ?? throw new BadImageFormatException());
                foreach (var argument in spec.Signature?.TypeArguments ?? throw new BadImageFormatException())
                {
                    Visit(ReferenceKind.GenericArgument).Visit(argument);
                }

                break;
            case IFieldDescriptor field when operand is CilOperandType.InlineField or CilOperandType.InlineTok
                && target is FieldDefinition or MemberReference { Signature: FieldSignature }:
                Visit(ReferenceKind.FieldUse).Record(field.DeclaringType, field.Name?.ToString() ?? throw new BadImageFormatException());
                Visit(ReferenceKind.ReferencedSignature).Visit(field.Signature?.FieldType);
                break;
            case IMethodDescriptor method when operand is CilOperandType.InlineMethod or CilOperandType.InlineTok
                && target is MethodDefinition or MemberReference { Signature: MethodSignature }:
                Visit(ReferenceKind.MethodUse).Record(method.DeclaringType, method.Name?.ToString() ?? throw new BadImageFormatException());
                Visit(ReferenceKind.ReferencedSignature).Method(method.Signature);
                break;
            case StandAloneSignature { Signature: MethodSignature signature } when operand == CilOperandType.InlineSig:
                Visit(ReferenceKind.CallSite).Method(signature);
                break;
            default:
                throw new BadImageFormatException();
        }
    }
}
