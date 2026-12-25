using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>Where paths lead.</summary>
public sealed class RealPathsTests
{
    /// <summary>
    /// Each link on the way is followed, and the last one too where that is what is asked, as far as something is there:
    /// what is not stays as it is spelt. A link to nothing leads to where that would be, and one that leads round to itself
    /// is where it is.
    /// </summary>
    [Fact]
    public void EachLinkIsFollowed_AsFarAsSomethingIsThere()
    {
        using var temp = new TempDirectory();
        var real = new RealPaths(new HarnessFactory().FileSystem);
        var file = temp.WriteFile(Path.Combine("a", "b", "file.h"));

        TestLinks.DirectoryLink(temp.Combine("link"), temp.Combine("a"));
        TestLinks.DirectoryLink(temp.Combine("a", "on"), temp.Combine("a", "b"));

        Assert.Equal((file, file), (real.Of(temp.Combine("link", "b", "file.h")), real.PlaceOf(temp.Combine("link", "b", "file.h"))));
        Assert.Equal((file, file), (real.Of(temp.Combine("link", "on", "file.h")), real.PlaceOf(temp.Combine("link", "on", "file.h"))));
        Assert.Equal(temp.Combine("a", "none", "more.h"), real.Of(temp.Combine("link", "none", "more.h")));
        Assert.Equal((temp.Combine("a"), temp.Combine("link")), (real.Of(temp.Combine("link")), real.PlaceOf(temp.Combine("link"))));
        Assert.Equal(Path.Combine(file, "below"), real.Of(Path.Combine(file, "below")));

        var root = Path.GetPathRoot(temp.Path)!;

        Assert.Equal((root, root, string.Empty), (real.Of(root), real.PlaceOf(root), real.Of(string.Empty)));
    }

    /// <summary>
    /// A link whose walk meets a place it could not see past is raised, naming that place, and never read as spelt - two
    /// spellings of one file it could not match would hide a change from the build that asked - and it is raised again
    /// when asked again, where it is on the way and where it is asked itself, never kept as spelt in between.
    /// </summary>
    [Fact]
    public void ALinkUntoldPastAPlace_IsRaised_NeverReadAsSpelt_EvenAskedAgain()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("a", "file.h"));
        TestLinks.DirectoryLink(temp.Combine("link"), temp.Combine("a"));
        var untold = new UntoldPast(new HarnessFactory().FileSystem, temp.Combine("link"));
        var real = new RealPaths(untold);

        Assert.Equal(untold.Message(temp.Combine("link")), Assert.Throws<UntoldPathException>(() => real.Of(temp.Combine("link", "file.h"))).Message);
        Assert.Equal(untold.Message(temp.Combine("link")), Assert.Throws<UntoldPathException>(() => real.Of(temp.Combine("link", "file.h"))).Message);
        Assert.Equal(untold.Message(temp.Combine("link")), Assert.Throws<UntoldPathException>(() => real.PlaceOf(temp.Combine("link", "file.h"))).Message);
        Assert.Equal(untold.Message(temp.Combine("link")), Assert.Throws<UntoldPathException>(() => real.Of(temp.Combine("link"))).Message);
    }

    /// <summary>A link to a file leads to that, and is where it is; one that leads nowhere, or round to itself, says so far.</summary>
    [Fact]
    public void ALinkToAFile_LeadsToIt_AndIsWhereItIs()
    {
        using var temp = new TempDirectory();
        var real = new RealPaths(new HarnessFactory().FileSystem);
        var file = temp.WriteFile("file.h");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("link.h"), file));
        File.CreateSymbolicLink(temp.Combine("nowhere.h"), temp.Combine("gone.h"));
        File.CreateSymbolicLink(temp.Combine("round.h"), temp.Combine("round.h"));

        Assert.Equal((file, temp.Combine("link.h")), (real.Of(temp.Combine("link.h")), real.PlaceOf(temp.Combine("link.h"))));
        Assert.Equal(temp.Combine("gone.h"), real.Of(temp.Combine("nowhere.h")));
        Assert.Equal(temp.Combine("round.h"), real.Of(temp.Combine("round.h")));
    }

    /// <summary>
    /// A name that stands for a longer one is that one, of a directory and of a file, and is asked for only where it can be
    /// one and something is there: not a link, whose name is its own. It is the name alone that is longer, wherever the
    /// system says that it is. Where the system would not say, it stays as it is. What is at each place is asked once,
    /// whether something is there or not, and so is where a link leads.
    /// </summary>
    [Fact]
    public void AShortName_IsTheLongerOne_AndEachPlaceIsAskedOnce()
    {
        using var temp = new TempDirectory();
        var asked = new Asked(new HarnessFactory().FileSystem);
        var real = new RealPaths(asked);
        var file = temp.WriteFile(Path.Combine("MYSRC~1", "A~1.H"));

        temp.WriteFile(Path.Combine("MYSRC~1", "held~.h"));
        TestLinks.DirectoryLink(temp.Combine("LINK~1"), temp.Combine("MYSRC~1"));

        var source = temp.Combine("long MYSRC~1");

        Assert.Equal(source, real.Of(temp.Combine("MYSRC~1")));
        Assert.Equal((temp.Combine("LINK~1"), source), (real.PlaceOf(temp.Combine("LINK~1")), real.Of(temp.Combine("LINK~1"))));
        Assert.Equal((temp.Combine("gone~.h"), temp.Combine("gone~.h")), (real.PlaceOf(temp.Combine("gone~.h")), real.Of(temp.Combine("gone~.h"))));

        real = new RealPaths(asked);
        asked.Kinds.Clear();
        asked.Followed.Clear();

        var held = temp.WriteFile("held~.h");

        for (var times = 0; times < 2; times++)
        {
            Assert.Equal((temp.Combine("long A~2.H"), temp.Combine("long A~2.H")), (real.PlaceOf(temp.WriteFile("A~2.H")), real.Of(temp.Combine("A~2.H"))));
            Assert.Equal((held, held), (real.PlaceOf(held), real.Of(held)));
            Assert.Equal(temp.Combine("none", "file.h"), real.Of(temp.Combine("none", "file.h")));
            Assert.Equal(source, real.Of(temp.Combine("LINK~1")));
        }

        Assert.Equal(asked.Kinds.Distinct(), asked.Kinds);
        Assert.Equal([temp.Combine("LINK~1")], asked.Followed);
        Assert.DoesNotContain(asked.Named, path => !Path.GetFileName(path).Contains('~', StringComparison.Ordinal));
        Assert.True(File.Exists(file));
    }

    /// <summary>What cannot be looked at is as what is not there, and a link that cannot be followed is where it is, whatever says so.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatCannotBeLookedAt_OrFollowed_IsWhereItIs(bool denied)
    {
        using var temp = new TempDirectory();
        var real = new RealPaths(new Refusing(new HarnessFactory().FileSystem, denied));

        Directory.CreateDirectory(temp.Combine("held"));

        foreach (var name in new[] { "unseen", "unfollowed" })
        {
            TestLinks.DirectoryLink(temp.Combine(name), temp.Combine("held"));

            Assert.Equal(temp.Combine(name, "x.h"), real.Of(temp.Combine(name, "x.h")));
            Assert.Equal(temp.Combine(name), real.Of(temp.Combine(name)));
        }
    }

    /// <summary>One that refuses to say what <c>unseen</c> is, and where <c>unfollowed</c> leads.</summary>
    private sealed class Refusing(IFileSystem inner, bool denied) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => Path.GetFileName(path) == "unseen" ? throw Refusal() : base.KindOf(path);

        public override string ResolveLinks(string path) => Path.GetFileName(path) == "unfollowed" ? throw Refusal() : base.ResolveLinks(path);

        private Exception Refusal() => denied ? new UnauthorizedAccessException("it is refused") : new IOException("it fails");
    }

    /// <summary>Links that lead to each other end, at the first that is asked of, and so does what is named below them.</summary>
    [Fact]
    public void LinksThatLeadToEachOther_End()
    {
        using var temp = new TempDirectory();
        var (one, other) = (temp.Combine("one"), temp.Combine("other"));
        var real = new RealPaths(new Round(new HarnessFactory().FileSystem, one, other));

        Assert.Equal((one, one), (real.Of(one), real.Of(other)));
        Assert.Equal((one, other), (real.PlaceOf(one), real.PlaceOf(other)));
        Assert.Equal(Path.Combine(one, "x.h"), real.Of(Path.Combine(other, "x.h")));
    }

    /// <summary>One where <paramref name="one"/> and <paramref name="other"/> are links, each to the other.</summary>
    private sealed class Round(IFileSystem inner, string one, string other) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => path == one || path == other ? PathKind.Link : base.KindOf(path);

        public override string ResolveLinks(string path) => path == one ? other : path == other ? one : base.ResolveLinks(path);
    }

    /// <summary>One that names what ends as a short name does by a longer one, in another place, and keeps what is asked of it.</summary>
    private sealed class Asked(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Kinds { get; } = [];

        public List<string> Followed { get; } = [];

        public List<string> Named { get; } = [];

        public override PathKind KindOf(string path)
        {
            Kinds.Add(path);

            return base.KindOf(path);
        }

        public override string ResolveLinks(string path)
        {
            Followed.Add(path);

            return base.ResolveLinks(path);
        }

        public override string FinalPathAt(string path)
        {
            Named.Add(path);

            return Path.GetFileName(path) == "held~.h"
                ? throw new IOException("it is held by another process")
                : Path.Combine(Path.GetDirectoryName(path)!, "by another way", "long " + Path.GetFileName(path));
        }
    }
}
