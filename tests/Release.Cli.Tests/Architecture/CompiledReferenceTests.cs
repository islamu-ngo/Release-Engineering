using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json.Serialization;

[assembly: System.Reflection.AssemblyMetadata("inspection-control", "safe-attribute-control")]

namespace Release.Cli.Tests.Architecture;

public sealed class CompiledReferenceTests
{
    private static readonly Lazy<AssemblyInspectionResult> Subject = new(() =>
        AssemblyIlInspector.Inspect(typeof(CompiledReferenceTests).Assembly.Location));

    [Test]
    public async Task TestAssembly_UsesOnlyTheSelectedReader()
    {
        var names = Subject.Value.ReferencedAssemblies;
        await Assert.That(names.Contains("Mono.Cecil")).IsFalse();
        await Assert.That(names).Contains("AsmResolver.DotNet");
    }

    [Test]
    public async Task GenericReceiver_DoesNotAssignItsMemberToArguments()
    {
        var uses = Subject.Value.TypeReferences.Where(e => e.SourceFullTypeName == typeof(CompiledReferenceTests).FullName
            && e.SourceMethodName == nameof(Receiver)).ToArray();
        await Assert.That(uses.Any(e => e.TargetTypeFullName == "System.Threading.Tasks.Task`1" && e.TargetMemberName == "get_Factory")).IsTrue();
        await Assert.That(uses.Any(e => e is { Kind: ReferenceKind.GenericArgument, TargetTypeFullName: "System.Uri", TargetMemberName: "<signature>" })).IsTrue();
        await Assert.That(uses.Any(e => e.TargetTypeFullName == "System.Uri" && e.TargetMemberName == "get_Factory")).IsFalse();
    }

    internal static object Receiver() => Task<Uri>.Factory;

    internal static async Task<int> LateAsync()
    {
        await Task.Yield();
        return Array.Empty<HttpClient>().Length;
    }

    internal static async Task<int> OtherAsync()
    {
        await Task.Yield();
        return Array.Empty<Uri>().Length;
    }

    [Test]
    public async Task Continuations_KeepTheForbiddenArgumentOnItsActualOwner()
    {
        var edges = Subject.Value.TypeReferences.Where(e => e.SourceFullTypeName == typeof(CompiledReferenceTests).FullName
            && e.SourceMethodName == "MoveNext").ToArray();
        var late = edges.Single(e => e.TargetTypeFullName == "System.Net.Http.HttpClient");
        var other = edges.Single(e => e.TargetTypeFullName == "System.Uri" && e.Kind == ReferenceKind.GenericArgument);
        await Assert.That(edges.Any(e => e.Token == late.Token && e.Offset < late.Offset
            && e.TargetTypeFullName == "System.Threading.Tasks.Task" && e.TargetMemberName == "Yield")).IsTrue();
        await Assert.That(late.Token != other.Token && late.Offset.HasValue).IsTrue();
        await Assert.That(late.Kind).IsEqualTo(ReferenceKind.GenericArgument);
        await Assert.That(ArchitectureBoundaryTests.OutsideDownloader(late)).IsTrue();

        byte[] copy = await File.ReadAllBytesAsync(typeof(CompiledReferenceTests).Assembly.Location);
        using PEReader pe = new(new MemoryStream(copy, writable: false));
        var method = pe.GetMetadataReader().GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(late.Token));
        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        var code = body.GetILBytes() ?? throw new BadImageFormatException();
        int start = copy.AsSpan().IndexOf(code);
        await Assert.That(start >= 0 && start == copy.AsSpan().LastIndexOf(code)).IsTrue();
        int call = start + late.Offset.GetValueOrDefault();
        await Assert.That(copy[call]).IsEqualTo((byte)ILOpCode.Call);
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(call + 1), 0x2BFFFFFF);
        await Assert.That(() => AssemblyIlInspector.Inspect(copy)).Throws<InvalidDataException>()
            .WithMessageContaining($"body 0x{late.Token:X8}");
    }

    [Test]
    public async Task CapturedBytes_StayIndependentOfPathAndAssemblyName()
    {
        using Actions.ActionWorkspace work = new();
        string path = Path.Combine(work.Path, "ReferenceFixture.dll");
        await File.WriteAllBytesAsync(path, ReferenceImageFixture.Marker(false));
        byte[] captured = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, ReferenceImageFixture.Marker(true));
        foreach (var (image, marker) in new[] { (captured, "A"), (await File.ReadAllBytesAsync(path), "B"), (captured, "A") })
        {
            var facts = AssemblyIlInspector.Inspect(image);
            await Assert.That(facts.UserStrings.Single() == "platform-" + marker).IsTrue();
            await Assert.That(facts.ReferencedAssemblies).Contains("Dependency" + marker);
            await Assert.That(facts.TypeReferences.Single(e => e.Kind == ReferenceKind.TypeOperand).TargetTypeFullName)
                .IsEqualTo("Markers.Marker" + marker);
        }
    }

    [Test]
    public async Task LateInvalidToken_RejectsTheWholeBody()
    {
        var edges = AssemblyIlInspector.Inspect(ReferenceImageFixture.LateToken(false)).TypeReferences;
        await Assert.That(edges.Any(e => e is { TargetTypeFullName: "Markers.Early", TargetMemberName: "First", Offset: 0 })).IsTrue();
        await Assert.That(edges.Any(e => e is { TargetTypeFullName: "Markers.Late", TargetMemberName: "Last", Offset: 5 })).IsTrue();
        await Assert.That(() => AssemblyIlInspector.Inspect(ReferenceImageFixture.LateToken(true)))
            .Throws<InvalidDataException>().WithMessageContaining("body 0x06000001");
        await Assert.That(() => AssemblyIlInspector.Inspect(ReferenceImageFixture.CyclicTypeSpec()))
            .Throws<InvalidDataException>().WithMessageContaining("body");
    }

    [Test]
    public async Task SingleModule_DistinguishesSidecarsFromNativeImports()
    {
        using Actions.ActionWorkspace work = new();
        string path = Path.Combine(work.Path, "ReferenceFixture.dll");
        await File.WriteAllBytesAsync(path, ReferenceImageFixture.Sidecar());
        await Assert.That(() => AssemblyIlInspector.Inspect(path)).Throws<InvalidDataException>().WithMessageContaining("single-module");
        await File.WriteAllBytesAsync(Path.Combine(work.Path, "Extra.netmodule"), ReferenceImageFixture.Marker(false));
        await Assert.That(() => AssemblyIlInspector.Inspect(path)).Throws<InvalidDataException>().WithMessageContaining("single-module");
        var native = AssemblyIlInspector.Inspect(ReferenceImageFixture.NativeImport());
        await Assert.That(native.TypeReferences.Any(e => e.SourceMethodName == "Native" && e.TargetTypeFullName == "System.Void")).IsTrue();
    }

    [Test]
    public async Task Locals_IncludeModifiersPointersAndFunctionSignatures()
    {
        var edges = AssemblyIlInspector.Inspect(ReferenceImageFixture.Shapes()).TypeReferences;
        var locals = edges.Where(e => e.Kind == ReferenceKind.Local && e.SourceMethodName == "Probe")
            .Select(e => e.TargetTypeFullName).Order(StringComparer.Ordinal);
        await Assert.That(string.Join(',', locals)).IsEqualTo(
            "Markers.Argument,Markers.Modified,Markers.Optional,Markers.Pinned,Markers.Pointer,Markers.Required,Markers.Result");
        await Assert.That(edges.Any(e => e is { Kind: ReferenceKind.FieldUse, TargetTypeFullName: "Markers.FieldOwner", TargetMemberName: "Value", Offset: 6 })).IsTrue();
        await Assert.That(edges.Any(e => e is { Kind: ReferenceKind.MethodUse, TargetTypeFullName: "Markers.MethodOwner", TargetMemberName: "Invoke", Offset: 12 })).IsTrue();
    }

    [Test]
    public async Task MetadataOnlySites_PreserveTheOriginAndDoNotInventCalls()
    {
        var edges = AssemblyIlInspector.Inspect(ReferenceImageFixture.Shapes()).TypeReferences;
        foreach (var (kind, targets) in new[]
        {
            (ReferenceKind.CallSite, "CallResult,Fixed,VarArg"),
            (ReferenceKind.ReferencedSignature, "FieldType,ParameterType,ReturnType"),
            (ReferenceKind.Event, "Handler"),
            (ReferenceKind.Property, "IndexType,PropertyType"),
        })
        {
            var actual = edges.Where(e => e.Kind == kind && e.TargetMemberName == "<signature>")
                .Select(e => e.TargetTypeFullName).Order(StringComparer.Ordinal);
            await Assert.That(string.Join(',', actual)).IsEqualTo(string.Join(',', targets.Split(',').Select(t => "Markers." + t)));
        }

        await Assert.That(edges.Any(e => e.Kind == ReferenceKind.Catch || e is { TargetTypeFullName: "Markers.ReturnType", TargetMemberName: "Invoke" })).IsFalse();
    }

    internal interface IConstrained<out T> where T : IFormatProvider
    {
        T Run<TValue>(ref TValue value, Uri[,] addresses) where TValue : IFormattable;
    }

    internal abstract class DeclarationEventArgs : EventArgs, IFormatProvider
    {
        internal readonly DayOfWeek Day = DayOfWeek.Monday;
        public abstract object? GetFormat(Type? formatType);
        internal abstract void Accept(ref DateOnly date, TimeOnly[] times, Environment.SpecialFolder folder);
        internal abstract void Also(ref DateOnly date);
        internal abstract DeclarationEventArgs Clone();
    }

    [Test]
    public async Task Declarations_KeepSharedReferencesNestedNamesAndElementTypes()
    {
        var edges = Subject.Value.TypeReferences.Where(e => e.SourceFullTypeName == typeof(CompiledReferenceTests).FullName).ToArray();
        await Assert.That(edges.Any(e => e is { Kind: ReferenceKind.Base, TargetTypeFullName: "System.EventArgs" })).IsTrue();
        await Assert.That(edges.Any(e => e is { Kind: ReferenceKind.Interface, TargetTypeFullName: "System.IFormatProvider" })).IsTrue();
        await Assert.That(edges.Any(e => e.SourceMethodName == $"<field:{nameof(DeclarationEventArgs.Day)}>" && e.TargetTypeFullName == "System.DayOfWeek")).IsTrue();
        await Assert.That(edges.Any(e => e.SourceMethodName == nameof(DeclarationEventArgs.Clone) && e.TargetTypeFullName == "Release.Cli.Tests.Architecture.CompiledReferenceTests")).IsTrue();
        var shared = edges.Where(e => e.Kind == ReferenceKind.Signature && e.TargetTypeFullName == "System.DateOnly");
        await Assert.That(string.Join(',', shared.Select(e => e.SourceMethodName).Order(StringComparer.Ordinal))).IsEqualTo("Accept,Also");
        var parameters = edges.Where(e => e.Kind == ReferenceKind.Signature && e.SourceMethodName == nameof(DeclarationEventArgs.Accept));
        await Assert.That(parameters.Any(e => e.TargetTypeFullName == "System.Environment+SpecialFolder")).IsTrue();
        await Assert.That(parameters.Any(e => e.TargetTypeFullName == "System.TimeOnly")).IsTrue();
    }

    internal static void Handlers(Action action)
    {
        try
        {
            action();
        }
        catch (FormatException) when (Environment.CurrentManagedThreadId > 1)
        {
            throw;
        }
        catch (ArithmeticException)
        {
            action();
        }
        finally
        {
            GC.KeepAlive(action);
        }
    }

    [Test]
    public async Task ConstraintsAndTypedCatches_DoNotDependOnInstructionOperands()
    {
        var edges = Subject.Value.TypeReferences.Where(e => e.SourceFullTypeName == typeof(CompiledReferenceTests).FullName).ToArray();
        await Assert.That(edges.Any(e => e is { Kind: ReferenceKind.Constraint, TargetTypeFullName: "System.IFormatProvider" })).IsTrue();
        await Assert.That(edges.Any(e => e.Kind == ReferenceKind.Constraint && e.SourceMethodName == nameof(IConstrained<IFormatProvider>.Run)
            && e.TargetTypeFullName == "System.IFormattable")).IsTrue();
        await Assert.That(edges.Any(e => e is { Kind: ReferenceKind.Signature, SourceMethodName: "Run", TargetTypeFullName: "System.Uri" })).IsTrue();
        await Assert.That(edges.Single(e => e.SourceMethodName == nameof(Handlers) && e.Kind == ReferenceKind.Catch).TargetTypeFullName)
            .IsEqualTo("System.ArithmeticException");
    }

    [Test]
    public async Task JsonContext_RecordsNamedConvertersEnumsAndSerializedTypes()
    {
        var image = AssemblyIlInspector.Inspect(typeof(ReleaseJsonContext).Assembly.Location);
        var attributes = image.TypeReferences.Where(e => e.SourceFullTypeName == typeof(ReleaseJsonContext).FullName).ToArray();
        await Assert.That(attributes.Any(e => e is
        {
            Kind: ReferenceKind.AttributeConstructor, TargetMemberName: ".ctor",
            TargetTypeFullName: "System.Text.Json.Serialization.JsonSerializableAttribute"
        })).IsTrue();
        foreach (string? target in new[] { typeof(ContractFamilyConverter).FullName, typeof(ContractSeverityConverter).FullName,
            typeof(BaselineConverter).FullName, typeof(JsonKnownNamingPolicy).FullName, typeof(JsonIgnoreCondition).FullName,
            typeof(ReleaseRenderingContextEntry).FullName, "System.Collections.Generic.IReadOnlyList`1", "System.Collections.Generic.Dictionary`2" })
        {
            await Assert.That(attributes.Any(e => e.Kind == ReferenceKind.AttributeArgument && e.TargetTypeFullName == target)).IsTrue();
        }
    }

    [Test]
    public async Task ConstantAndAttributeMarkers_AreRejectedWithoutDisclosure()
    {
        const string marker = "private-islamu.event-never-print";
        foreach (var (bytes, category) in new[]
        {
            (ReferenceImageFixture.Constants(marker, "", ""), "field"),
            (ReferenceImageFixture.Constants("", marker, ""), "property"),
            (ReferenceImageFixture.Constants("", "", marker), "parameter"),
        })
        {
            var facts = AssemblyIlInspector.Inspect(bytes);
            await Assert.That(facts.UserStrings.Count).IsEqualTo(0);
            await RefusesLiteral(facts, category);
        }

        byte[] copy = await File.ReadAllBytesAsync(typeof(CompiledReferenceTests).Assembly.Location);
        int index = copy.AsSpan().IndexOf("safe-attribute-control"u8);
        "islamu.event"u8.CopyTo(copy.AsSpan(index));
        var image = AssemblyIlInspector.Inspect(copy);
        await RefusesLiteral(image with { UserStrings = [], Literals = image.Literals.Where(l => l.Category == "attribute argument").ToArray() }, "attribute argument");
        await RefusesLiteral(AssemblyIlInspector.Inspect(ReferenceImageFixture.Marker(false)) with { UserStrings = [marker] }, "user string");
    }

    private static async Task RefusesLiteral(AssemblyInspectionResult facts, string category)
    {
        try
        {
            ProductImagePolicy.VerifyLiterals(facts);
        }
        catch (InvalidDataException error)
        {
            await Assert.That(error.Message.StartsWith($"REL-INV-001: {category} at 0x", StringComparison.Ordinal)).IsTrue();
            await Assert.That(error.ToString().Contains("islamu.event", StringComparison.OrdinalIgnoreCase)).IsFalse();
            return;
        }

        throw new InvalidOperationException($"Expected refusal: {category}");
    }
}
