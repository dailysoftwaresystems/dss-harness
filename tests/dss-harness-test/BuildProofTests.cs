using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>What is said of each project's build in a build directory once something there has been removed (<see cref="BuildProof.Remove"/>).</summary>
public sealed class BuildProofTests
{
    /// <summary>It is said of each project's build, and what else is kept beside them stays as it is.</summary>
    [Fact]
    public void WhatWasRemoved_IsSaidOfEachBuild_AndWhatIsKeptBesideThemStays()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var directory = temp.Combine("build", "debug");
        var beside = Path.Combine(directory, BuildProof.DirectoryName, "found");

        new BuildProof("Main", new Dictionary<string, string>()).Write(fileSystem, temp.Path, directory);
        new BuildProof("Other", new Dictionary<string, string>()).Write(fileSystem, temp.Path, directory);
        File.WriteAllText(beside, "what a build found");

        Assert.Equal((false, false), Removed());

        BuildProof.Remove(fileSystem, temp.Path, directory);

        Assert.Equal((true, true), Removed());
        Assert.Equal("what a build found", File.ReadAllText(beside));

        (bool Main, bool Other) Removed()
            => (BuildProof.Of(fileSystem, temp.Path, directory, "Main")!.Removed, BuildProof.Of(fileSystem, temp.Path, directory, "Other")!.Removed);
    }

    /// <summary>Where no build was, there is nothing to say it of, and nothing is made.</summary>
    [Fact]
    public void WhereNoBuildWas_NothingIsSaid_OrMade()
    {
        using var temp = new TempDirectory();
        var directory = temp.Combine("build", "debug");

        Directory.CreateDirectory(directory);
        BuildProof.Remove(new HarnessFactory().FileSystem, temp.Path, directory);

        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
    }
}
