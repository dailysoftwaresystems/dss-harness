using System.Runtime.Versioning;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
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
    /// and one that leads to what no path says, as a stream of a file, resolves to nothing, saying which link does.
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
            $"The link at '{Path.Combine(real, "odd")}' leads to no place that can be followed.",
            Assert.Throws<IOException>(() => LinkPaths.Resolve(temp.Combine("odd", "x"))).Message);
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
    /// What is further down than the system looks up at once is left as it is spelt, though a link can be there, and one
    /// that is reached by a shorter path is followed: whether one is there cannot be told of the longer. Through a link on
    /// the way the system's own word tells it, never the path's length: macOS counts what that link says with the rest of
    /// the path against its bound, as BSD's lookup does, and Linux counts no such sum.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatIsTooFarDownToLookUp_ResolvesAsItIsSpelt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only Linux and macOS bound the path they look up at once.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var note = temp.WriteFile("note.txt", "note");
        using var deep = new DeepLink(temp, note);

        Assert.Equal("note", File.ReadAllText(deep.Link));
        Assert.Equal(Path.Combine(real, "note.txt"), LinkPaths.Resolve(temp.Combine("near")));
        Assert.Equal(Path.Combine(real, Path.GetRelativePath(temp.Path, deep.Whole)), LinkPaths.Resolve(deep.Link));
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
    /// target of another leads through, and one on the way of what another says, before that other one - by paths, and by
    /// handles where an isolation is held.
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
    /// A path from a root its text cannot place - the object manager's own, or a pipe's - is hidden as it is spelt, nothing
    /// on it walked: where it leads is the system's to say, and its resolution is the path itself.
    /// </summary>
    [Theory]
    [InlineData(@"\\?\GLOBALROOT\Device\Nothing.invalid\a")]
    [InlineData(@"\\.\pipe\nothing.invalid")]
    public void APathFromARootItsTextCannotPlace_IsHiddenAsItIsSpelt(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a device in a path.");

        Assert.Equal(new LinkWalk.Place(path, path, Hidden: true), new LinkWalk(new Dictionary<string, LinkWalk.Place>(StringComparer.Ordinal)).To(path));
        Assert.Equal(path, LinkPaths.Resolve(path));
    }

    /// <summary>
    /// A '..' at a root stays there, the root read as every root is read: a share's by a device's prefix and 'unc' in lower
    /// case, which .NET's own reading takes for the directory a machine's name is in, among them. Walked where every name is
    /// a directory, so nothing is asked of the share; and of this machine's own share by its name, where it has one.
    /// </summary>
    [Fact]
    public void ADotDotAtARoot_StaysAtThatRoot_AShareByADevicesPrefixAmongThem()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a share by a device's prefix.");

        const string Share = @"\\?\unc\machine.invalid\share";

        Assert.Equal(new LinkWalk.Place(Share, Share, Hidden: false), new AllDirectories().To(Share + @"\.."));
        Assert.Equal(new LinkWalk.Place(Share, Share, Hidden: false), new AllDirectories().To(Share + @"\..\.."));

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

    /// <summary>This system's way of acting on held directories, saying the entry <paramref name="said"/> stands as a directory's link.</summary>
    private sealed class StandingAsALink(string said) : PassThroughNative
    {
        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
        {
            var standing = base.StandingAt(parent, name, path);

            return standing is not null && string.Equals(name, said, StringComparison.Ordinal) ? standing with { Link = true, Directory = true } : standing;
        }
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

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, string path) => Kept(base.OpenToPass(parent, name, path));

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

    /// <summary>The walk of the links along a path, taking every name for a directory and asking nothing of what is there.</summary>
    private sealed class AllDirectories() : LinkWalk(new Dictionary<string, LinkWalk.Place>(StringComparer.Ordinal))
    {
        protected override bool IsDirectory(string path) => true;
    }
}
