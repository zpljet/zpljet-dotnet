using System.Reflection;
using Xunit;

namespace ZplJet.Tests;

public class VersionTests
{
    [Fact]
    public void VersionConstMatchesPackageVersion()
    {
        // The csproj <Version> becomes AssemblyInformationalVersion
        // (possibly with a "+commit" suffix) — the const must match it.
        string? informational = typeof(ZplJetClient).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        Assert.NotNull(informational);
        string packageVersion = informational!.Split('+')[0];
        Assert.Equal(ZplJetClient.Version, packageVersion);
    }
}
