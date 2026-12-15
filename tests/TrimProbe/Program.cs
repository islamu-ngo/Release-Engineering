using Release.Application.Operations;
using Release.Core.Values;
using Release.Infrastructure.Tools;

foreach (Type marker in new[] { typeof(ReleaseIdentity), typeof(PrepareRelease), typeof(ToolchainStore) })
{
    Console.WriteLine(marker.Assembly.GetName().Name);
}
