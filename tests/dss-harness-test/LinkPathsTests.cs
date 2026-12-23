using System.Runtime.Versioning;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The one walk of links a path's resolution takes: every link followed, each once, ended only by a cycle; and what a link
/// is of itself.
/// </summary>
public sealed class LinkPathsTests
{
    /// <summary>How many links the long chain is made of: more than Linux's forty, which once bounded the walk.</summary>
    private const int Chain = 60;

    /// <summary>The first size a walk's work is measured at (<see cref="Linear"/>).</summary>
    private const int Size = 8;

    /// <summary>
    /// A chain of sixty links - each leading to the next, the last to a directory - is followed to its end, and a file
    /// below its first link resolves to the file in that directory. Links that lead back to one still being followed - a
    /// loop of three - end the walk where the loop closes, saying the path asked about and the link it came back to.
    /// </summary>
    [Fact]
    public void ASixtyLinkChain_Resolves_ALoopEndsAtTheRevisit()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        temp.WriteFile(Path.Combine("target", "f.txt"), "f");

        for (var index = Chain - 1; index >= 0; index--)
        {
            TestLinks.DirectoryLink(temp.Combine($"link{index}"), index == Chain - 1 ? temp.Combine("target") : temp.Combine($"link{index + 1}"));
        }

        Assert.Equal(Path.Combine(real, "target", "f.txt"), LinkPaths.Resolve(temp.Combine("link0", "f.txt")));

        // The loop's first link is made a directory until the last can lead to it, then a link to the second.
        Directory.CreateDirectory(temp.Combine("loop0"));
        TestLinks.DirectoryLink(temp.Combine("loop2"), temp.Combine("loop0"));
        TestLinks.DirectoryLink(temp.Combine("loop1"), temp.Combine("loop2"));
        Directory.Delete(temp.Combine("loop0"));
        TestLinks.DirectoryLink(temp.Combine("loop0"), temp.Combine("loop1"));

        var asked = temp.Combine("loop0", "f.txt");

        Assert.Equal(
            $"The links along '{asked}' lead back to '{Path.Combine(real, "loop0")}', which is still being followed: they form a cycle.",
            Assert.Throws<LinkCycleException>(() => LinkPaths.Resolve(asked)).Message);
    }

    /// <summary>
    /// A <c>..</c> in what a link says leads where the system goes: on Linux and macOS up from where the names before it
    /// led, through a link among them, and on Windows back past the name before it. The path that is asked about is made
    /// whole first, wherever its links lead.
    /// </summary>
    [Fact]
    public void AParentInWhatALinkSays_IsWhereTheSystemGoes()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        string[] note = OperatingSystem.IsWindows() ? ["note.txt"] : ["real", "note.txt"];

        temp.WriteFile("note.txt", "note.txt");
        temp.WriteFile(Path.Combine("real", "note.txt"), "real/note.txt");
        Directory.CreateDirectory(temp.Combine("real", "deep"));
        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(temp.Combine("way"), Path.Combine("real", "deep"));
            File.CreateSymbolicLink(temp.Combine("up"), Path.Combine("way", "..", "note.txt"));
            Directory.CreateSymbolicLink(temp.Combine("above"), Path.Combine("way", "..", "deep", ".."));
        });

        Assert.Equal(string.Join('/', note), File.ReadAllText(temp.Combine("up")));
        Assert.Equal(Path.Combine([real, .. note]), LinkPaths.Resolve(temp.Combine("up")));
        Assert.Equal(string.Join('/', note), File.ReadAllText(temp.Combine("above", "note.txt")));
        Assert.Equal(Path.Combine([real, .. note]), LinkPaths.Resolve(temp.Combine("above", "note.txt")));
        Assert.Equal(Path.Combine(real, "note.txt"), LinkPaths.Resolve(Path.Combine(temp.Combine("way"), "..", "note.txt")));
    }

    /// <summary>
    /// A path handed the system as it stands is opened where the system opens it: on Linux and macOS a name at a time, a
    /// <c>..</c> after a link taken from where the link leads, read from the directory it is given where it is not whole
    /// and from its root where it is; on Windows made whole by its text first, the <c>..</c> taking the link off with it.
    /// Each directory a name of it is looked up in on the way is told, in order.
    /// </summary>
    [Fact]
    public void APathHandedTheSystemAsItStands_IsOpenedWhereTheSystemOpensIt()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var from = Path.Combine(real, "w", "v", "u");
        var deep = Path.Combine(from, "d1", "d2", "d3");
        var spelt = string.Join('/', "l", "..", "..", "..", "x");
        var opened = OperatingSystem.IsWindows() ? Path.Combine(real, "w", "x") : Path.Combine(from, "x");

        Directory.CreateDirectory(deep);
        TestLinks.DirectoryLink(Path.Combine(from, "l"), deep);

        Assert.Equal(opened, LinkPaths.Opened(spelt, from).Path);
        Assert.Equal(opened, LinkPaths.Opened(from + "/" + spelt, real).Path);
        Assert.Equal(Path.Combine(deep, "x"), LinkPaths.Opened("l/x", from).Path);

        // Each directory a name is looked up in on the way, in order, each time one is - from the root, the link's own names
        // among them, a '..' looking nothing up.
        Assert.Equal(
            OperatingSystem.IsWindows() ? LookedUpIn(opened) : [.. LookedUpIn(Path.Combine(from, "l")), .. LookedUpIn(deep), from],
            LinkPaths.Opened(spelt, from).LookedIn.Select(directory => directory.Text));
    }

    /// <summary>The directories each name of <paramref name="path"/>, whole and with no link on the way, is looked up in, from its root.</summary>
    internal static List<string> LookedUpIn(string path)
    {
        var at = Path.GetPathRoot(path)!;
        var looked = new List<string>();

        foreach (var name in path[at.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            looked.Add(at);
            at = Path.Join(at, name);
        }

        return looked;
    }

    /// <summary>
    /// Where a link says <c>..</c> after what is no directory, Linux and macOS reach nothing, and it resolves to nothing
    /// that is there, though the same name without those two is. Above the root is the root.
    /// </summary>
    [Fact]
    public void AParentOfWhatIsNoDirectory_IsNowhere_AndThatOfTheRootIsTheRoot()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a '..' off what a link says as it reads it.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);

        temp.WriteFile("note.txt", "note");
        File.CreateSymbolicLink(temp.Combine("file"), "note.txt/../note.txt");
        File.CreateSymbolicLink(temp.Combine("missing"), "absent/../note.txt");
        File.CreateSymbolicLink(temp.Combine("top"), "/../.." + real + "//./note.txt");

        foreach (var (link, resolved) in new[] { ("file", "note.txt/note.txt"), ("missing", "absent/note.txt") })
        {
            Assert.ThrowsAny<IOException>(() => File.ReadAllText(temp.Combine(link)));
            Assert.Equal(real + "/" + resolved, LinkPaths.Resolve(temp.Combine(link)));
        }

        Assert.Equal("note", File.ReadAllText(temp.Combine("top")));
        Assert.Equal(real + "/note.txt", LinkPaths.Resolve(temp.Combine("top")));
    }

    /// <summary>
    /// A link to a volume that is mounted on a directory resolves to what the system names that, as its number is no path;
    /// and where one leads that says what no path does, as a stream of a file, which Windows still follows, is untold, saying
    /// which link does.
    /// </summary>
    [Fact]
    public void AMountedVolume_IsWhatWindowsNamesIt_AndNoPlaceIsNotFollowed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume by a link, and only its links lead to a stream.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);

        temp.WriteFile(Path.Combine("held", "note.txt"), "note");
        TestLinks.Junction(temp.Combine("way"), TestLinks.OnItsVolume(temp.Combine("held")));

        try
        {
            Assert.Equal(Path.Combine(real, "held", "note.txt"), LinkPaths.Resolve(temp.Combine("way", "note.txt")));
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(temp.Combine("way"));
        }

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("odd"), "note.txt:stream"));
        Assert.Equal(
            $"Where '{temp.Combine("odd", "x")}' leads cannot be told past '{Path.Combine(real, "odd")}', which is a link that leads to no place that can be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Resolve(temp.Combine("odd", "x"))).Message);
    }

    /// <summary>
    /// A volume mounted on a directory whose name ends in a space - which only a path that keeps the name as it is reaches -
    /// resolves to what the system names that volume, opened by the name its link was read by: asked for by a path that
    /// ends at it, Windows takes the space off and opens the entry without it, another link, here one to another directory.
    /// Linux and macOS take no name for another (<see cref="AParentInWhatALinkSays_IsWhereTheSystemGoes"/>).
    /// </summary>
    [Fact]
    public void AMountedVolume_IsOpenedByTheNameItsLinkWasReadBy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume by a link, and takes a space off the end of a name.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var spaced = @"\\?\" + temp.Combine("way ");

        temp.WriteFile(Path.Combine("held", "note.txt"), "note");
        Directory.CreateDirectory(temp.Combine("other"));
        TestLinks.Junction(temp.Combine("made"), TestLinks.OnItsVolume(temp.Combine("held")));

        try
        {
            // Renamed under Windows' own \\?\, which keeps the name's last space: the runtime's own move reads that form as a root apart and refuses.
            TestLinks.Renamed(temp.Combine("made"), spaced);
            TestLinks.Junction(temp.Combine("way"), temp.Combine("other"));
            Assert.Equal(Path.Combine(real, "held", "note.txt"), LinkPaths.Resolve(temp.Combine("way ", "note.txt")));
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes, by whichever of its two names it bears.
            Directory.Delete(Directory.Exists(spaced) ? spaced : temp.Combine("made"));
        }
    }

    /// <summary>
    /// What is further down than the system looks up at once is walked a name at a time, each name opened in the directory
    /// held before it, as any path is: a link there is followed as the system follows it, however long its whole path - by
    /// the whole path and through links on the way alike.
    /// Asked of by path, what a link says is the system's own word on whether it would look the path up, never the path's
    /// length: macOS counts what a link on the way says with the rest of the path against its bound, as BSD's lookup does,
    /// and Linux counts no such sum.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatIsTooFarDownToLookUpAtOnce_IsWalkedANameAtATime_ItsLinkFollowed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only Linux and macOS bound the path they look up at once.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var note = temp.WriteFile("note.txt", "note");
        using var deep = new DeepLink(temp, note);

        Assert.Equal("note", File.ReadAllText(deep.Link));
        Assert.Equal(Path.Combine(real, "note.txt"), LinkPaths.Resolve(temp.Combine("near")));
        Assert.Equal(Path.Combine(real, "note.txt"), LinkPaths.Resolve(deep.Link));
        Assert.Equal(Path.Combine(real, "note.txt"), LinkPaths.Resolve(deep.ThroughWhole));
        Assert.Equal(Path.Combine(real, "note.txt"), LinkPaths.Resolve(deep.Whole));
        Assert.Equal(note, LinkPaths.TargetOf(deep.Link)?.Path);
        Assert.Throws<PathTooLongException>(() => LinkPaths.TargetOf(deep.Whole));
        Assert.Null(LinkPaths.TargetOf(note));

        if (OperatingSystem.IsMacOS())
        {
            Assert.Throws<PathTooLongException>(() => LinkPaths.TargetOf(deep.ThroughWhole));
        }
        else
        {
            Assert.Equal(note, LinkPaths.TargetOf(deep.ThroughWhole)?.Path);
        }
    }

    /// <summary>
    /// What a link says is none only where the system says none is there: nothing is, what is there is no link, or a name on
    /// the way is no directory. A name longer than the system takes - than any name a directory on Linux holds, and than any
    /// path macOS looks up - and a way this process may not look along are raised, never taken for no link.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatTheSystemWillNotLookUp_IsNeverTakenForNoLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows tells what a link says by its own reader, whatever the path's length.");

        using var temp = new TempDirectory();
        var note = temp.WriteFile("note.txt", "note");
        var named = temp.Combine(new string('n', 1024));
        var above = temp.Combine("unsearchable");
        var inside = temp.WriteFile(Path.Combine("unsearchable", "in"), "in");

        Assert.Null(LinkPaths.TargetOf(temp.Combine("nothing")));
        Assert.Null(LinkPaths.TargetOf(note));
        Assert.Null(LinkPaths.TargetOf(Path.Combine(note, "below")));
        Assert.Equal(
            $"The system would not look up '{named}' at once: it, a name in it, or what a link on its way says with the rest of it is longer than the system takes, so whether a link is there cannot be told.",
            Assert.Throws<PathTooLongException>(() => LinkPaths.TargetOf(named)).Message);

        File.SetUnixFileMode(above, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(File.Exists(inside), "This user reads past a directory's permissions.");
            Assert.Equal(
                $"This process may not look up '{inside}', so whether a link is there cannot be told.",
                Assert.Throws<UnauthorizedAccessException>(() => LinkPaths.TargetOf(inside)).Message);
        }
        finally
        {
            File.SetUnixFileMode(above, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Below a directory the walk may not pass into, a name may be a link that leads anywhere - here one the system follows
    /// to a file - so where the path leads is untold, raised naming that directory, never the rest read as spelt: by the
    /// whole path, by one read from a directory, and by its <c>..</c>, a name asked of the directory too, where Linux and
    /// macOS take it from where the names before it lead. The directory itself is where it is, nothing in it asked. Red
    /// where the rest is read as spelt.
    /// </summary>
    [Fact]
    public void ADirectoryTheWalkMayNotPassInto_LeavesWhereANameInItLeadsUntold()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var locked = Path.Combine(real, "locked");
        var native = new Refusing { Unpassed = "locked" };
        var asked = temp.Combine("locked", "way", "note.txt");
        var relative = Path.Combine("locked", "way", "note.txt");

        temp.WriteFile(Path.Combine("target", "note.txt"), "note");
        Directory.CreateDirectory(temp.Combine("locked"));
        TestLinks.DirectoryLink(temp.Combine("locked", "way"), temp.Combine("target"));

        Assert.Equal("note", File.ReadAllText(asked));
        Assert.Equal(
            $"Where '{asked}' leads cannot be told past '{locked}', which is a directory this process may not pass through, so a link past it cannot be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(native, asked, followed: null)).Message);
        Assert.Equal(
            $"Where '{relative}' leads cannot be told past '{locked}', which is a directory this process may not pass through, so a link past it cannot be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Opened(native, relative, temp.Path)).Message);
        Assert.Equal(locked, LinkPaths.Walked(native, temp.Combine("locked"), followed: null));

        var above = Path.Combine("locked", "..", "target");

        if (OperatingSystem.IsWindows())
        {
            // Windows takes the '..' off with the name before it, asking nothing of the directory.
            Assert.Equal(Path.Combine(real, "target"), LinkPaths.Opened(native, above, temp.Path).Path);
        }
        else
        {
            Assert.Equal(
                $"Where '{above}' leads cannot be told past '{locked}', which is a directory this process may not pass through, so a link past it cannot be followed.",
                Assert.Throws<UntoldPathException>(() => LinkPaths.Opened(native, above, temp.Path)).Message);
        }
    }

    /// <summary>
    /// The directory a held one stands in - asked of its handle, where Linux and macOS take a <c>..</c> from where the names
    /// before it lead - that may not be held leaves where the <c>..</c> leads untold, raised naming the directory it was
    /// asked of, never the rest read as spelt from a parent not held. Red where it is.
    /// </summary>
    [Fact]
    public void ADotDotThatMayNotBeHeld_LeavesWhereItLeadsUntold()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a '..' off with the name before it, asking nothing.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var above = Path.Combine("dir", "..", "x");

        Directory.CreateDirectory(temp.Combine("dir"));

        Assert.Equal(
            $"Where '{above}' leads cannot be told past '{Path.Combine(real, "dir")}', which is a directory this process may not pass through, so a link past it cannot be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Opened(new Refusing { Unpassed = ".." }, above, temp.Path)).Message);
    }

    /// <summary>
    /// A link the walk may not read may lead anywhere: where it, and a path through it, leads is untold, raised naming the
    /// link - never taken for no link, the rest as spelt. Red where it is.
    /// </summary>
    [Fact]
    public void ALinkTheWalkMayNotRead_IsUntold_NeverNoLink()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var native = new Refusing { Unread = "way" };

        temp.WriteFile(Path.Combine("target", "note.txt"), "note");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("target"));

        foreach (var asked in new[] { temp.Combine("way"), temp.Combine("way", "note.txt") })
        {
            Assert.Equal(
                $"Where '{asked}' leads cannot be told past '{Path.Combine(real, "way")}', which is a link whose target this process may not read.",
                Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(native, asked, followed: null)).Message);
        }
    }

    /// <summary>
    /// Where a path read from a directory leads as the system opens it (<see cref="LinkPaths.Opened(string, string)"/>): a relative path from
    /// where the directory leads; on Linux and macOS each <c>..</c> of its own from where the names before it lead, through a
    /// link among them, and after what is no directory or nothing, the directory that is in, as its text says; on Windows by
    /// its text. By paths, and by handles where an isolation is held.
    /// </summary>
    [Fact]
    public void APathsOwnParent_IsWhereTheNamesBeforeItLead()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var files = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("real", "deep", "note.txt"), "note");
        temp.WriteFile("file", "file");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("real", "deep"));

        Found(path => LinkPaths.Opened(path, temp.Path).Path);
        Found(path => files.Opened(path, temp.Path).Path);

        using (TestIsolation.Hiding(Path.Combine(real, "secrets")))
        {
            Found(path => files.Opened(path, temp.Path).Path);
        }

        void Found(Func<string, string> found)
        {
            Assert.Equal(OperatingSystem.IsWindows() ? Path.Combine(real, "x") : Path.Combine(real, "real", "x"), found(Path.Combine("way", "..", "x")));
            Assert.Equal(Path.Combine(real, "x"), found(Path.Combine("missing", "..", "x")));
            Assert.Equal(Path.Combine(real, "x"), found(Path.Combine("file", "..", "x")));
            Assert.Equal(Path.Combine(real, "real", "deep", "note.txt"), found(temp.Combine("way", "note.txt")));
        }
    }

    /// <summary>
    /// A path is walked a name at a time, each asked of the directory the names before it reached - never by the path to it
    /// spelt again - so its steps, a step for each character of each text it makes among them, grow as its names do, however
    /// deep its <c>..</c> climb: names that go down and back up again and again, and a long way down followed by as many
    /// <c>..</c>. Red where a <c>..</c> is asked by the path to it spelt from the root.
    /// </summary>
    [Fact]
    public void AWalk_GrowsAsItsNamesDo_HoweverDeepItsParentsClimb()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);

        // A way down of three times the size, a directory b at each name of it.
        var down = real;

        for (var depth = 0; depth < 3 * Size; depth++)
        {
            down = Directory.CreateDirectory(Path.Combine(down, "a")).FullName;
            Directory.CreateDirectory(Path.Combine(down, "b"));
        }

        Linear(
            "a path that goes down and back up again and again",
            count => string.Concat(Enumerable.Repeat("a/b/../", count)) + "x",
            count => Path.Combine([real, .. Enumerable.Repeat("a", count), "x"]),
            path => LinkPaths.Opened(path, real).Path);
        Linear(
            "a long way down followed by as many '..'",
            count => string.Concat(Enumerable.Repeat("a/", count)) + string.Concat(Enumerable.Repeat("../", count)) + "x",
            count => Path.Combine(real, "x"),
            path => LinkPaths.Opened(path, real).Path);
    }

    /// <summary>
    /// A link at each name of a long way down, each saying the directory it is in, is followed where it is, never by the path
    /// to it spelt again; and so is one at each name saying the directory above and the name back down, its <c>..</c> taken
    /// where the walk stands - on Windows off the link's directory by its names, back to the very place the walk reached
    /// there: the walk's steps, a step for each character of each text it makes among them, grow as the path's names do. Red
    /// where a link is followed by the path to where it is spelt from the root, or a <c>..</c> it says is walked to from the
    /// root again.
    /// </summary>
    [Fact]
    public void AWalk_GrowsAsItsNamesDo_HoweverManyLinksItFollows()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);

        var down = real;

        for (var depth = 0; depth < 3 * Size; depth++)
        {
            down = Directory.CreateDirectory(Path.Combine(down, "a")).FullName;

            var link = Path.Combine(down, "l");
            var back = Path.Combine(down, "b");

            TestLinks.OrSkip(() =>
            {
                Directory.CreateSymbolicLink(link, ".");
                Directory.CreateSymbolicLink(back, Path.Combine("..", "a"));
            });
        }

        Linear(
            "a link at each name of a long way down",
            count => Path.Combine([real, .. Enumerable.Repeat(Path.Combine("a", "l"), count), "x"]),
            count => Path.Combine([real, .. Enumerable.Repeat("a", count), "x"]),
            LinkPaths.Resolve);
        Linear(
            "a link at each name of a long way down that climbs back to it",
            count => Path.Combine([real, .. Enumerable.Repeat(Path.Combine("a", "b"), count), "x"]),
            count => Path.Combine([real, .. Enumerable.Repeat("a", count), "x"]),
            LinkPaths.Resolve);
    }

    /// <summary>
    /// A link that says a path from the root of no drive, as Windows can keep one, leads there on the drive the link itself
    /// is on, whichever this process runs on.
    /// </summary>
    [Fact]
    public void ALinkFromTheRootOfNoDrive_LeadsThereOnItsOwnDrive()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a path rooted at no drive.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var target = temp.WriteFile(Path.Combine("held", "f.txt"), "f");

        Directory.CreateDirectory(temp.Combine("links"));
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("links", "way"), Path.GetDirectoryName(target)![2..]));

        Assert.Equal(Path.Combine(real, "held", "f.txt"), LinkPaths.Resolve(temp.Combine("links", "way", "f.txt")));
    }

    /// <summary>
    /// The one walk tells whoever asks each link it follows, as it ends following it, and where that leads: a link the
    /// target of another leads through, and one on the way of what another says, before that other one - with nothing
    /// hidden, and where an isolation is held.
    /// </summary>
    [Fact]
    public void EachLinkTheWalkFollows_IsTold_BeforeOneThatLeadsThroughIt()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var files = new HarnessFactory().FileSystem;

        Directory.CreateDirectory(At("target", "sub"));
        TestLinks.DirectoryLink(At("mid"), At("target"));
        TestLinks.DirectoryLink(At("outer"), At("mid"));
        TestLinks.DirectoryLink(At("via"), At("mid", "sub"));

        Walked();

        using (TestIsolation.Hiding(At("secrets")))
        {
            Walked();
        }

        void Walked()
        {
            var told = new List<(string Link, string To)>();

            Assert.Equal(At("target", "sub"), files.ResolveLinks(At("outer", "sub"), (link, to) => told.Add((link, to))));
            Assert.Equal([(At("mid"), At("target")), (At("outer"), At("target"))], told);

            told.Clear();

            Assert.Equal(At("target", "sub"), files.ResolveLinks(At("via"), (link, to) => told.Add((link, to))));
            Assert.Equal([(At("mid"), At("target")), (At("via"), At("target", "sub"))], told);
        }

        string At(params string[] names) => Path.Combine([real, .. names]);
    }

    /// <summary>
    /// Whoever is told each link the walk by handles follows may throw partway: every directory the walk held is let go
    /// before what it threw rises, as where any step of the walk fails.
    /// </summary>
    [Fact]
    public void ATellingThatThrowsPartway_LeavesNoDirectoryOfTheWalkHeld()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var native = new Handing();
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), native));
        var asked = Path.Combine(real, "outer", "sub");

        Directory.CreateDirectory(Path.Combine(real, "target", "sub"));
        TestLinks.DirectoryLink(Path.Combine(real, "mid"), Path.Combine(real, "target"));
        TestLinks.DirectoryLink(Path.Combine(real, "outer"), Path.Combine(real, "mid"));

        using var held = TestIsolation.Hiding(Path.Combine(real, "secrets"));

        // Once told through to the end, so what the isolation reads of its places once is read before the walk asked about.
        Assert.Equal(Path.Combine(real, "target", "sub"), files.ResolveLinks(asked, (_, _) => { }));
        native.Handed.Clear();

        var thrown = Assert.Throws<InvalidOperationException>(() => files.ResolveLinks(asked, (_, _) => throw new InvalidOperationException("Told.")));

        Assert.Equal("Told.", thrown.Message);
        Assert.NotEmpty(native.Handed);
        Assert.All(native.Handed, handle => Assert.True(handle.IsClosed));
    }

    /// <summary>
    /// A path from a root its text cannot place - the object manager's own, or a pipe's - is raised by the one walk of links
    /// itself, naming it, nothing on it walked and no root held: where the system leads from it no walk here can tell, so
    /// it is never answered as it is spelt, whichever caller asks, and whatever it refused before.
    /// </summary>
    [Theory]
    [InlineData(@"\\?\GLOBALROOT\Device\Nothing.invalid\a")]
    [InlineData(@"\\.\pipe\nothing.invalid")]
    public void APathFromARootItsTextCannotPlace_IsRaised_NothingOnItWalked(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a device in a path.");

        var native = new Asked();
        var raised = $"Where '{path}' leads cannot be told past '{Path.GetFullPath(path)}', which is from a root its text cannot place, so nothing on it can be followed.";

        Assert.Equal(raised, Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(native, path, followed: null)).Message);
        Assert.Empty(native.Anchors);
        Assert.Equal(raised, Assert.Throws<UntoldPathException>(() => LinkPaths.Resolve(path)).Message);
        Assert.Equal(raised, Assert.Throws<UntoldPathException>(() => LinkPaths.Resolve(path, (_, _) => { })).Message);
        Assert.Equal(raised, Assert.Throws<UntoldPathException>(() => new HarnessFactory().FileSystem.ResolveLinks(path)).Message);
    }

    /// <summary>
    /// Whoever asks where a path leads is told by the names the walk reached each place by: no directory on the way, nor
    /// where a link leads, is asked of the system by the name it gives it, which nothing judges where nothing is hidden - a
    /// whole name a step, which would make the walk's asking grow as the square of the path. Every link is followed all
    /// the same.
    /// </summary>
    [Fact]
    public void AWalkWithNothingHidden_AsksTheSystemForNoNameOnTheWay()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var native = new Asked();

        Directory.CreateDirectory(Path.Combine(real, "target", "a", "b"));
        TestLinks.DirectoryLink(Path.Combine(real, "way"), Path.Combine(real, "target"));

        Assert.Equal(Path.Combine(real, "target", "a", "b", "f.txt"), LinkPaths.Walked(native, Path.Combine(real, "way", "a", "b", "f.txt"), followed: null));
        Assert.Equal(0, native.Named);
        Assert.NotEmpty(native.Anchors);
    }

    /// <summary>
    /// On Windows a name of what is there that Windows may take as a short one - the path's own, or one a link says from where
    /// it is - is walked as the name its directory keeps for it, asked of that entry alone, so where a path leads is never
    /// answered by a short name that a comparison by one spelling would read as another place; one kept by that very name is
    /// walked as it is; and one whose long name cannot be asked is untold, naming it, never kept as spelt. Red where the walk
    /// keeps a short name as spelt, and where it keeps one whose long name could not be asked.
    /// </summary>
    [Fact]
    public void AShortNameOnTheWay_IsWalkedAsTheNameItsDirectoryKeeps()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a place by a short name.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var spelt = Path.Combine(real, "LONGNA~1", "f.txt");
        var asked = new Asked();

        Directory.CreateDirectory(Path.Combine(real, "LONGNA~1"));
        Directory.CreateDirectory(Path.Combine(real, "a-long-name"));

        // Kept by that very name: walked as it is, its name asked once.
        Assert.Equal(spelt, LinkPaths.Walked(asked, spelt, followed: null));
        Assert.Equal(1, asked.Named);

        // Kept by a long name: walked as that one.
        Assert.Equal(Path.Combine(real, "a-long-name", "f.txt"), LinkPaths.Walked(new KeptAs("LONGNA~1", "a-long-name"), spelt, followed: null));

        // Its long name not to be asked: untold, naming it.
        Assert.Equal(
            $"Where '{spelt}' leads cannot be told past '{Path.Combine(real, "LONGNA~1")}', which is a name Windows may take as a short one, whose long name could not be asked, so what it stands for cannot be told.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new KeptAs("LONGNA~1", null), spelt, followed: null)).Message);

        // Said by a link from where it is: walked as the long one too.
        var way = Path.Combine(real, "way");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(way, "LONGNA~1"));

        Assert.Equal(Path.Combine(real, "a-long-name", "f.txt"), LinkPaths.Walked(new KeptAs("LONGNA~1", "a-long-name"), Path.Combine(way, "f.txt"), followed: null));
    }

    /// <summary>
    /// Under a WSL distribution's mount of its Windows machine's files, which finds an entry by the short name Windows keeps for
    /// it, a name spelled as a short one is walked as the name its directory's listing gives that very entry, as Windows walks
    /// it, the path's own or one a link says; one the listing holds so spelt is walked as it is; and one that is no listed
    /// entry's is untold, naming it. Elsewhere on Linux such a name is as it is spelt, its directory never listed for it. Red
    /// where the walk keeps a short name as spelt there (HeldLinkWalk.ByItsLongName).
    /// </summary>
    [Fact]
    public void AShortNameUnderAWslMountOfWindowsFiles_IsWalkedAsTheNameItsDirectoryLists()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only a WSL distribution, a Linux system, mounts its Windows machine's files; Windows' own walk has a row of its own.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var spelt = Path.Combine(real, "ALONGN~1", "f.txt");
        var led = Path.Combine(real, "a-long-name", "f.txt");

        Directory.CreateDirectory(Path.Combine(real, "a-long-name"));
        Directory.CreateDirectory(Path.Combine(real, "alongname-other"));
        Directory.CreateDirectory(Path.Combine(real, "PLAIN~1"));
        Directory.CreateSymbolicLink(Path.Combine(real, "way"), "ALONGN~1");

        Assert.Equal(led, LinkPaths.Walked(new OnAWindowsMount("ALONGN~1", "a-long-name"), spelt, followed: null));
        Assert.Equal(led, LinkPaths.Walked(new OnAWindowsMount("ALONGN~1", "a-long-name"), Path.Combine(real, "way", "f.txt"), followed: null));
        Assert.Equal(
            Path.Combine(real, "PLAIN~1", "f.txt"),
            LinkPaths.Walked(new OnAWindowsMount("ALONGN~1", "a-long-name"), Path.Combine(real, "PLAIN~1", "f.txt"), followed: null));

        var untold = Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new OnAWindowsMount("ALONGN~1", "a-long-name", tells: false), spelt, followed: null));

        Assert.Equal(
            (Path.Combine(real, "ALONGN~1"), "is a name Windows may take as a short one, whose long name could not be asked, so what it stands for cannot be told"),
            (untold.Place, untold.Why));

        var elsewhere = new OnAWindowsMount("ALONGN~1", "a-long-name", mounted: false);

        Assert.Equal(spelt, LinkPaths.Walked(elsewhere, spelt, followed: null));
        Assert.Equal((0, false), (elsewhere.Listed, HeldDirectory.SystemNative.IsOnAWindowsMount(HeldDirectory.SystemNative.OpenAnchor(real), WalkedPath.Whole(real))));
    }

    /// <summary>
    /// A step this process may not look up - a name in a directory it may not search - is raised, naming the directory, with
    /// nothing hidden and where an isolation is held alike: whether a link is there cannot be told, and a directory's mode
    /// may change before what was asked of the path is done, so the rest is never taken as it is spelt.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AStepThisProcessMayNotLookUp_IsRaised_NamingItsDirectory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user from searching it on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var files = new HarnessFactory().FileSystem;
        var above = Path.Combine(real, "unsearchable");
        var inside = temp.WriteFile(Path.Combine("unsearchable", "in"), "in");
        var asked = Path.Combine(above, "in", "x");
        var raised = $"Where '{asked}' leads cannot be told past '{above}', which is a directory this process may not look up 'in' in, so whether a link is there cannot be told.";

        File.SetUnixFileMode(above, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(File.Exists(inside), "This user reads past a directory's permissions.");
            Assert.Equal(raised, Assert.Throws<UntoldPathException>(() => LinkPaths.Resolve(asked)).Message);

            using (TestIsolation.Hiding(temp.Combine("secrets")))
            {
                Assert.Equal(raised, Assert.Throws<UntoldPathException>(() => files.ResolveLinks(asked)).Message);
            }
        }
        finally
        {
            File.SetUnixFileMode(above, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A link in a directory this process may pass through and not list - which the system follows all the same - is
    /// followed as the system follows it, with nothing hidden and where an isolation is held alike, and so is one in a
    /// directory there: the directory held by the weakest open that holds it - <c>O_PATH</c> on Linux, <c>O_SEARCH</c> on
    /// macOS, on Windows a handle to pass through it or to wait on it - and each entry told what it is. On Windows this
    /// user may not read the attributes of either entry, nor pass through one, as the system does all the same: the
    /// junction is told by what is kept on it, and the directory held to wait on.
    /// </summary>
    [Fact]
    public void ALinkInADirectoryThisProcessMayPassAndNotList_IsFollowed_AsTheSystemFollowsIt()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var files = new HarnessFactory().FileSystem;
        var closed = Path.Combine(real, "closed");
        var target = Path.Combine(real, "target");
        var led = Path.Combine(target, "f.txt");
        string[] asked = [Path.Combine(closed, "l", "f.txt"), Path.Combine(closed, "d", "m", "f.txt")];

        temp.WriteFile(Path.Combine("target", "f.txt"), "f");
        Directory.CreateDirectory(Path.Combine(closed, "d"));
        TestLinks.DirectoryLink(Path.Combine(closed, "l"), target);
        TestLinks.DirectoryLink(Path.Combine(closed, "d", "m"), target);

        using var unlisted = TestLinks.Unlisted(closed, "l", "d");

        Assert.SkipWhen(unlisted is null, "This user lists a directory past its permissions.");
        Assert.Equal(["f", "f"], asked.Select(File.ReadAllText));
        Assert.Equal([led, led], asked.Select(LinkPaths.Resolve));

        using (var top = HeldDirectory.Hold(real, real, make: false))
        {
            var (held, kind) = top.Pass("closed");

            using (held)
            {
                Assert.Equal(PathKind.Directory, kind);
                Assert.Equal([PathKind.Link, PathKind.Directory], new[] { held!.KindOf("l"), held.KindOf("d") });
            }
        }

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            Assert.Equal([led, led], asked.Select(files.ResolveLinks));
        }
    }

    /// <summary>
    /// A directory no open the system offers this process holds is raised where names are still to be walked below it,
    /// naming it - whether a link lies past it cannot be told - and answered where the path ends at it, as nothing past it
    /// is asked.
    /// </summary>
    [Fact]
    public void ADirectoryNoOpenHolds_IsRaisedWithNamesBelowIt_AndAnsweredWhereThePathEndsAtIt()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var closed = Path.Combine(real, "closed");
        var below = Path.Combine(closed, "in", "x");
        var native = new Barred(closed);

        Directory.CreateDirectory(Path.Combine(closed, "in"));

        Assert.Equal(closed, LinkPaths.Walked(native, closed, followed: null));
        Assert.Equal(
            $"Where '{below}' leads cannot be told past '{closed}', which is a directory this process may not pass through, so a link past it cannot be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(native, below, followed: null)).Message);
    }

    /// <summary>
    /// A place on the way whose open fails for a fault of the system's own, not for want of a right - a device that does not
    /// answer - or one no open holds whose standing fails to be looked up so, or a link whose target fails to be read so, is
    /// untold, whether the path ends at it or goes on below it: the place named and the fault said, as another open of it, a
    /// program's, may still find a link there and follow it. It is no denial of this process's, so nothing takes it for a
    /// place the system's own look would be denied too. Red where the fault rises as it came, a failure of a file that a
    /// reader takes for a path that leads nowhere.
    /// </summary>
    [Theory]
    [InlineData("open", "is a place that could not be opened (", "), so whether a link is there cannot be told")]
    [InlineData("look", "is a place that could not be opened (", "), so whether a link is there cannot be told")]
    [InlineData("read", "is a link whose target could not be read (", ")")]
    public void APlaceTheSystemFailsToOpenOrRead_IsUntold_NamingItAndTheFault(string fails, string before, string after)
    {
        using var temp = new TempDirectory();
        var faulty = Path.Combine(LinkPaths.Resolve(temp.Path), "faulty");
        var native = fails switch
        {
            "open" => new Faulting { Unopened = "faulty" },
            "look" => new Faulting { Unseen = "faulty" },
            _ => new Faulting { Unread = "faulty" },
        };

        Directory.CreateDirectory(Path.Combine(faulty, "in"));

        foreach (var asked in new[] { faulty, Path.Combine(faulty, "in", "x") })
        {
            var untold = Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(native, asked, followed: null));

            Assert.Equal($"Where '{asked}' leads cannot be told past '{faulty}', which {before}{Faulting.Fault(faulty)}{after}.", untold.Message);
            Assert.False(untold.Denied);
            Assert.Equal(untold.Message, Assert.Throws<UntoldPathException>(() => LinkPaths.Opened(native, asked, temp.Path)).Message);
        }
    }

    /// <summary>
    /// A text that is no path the system takes, and a name in one that no entry can have - a character or a form it refuses
    /// there, or more of them than a name holds - lead nowhere, for this process as for any other
    /// (<see cref="KnownCauses.LeadsNowhere"/>), as links that lead round to each other do: raised as what they are, never as
    /// a place that cannot be told, for a word that names no place is read as a path too. Red where the system's refusal of
    /// such a name is read as any fault of it is, and on Linux - which alone looks an entry up below the link of a
    /// descriptor - where the refusal names that link (/proc/self/fd) in place of the path (UnixHeld.StandingAt).
    /// </summary>
    [Fact]
    public void ATextThatIsNoPath_AndANameNoEntryCanHave_LeadNowhere()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);

        Assert.True(KnownCauses.LeadsNowhere(Assert.Throws<NoPathException>(() => LinkPaths.Resolve(Path.Join(temp.Path, "a\0b")))));

        string[] names = OperatingSystem.IsWindows() ? ["a*b", "a?b"] : [new string('n', 300)];

        foreach (var name in names)
        {
            foreach (var asked in new[] { Path.Join(temp.Path, name), Path.Join(temp.Path, name, "x") })
            {
                var refused = Assert.Throws<NoPathException>(() => LinkPaths.Resolve(asked));

                // Named as each system's own file calls name a path they refuse (Win32Files.Said, UnixHeld).
                if (OperatingSystem.IsWindows())
                {
                    Assert.EndsWith($" : '{Path.Join(real, name)}'", refused.Message, StringComparison.Ordinal);
                }
                else
                {
                    Assert.StartsWith($"'{Path.Join(real, name)}': ", refused.Message, StringComparison.Ordinal);
                }
                Assert.True(KnownCauses.LeadsNowhere(refused));
            }
        }

        Assert.False(KnownCauses.LeadsNowhere(new IOException("a fault")));
        Assert.False(KnownCauses.LeadsNowhere(new UntoldPathException("a", "b", "c")));
    }

    /// <summary>
    /// An entry no open holds and whose standing this process may not look up either is raised, naming the directory it is
    /// in, whether the path ends at it or goes on below it: whether a link is there cannot be told.
    /// </summary>
    [Fact]
    public void AnEntryWhoseStandingCannotBeLookedUp_IsRaised_NamingItsDirectory()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var closed = Path.Combine(real, "closed");
        var native = new Barred(closed, unseen: true);

        Directory.CreateDirectory(Path.Combine(closed, "in"));

        foreach (var asked in new[] { closed, Path.Combine(closed, "in", "x") })
        {
            Assert.Equal(
                $"Where '{asked}' leads cannot be told past '{real}', which is a directory this process may not look up 'closed' in, so whether a link is there cannot be told.",
                Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(native, asked, followed: null)).Message);
        }
    }

    /// <summary>
    /// A <c>..</c> a link says, out of a directory no open the system offers this process takes it out of, is raised, naming
    /// the directory: where the rest leads cannot be told. Windows takes a <c>..</c> off the path before it walks it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADotDotOutOfADirectoryNoOpenTakesItOutOf_IsRaised_NamingIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a .. off the path before it walks it.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var way = Path.Combine(real, "way");
        var asked = Path.Combine(way, "l", "f.txt");

        temp.WriteFile(Path.Combine("target", "f.txt"), "f");
        Directory.CreateDirectory(way);
        Directory.CreateSymbolicLink(Path.Combine(way, "l"), "../target");

        Assert.Equal(Path.Combine(real, "target", "f.txt"), LinkPaths.Resolve(asked));
        Assert.Equal(
            $"Where '{asked}' leads cannot be told past '{way}', which is a directory this process may not pass through, so a link past it cannot be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new Unclimbable(real), asked, followed: null)).Message);
    }

    /// <summary>
    /// A <c>..</c> a link says, out of a directory that stands in no directory an open holds - one gone while the walk stood
    /// in it - is raised, naming where it leads: what the rest leads to cannot be told. Windows takes a <c>..</c> off the
    /// path before it walks it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADotDotToADirectoryNoOpenHolds_IsRaised_NamingIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a .. off the path before it walks it.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var way = Path.Combine(real, "way");
        var asked = Path.Combine(way, "l", "f.txt");

        temp.WriteFile(Path.Combine("target", "f.txt"), "f");
        Directory.CreateDirectory(way);
        Directory.CreateSymbolicLink(Path.Combine(way, "l"), "../target");

        Assert.Equal(
            $"Where '{asked}' leads cannot be told past '{real}', which is a directory this process could not hold, so nothing past it can be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new UnheldAbove(real), asked, followed: null)).Message);
    }

    /// <summary>
    /// A root this process may not hold is raised, naming it, and so is one it cannot hold otherwise; one where nothing is
    /// has nothing past it to follow, and the path is as it is spelt, as the system finds nothing there either.
    /// </summary>
    [Fact]
    public void ARootThatCannotBeHeld_IsRaised_ARootWhereNothingIs_LeavesThePathAsSpelt()
    {
        using var temp = new TempDirectory();
        var asked = Path.Combine(LinkPaths.Resolve(temp.Path), "x");
        var root = PlatformPaths.Root(asked)!;

        Assert.Equal(
            $"Where '{asked}' leads cannot be told past '{root}', which is a directory this process may not pass through, so a link past it cannot be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new Unrooted(new UnauthorizedAccessException(root)), asked, followed: null)).Message);
        Assert.Equal(
            $"Where '{asked}' leads cannot be told past '{root}', which is a directory this process could not hold, so nothing past it can be followed.",
            Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new Unrooted(new IOException(root)), asked, followed: null)).Message);
        Assert.Equal(asked, LinkPaths.Walked(new Unrooted(new DirectoryNotFoundException(root)), asked, followed: null));
    }

    /// <summary>
    /// A volume a link mounts by its number that cannot be held is raised, naming the link, where nothing is hidden: nothing
    /// past it is taken as it is spelt, as the system may still follow the link. A walk that hides places hides it instead.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AVolumeALinkMountsByItsNumber_ThatCannotBeHeld_IsRaised_NamingTheLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume by a link.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var way = Path.Combine(real, "way");
        var asked = Path.Combine(way, "f.txt");

        temp.WriteFile(Path.Combine("volume", "f.txt"), "f");
        TestLinks.Junction(way, TestLinks.OnItsVolume(Path.Combine(real, "volume")));

        try
        {
            Assert.Equal("f", File.ReadAllText(asked));
            Assert.Equal(
                $"Where '{asked}' leads cannot be told past '{way}', which is a link to a volume this process could not hold, so nothing past it can be followed.",
                Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new Unrooted(new IOException("volume"), @"\\?\Volume"), asked, followed: null)).Message);
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(way);
        }
    }

    /// <summary>
    /// A volume a link mounts by its number that the system will not name is raised, naming the link, where nothing is
    /// hidden, as one that cannot be held is (<see cref="AVolumeALinkMountsByItsNumber_ThatCannotBeHeld_IsRaised_NamingTheLink"/>):
    /// nothing past it is judged by the name it was asked by, and the system's own words are kept beneath.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AVolumeALinkMountsByItsNumber_ThatTheSystemWillNotName_IsRaised_NamingTheLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume by a link.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var way = Path.Combine(real, "way");
        var asked = Path.Combine(way, "f.txt");

        temp.WriteFile(Path.Combine("volume", "f.txt"), "f");
        TestLinks.Junction(way, TestLinks.OnItsVolume(Path.Combine(real, "volume")));

        try
        {
            Assert.Equal("f", File.ReadAllText(asked));

            var raised = Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new Unnaming(@"\\?\Volume"), asked, followed: null));

            Assert.Equal(
                ($"Where '{asked}' leads cannot be told past '{way}', which is a place whose name the system gives cannot be taken (volume), so nothing past it can be judged.", "volume"),
                (raised.Message, raised.InnerException?.Message));
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(way);
        }
    }

    /// <summary>
    /// A volume a link mounts by its number whose name the system gives leads to another directory than the volume's root
    /// is raised, naming the link and why, where nothing is hidden, as one the system will not name is
    /// (<see cref="AVolumeALinkMountsByItsNumber_ThatTheSystemWillNotName_IsRaised_NamingTheLink"/>): the name, opened as
    /// the system opens a root, holds another, so nothing past it is judged by it.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AVolumeALinkMountsByItsNumber_WhoseNameLeadsElsewhere_IsRaised_NamingTheLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume by a link.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var way = Path.Combine(real, "way");
        var asked = Path.Combine(way, "f.txt");
        var other = Directory.CreateDirectory(Path.Combine(real, "other")).FullName;

        temp.WriteFile(Path.Combine("volume", "f.txt"), "f");
        TestLinks.Junction(way, TestLinks.OnItsVolume(Path.Combine(real, "volume")));

        try
        {
            Assert.Equal("f", File.ReadAllText(asked));

            var raised = Assert.Throws<UntoldPathException>(() => LinkPaths.Walked(new Unnaming(@"\\?\Volume", other), asked, followed: null));

            Assert.Equal(
                ($"Where '{asked}' leads cannot be told past '{way}', which is a place whose name the system gives cannot be taken ('{other}', the name the system gives, is not taken: another is there), so nothing past it can be judged.",
                    $"'{other}', the name the system gives, is not taken: another is there."),
                (raised.Message, raised.InnerException?.Message));
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(way);
        }
    }

    /// <summary>
    /// A '..' at a root stays at it, and nothing is asked of the system for it, which on Windows opens none by that name: a
    /// path opened as it stands, which keeps its '..' at the root - on Windows by a device's prefix, which no reading takes one
    /// off of. Red where the walk asks the root's own '..' of the system (HeldLinkWalk.Up).
    /// </summary>
    [Fact]
    public void ADotDotAtARoot_IsAskedOfNobody()
    {
        var root = OperatingSystem.IsWindows() ? @"\\?\" + Path.GetPathRoot(Environment.SystemDirectory) : "/";

        Assert.Equal(root, LinkPaths.Opened(new Refusing { Unpassed = ".." }, root + ".." + Path.DirectorySeparatorChar + "..", Environment.CurrentDirectory).Path);
    }

    /// <summary>
    /// A '..' at a root stays there, the root read as every root is read: a share's by a device's prefix and 'unc' in lower
    /// case, which .NET's own reading takes for the directory a machine's name is in, among them. The walk steps up by the
    /// one reading of the place above a path (<see cref="WalkedPath.Parent"/>, <see cref="PlatformPaths.AboveEnd"/>), which
    /// gives none above such a root, with separators after it or none, and the root itself above a name below it - asked of
    /// the text alone, so nothing is asked of the share; and walked through this machine's own share by its name, where it
    /// has one.
    /// </summary>
    [Fact]
    public void ADotDotAtARoot_StaysAtThatRoot_AShareByADevicesPrefixAmongThem()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a share by a device's prefix.");

        const string Share = @"\\?\unc\machine.invalid\share";

        Assert.Equal(
            new string?[] { null, null, Share, Share },
            new[] { WalkedPath.Whole(Share).Parent?.Text, WalkedPath.Whole(Share + @"\").Parent?.Text, WalkedPath.Whole(Share + @"\x").Parent?.Text, PlatformPaths.DirectoryAbove(Share + @"\x") });

        const string Own = @"\\?\unc\localhost\C$";

        Assert.SkipUnless(Directory.Exists(Own), "This machine shares no drive by its own name.");
        Assert.Equal(Own, LinkPaths.Resolve(Own + @"\.."));
    }

    /// <summary>
    /// The one look at what is there itself tells a link by the kind it is of itself where asked: on Windows a file's link
    /// a file and a directory's link or a junction a directory, whatever each leads to; elsewhere, where a link is of no kind
    /// of its own, a link. What is no link is what it is, and nothing is nothing; asked as itself, with no kind of its own
    /// asked, a link is a link everywhere. The same with nothing held and under a held isolation, where the directory held
    /// that the link is in reads it.
    /// </summary>
    [Fact]
    public void ALinksOwnKind_IsReadOfItItself_WithNothingHeldAndUnderAHeldIsolation()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var files = new HarnessFactory().FileSystem;
        string[] names = ["file-to-dir", "dir-to-file", "way", "f.txt", "dir", "none"];
        PathKind[] own = OperatingSystem.IsWindows()
            ? [PathKind.File, PathKind.Directory, PathKind.Directory, PathKind.File, PathKind.Directory, PathKind.None]
            : [PathKind.Link, PathKind.Link, PathKind.Link, PathKind.File, PathKind.Directory, PathKind.None];

        Directory.CreateDirectory(At("dir"));
        File.WriteAllText(At("f.txt"), "f");
        TestLinks.DirectoryLink(At("way"), At("dir"));
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(At("file-to-dir"), At("dir"));
            Directory.CreateSymbolicLink(At("dir-to-file"), At("f.txt"));
        });

        Asked();

        using (TestIsolation.Hiding(At("secrets")))
        {
            Asked();
        }

        void Asked()
        {
            Assert.Equal(own, names.Select(name => files.KindOf(At(name), linkKind: true)));
            Assert.Equal(
                [PathKind.Link, PathKind.Link, PathKind.Link, PathKind.File, PathKind.Directory, PathKind.None],
                names.Select(name => files.KindOf(At(name))));
        }

        string At(string name) => Path.Combine(real, name);
    }

    /// <summary>
    /// Under a held isolation a kind of its own is what the one look at how the entry stands says, never what the walk met
    /// on its way there: a plain file the system says stands as a directory's link is, asked its kind of its own, a
    /// directory on Windows, where a link keeps a kind of its own, and a link elsewhere; asked as itself, the file it is.
    /// </summary>
    [Fact]
    public void AKindOfItsOwn_IsWhatTheOneLookAtHowItStandsSays()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var plain = Path.Combine(real, "plain");
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), new StandingAsALink("plain")));

        File.WriteAllText(plain, "p");

        using (TestIsolation.Hiding(Path.Combine(real, "secrets")))
        {
            Assert.Equal(OperatingSystem.IsWindows() ? PathKind.Directory : PathKind.Link, files.KindOf(plain, linkKind: true));
            Assert.Equal(PathKind.File, files.KindOf(plain));
        }
    }

    /// <summary>
    /// Asserts that <paramref name="walk"/> of what <paramref name="asked"/> spells at a size answers what
    /// <paramref name="answer"/> does, in steps that grow as the size does (<see cref="LinearWork"/>) - a step for each
    /// character of each text the walk makes among them (<see cref="DssHarness.Core.Work.Text"/>), so a path made again
    /// where it is made once goes red too.
    /// </summary>
    private static void Linear(string what, Func<int, string> asked, Func<int, string> answer, Func<string, string> walk)
        => LinearWork.Holds(
            count =>
            {
                var (path, expected) = (asked(count), answer(count));

                return () => Assert.Equal(expected, walk(path));
            },
            Size,
            $"steps of {what}");

    /// <summary>This system's way of acting on held directories, saying the entry <paramref name="said"/> stands as a directory's link.</summary>
    private sealed class StandingAsALink(string said) : PassThroughNative
    {
        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
        {
            var standing = base.StandingAt(parent, name, path);

            return standing is not null && string.Equals(name, said, StringComparison.Ordinal) ? standing with { Link = true, Directory = true } : standing;
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the directory keeps its entry <paramref name="spelt"/> by
    /// <paramref name="kept"/> - and that the name it keeps cannot be asked where that is null.
    /// </summary>
    /// <param name="spelt">The entry's name, as a path spells it.</param>
    /// <param name="kept">The name the directory keeps for it; null where it cannot be asked.</param>
    private sealed class KeptAs(string spelt, string? kept) : PassThroughNative
    {
        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path)
            => !string.Equals(name, spelt, StringComparison.Ordinal) ? base.KeptNameAt(parent, name, path)
                : kept ?? throw new IOException("the name could not be asked");
    }

    /// <summary>
    /// This system's way of acting on held directories, as a WSL distribution's mount of Windows files finds an entry: by its
    /// short name <paramref name="shortName"/> what is listed as <paramref name="longName"/>.
    /// </summary>
    /// <param name="shortName">The short name.</param>
    /// <param name="longName">The name the listing gives.</param>
    /// <param name="tells">Whether what tells the entry it finds by the short name from every other is the listed one's.</param>
    /// <param name="mounted">Whether its file system says it is such a mount.</param>
    private sealed class OnAWindowsMount(string shortName, string longName, bool tells = true, bool mounted = true) : PassThroughNative
    {
        /// <summary>How many times a directory was listed.</summary>
        public int Listed { get; private set; }

        public override bool IsOnAWindowsMount(SafeFileHandle directory, WalkedPath path) => mounted;

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
        {
            Listed++;

            return base.Entries(directory, path);
        }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path) => base.OpenToPass(parent, Found(name), path);

        public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path)
            => name == shortName && !tells ? [1] : base.EntryIdentityOf(parent, Found(name), path);

        private string Found(string name) => name == shortName ? longName : name;
    }

    /// <summary>This system's way of acting on held directories, saying which roots it was asked to hold, and how many times it was asked what it holds is named, or what an entry is kept by.</summary>
    private sealed class Asked : PassThroughNative
    {
        /// <summary>Each root held, in order.</summary>
        public List<string> Anchors { get; } = [];

        /// <summary>How many times the name the system gives what is held, or the name a directory keeps for an entry, was asked.</summary>
        public int Named { get; private set; }

        public override SafeFileHandle OpenAnchor(string path)
        {
            Anchors.Add(path);

            return base.OpenAnchor(path);
        }

        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path)
        {
            Named++;

            return base.FinalPathOf(handle, path);
        }

        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path)
        {
            Named++;

            return base.KeptNameAt(parent, name, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that no open it offers holds the directory <paramref name="barred"/>
    /// - nor, where <paramref name="unseen"/>, tells how it stands.
    /// </summary>
    /// <param name="barred">The directory, by its path.</param>
    /// <param name="unseen">Whether how it stands may not be looked up either.</param>
    private sealed class Barred(string barred, bool unseen = false) : PassThroughNative
    {
        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
            => path.Text == barred ? throw new UnauthorizedAccessException(path.Text) : base.OpenToPass(parent, name, path);

        public override PathKind KindOf(SafeFileHandle parent, string name, string path)
            => unseen && path == barred ? throw new UnauthorizedAccessException(path) : base.KindOf(parent, name, path);

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
            => unseen && path == barred ? throw new UnauthorizedAccessException(path) : base.StandingAt(parent, name, path);
    }

    /// <summary>This system's way of acting on held directories, but that no open it offers takes a <c>..</c> up into <paramref name="above"/>.</summary>
    /// <param name="above">The directory, by its path.</param>
    private sealed class Unclimbable(string above) : PassThroughNative
    {
        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
            => name == ".." && path.Text == above ? throw new UnauthorizedAccessException(path.Text) : base.OpenToPass(parent, name, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that a <c>..</c> to <paramref name="above"/> opens no directory,
    /// as one gone while a walk stood below it opens none.
    /// </summary>
    /// <param name="above">The directory the <c>..</c> leads to.</param>
    private sealed class UnheldAbove(string above) : PassThroughNative
    {
        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
            => name == ".." && path.Text == above ? HeldOpen.Not(PathKind.None) : base.OpenToPass(parent, name, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it holds no root - or none whose path begins with
    /// <paramref name="prefix"/>, where one is given - raising <paramref name="refusal"/> instead.
    /// </summary>
    /// <param name="refusal">What holding such a root raises.</param>
    /// <param name="prefix">What the path of each root not held begins with, in any letter case; every root where null.</param>
    private sealed class Unrooted(Exception refusal, string? prefix = null) : PassThroughNative
    {
        public override SafeFileHandle OpenAnchor(string path)
            => prefix is null || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? throw refusal : base.OpenAnchor(path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the system names no directory held whose path begins with
    /// <paramref name="prefix"/>, in any letter case: asking raises - or, where <paramref name="told"/> is given, answers it.
    /// </summary>
    /// <param name="prefix">What the path of each directory not named begins with.</param>
    /// <param name="told">The name each such directory is given; none, so asking raises, where null.</param>
    private sealed class Unnaming(string prefix, string? told = null) : PassThroughNative
    {
        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path)
            => !path.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? base.FinalPathOf(handle, path) : told ?? throw new IOException("volume");
    }

    /// <summary>This system's way of acting on held directories, keeping each handle of a directory it opens.</summary>
    private sealed class Handing : PassThroughNative
    {
        /// <summary>Each handle of a directory opened, in order.</summary>
        public List<SafeFileHandle> Handed { get; } = [];

        public override SafeFileHandle OpenAnchor(string path) => Kept(base.OpenAnchor(path));

        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => Kept(base.OpenDirectory(parent, name, path));

        public override HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path) => Kept(base.OpenDirectory(parent, name, path));

        public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => Kept(base.OpenAbove(child, identity, path));

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path) => Kept(base.OpenToPass(parent, name, path));

        private SafeFileHandle Kept(SafeFileHandle handle)
        {
            Handed.Add(handle);

            return handle;
        }

        private HeldOpen Kept(HeldOpen opened)
        {
            if (opened.Handle is { } handle)
            {
                Handed.Add(handle);
            }

            return opened;
        }
    }
}
