using Release.Cli.Configuration.Models;

namespace Release.Cli.Tests.Infrastructure;

internal interface IArchitectureFixture
{
    ContractDifferConfig ForbiddenSignature();
    string PermittedSignature();
}
