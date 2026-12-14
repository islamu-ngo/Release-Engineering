using System.Runtime.CompilerServices;
using DiffEngine;

namespace Release.Cli.Tests.Infrastructure;

internal static class VerifyModuleInitializer
{
    [ModuleInitializer]
    public static void Initialize()
    {
        DiffRunner.Disabled = true;
    }
}
