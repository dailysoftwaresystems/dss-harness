using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The home a child that may not write the user's is given in its place (<see cref="DotnetHome"/>).</summary>
public sealed class DotnetHomeTests
{
    /// <summary>
    /// What else the SDK and NuGet read below the user's home - workloads, credential providers, further configurations - is read through the home that stands in for it, by links
    /// made as each comes to be there; and once the user has a configuration of NuGet's, none stands in. Red where the home given holds the configuration alone.
    /// </summary>
    [Fact]
    public void TheHomeThatStandsIn_LeadsToWhatElseIsReadOfTheUsersOwn()
    {
        using var temp = new TempDirectory();
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("link"), temp.Path));
        var platform = new HomedPlatform(temp.Combine("home"), current: PlatformId.Linux);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        string? StandIn() => DotnetHome.StandIn(files, platform, _ => null, temp.Combine("outside"), TestContext.Current.CancellationToken);

        var first = StandIn();
        string[] places = [Path.Combine(".dotnet", "sdk-manifests"), Path.Combine(".nuget", "plugins"), Path.Combine(".nuget", "NuGet", "config")];

        Assert.All(places, place => Assert.False(Directory.Exists(Path.Combine(first!, place))));

        foreach (var place in places)
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(temp.Combine("home", place)).FullName, "theirs"), place);
        }

        Assert.Equal(first, StandIn());
        Assert.Equal(first, StandIn());
        Assert.Equal(places, places.Select(place => File.ReadAllText(Path.Combine(first!, place, "theirs"))));

        File.WriteAllText(temp.Combine("home", ".nuget", "NuGet", "NuGet.Config"), "<configuration />");

        Assert.Null(StandIn());
    }
}
