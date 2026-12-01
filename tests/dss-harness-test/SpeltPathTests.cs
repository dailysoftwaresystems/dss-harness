using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>A path that something else than this tool spelt is made whole one way, or names nothing.</summary>
public sealed class SpeltPathTests
{
    /// <summary>It is from the directory it is said in, whole, with nothing after its last name; one no file can have is none.</summary>
    [Fact]
    public void APath_IsMadeWhole_OrNamesNothing()
    {
        using var temp = new TempDirectory();

        Assert.Equal(temp.Combine("a", "c.h"), SpeltPath.Whole("a/b/../c.h", temp.Path));
        Assert.Equal(temp.Combine("a"), SpeltPath.Whole("./a/", temp.Path));
        Assert.Equal(temp.Combine("b"), SpeltPath.Whole(temp.Combine("b"), temp.Combine("a")));
        Assert.Equal(Path.GetPathRoot(temp.Path), SpeltPath.Whole(Path.GetPathRoot(temp.Path), temp.Path));

        foreach (var (path, directory) in new[] { (null, temp.Path), ("a", null), ("a\0b", temp.Path) })
        {
            Assert.Null(SpeltPath.Whole(path, directory));
        }

        Assert.Equal(temp.Combine("a"), SpeltPath.WholeOrThrow("a", temp.Path));
        Assert.Throws<IOException>(() => SpeltPath.WholeOrThrow("a\0b", temp.Path));
        Assert.Throws<IOException>(() => SpeltPath.WholeOrThrow(null, temp.Path));
    }

    /// <summary>One that is longer than Windows takes any path names nothing there.</summary>
    [Fact]
    public void APathThatIsTooLong_NamesNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows bounds how long a path it makes whole can be.");

        using var temp = new TempDirectory();

        Assert.Null(SpeltPath.Whole(new string('a', short.MaxValue + 1), temp.Path));
    }

    /// <summary>
    /// What another machine's share or a device is spelt by is told with either separator, and each way Windows takes to
    /// spell a share is that share. Any other device is what it is called, though a share can be reached through it. A
    /// drive, and what is from where it is said, are none of them.
    /// </summary>
    [Theory]
    [InlineData(@"\\machine.invalid\share\a", @"\\machine.invalid\share")]
    [InlineData("//machine.invalid/share/a", @"\\machine.invalid\share")]
    [InlineData(@"/\machine.invalid/share\a", @"\\machine.invalid\share")]
    [InlineData(@"\\?\UNC\machine.invalid\share\a", @"\\machine.invalid\share")]
    [InlineData(@"\\.\UNC\machine.invalid\share\a", @"\\machine.invalid\share")]
    [InlineData(@"\??\UNC\machine.invalid\share\a", @"\\machine.invalid\share")]
    [InlineData("//?/UNC/machine.invalid/share/a", @"\\machine.invalid\share")]
    [InlineData("/??/UNC/machine.invalid/share/a", @"\\machine.invalid\share")]
    [InlineData(@"\\?\unc\machine.invalid\share\a", @"\\?\unc\")]
    [InlineData(@"\\?\Mup\machine.invalid\share\a", @"\\?\Mup\")]
    [InlineData(@"\??\Mup\machine.invalid\share\a", @"\??\Mup\")]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\machine.invalid\share\a", @"\\?\GLOBALROOT\")]
    [InlineData(@"\\?\C:\a", @"\\?\C:\")]
    [InlineData(@"\\.\PhysicalDrive0", @"\\.\PhysicalDrive0")]
    [InlineData(@"C:\a", null)]
    [InlineData("C:a", null)]
    [InlineData(@"\a", null)]
    [InlineData("/a/b", null)]
    [InlineData(@"a\b", null)]
    [InlineData("", null)]
    public void AnotherMachine_OrADevice_IsToldByHowItIsSpelt(string path, string? machine)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells another machine in a path.");

        Assert.Equal(machine, SpeltPath.Machine(path));
    }

    /// <summary>
    /// A path that holds what a short name does is made whole by what it says alone as any other is: from the directory it
    /// is from, or this process's, whatever characters are in it.
    /// </summary>
    [Fact]
    public void APath_IsMadeWholeByWhatItSays()
    {
        using var temp = new TempDirectory();

        Assert.Equal(temp.Combine("b~1", "c"), SpeltPath.ByName("a~1/../b~1/./c", temp.Path));
        Assert.Equal(temp.Combine("c"), SpeltPath.ByName("a/../c", temp.Path));
        Assert.Equal(temp.Combine("\u0100~1", "\u0101"), SpeltPath.ByName("\u0100~1/\u0101", temp.Path));
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "a~1"), SpeltPath.ByName("a~1"));
        Assert.Throws<ArgumentException>(() => SpeltPath.ByName("a~1\0", temp.Path));
    }

    /// <summary>
    /// A short name is left as it is where a path is made whole by what it says alone, as one is while isolated work is acted
    /// for: to be told its long name, Windows goes through each link on the way to it.
    /// </summary>
    [Fact]
    public void AShortName_IsLeftAsItIs_WhileIsolated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives what is there a short name.");

        using var temp = new TempDirectory();
        var programs = Path.GetPathRoot(Environment.SystemDirectory) + "PROGRA~1";

        Assert.SkipWhen(Path.GetFullPath(programs) == programs, "Windows gave its directory of programs no short name here.");
        Assert.Equal((programs, programs + @"\a"), (SpeltPath.ByName(programs), SpeltPath.ByName("a", programs)));
        Assert.NotEqual(programs, SpeltPath.Whole(programs, temp.Path));

        using var held = TestIsolation.Hiding();

        Assert.Equal(programs, SpeltPath.Whole(programs, temp.Path));
    }

    /// <summary>
    /// A path is in a directory, and is said from it, by what each says alone, in the letter case that paths are compared
    /// in there: the directory itself is, and one whose name only begins with its name is not.
    /// </summary>
    [Fact]
    public void APathIsInADirectory_AndSaidFromIt_ByWhatEachSays()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var root = Path.GetPathRoot(tree)!;

        foreach (var (path, held, from) in new (string, bool, string[])[]
        {
            (tree, true, ["."]),
            (Path.Combine(tree, "a", "b~1"), true, ["a", "b~1"]),
            (tree + "s", false, ["..", "trees"]),
            (temp.Path, false, [".."]),
            (temp.Combine("other", "a"), false, ["..", "other", "a"]),
        })
        {
            Assert.Equal(held, SpeltPath.Holds(tree, path, StringComparison.Ordinal));
            Assert.Equal(Path.Combine(from), SpeltPath.Relative(tree, path, StringComparison.Ordinal));
        }

        Assert.Equal((false, true), (SpeltPath.Holds(tree, temp.Combine("TREE", "a"), StringComparison.Ordinal), SpeltPath.Holds(tree, temp.Combine("TREE", "a"), StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(Path.Combine("..", "TREE", "a"), SpeltPath.Relative(tree, temp.Combine("TREE", "a"), StringComparison.Ordinal));
        Assert.Equal("a", SpeltPath.Relative(tree, temp.Combine("TREE", "a"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal((true, true, false), (SpeltPath.Holds(root, root, StringComparison.Ordinal), SpeltPath.Holds(root, tree, StringComparison.Ordinal), SpeltPath.Holds(tree, root, StringComparison.Ordinal)));
        Assert.Equal((".", tree[root.Length..]), (SpeltPath.Relative(root, root, StringComparison.Ordinal), SpeltPath.Relative(root, tree, StringComparison.Ordinal)));

        if (OperatingSystem.IsWindows())
        {
            foreach (var elsewhere in new[] { @"\\machine.invalid\share\a~1", @"Q:\a", @"\\?\C:\a" })
            {
                Assert.False(SpeltPath.Holds(@"C:\tree", elsewhere, StringComparison.OrdinalIgnoreCase));
                Assert.Equal(elsewhere, SpeltPath.Relative(@"C:\tree", elsewhere, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    /// <summary>
    /// While isolated work is acted for, one on another machine, or a device, names nothing, unless it is said on that
    /// machine: by how it is spelt, with either separator.
    /// </summary>
    [Theory]
    [InlineData(@"\\machine.invalid\share\a", @"C:\tree", true)]
    [InlineData("//machine.invalid/share/a", @"C:\tree", true)]
    [InlineData(@"\\?\C:\a", @"C:\tree", true)]
    [InlineData(@"\\?\UNC\machine.invalid\share\a", @"C:\tree", true)]
    [InlineData(@"\\.\UNC\machine.invalid\share\a", @"C:\tree", true)]
    [InlineData(@"\??\UNC\machine.invalid\share\a", @"C:\tree", true)]
    [InlineData("/??/UNC/machine.invalid/share/a", @"C:\tree", true)]
    [InlineData(@"\\?\Mup\machine.invalid\share\a", @"C:\tree", true)]
    [InlineData(@"\\?\Mup\machine.invalid\share\a", @"\\machine.invalid\share\tree", true)]
    [InlineData(@"\\machine.invalid\other\a", @"\\machine.invalid\share\tree", true)]
    [InlineData("//MACHINE.invalid/share/a", @"\\machine.invalid\share\tree", false)]
    [InlineData(@"\\?\UNC\machine.invalid\SHARE\a", @"\\machine.invalid\share\tree", false)]
    [InlineData(@"\??\UNC\machine.invalid\share\a", @"\\?\UNC\machine.invalid\share\tree", false)]
    [InlineData(@"\\?\unc\machine.invalid\share\a", @"\\machine.invalid\share\tree", true)]
    [InlineData("a", @"\\machine.invalid\share\tree", false)]
    [InlineData(@"C:\a", @"\\machine.invalid\share\tree", false)]
    public void WhileIsolated_OneOnAnotherMachine_NamesNothing(string path, string directory, bool nothing)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells another machine in a path.");

        Assert.NotNull(SpeltPath.Whole(path, directory));

        using var held = TestIsolation.Hiding();

        Assert.Equal(nothing, SpeltPath.Whole(path, directory) is null);
    }
}
