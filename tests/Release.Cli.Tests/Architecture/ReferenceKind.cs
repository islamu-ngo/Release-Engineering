namespace Release.Cli.Tests.Architecture;

internal enum ReferenceKind
{
    Base,
    Interface,
    Field,
    Signature,
    Local,
    TypeOperand,
    MethodUse,
    FieldUse,
    GenericArgument,
    ReferencedSignature,
    Constraint,
    Catch,
    Property,
    Event,
    CallSite,
    AttributeConstructor,
    AttributeArgument,
}
