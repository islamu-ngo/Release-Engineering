using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Release.Cli.Tests.Architecture;

// Inspection inputs only. Each factory owns its tables, IL stream and marker references.
internal sealed class ReferenceImageFixture
{
    private readonly MetadataBuilder metadata = new();
    private readonly BlobBuilder bodies = new();
    private readonly AssemblyReferenceHandle dependency;
    private readonly TypeDefinitionHandle owner;

    private ReferenceImageFixture(string dependencyName = "Dependency")
    {
        Version version = new(1, 0, 0, 0);
        metadata.AddModule(0, Name("ReferenceFixture.dll"), metadata.GetOrAddGuid(new Guid("226aaecc-3554-4121-bb88-e79753069103")), default, default);
        metadata.AddAssembly(Name("ReferenceFixture"), version, default, default, 0, AssemblyHashAlgorithm.Sha256);
        var runtime = metadata.AddAssemblyReference(Name("System.Runtime"), new Version(10, 0, 0, 0), default, default, 0, default);
        dependency = metadata.AddAssemblyReference(Name(dependencyName), version, default, default, 0, default);
        var firstField = MetadataTokens.FieldDefinitionHandle(1);
        var firstMethod = MetadataTokens.MethodDefinitionHandle(1);
        metadata.AddTypeDefinition(0, default, Name("<Module>"), default, firstField, firstMethod);
        owner = metadata.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Abstract, Name("Synthetic"), Name("Owner"),
            metadata.AddTypeReference(runtime, Name("System"), Name("Object")), firstField, firstMethod);
    }

    public static byte[] Marker(bool second)
    {
        string suffix = second ? "B" : "A";
        ReferenceImageFixture image = new("Dependency" + suffix);
        image.metadata.GetOrAddUserString("platform-" + suffix);
        InstructionEncoder il = new(new BlobBuilder());
        LoadToken(il, image.Type("Marker" + suffix));
        return image.Probe(il);
    }

    public static byte[] LateToken(bool corrupt)
    {
        ReferenceImageFixture image = new();
        var signature = image.VoidSignature();
        var first = image.metadata.AddMemberReference(image.Type("Early"), image.Name("First"), signature);
        var last = image.metadata.AddMemberReference(image.Type("Late"), image.Name("Last"), signature);
        InstructionEncoder il = new(new BlobBuilder());
        il.Call(first);
        // Keep both rows in both images. Only the operand at IL_0005 points past the table.
        il.Call(corrupt ? MetadataTokens.MemberReferenceHandle(3) : last);
        return image.Probe(il);
    }

    public static byte[] CyclicTypeSpec()
    {
        ReferenceImageFixture image = new();
        var signature = image.Signature(blob =>
        {
            var element = blob.TypeSpecificationSignature().Pointer();
            element.CustomModifiers().AddModifier(MetadataTokens.TypeSpecificationHandle(1), isOptional: false);
            element.Int32();
        });
        InstructionEncoder il = new(new BlobBuilder());
        LoadToken(il, image.metadata.AddTypeSpecification(signature));
        return image.Probe(il);
    }

    public static byte[] Sidecar()
    {
        ReferenceImageFixture image = new();
        image.metadata.AddAssemblyFile(image.Name("Extra.netmodule"), image.metadata.GetOrAddBlob(new byte[32]), containsMetadata: true);
        return image.Serialize();
    }

    public static byte[] NativeImport()
    {
        ReferenceImageFixture image = new();
        var method = image.metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
            MethodImplAttributes.PreserveSig, image.Name("Native"), image.VoidSignature(), -1, MetadataTokens.ParameterHandle(1));
        image.metadata.AddMethodImport(method, MethodImportAttributes.CallingConventionCDecl, image.Name("entry"),
            image.metadata.AddModuleReference(image.Name("native")));
        return image.Serialize();
    }

    public static byte[] Shapes()
    {
        ReferenceImageFixture image = new();
        ControlFlowBuilder flow = new();
        InstructionEncoder il = new(new BlobBuilder(), flow);
        var start = il.DefineLabel();
        var fault = il.DefineLabel();
        var end = il.DefineLabel();
        il.MarkLabel(start);
        image.EmitTokens(il);
        image.EmitCallSite(il);
        il.Branch(ILOpCode.Leave_s, end);
        il.MarkLabel(fault);
        il.OpCode(ILOpCode.Endfinally);
        il.MarkLabel(end);
        flow.AddFaultRegion(start, fault, fault, end);
        image.AddMembers();
        return image.Probe(il, image.Locals());
    }

    private StandaloneSignatureHandle Locals() => metadata.AddStandaloneSignature(Signature(blob =>
    {
        var locals = blob.LocalVariableSignature(4);
        locals.AddVariable().Type(isPinned: true).Type(Type("Pinned"), false);
        locals.AddVariable().Type().Pointer().Type(Type("Pointer"), true);
        var modified = locals.AddVariable();
        modified.CustomModifiers().AddModifier(Type("Required"), isOptional: false).AddModifier(Type("Optional"), isOptional: true);
        modified.Type().Type(Type("Modified"), false);
        locals.AddVariable().Type().FunctionPointer().Parameters(1,
            result => result.Type().Type(Type("Result"), false),
            args => args.AddParameter().Type().Type(Type("Argument"), false));
    }));

    private void EmitTokens(InstructionEncoder il)
    {
        LoadToken(il, Type("TypeToken"));
        var field = Signature(blob => blob.FieldSignature().Type(Type("FieldType"), false));
        LoadToken(il, metadata.AddMemberReference(Type("FieldOwner"), Name("Value"), field));
        var method = Signature(blob => blob.MethodSignature().Parameters(1,
            result => result.Type().Type(Type("ReturnType"), false),
            args => args.AddParameter().Type().Type(Type("ParameterType"), false)));
        LoadToken(il, metadata.AddMemberReference(Type("MethodOwner"), Name("Invoke"), method));
    }

    private static void LoadToken(InstructionEncoder il, EntityHandle token)
    {
        il.OpCode(ILOpCode.Ldtoken);
        il.Token(token);
        il.OpCode(ILOpCode.Pop);
    }

    private void EmitCallSite(InstructionEncoder il)
    {
        var signature = Signature(blob => blob.MethodSignature(SignatureCallingConvention.VarArgs).Parameters(2,
            result => result.Type().Type(Type("CallResult"), false),
            args =>
            {
                args.AddParameter().Type().Type(Type("Fixed"), false);
                args.StartVarArgs().AddParameter().Type().Type(Type("VarArg"), false);
            }));
        il.OpCode(ILOpCode.Ldnull);
        il.OpCode(ILOpCode.Ldnull);
        il.LoadConstantI4(0);
        il.OpCode(ILOpCode.Conv_i);
        il.CallIndirect(metadata.AddStandaloneSignature(signature));
        il.OpCode(ILOpCode.Pop);
    }

    private void AddMembers()
    {
        var handler = Type("Handler");
        var changed = metadata.AddEvent(0, Name("Changed"), handler);
        metadata.AddEventMap(owner, changed);
        var listener = Signature(blob => blob.MethodSignature(isInstanceMethod: true).Parameters(1,
            result => result.Void(), args => args.AddParameter().Type().Type(handler, false)));
        metadata.AddMethodSemantics(changed, MethodSemanticsAttributes.Adder, Accessor("add_Changed", listener));
        metadata.AddMethodSemantics(changed, MethodSemanticsAttributes.Remover, Accessor("remove_Changed", listener));

        var propertyType = Type("PropertyType");
        var indexType = Type("IndexType");
        void Indexer(MethodSignatureEncoder signature) => signature.Parameters(1,
            result => result.Type().Type(propertyType, false),
            args => args.AddParameter().Type().Type(indexType, false));
        var item = metadata.AddProperty(0, Name("Item"), Signature(blob => Indexer(blob.PropertySignature(isInstanceProperty: true))));
        metadata.AddPropertyMap(owner, item);
        var getter = Signature(blob => Indexer(blob.MethodSignature(isInstanceMethod: true)));
        metadata.AddMethodSemantics(item, MethodSemanticsAttributes.Getter, Accessor("get_Item", getter));
    }

    private MethodDefinitionHandle Accessor(string name, BlobHandle signature) =>
        metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.Virtual |
            MethodAttributes.Abstract | MethodAttributes.NewSlot, MethodImplAttributes.IL, Name(name), signature, -1,
            MetadataTokens.ParameterHandle(1));

    public static byte[] Constants(string field, string property, string parameter)
    {
        ReferenceImageFixture image = new();
        var tables = image.metadata;
        var text = tables.AddFieldDefinition(FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault,
            image.Name("Text"), image.Signature(blob => blob.FieldSignature().String()));
        tables.AddConstant(text, field);
        var label = tables.AddProperty(PropertyAttributes.HasDefault, image.Name("Label"),
            image.Signature(blob => blob.PropertySignature(isInstanceProperty: true).Parameters(0, result => result.Type().String(), _ => { })));
        tables.AddPropertyMap(image.owner, label);
        var getter = image.Signature(blob => blob.MethodSignature(isInstanceMethod: true).Parameters(0, result => result.Type().String(), _ => { }));
        tables.AddMethodSemantics(label, MethodSemanticsAttributes.Getter, image.Accessor("get_Label", getter));
        tables.AddConstant(label, property);
        var value = tables.AddParameter(ParameterAttributes.Optional | ParameterAttributes.HasDefault, image.Name("value"), 1);
        tables.AddConstant(value, parameter);
        var signature = image.Signature(blob => blob.MethodSignature().Parameters(1,
            result => result.Void(), args => args.AddParameter().Type().String()));
        return image.Probe(new InstructionEncoder(new BlobBuilder()), signature: signature);
    }

    private byte[] Probe(InstructionEncoder il, StandaloneSignatureHandle locals = default, BlobHandle signature = default)
    {
        il.OpCode(ILOpCode.Ret);
        int offset = new MethodBodyStreamEncoder(bodies).AddMethodBody(il, localVariablesSignature: locals);
        metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static, MethodImplAttributes.IL, Name("Probe"),
            signature.IsNil ? VoidSignature() : signature, offset, MetadataTokens.ParameterHandle(1));
        return Serialize();
    }

    private StringHandle Name(string name) => metadata.GetOrAddString(name);

    private TypeReferenceHandle Type(string name) => metadata.AddTypeReference(dependency, Name("Markers"), Name(name));

    private BlobHandle VoidSignature() => Signature(blob => blob.MethodSignature().Parameters(0, result => result.Void(), _ => { }));

    private BlobHandle Signature(Action<BlobEncoder> encode)
    {
        BlobBuilder bytes = new();
        encode(new BlobEncoder(bytes));
        return metadata.GetOrAddBlob(bytes);
    }

    private byte[] Serialize()
    {
        ManagedPEBuilder pe = new(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), bodies,
            strongNameSignatureSize: 0, deterministicIdProvider: static _ => new BlobContentId(Guid.Empty, 1));
        BlobBuilder bytes = new();
        pe.Serialize(bytes);
        return bytes.ToArray();
    }
}
