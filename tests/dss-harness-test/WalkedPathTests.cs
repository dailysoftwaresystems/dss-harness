using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// A path a walk makes a name at a time (<see cref="WalkedPath"/>): spelt as <see cref="Path.Join(string, string)"/> puts a
/// name after a path, read back up a name at a time and never past its root, and spelt and read in steps linear in it
/// however deep.
/// </summary>
public sealed class WalkedPathTests
{
    /// <summary>The root of this system a test's paths begin at.</summary>
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\" : "/";

    /// <summary>
    /// A path made a name at a time is spelt as <see cref="Path.Join(string, string)"/> puts each name after the path above
    /// it - no separator put after a root or a path that ends in one - and is as long as it is spelt: from a root, from one
    /// whose text was made on the way, from a path begun whole, and from one with no root.
    /// </summary>
    [Fact]
    public void APathMadeANameAtATime_IsSpeltAsPathJoinPutsIt()
    {
        var top = WalkedPath.Whole(Root);
        var a = top.Then("a");

        Assert.Equal(Path.Join(Root, "a"), a.Text);

        var c = a.Then("b").Then("c");
        var spelt = new[]
        {
            (c, Path.Join(Root, "a", "b", "c")),
            (WalkedPath.Whole(Path.Join(Root, "x")).Then("y"), Path.Join(Root, "x", "y")),
            (WalkedPath.Whole(Path.Join(Root, "x") + Path.DirectorySeparatorChar).Then("y"), Path.Join(Root, "x", "y")),
            (WalkedPath.Whole("x").Then("y"), Path.Join("x", "y")),
        };

        foreach (var (path, text) in spelt)
        {
            Assert.Equal((text, text.Length), (path.Text, path.Length));
        }

        Assert.Equal(("c", 3, top), (c.Name, c.Depth, c.Top));
        Assert.Same(a, a.Then("b").Parent);
    }

    /// <summary>
    /// The path above one begun whole is read back from its end a name at a time, by the one reading of the place above a
    /// path (<see cref="PlatformPaths.AboveEnd"/>, which <see cref="PlatformPaths.DirectoryAbove"/> reads too), and kept as it
    /// is spelt - the separators before the last name gone with it, as <see cref="Path.GetDirectoryName(string)"/> takes them
    /// - and never past its root: none above a root, nor above a root with separators alone after it, nor above a path of
    /// one name with no root.
    /// </summary>
    [Fact]
    public void ThePathAboveOneBegunWhole_IsReadBackANameAtATime_NeverPastItsRoot()
    {
        var separator = Path.DirectorySeparatorChar;
        var up = new List<string>();
        var whole = $"{Root}a{separator}{separator}b{separator}c";

        for (var at = WalkedPath.Whole(whole); at is not null; at = at.Parent)
        {
            up.Add(at.Text);
        }

        Assert.Equal([$"{Root}a{separator}{separator}b{separator}c", $"{Root}a{separator}{separator}b", $"{Root}a", Root], up);
        string?[] above = [.. new[] { whole, up[1], up[2] }.Select(PlatformPaths.DirectoryAbove)];

        Assert.Equal(new string?[] { up[1], up[2], up[3] }, above);
        Assert.Equal("x", WalkedPath.Whole($"x{separator}y").Parent?.Text);
        Assert.Null(WalkedPath.Whole("x").Parent);
        Assert.Null(WalkedPath.Whole($"{Root}{separator}{separator}").Parent);
        Assert.Null(PlatformPaths.DirectoryAbove($"{Root}{separator}{separator}"));
    }

    /// <summary>
    /// A path of n names is spelt, and read back up to its root, in steps linear in it (<see cref="LinearWork"/>): its text
    /// made once, where it is asked for, and each step up reading the one name it takes off and the separators before it.
    /// </summary>
    [Fact]
    public void APath_IsSpeltAndReadBackUp_InStepsLinearInIt()
    {
        LinearWork.Holds(size =>
        {
            var whole = Path.Join([Root, .. Enumerable.Repeat("d", size)]);

            return () =>
            {
                var made = WalkedPath.Whole(Root);

                for (var name = 0; name < size; name++)
                {
                    made = made.Then("d");
                }

                Assert.Equal(whole, made.Text);

                var places = 0;

                for (var at = WalkedPath.Whole(whole); at is not null; at = at.Parent)
                {
                    places++;
                }

                Assert.Equal(size + 1, places);
            };
        }, 30);
    }

    /// <summary>
    /// A path is one place as it was made, whoever made it: the same name below the very same path above is one key, made
    /// twice; so is one begun whole by the same text, and the path read back above one begun whole; another name, or the same
    /// name below another path above, is another place.
    /// </summary>
    [Fact]
    public void APathMadeTwiceOfOnePlace_IsOneKey()
    {
        var top = WalkedPath.Whole(Root + "a");
        var once = top.Then("b");
        var again = top.Then("b");
        var keys = new HashSet<WalkedPath> { once, again, WalkedPath.Whole(Root + "a"), WalkedPath.Whole(Path.Join(Root + "a", "c")).Parent!, top.Then("c") };

        Assert.NotSame(once, again);
        Assert.True(once == again);
        Assert.False(once != again);
        Assert.Equal(once.GetHashCode(), again.GetHashCode());
        Assert.Equal(3, keys.Count);
        Assert.False(once == top.Then("c"));
        Assert.False(once == WalkedPath.Whole(Root + "x").Then("b"));
        Assert.False(once == WalkedPath.Whole(once.Text));
    }
}
