using System.Runtime.Versioning;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What isolated work names is told from what the isolation hides, whichever way it leads there, and before anything is asked of it.</summary>
public sealed class HiddenPlacesTests
{
    /// <summary>
    /// A path is in a hidden place by its own spelling, in any letter case and whether anything is there or not, and by the
    /// name that a place which is itself a link leads to: the innermost, where one is in another. Beside one, and where
    /// nothing is hidden, none is.
    /// </summary>
    [Fact]
    public void AHiddenPlace_HoldsWhatIsInIt_ByEachNameItHas()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        var file = temp.WriteFile("token.txt", "token");
        var secrets = new IsolatedPath(temp.Combine("secrets"), Directory: true);
        var hidden = new HiddenPlaces(fileSystem, [secrets, new IsolatedPath(file, Directory: false)]);

        foreach (var held in new[] { secret, temp.Combine("secrets"), temp.Combine("secrets", "none.txt"), temp.Combine("SECRETS", "key.env"), temp.Combine("other", "..", "secrets", "key.env") })
        {
            Assert.Equal(secrets.Path, hidden.Holding(held));
        }

        Assert.Equal(file, hidden.Holding(file));
        Assert.Null(hidden.Holding(temp.Combine("secrets-more", "note.txt")));
        Assert.Null(hidden.Holding(temp.Path));
        Assert.Null(new HiddenPlaces(fileSystem, []).Holding(secret));
        Assert.Equal((true, false, false), (hidden.AnyBelow(temp.Path), hidden.AnyBelow(secrets.Path), hidden.AnyBelow(temp.Combine("secrets-more"))));
        Assert.Equal(
            temp.Combine("secrets", "inner"),
            new HiddenPlaces(fileSystem, [secrets, new IsolatedPath(temp.Combine("secrets", "inner"), Directory: true)])
                .Holding(temp.Combine("secrets", "inner", "key.env")));

        TestLinks.DirectoryLink(temp.Combine("way"), secrets.Path);
        Assert.Equal(temp.Combine("way"), new HiddenPlaces(fileSystem, [new IsolatedPath(temp.Combine("way"), Directory: true)]).Holding(secret));
    }

    /// <summary>
    /// A place holds what is in it however either is spelt: with a separator at its end, in another letter case where what
    /// is above it is asked about, and on macOS on the volume that a home is on.
    /// </summary>
    [Fact]
    public void APlace_IsTheSame_HoweverItIsSpelt()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var place = temp.Combine("secrets");
        var ended = place + Path.DirectorySeparatorChar;

        Assert.Equal(place, new HiddenPlaces(fileSystem, [new IsolatedPath(place, Directory: true)]).Holding(ended));
        Assert.Equal(ended, new HiddenPlaces(fileSystem, [new IsolatedPath(ended, Directory: true)]).Holding(temp.Combine("secrets", "key.env")));
        Assert.True(new HiddenPlaces(fileSystem, [new IsolatedPath(place, Directory: true)]).AnyBelow(temp.Path.ToUpperInvariant()));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(place, new HiddenPlaces(fileSystem, [new IsolatedPath(place, Directory: true)]).Holding("/System/Volumes/Data" + place + "/key.env"));
            Assert.Null(new HiddenPlaces(fileSystem, [new IsolatedPath(place, Directory: true)]).Holding("/System/Volumes/Database" + place));
        }
    }

    /// <summary>
    /// A place that is a link holds what it leads to, though nothing is there, and each place holds what the system names
    /// it, though its links cannot be followed: one of links that lead round to each other holds what is spelt by its name.
    /// </summary>
    [Fact]
    public void APlace_HoldsWhatItLeadsTo_AndWhatTheSystemNamesIt_EachWhereItIsTold()
    {
        using var temp = new TempDirectory();
        var real = new HarnessFactory().FileSystem;
        var place = temp.Combine("place");
        var named = new Named(path => path == place ? temp.Combine("named") : real.FinalPathAt(path));

        Directory.CreateDirectory(temp.Combine("gone"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("gone"));
        Directory.Delete(temp.Combine("gone"));
        Assert.Equal(temp.Combine("way"), new HiddenPlaces(real, [new IsolatedPath(temp.Combine("way"), Directory: true)]).Holding(temp.Combine("gone", "key.env")));

        Directory.CreateDirectory(place);
        Assert.Equal(place, new HiddenPlaces(named, [new IsolatedPath(place, Directory: true)]).Holding(temp.Combine("named", "key.env")));

        named.Unfollowed = place;
        Assert.Equal(place, new HiddenPlaces(named, [new IsolatedPath(place, Directory: true)]).Holding(temp.Combine("named", "key.env")));

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(temp.Combine("a"), temp.Combine("b"));
            Directory.CreateSymbolicLink(temp.Combine("b"), temp.Combine("a"));
        });

        var round = new HiddenPlaces(real, [new IsolatedPath(temp.Combine("a"), Directory: true)]);

        Assert.Equal(temp.Combine("a"), round.Holding(temp.Combine("a", "key.env")));
        Assert.Equal((temp.Combine("a"), true), Led(round, temp.Combine("a"), itself: true));
        Assert.Equal((temp.Combine("a", "x"), true), Led(round, temp.Combine("a", "x")));
    }

    /// <summary>
    /// A hidden place that is a link is hidden itself, as what it leads to is, and nothing is asked of where it leads.
    /// </summary>
    [Fact]
    public void AHiddenPlaceThatIsALink_IsHiddenItself()
    {
        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("elsewhere"));
        TestLinks.DirectoryLink(temp.Combine("place"), temp.Combine("elsewhere"));

        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("place"), Directory: true)]);

        Assert.Equal((temp.Combine("place"), true), Led(hidden, temp.Combine("place"), itself: true));
        Assert.Equal((temp.Combine("place", "x"), true), Led(hidden, temp.Combine("place", "x")));
        Assert.Equal((temp.Combine("elsewhere", "x"), true), Led(hidden, temp.Combine("elsewhere", "x")));
    }

    /// <summary>
    /// Where a path leads is worked out a name at a time, through each link on the way but not at its end where it is asked
    /// about itself; and from a hidden place on as it is spelt, whatever is there: a link in it is never followed.
    /// </summary>
    [Fact]
    public void WhereAPathLeads_IsToldAsFarAsAHiddenPlace()
    {
        using var temp = new TempDirectory();
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var plain = temp.WriteFile(Path.Combine("plain", "note.txt"), "note");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        TestLinks.DirectoryLink(temp.Combine("secrets", "out"), temp.Combine("plain"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        TestLinks.DirectoryLink(temp.Combine("first"), temp.Combine("way"));
        TestLinks.DirectoryLink(temp.Combine("aside"), temp.Combine("plain"));

        (string Path, bool Hidden) Of(bool itself, params string[] names)
            => hidden.Of(temp.Combine(names), itself, new object()) is var place ? (place.Path, place.Hidden) : default;

        Assert.Equal((temp.Combine("secrets", "key.env"), true), Of(false, "secrets", "key.env"));
        Assert.Equal((temp.Combine("secrets", "key.env"), true), Of(false, "way", "key.env"));
        Assert.Equal((temp.Combine("secrets", "none", "x"), true), Of(true, "first", "none", "x"));
        Assert.Equal((temp.Combine("secrets", "out", "note.txt"), true), Of(false, "first", "out", "note.txt"));
        Assert.Equal((temp.Combine("way"), false), Of(true, "way"));
        Assert.Equal((temp.Combine("secrets"), true), Of(false, "way"));
        Assert.Equal((plain, false), Of(false, "aside", "note.txt"));
        Assert.Equal((temp.Combine("plain", "none", "x"), false), Of(false, "aside", "none", "x"));
        Assert.Equal((temp.Combine("plain"), false), Of(false, "way", "..", "aside"));
    }

    /// <summary>
    /// Where a link leads is worked out once for as long as nothing on the way can have changed, and again after that; and
    /// links that lead round to each other are told, and never followed for ever.
    /// </summary>
    [Fact]
    public void WhereALinkLeads_IsWorkedOutOnce_UntilItCanHaveChanged()
    {
        using var temp = new TempDirectory();
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var since = new object();

        Directory.CreateDirectory(temp.Combine("secrets"));
        Directory.CreateDirectory(temp.Combine("way"));
        Assert.False(hidden.Of(temp.Combine("way", "key.env"), itself: false, since).Hidden);

        Directory.Delete(temp.Combine("way"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        Assert.False(hidden.Of(temp.Combine("way", "key.env"), itself: false, since).Hidden);
        Assert.True(hidden.Of(temp.Combine("way", "key.env"), itself: false, new object()).Hidden);

        // As where a link that was followed leads is.
        since = new object();
        Directory.CreateDirectory(temp.Combine("plain"));
        TestLinks.DirectoryLink(temp.Combine("aside"), temp.Combine("plain"));
        Assert.Equal(temp.Combine("plain", "x"), hidden.Of(temp.Combine("aside", "x"), itself: false, since).Path);

        TestLinks.RemoveDirectoryLink(temp.Combine("aside"));
        TestLinks.DirectoryLink(temp.Combine("aside"), temp.Combine("secrets"));

        var kept = hidden.Of(temp.Combine("aside", "x"), itself: false, since);

        Assert.Equal((temp.Combine("plain", "x"), false), (kept.Path, kept.Hidden));
        Assert.True(hidden.Of(temp.Combine("aside", "x"), itself: false, new object()).Hidden);

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(temp.Combine("a"), temp.Combine("b"));
            Directory.CreateSymbolicLink(temp.Combine("b"), temp.Combine("a"));
        });
        Assert.Contains("form a cycle", Assert.Throws<IOException>(() => hidden.Of(temp.Combine("a", "x"), itself: false, new object())).Message, StringComparison.Ordinal);
        Assert.False(hidden.Of(temp.Combine("a"), itself: true, new object()).Hidden);
    }

    /// <summary>
    /// A link is followed from the directory it is in, and what it says as the system takes it: on Linux and macOS a
    /// <c>..</c> there goes up from where the names before it led, and from what is no directory it leads nowhere. Beyond a
    /// hidden place nothing is gone up from, so what is said stays in that place. On Windows it can say a path from the root
    /// of the drive that the link is on.
    /// </summary>
    [Fact]
    public void WhatALinkSays_IsFollowedAsTheSystemFollowsIt()
    {
        using var temp = new TempDirectory();
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var held = (temp.Combine("secrets", "key.env"), true);

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        temp.WriteFile("file.txt", "file");
        Directory.CreateDirectory(temp.Combine("real", "deep"));
        Directory.CreateDirectory(temp.Combine("sub"));
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("sub", "way"), Path.Combine("..", "secrets")));

        Assert.Equal(held, Led(hidden, temp.Combine("sub", "way", "key.env")));

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(temp.Combine("sub", "rooted"), temp.Combine("secrets")[2..]);
            Assert.Equal(held, Led(hidden, temp.Combine("sub", "rooted", "key.env")));
            return;
        }

        Directory.CreateSymbolicLink(temp.Combine("way"), "real/deep");
        Directory.CreateSymbolicLink(temp.Combine("up"), "way/../../secrets");
        Directory.CreateSymbolicLink(temp.Combine("past"), "file.txt/../secrets");
        Directory.CreateSymbolicLink(temp.Combine("top"), "/../.." + temp.Combine("secrets"));
        Directory.CreateSymbolicLink(temp.Combine("beyond"), "secrets/../key.env");

        Assert.True(File.Exists(temp.Combine("up", "key.env")));
        Assert.Equal(held, Led(hidden, temp.Combine("up", "key.env")));
        Assert.Equal(held, Led(hidden, temp.Combine("top", "key.env")));
        Assert.Equal(held, Led(hidden, temp.Combine("beyond")));
        Assert.False(File.Exists(temp.Combine("past", "key.env")));
        Assert.Equal((temp.Combine("file.txt", "secrets", "key.env"), false), Led(hidden, temp.Combine("past", "key.env")));
    }

    /// <summary>
    /// What a path ends at is asked about each time, as many are and few twice, and each directory on the way once, for as
    /// long as nothing can have changed.
    /// </summary>
    [Fact]
    public void WhatAPathEndsAt_IsAskedAboutEachTime_AndADirectoryOnTheWayOnce()
    {
        using var temp = new TempDirectory();
        var named = new Named(path => path);
        var places = new HiddenPlaces(named, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var since = new object();
        var file = temp.WriteFile(Path.Combine("src", "app.cpp"), "app");

        foreach (var _ in new[] { 1, 2 })
        {
            Assert.False(places.Of(file, itself: false, since).Hidden);
        }

        Assert.Equal((2, 1), (named.Asked.Count(path => path == file), named.Asked.Count(path => path == temp.Combine("src"))));
    }

    /// <summary>
    /// A file beside one that is hidden is held to what the system names it, as a short name or another spelling of that one
    /// is, and no other file is asked about. Where the system names nothing, each is held to what it is spelt by.
    /// </summary>
    [Fact]
    public void AFileBesideAHiddenOne_IsHeldToWhatTheSystemNamesIt()
    {
        using var temp = new TempDirectory();
        var token = temp.WriteFile("token.txt", "token");
        var other = temp.WriteFile("token~1.txt", "another file, named as that one");
        var apart = temp.WriteFile(Path.Combine("src", "token~1.txt"), "apart");
        var named = new Named(path => path == other ? token : path);
        var places = new HiddenPlaces(named, [new IsolatedPath(token, Directory: false)]);

        Assert.Equal((other, true), Led(places, other));
        Assert.Equal((apart, false), Led(places, apart));
        Assert.Contains(other, named.Files);
        Assert.DoesNotContain(apart, named.Files);

        var unnamed = new HiddenPlaces(new Named(path => throw new IOException(path)), [new IsolatedPath(token, Directory: false)]);

        Assert.Equal((token, true), Led(unnamed, token));
        Assert.Equal((other, false), Led(unnamed, other));
        Assert.Equal((apart, false), Led(unnamed, apart));
    }

    /// <summary>
    /// macOS names a file by its volume's number and its own too, which say nothing of where it is, so such a path is
    /// hidden. A colon is a character of a name on Linux and macOS, and says no stream.
    /// </summary>
    [Fact]
    public void AFileByItsNumber_IsHidden_AndAColonIsNoStream_OnLinuxAndMacOs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such path, and tells a stream by a colon; see that test.");

        using var temp = new TempDirectory();
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal(("/.vol/1/2", true), Led(places, "/.vol/1/2"));
        Assert.Equal((temp.Combine("a:b.txt"), false), Led(places, temp.Combine("a:b.txt")));
    }

    /// <summary>
    /// A link that says what no path does, as a stream of a file, leads to a place that cannot be told, so what it leads to
    /// is hidden. The link itself is there.
    /// </summary>
    [Fact]
    public void ALinkToNoPlace_IsHidden_AndIsThereItself()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only a link on Windows leads to a stream.");

        using var temp = new TempDirectory();
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("odd"), "note.txt:stream"));

        Assert.Equal((temp.Combine("odd"), true), Led(places, temp.Combine("odd")));
        Assert.Equal((temp.Combine("odd", "x"), true), Led(places, temp.Combine("odd", "x")));
        Assert.Equal((temp.Combine("odd"), false), Led(places, temp.Combine("odd"), itself: true));
    }

    /// <summary>
    /// What is further down than the system looks up at once is hidden, as it can be a link that the system follows by a
    /// shorter path: one to a hidden place is never told from one to another.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatIsTooFarDownToLookUp_IsHidden()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only Linux and macOS bound the path they look up at once.");

        using var temp = new TempDirectory();
        using var deep = new DeepLink(temp, temp.WriteFile(Path.Combine("secrets", "key.env"), "key"));
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal("key", File.ReadAllText(deep.Link));
        Assert.True(Led(places, deep.Link).Hidden);
        Assert.True(Led(places, temp.Combine("near")).Hidden);
        Assert.False(Led(places, temp.Combine("half")).Hidden);
    }

    /// <summary>
    /// Beyond a hidden place a short name stays as it is spelt: the long name of what is there, which Windows tells for one
    /// that is, says nothing of it.
    /// </summary>
    [Fact]
    public void AShortNameBeyondAHiddenPlace_StaysAsItIsSpelt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives what is there a short name.");

        using var temp = new TempDirectory();
        var shortName = Path.GetFileName(TestLinks.ShortOf(temp.WriteFile(Path.Combine("secrets", "a-key-named-long.env"), "key")) ?? string.Empty);

        Assert.SkipUnless(shortName.Contains('~', StringComparison.Ordinal), "This volume makes no short names.");
        TestLinks.Junction(temp.Combine("way"), temp.Combine("secrets"));

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal((temp.Combine("secrets", shortName), true), Led(places, temp.Combine("way", shortName)));
    }

    /// <summary>
    /// What names something by no place on this machine is hidden, told by how it is spelt: another machine's share that
    /// none of the isolation's own places is on, a device, a stream of a file, whatever a link on the way leads to.
    /// </summary>
    [Theory]
    [InlineData(@"\\machine.invalid\share\a~1", true)]
    [InlineData("//machine.invalid/share/a", true)]
    [InlineData(@"\\?\UNC\machine.invalid\share\a", true)]
    [InlineData(@"\\.\UNC\machine.invalid\share\a", true)]
    [InlineData(@"\??\UNC\machine.invalid\share\a", true)]
    [InlineData("//?/UNC/machine.invalid/share/a", true)]
    [InlineData(@"\\?\unc\machine.invalid\share\a", true)]
    [InlineData(@"\\?\Mup\machine.invalid\share\a", true)]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\machine.invalid\share\a", true)]
    [InlineData(@"\\?\C:\a", true)]
    [InlineData(@"\\.\C:\a", true)]
    [InlineData(@"\??\C:\a", true)]
    [InlineData(@"C:\a.txt:stream", true)]
    [InlineData(@"C:\a.txt", false)]
    public void WhatIsOnAnotherMachine_OrNoPlace_IsHidden(string path, bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a path like this.");

        using var temp = new TempDirectory();
        var fileSystem = new Answering();

        Assert.Equal(held, new HiddenPlaces(fileSystem, []).Of(path, itself: true, new object()).Hidden);
        Assert.DoesNotContain(fileSystem.Asked, asked => asked.Contains("machine", StringComparison.Ordinal));

        // Nor one that the isolation's own places are on, where its name says so.
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\share", itself: true, new object()).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\other", itself: true, new object()).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\?\UNC\machine.invalid\share", itself: true, new object()).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\?\UNC\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\share", itself: true, new object()).Hidden);
    }

    /// <summary>
    /// A volume that is mounted in a directory is what Windows names it, and not the path that its number would be, and so
    /// is what a symbolic link says by such a number. What Windows does not name is hidden, wherever it is.
    /// </summary>
    [Fact]
    public void AMountedVolume_IsHeldByItsOwnName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume by a link.");

        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        TestLinks.Junction(temp.Combine("way"), TestLinks.OnItsVolume(temp.Combine("secrets")));

        try
        {
            Assert.Equal("key", File.ReadAllText(temp.Combine("way", "key.env")));

            foreach (var (hidden, held) in new[] { ("secrets", true), ("others", false) })
            {
                var places = new HiddenPlaces(fileSystem, [new IsolatedPath(temp.Combine(hidden), Directory: true)]);

                Assert.Equal(held, places.Of(temp.Combine("way", "key.env"), itself: false, new object()).Hidden);
                Assert.Equal(held, places.Of(temp.Combine("way"), itself: true, new object()).Hidden);
            }

            // A place in it that is not there is told by what the system names what it is in.
            Assert.True(Led(new HiddenPlaces(fileSystem, [new IsolatedPath(temp.Combine("secrets", "gone"), Directory: true)]), temp.Combine("way", "gone", "x")).Hidden);

            var unnamed = new Named(path => path == temp.Combine("way") ? throw new IOException(path) : fileSystem.FinalPathAt(path));

            Assert.Equal((temp.Combine("way", "key.env"), true), Led(new HiddenPlaces(unnamed, [new IsolatedPath(temp.Combine("others"), Directory: true)]), temp.Combine("way", "key.env")));

            if (TestLinks.Try(() => File.CreateSymbolicLink(temp.Combine("file"), TestLinks.OnItsVolume(temp.Combine("secrets", "key.env")))))
            {
                Assert.True(Led(new HiddenPlaces(fileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]), temp.Combine("file")).Hidden);
                Assert.False(Led(new HiddenPlaces(fileSystem, [new IsolatedPath(temp.Combine("others"), Directory: true)]), temp.Combine("file")).Hidden);
            }
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(temp.Combine("way"));
        }
    }

    /// <summary>Where <paramref name="path"/> leads, and whether that is hidden, as of now.</summary>
    private static (string Path, bool Hidden) Led(HiddenPlaces places, string path, bool itself = false)
        => places.Of(path, itself, new object()) is var place ? (place.Path, place.Hidden) : default;

    /// <summary>A file system that names what is at a path as the test says, and which paths were asked about.</summary>
    private sealed class Named(Func<string, string> name) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        /// <summary>Each path that was asked about, for a directory or a file.</summary>
        public List<string> Asked { get; } = [];

        /// <summary>Each that was asked about for a file.</summary>
        public List<string> Files { get; } = [];

        /// <summary>A path whose links cannot be followed.</summary>
        public string? Unfollowed { get; set; }

        public override bool DirectoryExists(string path)
        {
            Asked.Add(path);

            return base.DirectoryExists(path);
        }

        public override bool FileExists(string path)
        {
            Files.Add(path);

            return base.FileExists(path);
        }

        public override string FinalPathAt(string path) => name(path);

        public override string ResolveLinks(string path) => path == Unfollowed ? throw new IOException(path) : base.ResolveLinks(path);
    }

    /// <summary>A file system that says nothing of another machine, and which paths it was asked of.</summary>
    private sealed class Answering() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public List<string> Asked { get; } = [];

        public override bool DirectoryExists(string path) => Told(path) && base.DirectoryExists(path);

        public override bool FileExists(string path) => Told(path) && base.FileExists(path);

        private bool Told(string path)
        {
            Asked.Add(path);

            return !path.StartsWith(@"\\", StringComparison.Ordinal);
        }
    }
}
