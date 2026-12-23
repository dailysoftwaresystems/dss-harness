using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>What the test process is given (<see cref="TestHost"/>).</summary>
public sealed class TestHostTests
{
    /// <summary>
    /// A test that loads this assembly again beside the one that runs - with another compiler (<see cref="CSharpNamedTests"/>) -
    /// leaves the process's temporary root as it stands, with what the tests beside it work on, and its environment as it was:
    /// the second load has the same root and the same state.
    /// </summary>
    [Fact]
    public void ThisAssemblyLoadedAgain_LeavesTheProcesssRootAndItsEnvironment()
    {
        using var temp = new TempDirectory();
        var kept = temp.WriteFile("kept.txt", "kept");
        var environment = Environments();
        var again = new Again().LoadFromAssemblyPath(TestHost.AssemblyPath);

        RuntimeHelpers.RunModuleConstructor(again.ManifestModule.ModuleHandle);
        var host = again.GetType(typeof(TestHost).FullName!, throwOnError: true)!;

        Assert.NotSame(typeof(TestHost), host);
        Assert.True(File.Exists(kept), "the second load removed the root of the tests under way");
        Assert.Equal((TestHost.TemporaryRoot, TestHost.UserStateDirectory), (Of(nameof(TestHost.TemporaryRoot)), Of(nameof(TestHost.UserStateDirectory))));
        Assert.Equal(environment, Environments());

        object? Of(string property) => host.GetProperty(property, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);

        static (string?, string?, string?) Environments()
            => (Environment.GetEnvironmentVariable(UserState.Variable), Environment.GetEnvironmentVariable(TestHost.NpmPrefixVariable), Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL"));
    }

    /// <summary>This assembly again, every other the process's own.</summary>
    private sealed class Again() : AssemblyLoadContext("this assembly again")
    {
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }
}
