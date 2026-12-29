using DssHarness.Core.Build;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What dotnet is started with inside Windows' process container, and what a build refused by a package feed there is told.</summary>
public sealed class DotnetInContainerTests
{
    /// <summary>
    /// A command that runs the build tool is given one node, last among dotnet's own words, so it goes over a count given
    /// before it; no other program is given it, nor a command that runs none, nor a test of files already built, whose own
    /// tool refuses it, nor a file-based app, which dotnet with it takes for a project's file.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "build App.slnx --configuration Debug", "build App.slnx --configuration Debug -m:1")]
    [InlineData("dotnet.exe", "build App.slnx -m:8", "build App.slnx -m:8 -m:1")]
    [InlineData("dotnet", "test App.slnx --no-build --logger trx -- RunConfiguration.X=1", "test App.slnx --no-build --logger trx -m:1 -- RunConfiguration.X=1")]
    [InlineData("dotnet", "test bin/App.Tests.dll", "test bin/App.Tests.dll")]
    [InlineData("dotnet", "test --logger trx bin/App.Tests.dll", "test --logger trx bin/App.Tests.dll")]
    [InlineData("dotnet", "test App.csproj --filter Name=Shop.dll", "test App.csproj --filter Name=Shop.dll -m:1")]
    [InlineData("dotnet", "test", "test -m:1")]
    [InlineData("dotnet", "publish", "publish -m:1")]
    [InlineData("dotnet", "restore app.cs -property:A=1 -getProperty:B", "restore app.cs -property:A=1 -getProperty:B")]
    [InlineData("dotnet", "build --no-restore tools/app.cs -c Release", "build --no-restore tools/app.cs -c Release")]
    [InlineData("dotnet", "build App.csproj -p Page=a.cs", "build App.csproj -p Page=a.cs -m:1")]
    [InlineData("dotnet", "test App.csproj /p:Tool=a.dll", "test App.csproj /p:Tool=a.dll -m:1")]
    [InlineData("dotnet", "test App.csproj -p Tool=a.dll", "test App.csproj -p Tool=a.dll -m:1")]
    [InlineData("dotnet", "build App.csproj /p Page=a.cs", "build App.csproj /p Page=a.cs -m:1")]
    [InlineData("dotnet", "msbuild App.csproj /p:Page=a.cs", "msbuild App.csproj /p:Page=a.cs -m:1")]
    [InlineData("dotnet", "build App.csproj -p:Page=a.cs", "build App.csproj -p:Page=a.cs -m:1")]
    [InlineData("dotnet", "bin/App.Tests.dll build", "bin/App.Tests.dll build")]
    [InlineData("dotnet", "run --project app", "run --project app")]
    [InlineData("dotnet", "--version", "--version")]
    [InlineData("cmake", "build", "build")]
    public void ABuildOfDotnets_IsGivenOneNode_AndNothingElseIs(string program, string asked, string started)
        => Assert.Equal(started.Split(' '), DotnetInContainer.Arguments(Path.Combine(Path.GetTempPath(), program), asked.Split(' ')));

    /// <summary>
    /// The container alone starts dotnet so: its settings are the three that a dotnet inside needs, and another mechanism has
    /// none and hands arguments on as they are, so a build there starts its nodes and its servers as ever.
    /// </summary>
    [Fact]
    public void TheContainerAlone_StartsDotnetSo()
    {
        IReadOnlyList<string> build = ["build", "App.slnx"];
        IIsolationMechanism container = new MxcProcessContainer("1.3.0", ("dssharness", []));
        IIsolationMechanism other = new PassThroughMechanism();

        Assert.Equal(
            [new("DOTNET_CLI_TELEMETRY_OPTOUT", "1"), new("DOTNET_CLI_USE_MSBUILD_SERVER", "0"), new("UseSharedCompilation", "false")],
            container.Settings);
        Assert.Equal(["build", "App.slnx", "-m:1"], container.ArgumentsOf("dotnet", build));
        Assert.Empty(other.Settings);
        Assert.Same(build, other.ArgumentsOf("dotnet", build));
    }

    /// <summary>
    /// NuGet's refusal by a feed that asks for a sign-in is told by its code, the feed's address and the status alone, in
    /// whatever language it speaks; a feed that is not there, and a build that failed otherwise, tell nothing.
    /// </summary>
    [Fact]
    public void AFeedThatAsksForASignIn_IsNamed_WithWhyNoneIsGiven_AndTheWay()
    {
        const string Said = "the package feed 'https://feed.example/v3/index.json' asked for a sign-in, and no credential of the user's for a feed is given to what the agents write: "
            + "a nuget.config in the tree that clears packageSources and names only feeds that ask for none, or a folder of the packages it needs, lets it restore inside the isolation";

        Assert.Equal(Said, PrivateFeed.SignInHidden(
        [
            "C:\\a\\App.csproj : error NU1301: Unable to load the service index for source https://feed.example/v3/index.json. [C:\\a\\App.slnx]",
            "C:\\a\\App.csproj : error NU1301:   Response status code does not indicate success: 401 (Unauthorized). [C:\\a\\App.slnx]",
        ]));
        Assert.Equal(Said, PrivateFeed.SignInHidden(
        [
            "/a/App.csproj : error NU1301: Es ist nicht möglich, den Dienstindex für die Quelle \"https://feed.example/v3/index.json\" zu laden.",
            "/a/App.csproj : error NU1301:   Der Antwortstatuscode gibt keinen Erfolg an: 403 (Forbidden).",
        ]));
        Assert.Null(PrivateFeed.SignInHidden(
        [
            "/a/App.csproj : error NU1301: Unable to load the service index for source https://feed.example/v3/index.json.",
            "/a/App.csproj : error NU1301:   No such host is known. (feed.example:443)",
            "/a/App.cs(1,1): error CS0401: 401 (nothing of a feed's)",
        ]));
    }
}
