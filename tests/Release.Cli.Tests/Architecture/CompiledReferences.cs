using Mono.Cecil;

namespace Release.Cli.Tests.Architecture;

internal static class CompiledReferences
{
    public static IReadOnlyList<IlReference> Read(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);
        List<IlReference> references = [];
        foreach (TypeDefinition type in module.GetTypes())
        {
            TypeDefinition owner = type;
            while (owner.IsNested)
            {
                owner = owner.DeclaringType;
            }

            void Record(string source, TypeReference? target, string member = "<signature>")
            {
                switch (target)
                {
                    case null or Mono.Cecil.GenericParameter:
                        return;
                    case FunctionPointerType pointer:
                        Record(source, pointer.ReturnType);
                        foreach (var parameter in pointer.Parameters)
                        {
                            Record(source, parameter.ParameterType);
                        }

                        return;
                    case GenericInstanceType instance:
                        foreach (var argument in instance.GenericArguments)
                        {
                            Record(source, argument, member);
                        }

                        break;
                    case IModifierType modifier:
                        Record(source, modifier.ModifierType);
                        break;
                }

                if (target is TypeSpecification specification)
                {
                    Record(source, specification.ElementType, member);
                    return;
                }

                while (target is TypeDefinition { IsNested: true } nested)
                {
                    target = nested.DeclaringType;
                }

                references.Add(new IlReference(owner.Namespace, owner.FullName, source, target.FullName.Replace('/', '+'), member));
            }

            Record("<type-base>", type.BaseType);
            foreach (var implemented in type.Interfaces)
            {
                Record("<type-interface>", implemented.InterfaceType);
            }

            foreach (var field in type.Fields)
            {
                Record($"<field:{field.Name}>", field.FieldType);
            }

            foreach (var method in type.Methods)
            {
                Record(method.Name, method.ReturnType);
                foreach (var parameter in method.Parameters)
                {
                    Record(method.Name, parameter.ParameterType);
                }

                if (!method.HasBody)
                {
                    continue;
                }

                foreach (var variable in method.Body.Variables)
                {
                    Record(method.Name, variable.VariableType);
                }

                foreach (var operand in method.Body.Instructions.Select(instruction => instruction.Operand))
                {
                    if (operand is TypeReference typeOperand)
                    {
                        Record(method.Name, typeOperand);
                    }
                    else if (operand is MemberReference member)
                    {
                        Record(method.Name, member.DeclaringType, member.Name);
                        if (member is GenericInstanceMethod call)
                        {
                            foreach (var argument in call.GenericArguments)
                            {
                                Record(method.Name, argument);
                            }
                        }
                    }
                }
            }
        }

        return references;
    }
}
