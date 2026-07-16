using System.Reflection;
using Xunit;

namespace ZplJet.Tests;

public class VersionTests
{
    [Fact]
    public void VersionConstMatchesPackageVersion()
    {
        string? informational = typeof(ZplJetClient).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        Assert.NotNull(informational);
        string packageVersion = informational!.Split('+')[0];
        Assert.Equal(ZplJetClient.Version, packageVersion);
    }
}
