using Release.Cli.Commands;

namespace Release.Cli.Tests.Architecture;

internal interface IArchitectureFixture
{
    CliApplication ForbiddenSignature();
    string PermittedSignature();
}
