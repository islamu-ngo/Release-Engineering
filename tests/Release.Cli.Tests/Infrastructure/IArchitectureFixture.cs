using Release.Cli.Commands;

namespace Release.Cli.Tests.Infrastructure;

internal interface IArchitectureFixture
{
    CliApplication ForbiddenSignature();
    string PermittedSignature();
}
