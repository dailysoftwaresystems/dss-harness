using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>What a ninja manifest says of the files it is read from.</summary>
public sealed class NinjaManifestTests
{
    /// <summary>
    /// A file that a manifest reads by a name that can be no file's is said to be passed over, as one that is not there is,
    /// and the rest of the manifest is read.
    /// </summary>
    [Theory]
    [InlineData("include")]
    [InlineData("subninja")]
    public void AFileOfANameThatCanBeNone_IsPassedOver(string keyword)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("build.ninja", $"{keyword} a\0b.ninja\n{keyword} none.ninja\nrule cc\n  command = cc\nbuild a.o: cc a.c\n");

        var manifest = NinjaManifest.Read(new HarnessFactory().FileSystem, temp.Path);

        Assert.Equal([("a\0b.ninja", "can be no file"), ("none.ninja", "is not there")], manifest.PassedOver);
        Assert.Equal(["a.o"], manifest.Outputs);
    }
}
