using System.Runtime.Versioning;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using Microsoft.Win32.SafeHandles;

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
    /// A link whose target this process may not read cannot be followed by the walk, though the system can still follow it:
    /// what is through it raises as a link that leads to no place this walk can follow does, naming the link alone - never a
    /// hidden place, which the system does not hide - and the link itself is there as itself. The system's refusal is stood
    /// in for by the double, as no link on disk can be made that this process may not read where it may read all beside it.
    /// </summary>
    [Fact]
    public void ALinkThatCannotBeRead_CannotBeFollowed_AndIsThereItself()
    {
        using var temp = new TempDirectory();
        var way = temp.Combine("way");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        TestLinks.DirectoryLink(way, temp.Combine("secrets"));

        var places = new HiddenPlaces(new Named(path => path, unreadable: way), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal(
            $"The link at '{way}' leads to no place that can be followed.",
            Assert.Throws<IOException>(() => Led(places, temp.Combine("way", "key.env"))).Message);
        Assert.Equal((way, false), Led(places, way, itself: true));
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
            => hidden.Of(temp.Combine(names), itself) is var place ? (place.Path, place.Hidden) : default;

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
    /// Where a link leads is worked out again each time a path is asked about, though nothing has run since: what isolated
    /// work leaves running, and another leg's work, put a link on the way whenever they like. Links that lead round to each
    /// other are told, and never followed for ever.
    /// </summary>
    [Fact]
    public void WhereALinkLeads_IsWorkedOutAgain_EachTimeAPathIsAskedAbout()
    {
        using var temp = new TempDirectory();
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Directory.CreateDirectory(temp.Combine("secrets"));
        Directory.CreateDirectory(temp.Combine("way"));
        Assert.Equal((temp.Combine("way", "key.env"), false), Led(hidden, temp.Combine("way", "key.env")));

        Directory.Delete(temp.Combine("way"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        Assert.Equal((temp.Combine("secrets", "key.env"), true), Led(hidden, temp.Combine("way", "key.env")));

        // As where a link that was followed leads is.
        Directory.CreateDirectory(temp.Combine("plain"));
        TestLinks.DirectoryLink(temp.Combine("aside"), temp.Combine("plain"));
        Assert.Equal((temp.Combine("plain", "x"), false), Led(hidden, temp.Combine("aside", "x")));

        TestLinks.RemoveDirectoryLink(temp.Combine("aside"));
        TestLinks.DirectoryLink(temp.Combine("aside"), temp.Combine("secrets"));
        Assert.Equal((temp.Combine("secrets", "x"), true), Led(hidden, temp.Combine("aside", "x")));

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(temp.Combine("a"), temp.Combine("b"));
            Directory.CreateSymbolicLink(temp.Combine("b"), temp.Combine("a"));
        });
        Assert.Contains("form a cycle", Assert.Throws<LinkCycleException>(() => hidden.Of(temp.Combine("a", "x"), itself: false)).Message, StringComparison.Ordinal);
        Assert.False(hidden.Of(temp.Combine("a"), itself: true).Hidden);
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
    /// What a path ends at, and each directory on the way to it, is asked about each time the path is: nothing that was
    /// asked before stands for what is there now.
    /// </summary>
    [Fact]
    public void WhatAPathEndsAt_AndEachDirectoryOnTheWay_AreAskedAboutEachTime()
    {
        using var temp = new TempDirectory();
        var named = new Named(path => path);
        var places = new HiddenPlaces(named, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var file = temp.WriteFile(Path.Combine("src", "app.cpp"), "app");

        foreach (var _ in new[] { 1, 2 })
        {
            Assert.False(places.Of(file, itself: false).Hidden);
        }

        Assert.Equal((2, 2), (named.Asked.Count(path => path == file), named.Asked.Count(path => path == temp.Combine("src"))));
    }

    /// <summary>
    /// A path is walked once for each question, each name of it opened once, in the directory held before it: what it costs
    /// grows as the path does, however deep it is.
    /// </summary>
    [Fact]
    public void EachNameOfAPath_IsOpenedOnce_ForEachQuestion()
    {
        using var temp = new TempDirectory();
        var named = new Named(path => path);
        var places = new HiddenPlaces(named, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        string[] names = [.. Enumerable.Range(0, 40).Select(one => "d" + one)];
        var file = temp.WriteFile(Path.Combine([.. names, "file.txt"]), "file");

        Assert.False(places.Of(file, itself: false).Hidden);

        var below = named.Asked.Where(path => path.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToList();

        Assert.Equal(names.Length + 1, below.Count);
        Assert.Equal(below.Count, below.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// A link met again in one walk, through others that lead through it, is followed once: links that each lead through the
    /// one before twice are read once each, where following each again would read the first as many times as they double.
    /// Windows takes a <c>..</c> out of what a link says before it follows it, so no walk there meets one link twice
    /// (<see cref="EachNameOfAPath_IsOpenedOnce_ForEachQuestion"/>).
    /// </summary>
    [Fact]
    public void ALinkMetAgainInOneWalk_IsFollowedOnce()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a .. out of what a link says, so no walk meets a link twice; see the test of names opened once.");

        using var temp = new TempDirectory();
        var named = new Named(path => path);
        var places = new HiddenPlaces(named, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        const int Links = 12;

        Directory.CreateDirectory(temp.Combine("d"));
        Directory.CreateSymbolicLink(temp.Combine("l0"), "d");

        for (var link = 1; link <= Links; link++)
        {
            Directory.CreateSymbolicLink(temp.Combine("l" + link), $"l{link - 1}/../l{link - 1}");
        }

        Assert.Equal((temp.Combine("d", "x"), false), Led(places, temp.Combine("l" + Links, "x")));
        Assert.Equal(Links + 1, named.Links.Count);
    }

    /// <summary>
    /// A name that Windows keeps before another and takes for another where it ends a path - one ending in a space - is
    /// hidden, and nothing is asked of what is there: asked by itself, Windows takes the space off and opens the link of the
    /// name without it, which leads where nothing judged, to another machine or a device. A name that Windows changes before
    /// another too is followed as the name it makes of it. On Linux and macOS every name is as it is spelt
    /// (<see cref="AFileByItsNumber_IsHidden_AndAColonIsNoStream_OnLinuxAndMacOs"/>).
    /// </summary>
    [Fact]
    public void ANameTheSystemTakesForAnother_IsHidden_AndNothingIsAskedOfIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes a dot or a space off the end of a name; see the test of names on Linux and macOS.");

        using var temp = new TempDirectory();
        var opened = new List<string>();
        var named = new Named(path =>
        {
            opened.Add(path);
            return path;
        });
        var places = new HiddenPlaces(named, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Directory.CreateDirectory(temp.Combine("plain"));
        TestLinks.Junction(temp.Combine("a"), temp.Combine("plain"));

        Assert.Equal((temp.Combine("a ", "key.env"), true), Led(places, temp.Combine("a ", "key.env")));

        foreach (var spelt in new[] { "a. ", "a..", "a.", "a", "a  " })
        {
            // As Windows itself makes the path whole: a name it leaves before another as it is spelt is hidden, and one it
            // makes the link's own name is followed.
            var whole = Path.GetFullPath(temp.Combine(spelt, "key.env"));
            var kept = Path.GetFileName(Path.GetDirectoryName(whole))!;

            Assert.Equal(kept == "a" ? (temp.Combine("plain", "key.env"), false) : (whole, true), Led(places, temp.Combine(spelt, "key.env")));
        }

        Assert.DoesNotContain(named.Asked.Concat(named.Files).Concat(opened), path => path.EndsWith(' ') || path.EndsWith('.'));
    }

    /// <summary>
    /// On macOS a place on the data volume is below that volume's own name and what holds it - <c>/System/Volumes/Data</c>,
    /// <c>/System/Volumes</c> and <c>/System</c> - as it is below its own name's parents: a directory that a link leads to
    /// there keeps the places in it out of every list, and nothing else does. Windows names no such volume
    /// (<see cref="APlace_IsTheSame_HoweverItIsSpelt"/>).
    /// </summary>
    [Fact]
    public void TheDataVolume_AndWhatHoldsIt_HoldEachPlaceOnIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows names no data volume of macOS's; see the test of spellings on every system.");

        using var temp = new TempDirectory();
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        foreach (var holder in new[] { "/System/Volumes/Data", "/System/Volumes/Data/", "/System/Volumes", "/System", "/" })
        {
            Assert.True(places.AnyBelow(holder), holder);
        }

        foreach (var other in new[] { "/System/Volumes/Database", "/System/Library", "/Systems", temp.Combine("secrets") })
        {
            Assert.False(places.AnyBelow(other), other);
        }

        Assert.Null(places.Holding("/System/Volumes/Data"));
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
    /// A link that says what no path does, as a stream of a file, leads to no place the walk can follow: what is through it
    /// raises, naming the link alone, as the walk by paths raises - never a hidden place, which the system, following it,
    /// does not hide. The link itself is there.
    /// </summary>
    [Fact]
    public void ALinkToNoPlace_CannotBeFollowed_AndIsThereItself()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only a link on Windows leads to a stream.");

        using var temp = new TempDirectory();
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("odd"), "note.txt:stream"));

        var nowhere = $"The link at '{temp.Combine("odd")}' leads to no place that can be followed.";

        Assert.Equal(nowhere, Assert.Throws<IOException>(() => Led(places, temp.Combine("odd"))).Message);
        Assert.Equal(nowhere, Assert.Throws<IOException>(() => Led(places, temp.Combine("odd", "x"))).Message);
        Assert.Equal((temp.Combine("odd"), false), Led(places, temp.Combine("odd"), itself: true));
    }

    /// <summary>
    /// What is further down than the system looks up at once is walked a name at a time as any path is, each name in the
    /// directory held before it: a link there to a hidden place is told from one to any other, and what it leads to is
    /// the system's own path to it. Windows bounds no path it walks so (<see cref="WhereAPathLeads_IsToldAsFarAsAHiddenPlace"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatIsTooFarDownToLookUpAtOnce_IsWalkedANameAtATime()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only Linux and macOS bound the path they look up at once; see the test of where a path leads.");

        using var temp = new TempDirectory();
        using var deep = new DeepLink(temp, temp.WriteFile(Path.Combine("secrets", "key.env"), "key"));
        using var other = new TempDirectory();
        using var plain = new DeepLink(other, other.WriteFile("plain.txt", "plain"));
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal("key", File.ReadAllText(deep.Link));
        Assert.Equal((temp.Combine("secrets", "key.env"), true), Led(places, deep.Link));
        Assert.True(Led(places, temp.Combine("near")).Hidden);
        Assert.False(Led(places, temp.Combine("half")).Hidden);
        Assert.Equal((other.Combine("plain.txt"), false), Led(places, plain.Link));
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
    /// A short name of a hidden directory is hidden: the directory a walk opens by it is told by the name the system gives
    /// it, which is the hidden one's. macOS takes other spellings for a name too
    /// (<see cref="IsolatedFilesTests.OnMacOs_WhatIsHidden_IsHiddenByEachNameThatTheSystemTakesForIt"/>).
    /// </summary>
    [Fact]
    public void AShortNameOfAHiddenDirectory_IsHiddenByWhatTheSystemNamesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives what is there a short name; see the test of macOS's spellings.");

        using var temp = new TempDirectory();
        var secrets = temp.Combine("secrets-named-long");

        temp.WriteFile(Path.Combine("secrets-named-long", "key.env"), "key");

        var shortName = Path.GetFileName(TestLinks.ShortOf(secrets) ?? string.Empty);

        Assert.SkipUnless(shortName.Contains('~', StringComparison.Ordinal), "This volume makes no short names.");

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(secrets, Directory: true)]);

        Assert.Equal((temp.Combine(shortName, "key.env"), true), Led(places, temp.Combine(shortName, "key.env")));
        Assert.True(Led(places, temp.Combine(shortName)).Hidden);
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

        Assert.Equal(held, new HiddenPlaces(fileSystem, []).Of(path, itself: true).Hidden);
        Assert.DoesNotContain(fileSystem.Asked, asked => asked.Contains("machine", StringComparison.Ordinal));

        // Nor one that the isolation's own places are on, where its name says so.
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\share", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\other", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\?\UNC\machine.invalid\share", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\?\unc\machine.invalid\share", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\?\UNC\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\share", itself: true).Hidden);
    }

    /// <summary>
    /// A '..' at a share the walk holds stays there, the share read as every root is read: this machine's own by a device's
    /// prefix and 'unc' in lower case, which .NET's own reading takes for the directory a machine's name is in, where the
    /// isolation's own places are on it.
    /// </summary>
    [Fact]
    public void ADotDotAtAShareHeld_StaysAtThatShare()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a share by a device's prefix.");
        Assert.SkipUnless(Directory.Exists(@"\\localhost\C$"), "This machine shares no drive by its own name.");

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, [], [@"\\localhost\C$\tree"]);

        Assert.Equal((@"\\?\unc\localhost\C$", false), places.Of(@"\\?\unc\localhost\C$\..", itself: true));
    }

    /// <summary>
    /// On Windows a drive letter is another machine's unless its device is a disk's as Windows names one: a letter the user
    /// mapped to a share, one behind a device the tool cannot tell, and one with no device. A path by it is hidden as it is
    /// spelt, and its root is never held. The share a mapped one names is the machine's as its own name is, so the isolation's
    /// own places on it are not beyond it by either spelling, and the letter's root is then asked for as any path's is. A
    /// letter of a volume of this machine is no machine's. What the device is linked to is asked of a double, and a root but
    /// the test's own volume is refused before anything is asked of it: no drive is mapped by a test, and no share is reached.
    /// </summary>
    [Fact]
    public void ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows links a drive letter to a device; see SpeltPathTests.ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks.");

        using var temp = new TempDirectory();
        var fileSystem = new Answering(home: Path.GetPathRoot(temp.Path)!);
        string? Device(string letter)
            => letter.Equals("Z:", StringComparison.OrdinalIgnoreCase) ? @"\Device\LanmanRedirector\;Z:0\machine.invalid\share"
                : letter.Equals("Y:", StringComparison.OrdinalIgnoreCase) ? @"\Device\HarddiskVolume9"
                : letter.Equals("W:", StringComparison.OrdinalIgnoreCase) ? @"\Device\VendorDisk\Volume0"
                : null;

        Assert.True(new HiddenPlaces(fileSystem, [], dosDevice: Device).Of(@"Z:\Users\me\notes.txt", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, [], dosDevice: Device).Of("Z:notes.txt", itself: true).Hidden);

        // A device the tool cannot tell, and a letter with none: another machine's too, by what each is called.
        Assert.True(new HiddenPlaces(fileSystem, [], dosDevice: Device).Of(@"W:\a.txt", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, [], dosDevice: Device).Of(@"Q:\a.txt", itself: true).Hidden);
        Assert.Empty(fileSystem.Asked);

        // The isolation's own share, by the letter or by the share's own name: not beyond it, and the letter's root asked for as any path's is.
        Assert.False(new HiddenPlaces(fileSystem, [], [@"Z:\tree"], dosDevice: Device).Of(@"Z:\tree\a.txt", itself: true).Hidden);
        Assert.Equal([@"Z:\"], fileSystem.Asked);
        fileSystem.Asked.Clear();

        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\SHARE\tree"], dosDevice: Device).Of(@"Z:\tree\a.txt", itself: true).Hidden);
        Assert.Equal([@"Z:\"], fileSystem.Asked);
        fileSystem.Asked.Clear();

        // The share's root itself, as the runtime spells it, is the same share.
        Assert.False(new HiddenPlaces(fileSystem, [], [@"\\machine.invalid\share\"], dosDevice: Device).Of(@"Z:\tree\a.txt", itself: true).Hidden);
        Assert.Equal([@"Z:\"], fileSystem.Asked);
        fileSystem.Asked.Clear();

        // Another share of that machine is beyond it, and its root never held.
        Assert.True(new HiddenPlaces(fileSystem, [], [@"Z:\tree"], dosDevice: Device).Of(@"\\machine.invalid\other\a.txt", itself: true).Hidden);
        Assert.Empty(fileSystem.Asked);

        // A letter of a volume of this machine is no machine's: followed, its root asked for.
        Assert.False(new HiddenPlaces(fileSystem, [], [@"Z:\tree"], dosDevice: Device).Of(@"Y:\a.txt", itself: true).Hidden);
        Assert.Equal([@"Y:\"], fileSystem.Asked);
    }

    /// <summary>
    /// On Linux a path under <c>/proc</c> or <c>/sys</c> is a device's, as a share of another machine is on Windows: hidden
    /// as it is spelt, and no root held for it - not this process's own environment, nor another's, is ever reached by a name
    /// the work wrote. <c>/dev</c> is not: its <c>null</c> is followed as any path is. No root is held by the test: one asked
    /// for is refused and recorded.
    /// </summary>
    [Fact]
    public void OnLinux_APathUnderProcOrSys_IsADevices_AndIsFollowedNowhere()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux mounts /proc and /sys; see SpeltPathTests.OnLinux_TheKernelFileSystems_AreADevices.");

        var fileSystem = new Refusing();

        Assert.True(new HiddenPlaces(fileSystem, []).Of("/proc/1/environ", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, []).Of("/proc/self/fd/0", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, []).Of("/proc", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, []).Of("/sys/kernel/vmcoreinfo", itself: true).Hidden);
        Assert.Empty(fileSystem.Asked);

        Assert.False(new HiddenPlaces(fileSystem, []).Of("/dev/null", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, []).Of("/procraft/x", itself: true).Hidden);
        Assert.Equal(["/", "/"], fileSystem.Asked);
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

                Assert.Equal(held, places.Of(temp.Combine("way", "key.env"), itself: false).Hidden);
                Assert.Equal(held, places.Of(temp.Combine("way"), itself: true).Hidden);
            }

            // A place in it that is not there is told by what the system names what it is in.
            Assert.True(Led(new HiddenPlaces(fileSystem, [new IsolatedPath(temp.Combine("secrets", "gone"), Directory: true)]), temp.Combine("way", "gone", "x")).Hidden);

            // Held by its number, a volume the system does not name.
            var unnamed = new Named(path => path.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase) ? throw new IOException(path) : fileSystem.FinalPathAt(path));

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

    /// <summary>
    /// Below a volume reached by its number - held by that number, and spelt by the name the system gives it - what a link
    /// says from where it is is told from that name, from which the walk makes it whole, and not from the number, by which
    /// Windows takes nothing off a name: so a link there that says a name with a dot at its end leads to no place that can
    /// be followed, as anywhere else, and the walk never reads the entry that name without its dot is. The link is a
    /// stand-in, which no test needs a privilege to make: an entry the system says is a symbolic link saying <c>a.</c>.
    /// </summary>
    [Fact]
    public void BelowAVolumeByItsNumber_WhatALinkSays_IsToldFromTheNameTheWalkMakesItWholeFrom()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reaches a volume by its number.");

        using var temp = new TempDirectory();
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, new Saying("link", "a.")), []);

        temp.WriteFile(Path.Combine("volume", "a"), "a");
        TestLinks.Junction(temp.Combine("way"), TestLinks.OnItsVolume(temp.Combine("volume")));

        try
        {
            Assert.Equal(
                $"The link at '{temp.Combine("volume", "link")}' leads to no place that can be followed.",
                Assert.Throws<IOException>(() => places.Of(temp.Combine("way", "link"), itself: false)).Message);
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(temp.Combine("way"));
        }
    }

    /// <summary>Where <paramref name="path"/> leads, and whether that is hidden, as of now.</summary>
    private static (string Path, bool Hidden) Led(HiddenPlaces places, string path, bool itself = false)
        => places.Of(path, itself) is var place ? (place.Path, place.Hidden) : default;

    /// <summary>
    /// A file system that names what is at a path as the test says - what a walk holds, by the path it reached it by, and a
    /// place by its path - and which paths a walk passed through, or named as files; and whose link at one path of the
    /// test's choice is one this process may not read the target of.
    /// </summary>
    private sealed class Named : HeldThrough
    {
        private readonly Func<string, string> _name;
        private readonly Naming _native;

        /// <summary>Makes one that names each path as <paramref name="name"/> says, with one link whose target cannot be read.</summary>
        /// <param name="name">How each is named, by the path it was reached by.</param>
        /// <param name="unreadable">The link whose target cannot be read; none where null.</param>
        public Named(Func<string, string> name, string? unreadable = null)
            : this(name, new Naming(name, unreadable))
        {
        }

        private Named(Func<string, string> name, Naming native)
            : base(new HarnessFactory().FileSystem, native)
        {
            _name = name;
            _native = native;
        }

        /// <summary>Each path a walk opened to pass through, a directory or what stood there instead.</summary>
        public List<string> Asked => _native.Asked;

        /// <summary>Each a walk named as a file.</summary>
        public List<string> Files => _native.Files;

        /// <summary>Each link a walk read.</summary>
        public List<string> Links => _native.Links;

        /// <summary>A path whose links cannot be followed.</summary>
        public string? Unfollowed { get; set; }

        public override string FinalPathAt(string path) => _name(path);

        public override string ResolveLinks(string path) => path == Unfollowed ? throw new IOException(path) : base.ResolveLinks(path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it names what it holds as the test says, by the path it reached
    /// it by; and that the link at <paramref name="unreadable"/> is one whose target this process may not read.
    /// </summary>
    /// <param name="name">How each is named, by the path it was reached by.</param>
    /// <param name="unreadable">The link whose target cannot be read; none where null.</param>
    private sealed class Naming(Func<string, string> name, string? unreadable = null) : PassThroughNative
    {
        public List<string> Asked { get; } = [];

        public List<string> Files { get; } = [];

        public List<string> Links { get; } = [];

        public override LinkTarget? LinkAt(SafeFileHandle parent, string entry, string path)
        {
            Links.Add(path);

            return path == unreadable ? throw new UnauthorizedAccessException(path) : base.LinkAt(parent, entry, path);
        }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, string path)
        {
            Asked.Add(path);

            return base.OpenToPass(parent, entry, path);
        }

        public override string NameAt(SafeFileHandle parent, string entry, string path)
        {
            Files.Add(path);

            return name(path);
        }

        public override string FinalPathOf(SafeFileHandle handle, string path) => name(path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the entry <paramref name="link"/>, in whichever directory it
    /// is asked of, is a symbolic link that says <paramref name="says"/> from where it is, read by the one reader of what a
    /// link on Windows keeps, from where the walk says the link is.
    /// </summary>
    /// <param name="link">The entry's name.</param>
    /// <param name="says">What it says.</param>
    private sealed class Saying(string link, string says) : PassThroughNative
    {
        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, string path)
            => string.Equals(entry, link, StringComparison.Ordinal) ? HeldOpen.Not(PathKind.Link) : base.OpenToPass(parent, entry, path);

        public override LinkTarget? LinkAt(SafeFileHandle parent, string entry, string path)
            => string.Equals(entry, link, StringComparison.Ordinal)
                ? WindowsLinks.Parse(WindowsLinksTests.Data(WindowsLinksTests.SymbolicLink, says, flags: 1), path)
                : base.LinkAt(parent, entry, path);
    }

    /// <summary>A file system that holds no root - so that none of what a test names is ever reached - and says which it was asked to hold.</summary>
    private sealed class Refusing() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public List<string> Asked { get; } = [];

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Asked.Add(anchor);

            throw new IOException(anchor);
        }
    }

    /// <summary>
    /// A file system that asks nothing of another machine, and which places it was asked to hold: a share's root by its
    /// name, and - where <paramref name="home"/> is given - every root but that one, a letter's among them, which no test
    /// maps and none may reach.
    /// </summary>
    /// <param name="home">The one root to hold, the test's own volume; null to hold each but a share's.</param>
    private sealed class Answering(string? home = null) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public List<string> Asked { get; } = [];

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Asked.Add(anchor);

            return anchor.StartsWith(@"\\", StringComparison.Ordinal) || (home is not null && !string.Equals(anchor, home, StringComparison.OrdinalIgnoreCase))
                ? throw new IOException(anchor)
                : base.Hold(anchor, directory, make, asked);
        }
    }
}
