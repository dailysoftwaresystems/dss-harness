using System.Runtime.Versioning;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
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
        var hidden = new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [secrets, new IsolatedPath(file, Directory: false)]);

        foreach (var held in new[] { secret, temp.Combine("secrets"), temp.Combine("secrets", "none.txt"), temp.Combine("SECRETS", "key.env"), temp.Combine("other", "..", "secrets", "key.env") })
        {
            Assert.Equal(secrets.Path, hidden.Holding(held));
        }

        Assert.Equal(file, hidden.Holding(file));
        Assert.Null(hidden.Holding(temp.Combine("secrets-more", "note.txt")));
        Assert.Null(hidden.Holding(temp.Path));
        Assert.Null(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Holding(secret));
        Assert.Equal((true, false, false), (hidden.AnyBelow(temp.Path), hidden.AnyBelow(secrets.Path), hidden.AnyBelow(temp.Combine("secrets-more"))));
        Assert.Equal(
            temp.Combine("secrets", "inner"),
            new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [secrets, new IsolatedPath(temp.Combine("secrets", "inner"), Directory: true)])
                .Holding(temp.Combine("secrets", "inner", "key.env")));

        TestLinks.DirectoryLink(temp.Combine("way"), secrets.Path);
        Assert.Equal(temp.Combine("way"), new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("way"), Directory: true)]).Holding(secret));
    }

    /// <summary>
    /// A place holds what is in it however either is spelt: with a separator at its end, in another letter case where what
    /// is above it is asked about, in another Unicode form or folded in full - which the runtime's ignore-case comparison
    /// tells apart - on every system, as a file system may find a name so where its own does not (<see cref="PathCase.Refusing"/>),
    /// and on macOS on the volume that a home is on.
    /// </summary>
    [Fact]
    public void APlace_IsTheSame_HoweverItIsSpelt()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var place = temp.Combine("secrets");
        var ended = place + Path.DirectorySeparatorChar;

        Assert.Equal(place, new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]).Holding(ended));
        Assert.Equal(ended, new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(ended, Directory: true)]).Holding(temp.Combine("secrets", "key.env")));
        Assert.True(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]).AnyBelow(temp.Path.ToUpperInvariant()));

        var composed = temp.Combine("Straße-Café");
        var unicode = new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(composed, Directory: true)]);

        Assert.Equal(composed, unicode.Holding(temp.Combine("STRASSE-CAFÉ", "key.env")));
        Assert.Null(unicode.Holding(temp.Combine("STRASSE-CAFE", "key.env")));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(place, new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]).Holding("/System/Volumes/Data" + place + "/key.env"));
            Assert.Null(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]).Holding("/System/Volumes/Database" + place));
        }
    }

    /// <summary>
    /// Which hidden place a path is in, and whether one is below a directory, is told in steps linear in the path's length
    /// (<see cref="LinearWork"/>), however many places there are and however deep: a path of n names in the place at its
    /// first, or in none, with a place beside each directory on its way, is one walk down the places' names along its own -
    /// never each directory it is in looked up, nor each place weighed.
    /// </summary>
    [Fact]
    public void WhichHiddenPlaceAPathIsIn_IsToldInStepsLinearInItsLength_HoweverManyPlacesAndHoweverDeep()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        LinearWork.Holds(size =>
        {
            var directories = new List<string> { Path.Join(root, "d") };

            while (directories.Count < size)
            {
                directories.Add(Path.Join(directories[^1], "d"));
            }

            var places = new HiddenPlaces(new Unasked(), WindowsDouble.Disks(), [new IsolatedPath(directories[0], Directory: true), .. directories.Select(directory => new IsolatedPath(directory + "x", Directory: true))]);
            var beside = new HiddenPlaces(new Unasked(), WindowsDouble.Disks(), [.. directories.Select(directory => new IsolatedPath(directory + "x", Directory: true))]);
            var path = Path.Join(directories[^1], "key.env");

            // The places made into their tree before what is counted.
            Assert.Equal(directories[0], places.Holding(path));
            Assert.Null(beside.Holding(path));

            return () =>
            {
                Assert.Equal(directories[0], places.Holding(path));
                Assert.Null(beside.Holding(path));
                Assert.Equal((true, false), (places.AnyBelow(directories[^2]), places.AnyBelow(path)));
            };
        }, 40);
    }

    /// <summary>
    /// Which keyed place a key is in is one walk down the places' tree along the key's names (<see cref="KeyedPlaces{T}"/>),
    /// told in steps linear in the key's length (<see cref="LinearWork"/>), however many places there are and however deep:
    /// a key of n names in the place at its first, or in none, with a place beside each name on its way - never a name of
    /// it looked up from the key's beginning.
    /// </summary>
    [Fact]
    public void WhichKeyedPlaceAKeyIsIn_IsToldInStepsLinearInItsLength_HoweverManyPlacesAndHoweverDeep()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        LinearWork.Holds(size =>
        {
            var directories = new List<string> { Path.Join(root, "d") };

            while (directories.Count < size)
            {
                directories.Add(Path.Join(directories[^1], "d"));
            }

            var beside = directories.Select(directory => KeyValuePair.Create(PathCase.Refusing(directory + "x"), directory + "x")).ToList();
            var places = new KeyedPlaces<string>([KeyValuePair.Create(PathCase.Refusing(directories[0]), directories[0]), .. beside]);
            var besideOnly = new KeyedPlaces<string>(beside);
            var key = PathCase.Refusing(Path.Join(directories[^1], "key.env"));

            return () => Assert.Equal((directories[0], (string?)null), (places.Holding(key), besideOnly.Holding(key)));
        }, 40);
    }

    /// <summary>
    /// The key of macOS's data volume, which every place is weighed by and a process makes once, is made in no step of the work that
    /// happens to weigh a path first (<see cref="RefusingPlaces"/>): red where it is, and the first count of a process that asks
    /// a policy holds its characters over every later one, so work linear in its input is counted as growing unevenly.
    /// </summary>
    [Fact]
    public void TheDataVolumesKey_IsNoStepOfTheWorkThatWeighsAPathFirst()
    {
        RefusingKey? made = null;

        Assert.Equal(0, DssHarness.Core.Work.Counted(() => made = RefusingPlaces.KeyedDataVolume()));
        Assert.Equal("/system/volumes/data", made!.Text);
    }

    /// <summary>
    /// A path is in a place where its names begin with the place's, as a check that refuses weighs a path
    /// (<see cref="PathCase.RefusingAtOrBelow"/>, over the hidden places' names, <see cref="RefusingPlaces"/>): two separators
    /// together are no name between them - which a path by a device's prefix keeps as it is spelt, where Windows makes no
    /// path whole - so a place spelt with them holds a path spelt without, and the other way round. Asked of the places as
    /// they are weighed, each by the spelling given: what spellings a hidden place has is the one reader's of them
    /// (<see cref="PlaceSpellings"/>), which reads a device's prefix as the place it names.
    /// </summary>
    [Fact]
    public void TwoSeparatorsTogether_AreNoNameBetweenThem_WhereAPathIsWeighed()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Linux and macOS make every path whole with no two separators together.");

        Assert.Equal(@"\\?\C:\a\\b", RefusingPlaces.Of([@"\\?\C:\a\\b"]).Holding(@"\\?\C:\a\b\key.env"));
        Assert.Equal(@"\\?\C:\a\b", RefusingPlaces.Of([@"\\?\C:\a\b"]).Holding(@"\\?\C:\a\\b\key.env"));
        Assert.Null(RefusingPlaces.Of([@"\\?\C:\a\b"]).Holding(@"\\?\C:\a\bc\key.env"));
    }

    /// <summary>
    /// A walk judges each step by its name and where the place above it stands, and makes no path's text but what it ends
    /// at (<see cref="WalkedPath"/>): where a path of n names leads, and that one through a hidden place at its end is
    /// hidden, are told in steps linear in the path however deep (<see cref="LinearWork"/>) - here where the system names
    /// no directory the walk holds, so each is told by its name.
    /// </summary>
    [Fact]
    public void AWalk_JudgesEachStepByItsName_InStepsLinearInThePath()
    {
        using var temp = new TempDirectory();

        // Below the temporary directory as the system names it, whose way may hold a link (macOS's /var).
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);

        LinearWork.Holds(size =>
        {
            var deepest = Path.Join([top, $"{size}", .. Enumerable.Repeat("d", size)]);
            Directory.CreateDirectory(deepest);
            var secret = Path.Join(deepest, "secret");
            var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, new Unnamed()), WindowsDouble.Disks(), [new IsolatedPath(secret, Directory: true)]);
            var open = Path.Join(deepest, "f");
            var hidden = Path.Join(secret, "key");

            // The places made into their tree before what is counted.
            Assert.Equal((open, false), places.Of(open, itself: false));

            return () =>
            {
                Assert.Equal((open, false), places.Of(open, itself: false));
                Assert.Equal((hidden, true), places.Of(hidden, itself: false));
            };
        }, 30);
    }

    /// <summary>
    /// A walk tells each place as the system names it a name at a time - a root by the name the system gives it, once; each
    /// directory entered by the name the one it is in keeps for it; a <c>..</c> by the place above the one told - so where a
    /// path of n names leads, that one through a hidden place at its end is hidden, and one handed the system as it stands
    /// that goes down and back up by <c>..</c> - which Linux and macOS take in the directory held, and Windows off the path
    /// first - are told in steps linear in the path however deep (<see cref="LinearWork"/>), the system asked one name a step.
    /// </summary>
    [Fact]
    public void AWalk_TellsEachPlaceByTheNameTheSystemKeeps_InStepsLinearInThePath()
    {
        using var temp = new TempDirectory();

        // Below the temporary directory as the system names it, whose way may hold a link (macOS's /var).
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);

        LinearWork.Holds(size =>
        {
            var deepest = Path.Join([top, $"{size}", .. Enumerable.Repeat("d", size)]);
            Directory.CreateDirectory(deepest);
            var secret = Path.Join(deepest, "secret");
            var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(secret, Directory: true)]);
            var open = Path.Join(deepest, "f");
            var hidden = Path.Join(secret, "key");
            var back = Path.Join([.. Enumerable.Repeat("..", size), .. Enumerable.Repeat("d", size), "f"]);

            // The places made into their tree before what is counted.
            Assert.Equal((open, false), places.Of(open, itself: false));

            return () =>
            {
                Assert.Equal((open, false), places.Of(open, itself: false));
                Assert.Equal((hidden, true), places.Of(hidden, itself: false));

                using var reach = places.Opened(back, deepest, _ => { });

                Assert.Equal((open, false), (reach.Path, reach.Hidden));
            };
        }, 30);
    }

    /// <summary>
    /// A <c>..</c> goes back to the directory the walk took at the place above, never asking the system's name for it nor
    /// beginning again from the root: a path that follows a link saying a whole path D names deep, and comes back up by
    /// <c>..</c>, n times over, is walked in opens linear in n and D (<see cref="LinearWork"/>) - where the link's text spells
    /// the way down otherwise than the system keeps it, as a volume blind to letter case takes it, too. Off Windows, which
    /// takes each <c>..</c> off with the name before it.
    /// </summary>
    [Fact]
    public void RepeatedWaysBackUp_AfterALinkSpeltOtherwise_OpenInStepsLinearInThePath()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes each '..' off with the name before it before a path is opened.");

        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);

        LinearWork.Grows(size =>
        {
            var deepest = Directory.CreateDirectory(Path.Join([top, $"{size}", .. Enumerable.Repeat("d", size)])).FullName;
            Directory.CreateDirectory(Path.Join(deepest, "t"));
            File.WriteAllText(Path.Join(deepest, "f"), "f");

            // The way down spelt in capitals where the volume finds a name in either case, as macOS's does by default.
            var spelt = Directory.Exists(Path.Join(top, $"{size}", "D")) ? Path.Join([top, $"{size}", .. Enumerable.Repeat("D", size), "t"]) : Path.Join(deepest, "t");
            Directory.CreateSymbolicLink(Path.Join(deepest, "l"), spelt);
            var counting = new CountingOpens();
            var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, counting), WindowsDouble.Disks(), [new IsolatedPath(Path.Join(top, "secrets"), Directory: true)]);
            var back = Path.Join([.. Enumerable.Repeat(Path.Join("l", ".."), size), "f"]);

            using var reach = places.Opened(back, deepest, _ => { });

            Assert.False(reach.Hidden);

            return counting.Opens;
        }, 30, "the opens of a walk back up after a link n times");
    }

    /// <summary>
    /// A walk from a borrowed start goes above it once, by the start's own path walked from its root - on Linux and macOS
    /// back up by each <c>..</c> after that to the directory it took there; on Windows, which takes each <c>..</c> a link
    /// says off the names of the directory the link is in, to where what is left leads - and the pass walks the start's path
    /// once: a link in a start n names deep that goes up n times by <c>..</c> and back down to a file beside it is walked
    /// and checked in opens linear in n (<see cref="LinearWork"/>) - never each <c>..</c> above the start walked from the
    /// root again, nor the start's path walked again for each place taken. On every system.
    /// </summary>
    [Fact]
    public void AWalkFromABorrowedStart_UpPastItAndBackDown_OpensInStepsLinearInItsDepth()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var top = files.ResolveLinks(temp.Path);

        LinearWork.Grows(size =>
        {
            var start = Directory.CreateDirectory(Path.Join([top, $"{size}", .. Enumerable.Repeat("d", size)])).FullName;
            File.WriteAllText(Path.Join(start, "f"), "f");
            TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Join(start, "l"), Path.Join([.. Enumerable.Repeat("..", size), .. Enumerable.Repeat("d", size), "f"])));
            var counting = new CountingOpens();
            var through = new HeldThrough(files, counting);
            var places = new HiddenPlaces(through, WindowsDouble.Disks(), [new IsolatedPath(Path.Join(top, "secrets"), Directory: true)]);
            using var held = through.Hold(start, start, make: false);

            using var reach = places.ReachFrom(held, start, start, "l");

            Assert.Equal((Path.Join(start, "f"), false), (reach.Path, reach.Hidden));

            return counting.Opens;
        }, 30, "the opens of a walk from a borrowed start up past it n times and back down");
    }

    /// <summary>
    /// A directory the walk took that is moved into a hidden place, removed, or swapped for another or a link while the walk holds what
    /// is below it is never judged where the walk took it: before the walk answers, every name it took is opened again from
    /// the directory above and told from every other as the one taken was, so the walk raises it as moved while it was
    /// judged - whether the walk goes on down through it or comes back up by <c>..</c>. Off Windows, which takes each
    /// <c>..</c> off with the name before it before a path is opened.
    /// </summary>
    /// <param name="spelt">The path handed the system, from the temporary directory.</param>
    /// <param name="change">What becomes of <c>plain/sub</c> once the walk holds it: moved into the hidden place, that and another made at its name, deleted, or put elsewhere and a link to the hidden place made at its name.</param>
    [Theory]
    [InlineData("plain/sub/y/../../../x", "moved")]
    [InlineData("plain/../plain/sub/y/../../../x", "moved")]
    [InlineData("plain/../plain/sub/y/../k", "moved")]
    [InlineData("plain/sub/y/k", "moved")]
    [InlineData("plain/sub/y/k", "swapped")]
    [InlineData("plain/sub/k", "deleted")]
    [InlineData("plain/sub/k", "linked")]
    public void ADirectoryChangedWhileTheWalkHoldsIt_IsRaisedAsMoved(string spelt, string change)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes each '..' off with the name before it before a path is opened.");

        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var sub = Directory.CreateDirectory(Path.Join(top, "plain", "sub", "y")).Parent!.FullName;
        File.WriteAllText(Path.Join(secrets, "x"), "key");
        File.WriteAllText(Path.Join(sub, "k"), "k");
        File.WriteAllText(Path.Join(sub, "y", "k"), "k");
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        var changed = false;

        // Once the walk holds 'sub' and looks a name up in it, 'sub' is changed, the walk still in it.
        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.Opened(spelt, top, place =>
            {
                if (!changed && place.Text == sub)
                {
                    Change(sub, change, secrets, top);
                    changed = true;
                }
            });
        });

        Assert.True(changed);
        Assert.Equal($"Where '{spelt}' leads cannot be told: '{sub}' moved while it was judged.", refused.Message);
    }

    /// <summary>
    /// What a <c>..</c> opens is held to the directory the walk took above as it is opened: where the directory the walk
    /// stands in is moved into a hidden place just as its <c>..</c> is opened, and moved back once it is, the <c>..</c> opened
    /// the hidden place, and the walk raises the directory as moved - never answers by the hidden place's handle, which the
    /// pass, finding every name where it was, would let through. Off Windows, which takes each <c>..</c> off with the name
    /// before it before a path is opened.
    /// </summary>
    [Fact]
    public void WhatAWayBackUpOpens_IsTheDirectoryTakenAbove_ThoughTheOneBelowMovesAndMovesBackAsItIsOpened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes each '..' off with the name before it before a path is opened.");

        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var y = Directory.CreateDirectory(Path.Join(top, "plain", "sub", "y")).FullName;
        var sub = Path.GetDirectoryName(y)!;
        File.WriteAllText(Path.Join(secrets, "k"), "key");
        File.WriteAllText(Path.Join(sub, "k"), "k");
        Directory.CreateSymbolicLink(Path.Join(top, "plain", "l"), Path.Join("sub", "y", ".."));
        var racing = new Racing("..", sub, 1, () => Directory.Move(y, Path.Join(secrets, "y")), () => Directory.Move(Path.Join(secrets, "y"), y));
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, racing), WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        var spelt = Path.Join("plain", "l", "k");

        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.Opened(spelt, top, _ => { });
        });

        Assert.True(racing.Ran);
        Assert.Equal($"Where '{spelt}' leads cannot be told: '{y}' moved while it was judged.", refused.Message);
    }

    /// <summary>
    /// A name the walk steps down to again is held to the directory it took there first, as it is opened: where another is
    /// swapped in at the name just as it is opened again, and swapped out once it is, the walk raises the name as moved -
    /// never answers by the other's handle, which the pass, finding the first back at the name, would let through. Off
    /// Windows, which takes each <c>..</c> off with the name before it before a path is opened.
    /// </summary>
    [Fact]
    public void ANameSteppedDownToAgain_IsTheDirectoryTakenThereFirst_ThoughAnotherIsSwappedInAndOutAsItIsOpened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes each '..' off with the name before it before a path is opened.");

        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var a = Directory.CreateDirectory(Path.Join(top, "plain", "a")).FullName;
        var (away, other) = (Path.Join(top, "away"), Directory.CreateDirectory(Path.Join(top, "other")).FullName);
        File.WriteAllText(Path.Join(a, "k"), "k");
        File.WriteAllText(Path.Join(other, "k"), "key");

        // The other put at the name as it is opened again, and the first put back once it is.
        var racing = new Racing(
            "a",
            a,
            2,
            () =>
            {
                Directory.Move(a, away);
                Directory.Move(other, a);
            },
            () =>
            {
                Directory.Move(a, other);
                Directory.Move(away, a);
            });
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, racing), WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        var spelt = Path.Join("plain", "a", "..", "a", "k");

        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.Opened(spelt, top, _ => { });
        });

        Assert.True(racing.Ran);
        Assert.Equal($"Where '{spelt}' leads cannot be told: '{a}' moved while it was judged.", refused.Message);
    }

    /// <summary>
    /// A file a walk opens to read where it took a directory before is held to that directory as it is opened, and raised
    /// as moved: where a file is put at the name just as the walk steps to it again, and the directory put back once the
    /// file is opened, the walk never answers with the file, which the pass, finding the directory back, would let through.
    /// Off Windows, which takes each <c>..</c> off with the name before it before it follows a link.
    /// </summary>
    [Fact]
    public void AFileReadWhereTheWalkTookADirectory_IsRaisedAsMoved_ThoughTheDirectoryIsBackWhenTheWalkAnswers()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes each '..' off with the name before it before it follows a link.");

        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var d = Directory.CreateDirectory(Path.Join(top, "plain", "d")).FullName;
        var away = Path.Join(top, "away");
        var link = Path.Join(top, "plain", "l");
        Directory.CreateSymbolicLink(link, Path.Join("d", "..", "d"));
        var racing = new Racing(
            "d",
            d,
            2,
            () =>
            {
                Directory.Move(d, away);
                File.WriteAllText(d, "key");
            },
            () => { },
            () =>
            {
                File.Delete(d);
                Directory.Move(away, d);
            });
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, racing), WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);

        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.Read(link);
            reach.Opened?.Dispose();
        });

        Assert.True(racing.Ran);
        Assert.Equal($"Where '{link}' leads cannot be told: '{d}' moved while it was judged.", refused.Message);
    }

    /// <summary>Changes the directory <paramref name="sub"/>, which holds a file <c>k</c> and a directory <c>y</c> holding one, as <paramref name="change"/> says.</summary>
    private static void Change(string sub, string change, string secrets, string top)
    {
        switch (change)
        {
            case "moved":
                Directory.Move(sub, Path.Join(secrets, "sub"));
                break;
            case "swapped":
                Directory.Move(sub, Path.Join(secrets, "sub"));
                Directory.CreateDirectory(Path.Join(sub, "y"));
                break;
            case "deleted":
                File.Delete(Path.Join(sub, "y", "k"));
                Directory.Delete(Path.Join(sub, "y"));
                File.Delete(Path.Join(sub, "k"));
                Directory.Delete(sub);
                break;
            default:
                Directory.Move(sub, Path.Join(top, "away"));
                Directory.CreateSymbolicLink(sub, secrets);
                break;
        }
    }

    /// <summary>
    /// A directory no open the system offers this process holds, with names still below it in a path handed the system as
    /// it stands, is raised, naming it, as one in a path asked about whole is: never walked past as it is spelt, as the
    /// system may still pass through it and follow a link below.
    /// </summary>
    [Fact]
    public void ADirectoryNoOpenHolds_InAPathHandedTheSystem_IsRaised_NamingIt()
    {
        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var barred = Directory.CreateDirectory(Path.Join(top, "a", "b", "c")).Parent!.FullName;
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, new Unopened(barred)), WindowsDouble.Disks(), []);
        var spelt = Path.Join("b", "c");

        var refused = Assert.Throws<UntoldPathException>(() =>
        {
            using var reach = places.Opened(spelt, Path.Join(top, "a"), _ => { });
        });

        Assert.Equal($"Where '{spelt}' leads cannot be told past '{barred}', which is a directory this process may not pass through, so a link past it cannot be followed.", refused.Message);
    }

    /// <summary>
    /// Above a directory a walk borrowed and began at, where the walk took nothing, a <c>..</c> leads to the place the
    /// start's own path is in, walked to from its root as any path is - the system never asked to name it, nor what a
    /// <c>..</c> out of the start opens - and the start checked to stand in it by its name: answered where it does, and
    /// raised as moved where the start was moved with its name since it was judged, never judged where its path says. Where
    /// the start is moved into the hidden place just as a <c>..</c> out of it would open, and back once it would, what is
    /// read above is still the place its path says. On every system: on Windows the <c>..</c> a link says is taken off the
    /// names of the directory the link is in, and what is left walked to as the start's own path is, from its root.
    /// </summary>
    [Fact]
    public void AboveADirectoryAWalkBorrowed_TheWayBackUpIsItsOwnPath_TheStartCheckedToStandInIt()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var top = files.ResolveLinks(temp.Path);
        var plain = Path.Join(top, "plain");
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var sub = Directory.CreateDirectory(Path.Join(plain, "sub")).FullName;
        File.WriteAllText(Path.Join(plain, "x"), "x");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Join(sub, "up"), Path.Join("..", "x")));
        var places = new HiddenPlaces(files, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        using var held = files.Hold(sub, sub, make: false);

        using (var reach = places.ReachFrom(held, sub, sub, "up"))
        {
            Assert.Equal((Path.Join(plain, "x"), false), (reach.Path, reach.Hidden));
        }

        // The start moved, with its name, into the hidden place: the way back up by its path finds it no longer there.
        Directory.Move(sub, Path.Join(secrets, "sub"));

        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.ReachFrom(held, sub, sub, "up");
        });

        Assert.Equal($"Where '{Path.Join(sub, "up")}' leads cannot be told: '{sub}' moved while it was judged.", refused.Message);

        // Back at its path, and a file of the same name in the hidden place: one the start is moved into just as a '..' out of
        // it would open, and moved back out of once it would.
        Directory.Move(Path.Join(secrets, "sub"), sub);
        File.WriteAllText(Path.Join(secrets, "x"), "key");
        var racing = new Racing("..", plain, 1, () => Directory.Move(sub, Path.Join(secrets, "sub")), () => Directory.Move(Path.Join(secrets, "sub"), sub));
        var through = new HeldThrough(files, racing);
        using var start = through.Hold(sub, sub, make: false);

        using (var reach = new HiddenPlaces(through, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]).ReachFrom(start, sub, sub, "up"))
        {
            Assert.Equal((Path.Join(plain, "x"), false), (reach.Path, reach.Hidden));

            using var read = new StreamReader(reach.Parent!.OpenRead(reach.Name!));

            Assert.Equal("x", read.ReadToEnd());
        }

        Assert.False(racing.Ran);
    }

    /// <summary>
    /// A directory a walk borrowed and began at, moved with its name into a hidden place since it was judged, is raised as
    /// moved however the walk comes back to it - never answered at its old path: by a link that goes down out of it and
    /// back up past it (<c>up</c>, the start moved before the walk), by a link that says a whole path through it (<c>whole</c>,
    /// moved as the walk enters the directory below it), and by a <c>..</c> out of the start itself once the walk took the
    /// place above (<c>back</c>, moved as the walk opens the last name there). The walk checks the start's own path in every
    /// walk, whether it went above the start or not. Off Windows, which takes each <c>..</c> off with the name before it.
    /// </summary>
    /// <param name="link">The link in the start the walk follows.</param>
    /// <param name="when">When the start is moved.</param>
    [Theory]
    [InlineData("up", "before")]
    [InlineData("whole", "entered")]
    [InlineData("back", "after")]
    public void AStartAWalkBorrowed_MovedWithItsName_IsRaised_HoweverTheWalkComesBackToIt(string link, string when)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes each '..' off with the name before it before a path is opened.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var top = files.ResolveLinks(temp.Path);
        var plain = Path.Join(top, "plain");
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var sub = Directory.CreateDirectory(Path.Join(plain, "sub")).FullName;
        Directory.CreateDirectory(Path.Join(sub, "x"));
        Directory.CreateDirectory(Path.Join(sub, "y"));
        File.WriteAllText(Path.Join(sub, "y", "k"), "k");
        File.WriteAllText(Path.Join(plain, "k"), "k");
        Directory.CreateSymbolicLink(Path.Join(sub, "m"), ".");
        File.CreateSymbolicLink(Path.Join(sub, "up"), Path.Join("x", "..", "..", "k"));
        File.CreateSymbolicLink(Path.Join(sub, "whole"), Path.Join(sub, "y", "k"));
        File.CreateSymbolicLink(Path.Join(sub, "back"), Path.Join("m", "x", "..", "..", "sub", "m", "..", "k"));
        void Move() => Directory.Move(sub, Path.Join(secrets, "sub"));
        var racing = when switch
        {
            "entered" => new Racing("y", Path.Join(sub, "y"), 1, Move, () => { }),
            "after" => new Racing("k", Path.Join(plain, "k"), 1, Move, () => { }),
            _ => new Racing(string.Empty, string.Empty, 1, () => { }, () => { }),
        };
        var through = new HeldThrough(files, racing);
        var places = new HiddenPlaces(through, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        using var held = through.Hold(sub, sub, make: false);

        if (when == "before")
        {
            Move();
        }

        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.ReachFrom(held, sub, sub, link);
        });

        Assert.Equal(when != "before", racing.Ran);
        Assert.Equal($"Where '{Path.Join(sub, link)}' leads cannot be told: '{sub}' moved while it was judged.", refused.Message);
    }

    /// <summary>
    /// Links that lead round to each other end a walk only once every place it took is checked to stand where it was
    /// judged, as an answer is given: where the directory they are in is swapped, as the walk meets them, for one in which
    /// the same name leads into a hidden place, whether a place through them is hidden is raised as moved - never answered
    /// "not hidden", which the system, following the name now, would take into the hidden place. On every system: a link
    /// that says names from where it is, with no <c>..</c>, is followed from the directory the walk holds - on Windows too -
    /// so once the directory is swapped the walk goes round in the one moved away, and only the check of every place it took
    /// keeps the end it meets there from being its answer.
    /// </summary>
    [Fact]
    public void LinksThatLeadRoundToEachOther_InADirectorySwappedAsTheWalkMeetsThem_AreRaisedAsMoved_NeverAnsweredNotHidden()
    {
        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var a = Directory.CreateDirectory(Path.Join(top, "plain", "a")).FullName;
        File.WriteAllText(Path.Join(secrets, "k"), "key");
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(Path.Join(a, "c1"), "c2");
            File.CreateSymbolicLink(Path.Join(a, "c2"), "c1");
        });

        // As the walk opens the second link, the directory it holds is moved away, and one put at its name whose 'c1' leads
        // into the hidden place.
        var racing = new Racing("c2", Path.Join(a, "c2"), 1, () =>
        {
            Directory.Move(a, Path.Join(top, "away"));
            Directory.CreateDirectory(a);
            Directory.CreateSymbolicLink(Path.Join(a, "c1"), secrets);
        }, () => { });
        var files = new IsolatedFiles(new HeldThrough(new HarnessFactory().FileSystem, racing));
        var asked = Path.Join(a, "c1", "k");
        using var hiding = TestIsolation.Hiding(secrets);

        var refused = Assert.Throws<IOException>(() => files.IsHidden(asked));

        Assert.True(racing.Ran);
        Assert.Equal($"Where '{asked}' leads cannot be told: '{a}' moved while it was judged.", refused.Message);
    }

    /// <summary>
    /// A directory the walk takes whose identity the system will not give - it answers none, or raises - or that the pass
    /// cannot hold again to tell it, or, the deepest the walk took, cannot tell as an entry of the directory it is in, as the
    /// pass tells one below which nothing was taken, cannot be checked to stand where it was judged: the walk is refused
    /// there, naming it, never answered by a place it could not tell, and never with the system's own raise let out as it
    /// was. On every system.
    /// </summary>
    /// <param name="how">How the system will not tell it: it answers none, it raises, its open by the pass raises, or its look-up as an entry by the pass raises.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("raised")]
    [InlineData("reheld")]
    [InlineData("unstood")]
    public void ADirectoryWhoseIdentityTheSystemWillNotGive_IsRefused_NamingIt(string how)
    {
        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var a = Directory.CreateDirectory(Path.Join(top, "plain", "a", "b")).Parent!.FullName;
        File.WriteAllText(Path.Join(a, "b", "k"), "k");

        // The pass looks up as an entry only a directory below which the walk took nothing: here 'b', the deepest.
        var untold = how == "unstood" ? Path.Join(a, "b") : a;
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, new Unidentified(untold, how)), WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        var asked = Path.Join(a, "b", "k");

        var refused = Assert.Throws<IOException>(() => places.Of(asked, itself: false));

        Assert.Equal($"Where '{asked}' leads cannot be told: whether '{untold}' moved while it was judged cannot be told, as what tells it from every other cannot be read.", refused.Message);
    }

    /// <summary>
    /// A directory a walk borrowed and began at whose own path the pass cannot walk to it - the system raises as the start
    /// is looked up as an entry of the directory it is in, at the path's end - cannot be checked to stand where it was
    /// judged: the walk is refused, naming the start, never answered below it, and never with the system's own raise let out
    /// as it was. On every system.
    /// </summary>
    [Fact]
    public void AStartAWalkBorrowed_WhosePathThePassCannotWalk_IsRefused_NamingIt()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var top = files.ResolveLinks(temp.Path);
        var secrets = Directory.CreateDirectory(Path.Join(top, "secrets")).FullName;
        var sub = Directory.CreateDirectory(Path.Join(top, "plain", "sub")).FullName;
        File.WriteAllText(Path.Join(sub, "k"), "k");
        var through = new HeldThrough(files, new Unidentified(sub, "unstood"));
        var places = new HiddenPlaces(through, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);
        using var held = through.Hold(sub, sub, make: false);

        var refused = Assert.Throws<IOException>(() =>
        {
            using var reach = places.ReachFrom(held, sub, sub, "k");
        });

        Assert.Equal($"Where '{Path.Join(sub, "k")}' leads cannot be told: whether '{sub}' moved while it was judged cannot be told, as what tells it from every other cannot be read.", refused.Message);
    }

    /// <summary>
    /// A directory asked for in another letter case than it was made in, where the file system takes that for it, is told
    /// by the name the directory it is in keeps for it - as it was made - and not as it was asked: what the walk says the
    /// system names it by is the system's own spelling. For a file system that keeps a name's case and finds it in another,
    /// as Windows' and macOS's do: Linux tells a name as it was asked, which a folded directory takes other spellings of and
    /// a check that refuses covers by its key.
    /// </summary>
    [Fact]
    public void ADirectoryAskedInAnotherLetterCase_IsToldByTheNameItsDirectoryKeeps()
    {
        Assert.SkipWhen(OperatingSystem.IsLinux(), "Linux tells a name as it was asked; a folded directory's other spellings are covered by the refusing key.");

        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;

        Directory.CreateDirectory(temp.Combine("plain"));
        Assert.SkipUnless(Directory.Exists(temp.Combine("PLAIN")), "This file system takes no other letter case for a name.");

        var places = new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        using var reach = places.Reach(temp.Combine("PLAIN", "x"), itself: false);

        Assert.Equal((Path.Join(fileSystem.FinalPathAt(temp.Combine("plain")), "x"), false), (reach.Named, reach.Hidden));
    }

    /// <summary>
    /// A name the system cannot be asked - the name a directory keeps for an entry the walk entered, raised as the system
    /// raised it, or the one it gives a root, raised naming the path asked, the root and why - is never taken for the name
    /// asked: a short name, or another spelling, would be judged by the name it stands for alone.
    /// </summary>
    [Fact]
    public void ANameTheSystemCannotBeAsked_IsRaised_NeverTakenForTheOneAsked()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var asked = Path.Combine(fileSystem.ResolveLinks(temp.Path), "plain", "x");

        Directory.CreateDirectory(temp.Combine("plain"));

        foreach (var root in new[] { false, true })
        {
            var places = new HiddenPlaces(new HeldThrough(fileSystem, new Untold(root)), WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

            // A root's name not taken leaves where the path leads untold; the name a directory keeps for an entry, not asked.
            Exception raised = root
                ? Assert.Throws<UntoldPathException>(() => places.Of(asked, itself: false))
                : Assert.Throws<IOException>(() => places.Of(asked, itself: false));

            Assert.Equal(
                root ? $"Where '{asked}' leads cannot be told past '{PlatformPaths.Root(asked)}', which is a place whose name the system gives cannot be taken (root), so nothing past it can be judged." : "entry",
                raised.Message);
            Assert.Equal(root ? "root" : null, raised.InnerException?.Message);
        }
    }

    /// <summary>
    /// The name the system gives a root, where it leads to another directory than the root held, is never taken for that
    /// root: the walk raises, naming the path asked, the root and why, and judges nothing past it by either name - as the
    /// name, walked back from its root, leads to another.
    /// </summary>
    [Fact]
    public void ARootsNameThatLeadsElsewhere_IsRaised_NeverTakenForTheRoot()
    {
        using var temp = new TempDirectory();
        var real = new HarnessFactory().FileSystem;
        var asked = Path.Combine(real.ResolveLinks(temp.Path), "plain", "x");
        var root = PlatformPaths.Root(asked);
        var other = Directory.CreateDirectory(temp.Combine("other")).FullName;

        Directory.CreateDirectory(temp.Combine("plain"));

        var places = new HiddenPlaces(new Named(path => path == root ? other : path), WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var raised = Assert.Throws<UntoldPathException>(() => places.Of(asked, itself: false));

        Assert.Equal(
            ($"Where '{asked}' leads cannot be told past '{root}', which is a place whose name the system gives cannot be taken ('{other}', the name the system gives, is not taken: another is there), so nothing past it can be judged.",
                $"'{other}', the name the system gives, is not taken: another is there."),
            (raised.Message, raised.InnerException?.Message));
    }

    /// <summary>
    /// A name a directory keeps for an entry is judged as any step is: one that Windows takes for another where a path is
    /// asked for - a dot or a space at its end, a stream's colon - is the name of no place that could be told, as the whole
    /// path told would be asked of by another name, and what is through it is hidden. A plain one is told and judged by
    /// where it stands. The name kept stands in for one a short name could be the system's for.
    /// </summary>
    /// <param name="kept">The name the directory keeps for the entry asked for.</param>
    /// <param name="hidden">Whether what is through it is hidden.</param>
    [Theory]
    [InlineData("a.", true)]
    [InlineData("a ", true)]
    [InlineData("x:stream", true)]
    [InlineData("kept", false)]
    public void ANameADirectoryKeeps_ThatWindowsTakesForAnother_IsHidden(string kept, bool hidden)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes a name for another; see the test of names on Linux and macOS.");

        using var temp = new TempDirectory();
        var real = new HarnessFactory().FileSystem;
        var asked = temp.Combine("asked");

        temp.WriteFile(Path.Combine("asked", "key.env"), "key");

        // Joined, never combined: a kept name of one letter and a colon is a path from that drive to Path.Combine, which would
        // hand the name after the colon alone.
        var places = new HiddenPlaces(new Named(path => path == asked ? Path.Join(temp.Path, kept) : real.FinalPathAt(path)), WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal((Path.Combine(asked, "key.env"), hidden), Led(places, Path.Combine(asked, "key.env")));
    }

    /// <summary>
    /// In a directory this process may pass through but not list, an entry is told by the last name of the whole path the
    /// system names it by, which says a short name's long one: so a short name of a hidden directory there is told by the
    /// hidden one's name, and hidden, and a plain directory's name is its own.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void InADirectoryThisProcessMayNotList_AShortName_IsToldByItsLongOne()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives what is there a short name, and passes through a directory it may not list.");

        using var temp = new TempDirectory();
        var closed = temp.Combine("closed");
        var secrets = Path.Combine(closed, "secrets-named-long");

        temp.WriteFile(Path.Combine("closed", "secrets-named-long", "key.env"), "key");
        Directory.CreateDirectory(Path.Combine(closed, "plain"));

        var shortName = Path.GetFileName(TestLinks.ShortOf(secrets) ?? string.Empty);

        Assert.SkipUnless(shortName.Contains('~', StringComparison.Ordinal), "This volume makes no short names.");

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);

        // Each name of the hidden place told before the directory is closed to a listing.
        Assert.Equal(secrets, places.Holding(secrets));

        using var unlisted = TestLinks.Unlisted(closed);

        Assert.SkipWhen(unlisted is null, "This user lists a directory past its permissions.");
        Assert.Equal((Path.Combine(closed, shortName, "key.env"), true), Led(places, Path.Combine(closed, shortName, "key.env")));
        Assert.Equal((Path.Combine(closed, "plain", "x"), false), Led(places, Path.Combine(closed, "plain", "x")));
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
        Assert.Equal(temp.Combine("way"), new HiddenPlaces(real, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("way"), Directory: true)]).Holding(temp.Combine("gone", "key.env")));

        Directory.CreateDirectory(place);
        Assert.Equal(place, new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]).Holding(temp.Combine("named", "key.env")));

        named.Unfollowed = place;
        Assert.Equal(place, new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]).Holding(temp.Combine("named", "key.env")));

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(temp.Combine("a"), temp.Combine("b"));
            Directory.CreateSymbolicLink(temp.Combine("b"), temp.Combine("a"));
        });

        var round = new HiddenPlaces(real, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("a"), Directory: true)]);

        Assert.Equal(temp.Combine("a"), round.Holding(temp.Combine("a", "key.env")));
        Assert.Equal((temp.Combine("a"), true), Led(round, temp.Combine("a"), itself: true));
        Assert.Equal((temp.Combine("a", "x"), true), Led(round, temp.Combine("a", "x")));

        // It opens nothing for anyone, so where it is is told: no launch is refused for it.
        var spelt = new PlaceSpellings(real, WindowsDouble.Disks()).Of(new IsolatedPath(temp.Combine("a"), Directory: true));

        Assert.Null(spelt.Untold);
        Assert.Contains(spelt.Places, place => place.Path == temp.Combine("a"));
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

        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("place"), Directory: true)]);

        Assert.Equal((temp.Combine("place"), true), Led(hidden, temp.Combine("place"), itself: true));
        Assert.Equal((temp.Combine("place", "x"), true), Led(hidden, temp.Combine("place", "x")));
        Assert.Equal((temp.Combine("elsewhere", "x"), true), Led(hidden, temp.Combine("elsewhere", "x")));
    }

    /// <summary>
    /// A link whose target this process may not read cannot be followed by the walk, though the system can still follow it:
    /// where what is through it leads is untold, raised as a place the walk could not see past, the link named as that
    /// place, the system's refusal under it - never a hidden place, which the system does not hide - and the link itself is
    /// there as itself. The system's refusal is stood in for by the double, as no link on disk can be made that this process
    /// may not read where it may read all beside it.
    /// </summary>
    [Fact]
    public void ALinkThatCannotBeRead_CannotBeFollowed_AndIsThereItself()
    {
        using var temp = new TempDirectory();
        var way = temp.Combine("way");
        var through = temp.Combine("way", "key.env");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        TestLinks.DirectoryLink(way, temp.Combine("secrets"));

        var places = new HiddenPlaces(new Named(path => path, unreadable: way), WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var untold = Assert.Throws<UntoldPathException>(() => Led(places, through));

        Assert.Equal(
            ($"Where '{through}' leads cannot be told past '{way}', which is a link whose target this process may not read.", true),
            (untold.Message, untold.Denied));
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
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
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
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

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
        var hidden = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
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
        var places = new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var file = temp.WriteFile(Path.Combine("src", "app.cpp"), "app");

        foreach (var _ in new[] { 1, 2 })
        {
            Assert.False(places.Of(file, itself: false).Hidden);
        }

        Assert.Equal((2, 2), (named.Asked.Count(path => path == file), named.Asked.Count(path => path == temp.Combine("src"))));
    }

    /// <summary>
    /// A path is walked once for each question, each name of it opened once, in the directory held before it, and checked
    /// once by the pass before the walk answers, which opens again each directory the walk took with another taken below it
    /// and tells the last one taken from every other without opening it: for a path of n directories and a file, n + 1 opens
    /// by the walk and n - 1 by the pass, in that order, so no name is opened more than twice and what it costs grows as the
    /// path does, however deep it is.
    /// </summary>
    [Fact]
    public void EachNameOfAPath_IsOpenedOnce_ForEachQuestion()
    {
        using var temp = new TempDirectory();
        var named = new Named(path => path);
        var places = new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        string[] names = [.. Enumerable.Range(0, 40).Select(one => "d" + one)];
        var file = temp.WriteFile(Path.Combine([.. names, "file.txt"]), "file");

        Assert.False(places.Of(file, itself: false).Hidden);

        var below = named.Asked.Where(path => path.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToList();
        string[] directories = [.. names.Select((_, depth) => Path.Combine([temp.Path, .. names[..(depth + 1)]]))];

        // The walk: every directory and the file, n + 1; then the pass: every directory but the last, n - 1; 2n in all.
        Assert.Equal([.. directories, file, .. directories[..^1]], below);
        Assert.Equal(2 * names.Length, below.Count);
    }

    /// <summary>
    /// A link met again in one walk, through others that lead through it, is followed once: links that each lead through the
    /// one before twice - by a path from the link's own directory, or by a whole path from the root, whose every name the
    /// walk told before and tells again as the same place - are read once each, where following each again would read the
    /// first as many times as they double. Windows takes a <c>..</c> out of what a link says before it follows it, so no
    /// walk there meets one link twice (<see cref="EachNameOfAPath_IsOpenedOnce_ForEachQuestion"/>).
    /// </summary>
    /// <param name="whole">Whether each link says a whole path, rather than one from its own directory.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkMetAgainInOneWalk_IsFollowedOnce(bool whole)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a .. out of what a link says, so no walk meets a link twice; see the test of names opened once.");

        using var temp = new TempDirectory();
        var named = new Named(path => path);
        var places = new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        const int Links = 12;

        Directory.CreateDirectory(temp.Combine("d"));
        Directory.CreateSymbolicLink(temp.Combine("l0"), "d");

        for (var link = 1; link <= Links; link++)
        {
            var through = $"l{link - 1}/../l{link - 1}";
            Directory.CreateSymbolicLink(temp.Combine("l" + link), whole ? $"{temp.Path}/{through}" : through);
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
        var places = new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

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

        Assert.DoesNotContain(named.Asked.Concat(named.Kept).Concat(opened), path => path.EndsWith(' ') || path.EndsWith('.'));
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
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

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
    /// A path's two names by macOS's data volume are read as a walk reads the volume's names, a name at a time in any case:
    /// on the volume by its name, the path is named without it too - the volume's own name the root <c>/</c>, as a place there
    /// is kept and as a walk stands there - and elsewhere from the root with it; one whose name only begins as the volume's
    /// does, or that stops above it, is not on it.
    /// </summary>
    [Theory]
    [InlineData("/System/Volumes/Data/Users/a", "/Users/a")]
    [InlineData("/system/volumes/DATA/Users/a", "/Users/a")]
    [InlineData("/System//Volumes/Data/Users/a", "/Users/a")]
    [InlineData("/System/Volumes/Data", "/")]
    [InlineData("/System/Volumes/Data/", "/")]
    [InlineData("/Users/a", "/System/Volumes/Data/Users/a")]
    [InlineData("/", "/System/Volumes/Data")]
    [InlineData("/System/Volumes/Database/a", "/System/Volumes/Data/System/Volumes/Database/a")]
    [InlineData("/System/Volumes/Database", "/System/Volumes/Data/System/Volumes/Database")]
    [InlineData("/System//Volumes//Data", "/")]
    [InlineData("//System/Volumes/Data//Users//a", "//Users//a")]
    [InlineData("/System/Volumes", "/System/Volumes/Data/System/Volumes")]
    public void APathsNames_AreReadAsAWalkReadsTheDataVolumesNames(string whole, string other)
        => Assert.Equal([whole, other], RefusingPlaces.Names(whole));

    /// <summary>
    /// A path walked onto macOS's data volume by the volume's whole name is in each place on the volume by the names after
    /// it, as a path given whole is (<see cref="APlace_IsTheSame_HoweverItIsSpelt"/>) - told a name at a time from the
    /// volume's names on where the system names nothing on the way, as here where no root is held - and one whose name only
    /// begins as the volume's does is not on it, nor is the volume itself in any. Windows names no such volume.
    /// </summary>
    [Fact]
    public void APathWalkedOntoTheDataVolume_IsInThePlacesOnIt_NameByName()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows names no data volume of macOS's; see the test of spellings on every system.");

        using var temp = new TempDirectory();
        var place = temp.Combine("secrets");
        var places = new HiddenPlaces(new Refusing(), WindowsDouble.Disks(), [new IsolatedPath(place, Directory: true)]);
        var onIt = "/System/Volumes/Data" + place + "/key.env";
        var notOnIt = "/System/Volumes/Database" + place + "/key.env";

        Assert.Equal((onIt, true), Led(places, onIt));
        Assert.Equal((notOnIt, false), Led(places, notOnIt));
        Assert.Equal(("/System/Volumes/Data", false), Led(places, "/System/Volumes/Data"));
    }

    /// <summary>
    /// A path is in a hidden place by either name macOS gives what is on its data volume, at every depth, whichever of them
    /// it is told by: a place given with the volume's name holds a path given without it and the other way round, whole and
    /// walked a name at a time; and a place at or above the volume's name - <c>/System/Volumes/Data</c>,
    /// <c>/System/Volumes</c>, <c>/System</c> - holds every path from the root, as each is named below that name too, a place
    /// below it that holds the path the innermost. Windows names no such volume.
    /// </summary>
    [Fact]
    public void APathIsInAHiddenPlace_ByEitherNameOfTheDataVolume_AtEveryDepth()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows names no data volume of macOS's; see the test of spellings on every system.");

        using var temp = new TempDirectory();
        var place = temp.Combine("secrets");
        var onIt = "/System/Volumes/Data" + place;
        var other = temp.Combine("other", "key.env");

        foreach (var (hidden, asked) in new[] { (place, onIt + "/key.env"), (onIt, place + "/key.env"), (onIt, onIt + "/key.env") })
        {
            var places = new HiddenPlaces(new Refusing(), WindowsDouble.Disks(), [new IsolatedPath(hidden, Directory: true)]);

            Assert.Equal((hidden, asked, true), (places.Holding(asked), Led(places, asked).Path, Led(places, asked).Hidden));
        }

        foreach (var holder in new[] { "/System/Volumes/Data", "/System/Volumes", "/System" })
        {
            var places = new HiddenPlaces(new Refusing(), WindowsDouble.Disks(), [new IsolatedPath(holder, Directory: true), new IsolatedPath(place, Directory: true)]);

            Assert.Equal(
                (place, place, holder, holder, true, true),
                (places.Holding(place + "/key.env"), places.Holding(onIt + "/key.env"), places.Holding(other), places.Holding("/System/Volumes/Data" + other),
                    Led(places, other).Hidden, Led(places, "/").Hidden));
        }
    }

    /// <summary>
    /// A path lies in a hidden place by the names the walk asked it by as well as by those the system tells: where the system
    /// tells a directory on the way by another name - as macOS may tell the root of its data volume by the volume's own - a
    /// hidden place below it by the name asked is hidden all the same, and what is in none is not.
    /// </summary>
    [Fact]
    public void APlaceBelowADirectoryTheSystemTellsByAnotherName_IsHiddenByTheNameAsked()
    {
        using var temp = new TempDirectory();
        var mounted = temp.Combine("mounted");
        var asked = temp.WriteFile(Path.Combine("mounted", "secrets", "key.env"), "key");
        var open = temp.WriteFile(Path.Combine("mounted", "open", "a.txt"), "a");
        var named = new Named(path => path == mounted ? temp.Combine("label") : path);
        var places = new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(Path.Combine(mounted, "secrets"), Directory: true)]);

        Assert.Equal((asked, true), Led(places, asked));
        Assert.Equal((open, false), Led(places, open));
        Assert.Contains(mounted, named.Kept);
    }

    /// <summary>
    /// On macOS a path through the data volume's own name, and one given without it, is hidden where a hidden place holds it
    /// by either name - the place given with the volume's name, without it, or as the volume itself - walked on the real file
    /// system whatever names the system tells on the way, at the volume's root and below it. macOS alone has such a volume.
    /// </summary>
    [Fact]
    public void OnMacOs_APathByEitherNameOfTheDataVolume_IsHiddenWhicheverNameTheSystemTells()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS alone has a data volume named /System/Volumes/Data.");

        using var temp = new TempDirectory();
        var place = Path.Combine(LinkPaths.Resolve(temp.Path), "secrets");
        var onIt = "/System/Volumes/Data" + place;
        var fileSystem = new HarnessFactory().FileSystem;

        Directory.CreateDirectory(place);
        File.WriteAllText(Path.Combine(place, "key.env"), "key");
        Assert.Equal("key", File.ReadAllText(Path.Combine(onIt, "key.env")));

        foreach (var hidden in new[] { place, onIt, "/System/Volumes/Data" })
        {
            var places = new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(hidden, Directory: true)]);

            Assert.Equal((hidden, true, true), (hidden, Led(places, Path.Combine(place, "key.env")).Hidden, Led(places, Path.Combine(onIt, "key.env")).Hidden));
        }
    }

    /// <summary>
    /// A file beside one that is hidden is held to what the system names it - the name its directory keeps for it - as a
    /// short name or another spelling of that one is, and no other file is asked about. Where the system will not name a
    /// file beside the hidden one, whether it is that one cannot be told: it is raised as the system raised it, never held to what it is
    /// spelt by. The hidden one is hidden by its own name before anything is asked of it, and a file apart is asked nothing.
    /// </summary>
    [Fact]
    public void AFileBesideAHiddenOne_IsHeldToWhatTheSystemNamesIt()
    {
        using var temp = new TempDirectory();
        var token = temp.WriteFile("token.txt", "token");
        var other = temp.WriteFile("token~1.txt", "another file, named as that one");
        var apart = temp.WriteFile(Path.Combine("src", "token~1.txt"), "apart");
        var named = new Named(path => path == other ? token : path);
        var places = new HiddenPlaces(named, WindowsDouble.Disks(), [new IsolatedPath(token, Directory: false)]);

        Assert.Equal((other, true), Led(places, other));
        Assert.Equal((apart, false), Led(places, apart));
        Assert.Contains(other, named.Kept);
        Assert.DoesNotContain(apart, named.Kept);

        var unnamed = new Named(path => path == token || path == other ? throw new IOException(path) : path);
        var held = new HiddenPlaces(unnamed, WindowsDouble.Disks(), [new IsolatedPath(token, Directory: false)]);

        Assert.Equal((token, true), Led(held, token));
        Assert.Equal(other, Assert.Throws<IOException>(() => Led(held, other)).Message);
        Assert.Equal((apart, false), Led(held, apart));
        Assert.Equal([other], unnamed.Kept.Where(kept => kept == token || kept == other || kept == apart));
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
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal(("/.vol/1/2", true), Led(places, "/.vol/1/2"));
        Assert.Equal((temp.Combine("a:b.txt"), false), Led(places, temp.Combine("a:b.txt")));
    }

    /// <summary>
    /// A link that says what no path does, as a stream of a file, leads to no place the walk can follow: what is through it
    /// is untold, naming the link alone, as a resolution with nothing hidden raises it - never a hidden place, which the system, following it,
    /// does not hide. The link itself is there.
    /// </summary>
    [Fact]
    public void ALinkToNoPlace_CannotBeFollowed_AndIsThereItself()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only a link on Windows leads to a stream.");

        using var temp = new TempDirectory();
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("odd"), "note.txt:stream"));

        foreach (var asked in new[] { temp.Combine("odd"), temp.Combine("odd", "x") })
        {
            Assert.Equal(
                $"Where '{asked}' leads cannot be told past '{temp.Combine("odd")}', which is a link that leads to no place that can be followed.",
                Assert.Throws<UntoldPathException>(() => Led(places, asked)).Message);
        }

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
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

        Assert.Equal("key", File.ReadAllText(deep.Link));
        Assert.Equal((temp.Combine("secrets", "key.env"), true), Led(places, deep.Link));
        Assert.True(Led(places, temp.Combine("near")).Hidden);
        Assert.False(Led(places, temp.Combine("half")).Hidden);
        Assert.Equal((other.Combine("plain.txt"), false), Led(places, plain.Link));
    }

    /// <summary>
    /// A <c>..</c> under a directory further down than the system can name is answered as any is - by the directory the walk
    /// took there - never refused for the length of a name the system was never asked for. Linux and macOS alone bound the
    /// path they look up or name at once.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AWayBackUp_FurtherDownThanTheSystemCanName_IsAnswered()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only Linux and macOS bound the path they look up or name at once.");

        using var temp = new TempDirectory();
        using var deep = new DeepLink(temp, temp.WriteFile("plain.txt", "plain"));
        var upper = Path.GetDirectoryName(Path.GetDirectoryName(deep.Link))!;
        var name = Path.GetFileName(Path.GetDirectoryName(deep.Whole))!;
        File.WriteAllText(Path.Join(upper, "on", "x.txt"), "x");
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);
        var spelt = Path.Join("on", "..", name, "x.txt");

        using var reach = places.Opened(spelt, upper, _ => { });

        Assert.Equal((top + Path.Join(Path.GetDirectoryName(deep.Whole)!, "x.txt")[temp.Path.Length..], false), (reach.Path, reach.Hidden));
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

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]);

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

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);

        Assert.Equal((temp.Combine(shortName, "key.env"), true), Led(places, temp.Combine(shortName, "key.env")));
        Assert.True(Led(places, temp.Combine(shortName)).Hidden);
    }

    /// <summary>
    /// A directory a walk enters is told by the name the directory it is in keeps for it, whatever its name was spelt: where
    /// that is a hidden place's, it is hidden, and what is in it, though no spelling of the hidden place says the name the
    /// walk took; one the system names as it was spelt is not. A short name says one on Windows, as the path of it made
    /// whole does (<see cref="AShortNameOfAHiddenDirectory_IsHiddenByWhatTheSystemNamesIt"/>).
    /// </summary>
    [Fact]
    public void ADirectoryAWalkEnters_IsToldByTheNameTheSystemGivesWhatItHolds()
    {
        using var temp = new TempDirectory();
        var real = new HarnessFactory().FileSystem;
        var secrets = temp.Combine("secrets");
        var alias = temp.Combine("alias");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("alias", "key.env"), "key");
        Directory.CreateDirectory(temp.Combine("plain"));

        var places = new HiddenPlaces(new Named(path => path == alias ? secrets : real.FinalPathAt(path)), WindowsDouble.Disks(), [new IsolatedPath(secrets, Directory: true)]);

        Assert.Equal((alias, true), Led(places, alias));
        Assert.Equal((Path.Combine(alias, "key.env"), true), Led(places, Path.Combine(alias, "key.env")));
        Assert.Equal((temp.Combine("plain"), false), Led(places, temp.Combine("plain")));
    }

    /// <summary>
    /// What names something by no place on this machine is hidden, told by how it is spelt: another machine's share that
    /// none of the isolation's own places is on, a device, a stream of a file however deep - its name judged alone below the
    /// names a root is read from - whatever a link on the way leads to.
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
    [InlineData(@"C:\a\b\c.txt:stream", true)]
    [InlineData(@"C:\a.txt", false)]
    public void WhatIsOnAnotherMachine_OrNoPlace_IsHidden(string path, bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a path like this.");

        using var temp = new TempDirectory();
        var fileSystem = new Answering();

        Assert.Equal(held, new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of(path, itself: true).Hidden);
        Assert.DoesNotContain(fileSystem.Asked, asked => asked.Contains("machine", StringComparison.Ordinal));

        // Nor one that the isolation's own places are on, where its name says so.
        Assert.False(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\share", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\other", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\?\UNC\machine.invalid\share", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [], [@"\\machine.invalid\SHARE\tree"]).Of(@"\\?\unc\machine.invalid\share", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [], [@"\\?\UNC\machine.invalid\SHARE\tree"]).Of(@"\\machine.invalid\share", itself: true).Hidden);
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

        var places = new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [], [@"\\localhost\C$\tree"]);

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
        var windows = new WindowsDouble
        {
            Devices =
            {
                ["Z:"] = @"\Device\LanmanRedirector\;Z:0\machine.invalid\share",
                ["Y:"] = @"\Device\HarddiskVolume9",
                ["W:"] = @"\Device\VendorDisk\Volume0",
            },
        };

        Assert.True(new HiddenPlaces(fileSystem, windows, []).Of(@"Z:\Users\me\notes.txt", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, windows, []).Of("Z:notes.txt", itself: true).Hidden);

        // A device the tool cannot tell, and a letter with none: another machine's too, by what each is called.
        Assert.True(new HiddenPlaces(fileSystem, windows, []).Of(@"W:\a.txt", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, windows, []).Of(@"Q:\a.txt", itself: true).Hidden);
        Assert.Empty(fileSystem.Asked);

        // The isolation's own share, by the letter or by the share's own name: not beyond it, and the letter's root asked for as any path's is.
        Assert.False(new HiddenPlaces(fileSystem, windows, [], [@"Z:\tree"]).Of(@"Z:\tree\a.txt", itself: true).Hidden);
        Assert.Equal([@"Z:\"], fileSystem.Asked);
        fileSystem.Asked.Clear();

        Assert.False(new HiddenPlaces(fileSystem, windows, [], [@"\\machine.invalid\SHARE\tree"]).Of(@"Z:\tree\a.txt", itself: true).Hidden);
        Assert.Equal([@"Z:\"], fileSystem.Asked);
        fileSystem.Asked.Clear();

        // The share's root itself, as the runtime spells it, is the same share.
        Assert.False(new HiddenPlaces(fileSystem, windows, [], [@"\\machine.invalid\share\"]).Of(@"Z:\tree\a.txt", itself: true).Hidden);
        Assert.Equal([@"Z:\"], fileSystem.Asked);
        fileSystem.Asked.Clear();

        // Another share of that machine is beyond it, and its root never held.
        Assert.True(new HiddenPlaces(fileSystem, windows, [], [@"Z:\tree"]).Of(@"\\machine.invalid\other\a.txt", itself: true).Hidden);
        Assert.Empty(fileSystem.Asked);

        // A letter of a volume of this machine is no machine's: followed, its root asked for.
        Assert.False(new HiddenPlaces(fileSystem, windows, [], [@"Z:\tree"]).Of(@"Y:\a.txt", itself: true).Hidden);
        Assert.Equal([@"Y:\"], fileSystem.Asked);
    }

    /// <summary>
    /// On Windows, a path whose root is a share this machine serves - by its own path, or by a letter mapped to it - is read as
    /// the folder the share opens (<see cref="WindowsMountReach.Opened"/>), so a hidden place there is hidden by its spelling
    /// through the share even where the share is one of the isolation's own; and a hidden place spelt by the share is held
    /// where the system opens it. The share and the mapping are a double's: no share is reached, and no root but the test's
    /// own volume is held.
    /// </summary>
    [Fact]
    public void APathByAShareOfThisMachine_IsReadAsTheFolderItOpens_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows serves a share of its own folders.");

        using var temp = new TempDirectory();
        var drive = Path.GetPathRoot(temp.Path)!;
        var keys = temp.Combine("keys");
        Directory.CreateDirectory(keys);
        var share = $@"\\localhost\{drive[0]}$";
        var windows = WindowsDouble.Disks();
        windows.Devices["Z:"] = $@"\Device\LanmanRedirector\;Z:0000000000012345\localhost\{drive[0]}$";
        windows.Servers["localhost"] = ServerIs.ThisMachine;
        windows.Shares[$"{drive[0]}$"] = drive;
        var fileSystem = new Answering(home: drive);
        var below = keys[drive.Length..];

        Assert.All(
            new[] { $@"{share}\{below}\a.txt", $@"Z:\{below}\a.txt" },
            spelt => Assert.True(new HiddenPlaces(fileSystem, windows, [new IsolatedPath(keys, Directory: true)], [share]).Of(spelt, itself: true).Hidden));
        Assert.All(
            new[] { $@"{share}\{below}", $@"Z:\{below}" },
            spelt => Assert.Equal(spelt, new HiddenPlaces(fileSystem, windows, [new IsolatedPath(spelt, Directory: true)]).Holding(Path.Combine(fileSystem.FinalPathAt(keys), "a.txt"))));
    }

    /// <summary>
    /// A place is spelt as the system opens it (<see cref="WindowsMountReach.Opened"/>): without a device's prefix, a drive
    /// letter <c>subst</c> put over a directory read by what the system names the place opened, and in a WSL distribution's
    /// files by both names Windows serves them under. One by a letter that stands for nothing this machine can tell is
    /// untold, and kept as it is given. What a letter's device is linked to, and what each place is opened as, is asked of
    /// doubles, and nothing is asked of any machine.
    /// </summary>
    [Fact]
    public void APlace_IsSpeltAsTheSystemOpensIt_AndOneByALetterThatStandsForNothingIsUntold()
    {
        var windows = new WindowsDouble { Devices = { ["C:"] = @"\Device\HarddiskVolume3", ["S:"] = @"\??\C:\Users\u" } };
        var spellings = new PlaceSpellings(
            new Bare(path => path.StartsWith(@"S:\", StringComparison.OrdinalIgnoreCase) ? @"C:\Users\u" + path[2..] : path),
            windows);

        Assert.Equal(
            [
                ([@"C:\Users\u\.ssh"], null),
                ([@"C:\Users\u"], null),
                ([@"R:\keys"], @"where the hidden place 'R:\keys' is cannot be told: the drive letter R: stands for nothing this machine can tell (no device)"),
                ([@"\\wsl$\Ubuntu\home\u\.ssh", @"\\wsl.localhost\Ubuntu\home\u\.ssh"], null),
            ],
            new[] { new IsolatedPath(@"S:\.ssh", Directory: true), new IsolatedPath(@"\\?\C:\Users\u", Directory: true), new IsolatedPath(@"R:\keys", Directory: false), new IsolatedPath(@"\\wsl$\Ubuntu\home\u\.ssh", Directory: true) }
                .Select(place => spellings.Of(place))
                .Select(spelt => (spelt.Places.Select(place => place.Path).ToArray(), spelt.Untold?.Why)));
    }

    /// <summary>
    /// A name on the way to a hidden place that has a short form is the same name by either, in any mixture and letter case:
    /// a path is hidden where it is in the place, and never for being below a directory on the way to it, however that is
    /// spelt - as a pull, which weighs a path whole, and as a walk, a name at a time - and a directory above the place holds
    /// one below it by either name. The names are a double's, so this is held on every volume.
    /// </summary>
    [Fact]
    public void ADirectoryOnTheWayWithAShortName_IsNoHiddenPlace_AndThePlaceIsFoundByEitherNameOfEach()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a drive's path, and keeps short names.");

        const string Tree = @"Q:\Company Work\repo";
        var windows = new WindowsDouble
        {
            Devices = { ["Q:"] = @"\Device\HarddiskVolume3" },
            Names =
            {
                (@"Q:\Company Work", @"Q:\COMPAN~1"),
                (Tree + @"\.harness-config", Tree + @"\HARNES~1"),
                (Tree + @"\.harness-config\sshItems.kept", Tree + @"\.harness-config\SSHITE~1.KEP"),
            },
        };
        var place = Tree + @"\.harness-config\sshItems.kept";
        var places = new HiddenPlaces(new Bare(path => path), windows, [new IsolatedPath(place, Directory: true)]);
        var walked = places.Walked();

        string?[] Held(string path) => [places.Holding(path), walked.Holding(WalkedTo(path))];

        foreach (var work in new[] { "Company Work", "COMPAN~1", "compan~1" })
        {
            foreach (var harness in new[] { ".harness-config", "HARNES~1", "harnes~1" })
            {
                foreach (var slot in new[] { "sshItems.kept", "SSHITE~1.KEP" })
                {
                    Assert.Equal([place, place], Held($@"Q:\{work}\repo\{harness}\{slot}"));
                    Assert.Equal([place, place], Held($@"Q:\{work}\repo\{harness}\{slot}\host\.env"));
                }

                Assert.Equal([null, null], Held($@"Q:\{work}\repo\{harness}"));
                Assert.Equal([null, null], Held($@"Q:\{work}\repo\{harness}\runs\a.txt"));
                Assert.True(places.AnyBelow($@"Q:\{work}\repo\{harness}"));
            }

            Assert.Equal([null, null], Held($@"Q:\{work}\other"));
        }

        Assert.False(places.AnyBelow(@"Q:\COMPAN~1\other"));

        static WalkedPath WalkedTo(string path) => path[3..].Split('\\').Aggregate(WalkedPath.Whole(path[..3]), (at, name) => at.Then(name));
    }

    /// <summary>
    /// A place given by a short name itself is one place with its long name, found by both, and hides nothing beside it.
    /// </summary>
    [Fact]
    public void APlaceGivenByAShortName_IsFoundByBoth()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a drive's path, and keeps short names.");

        var windows = new WindowsDouble { Devices = { ["Q:"] = @"\Device\HarddiskVolume3" }, Names = { (@"Q:\Company Work", @"Q:\COMPAN~1") } };
        var opening = new Bare(path => path.Replace("COMPAN~1", "Company Work", StringComparison.OrdinalIgnoreCase));
        var places = new HiddenPlaces(opening, windows, [new IsolatedPath(@"Q:\COMPAN~1\keys", Directory: true)]);

        Assert.Equal(
            [@"Q:\COMPAN~1\keys", @"Q:\COMPAN~1\keys", null, null],
            new[] { @"Q:\COMPAN~1\keys\a", @"Q:\Company Work\keys\a", @"Q:\COMPAN~1\other", @"Q:\Company Work\other" }.Select(places.Holding));
    }

    /// <summary>
    /// On a volume that keeps short names, this machine's own: a file beside a hidden place, below directories with short
    /// names, is read, by long names and by short ones, and one in the place is hidden by either - asked whole, as a pull
    /// asks of what it opened, and walked by handles, as an isolated work's paths are.
    /// </summary>
    [Fact]
    public void OnAVolumeWithShortNames_AFileBesideAHiddenPlace_IsRead_AndOneInItIsNot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps short names.");

        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var windows = new WindowsPlaces();
        var harness = Path.GetDirectoryName(temp.WriteFile(Path.Combine("a long directory", ".harness-config", "settings.txt"), "read"))!;
        temp.WriteFile(Path.Combine("a long directory", ".harness-config", "sshItems", "host.env"), "key");

        var above = windows.NamesOf(temp.Combine("a long directory")).Short;
        var its = windows.NamesOf(harness).Short;

        Assert.SkipWhen(above is null || its is null, "This volume keeps no short names.");

        var real = fileSystem.FinalPathAt(temp.Path);
        var hidden = new HiddenPlaces(fileSystem, windows, [new IsolatedPath(Path.Combine(harness, "sshItems"), Directory: true)]);

        foreach (var spelt in new[] { harness, temp.Combine(above!, its!), temp.Combine("a long directory", its!), temp.Combine(above!, ".harness-config") })
        {
            var opened = fileSystem.FinalPathAt(Path.Combine(spelt, "settings.txt"));

            Assert.Equal(Path.Combine(real, "a long directory", ".harness-config", "settings.txt"), opened);
            Assert.Null(hidden.Holding(opened));
            Assert.Null(hidden.Holding(Path.Combine(spelt, "settings.txt")));
            Assert.False(hidden.Of(Path.Combine(spelt, "settings.txt"), itself: false).Hidden);
            Assert.False(hidden.Of(spelt, itself: false).Hidden);

            Assert.NotNull(hidden.Holding(fileSystem.FinalPathAt(Path.Combine(spelt, "sshItems", "host.env"))));
            Assert.NotNull(hidden.Holding(Path.Combine(spelt, "sshItems", "host.env")));
            Assert.True(hidden.Of(Path.Combine(spelt, "sshItems", "host.env"), itself: false).Hidden);
        }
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

        Assert.True(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of("/proc/1/environ", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of("/proc/self/fd/0", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of("/proc", itself: true).Hidden);
        Assert.True(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of("/sys/kernel/vmcoreinfo", itself: true).Hidden);
        Assert.Empty(fileSystem.Asked);

        Assert.False(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of("/dev/null", itself: true).Hidden);
        Assert.False(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), []).Of("/procraft/x", itself: true).Hidden);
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
                var places = new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine(hidden), Directory: true)]);

                Assert.Equal(held, places.Of(temp.Combine("way", "key.env"), itself: false).Hidden);
                Assert.Equal(held, places.Of(temp.Combine("way"), itself: true).Hidden);
            }

            // A place in it that is not there is told by what the system names what it is in.
            Assert.True(Led(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets", "gone"), Directory: true)]), temp.Combine("way", "gone", "x")).Hidden);

            // Held by its number, a volume the system does not name.
            var unnamed = new Named(path => path.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase) ? throw new IOException(path) : fileSystem.FinalPathAt(path));

            Assert.Equal((temp.Combine("way", "key.env"), true), Led(new HiddenPlaces(unnamed, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("others"), Directory: true)]), temp.Combine("way", "key.env")));

            if (TestLinks.Try(() => File.CreateSymbolicLink(temp.Combine("file"), TestLinks.OnItsVolume(temp.Combine("secrets", "key.env")))))
            {
                Assert.True(Led(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("secrets"), Directory: true)]), temp.Combine("file")).Hidden);
                Assert.False(Led(new HiddenPlaces(fileSystem, WindowsDouble.Disks(), [new IsolatedPath(temp.Combine("others"), Directory: true)]), temp.Combine("file")).Hidden);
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
        var places = new HiddenPlaces(new HeldThrough(new HarnessFactory().FileSystem, new Saying("link", "a.")), WindowsDouble.Disks(), []);

        temp.WriteFile(Path.Combine("volume", "a"), "a");
        TestLinks.Junction(temp.Combine("way"), TestLinks.OnItsVolume(temp.Combine("volume")));

        try
        {
            Assert.Equal(
                $"Where '{temp.Combine("way", "link")}' leads cannot be told past '{temp.Combine("volume", "link")}', which is a link that leads to no place that can be followed.",
                Assert.Throws<UntoldPathException>(() => places.Of(temp.Combine("way", "link"), itself: false)).Message);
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
    /// A file system that names what is at a path as the test says - what a walk holds, and an entry its directory keeps a
    /// name for, by the path it reached it by, and a place by its path - and which paths a walk passed through, or asked the
    /// kept name of; and whose link at one path of the test's choice is one this process may not read the target of. A place
    /// that is no whole path is never named: refused as the real file system refuses it (<see cref="WholePlaces"/>).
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

        /// <summary>Each entry a walk asked the name its directory keeps for: a directory entered, or a file beside a hidden one.</summary>
        public List<string> Kept => _native.Kept;

        /// <summary>Each link a walk read.</summary>
        public List<string> Links => _native.Links;

        /// <summary>A path whose links cannot be followed.</summary>
        public string? Unfollowed { get; set; }

        public override string FinalPathAt(string path) => _name(WholePlaces.Asked(path));

        public override string ResolveLinks(string path) => path == Unfollowed ? throw new IOException(path) : base.ResolveLinks(path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it names what it holds as the test says, by the path it reached
    /// it by - and an entry by the last name of what the test names its path - and that the link at
    /// <paramref name="unreadable"/> is one whose target this process may not read.
    /// </summary>
    /// <param name="name">How each is named, by the path it was reached by.</param>
    /// <param name="unreadable">The link whose target cannot be read; none where null.</param>
    private sealed class Naming(Func<string, string> name, string? unreadable = null) : PassThroughNative
    {
        public List<string> Asked { get; } = [];

        public List<string> Kept { get; } = [];

        public List<string> Links { get; } = [];

        public override LinkTarget? LinkAt(SafeFileHandle parent, string entry, WalkedPath path)
        {
            Links.Add(path.Text);

            return path.Text == unreadable ? throw new UnauthorizedAccessException(path.Text) : base.LinkAt(parent, entry, path);
        }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
        {
            Asked.Add(path.Text);

            return base.OpenToPass(parent, entry, path);
        }

        public override string KeptNameAt(SafeFileHandle parent, string entry, WalkedPath path)
        {
            Kept.Add(path.Text);

            return Path.GetFileName(name(path.Text));
        }

        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => name(path.Text);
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
        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
            => string.Equals(entry, link, StringComparison.Ordinal) ? HeldOpen.Not(PathKind.Link) : base.OpenToPass(parent, entry, path);

        public override LinkTarget? LinkAt(SafeFileHandle parent, string entry, WalkedPath path)
            => string.Equals(entry, link, StringComparison.Ordinal)
                ? WindowsLinks.Parse(WindowsLinksTests.Data(WindowsLinksTests.SymbolicLink, says, flags: 1), path)
                : base.LinkAt(parent, entry, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that as a name is opened to pass through it - <paramref name="name"/>,
    /// by the place <paramref name="at"/>, the <paramref name="time"/>th time - <paramref name="before"/> runs first and
    /// <paramref name="after"/> once the open has answered, and that <paramref name="read"/> runs once a file of that name is
    /// opened to read: what moves between a walk's open of a name and anything it then looks at.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="at">The place it is opened by: the entry's own path, or for <c>..</c> the place above the one it is opened in.</param>
    /// <param name="time">Which open of it sets the race off, the first being 1.</param>
    /// <param name="before">What runs before that open.</param>
    /// <param name="after">What runs once that open has answered.</param>
    /// <param name="read">What runs once a file of the name is opened to read; nothing where null.</param>
    private sealed class Racing(string name, string at, int time, Action before, Action after, Action? read = null) : PassThroughNative
    {
        private int _opens;

        /// <summary>Whether the race was set off.</summary>
        public bool Ran { get; private set; }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
        {
            if (entry != name || path.Text != at || ++_opens != time)
            {
                return base.OpenToPass(parent, entry, path);
            }

            Ran = true;
            before();

            try
            {
                return base.OpenToPass(parent, entry, path);
            }
            finally
            {
                after();
            }
        }

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string entry, string path)
        {
            var opened = base.OpenFile(parent, entry, path);

            if (entry == name)
            {
                read?.Invoke();
            }

            return opened;
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that will not tell the directory <paramref name="at"/> from every
    /// other as <paramref name="how"/> says: answering nothing of it (<c>none</c>), raising (<c>raised</c>), raising where
    /// it is opened a second time, as the pass opens it again (<c>reheld</c>), or raising where it is looked up as an entry
    /// of the directory it is in (<c>unstood</c>), as the pass looks up one below which nothing was taken, and the end of
    /// a borrowed start's own path.
    /// </summary>
    private sealed class Unidentified(string at, string how) : PassThroughNative
    {
        private int _opens;

        public override byte[]? IdentityOf(SafeFileHandle directory, WalkedPath path)
            => path.Text != at || how is "reheld" or "unstood" ? base.IdentityOf(directory, path)
                : how == "raised" ? throw new IOException($"'{at}' would not be told")
                : null;

        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
            => how == "reheld" && path.Text == at && ++_opens == 2
                ? throw new IOException($"'{at}' would not be held again")
                : base.OpenToPass(parent, entry, path);

        public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path)
            => how == "unstood" && path.Text == at
                ? throw new IOException($"'{at}' would not be told as an entry")
                : base.EntryIdentityOf(parent, name, path);
    }

    /// <summary>This system's way of acting on held directories, counting each name it opens to pass.</summary>
    private sealed class CountingOpens : PassThroughNative
    {
        /// <summary>How many names were opened to pass.</summary>
        public long Opens { get; private set; }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
        {
            Opens++;

            return base.OpenToPass(parent, entry, path);
        }
    }

    /// <summary>This system's way of acting on held directories, but that no open it offers holds <paramref name="barred"/>: a directory this process may pass through and not open.</summary>
    /// <param name="barred">The directory, by its path.</param>
    private sealed class Unopened(string barred) : PassThroughNative
    {
        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
            => path.Text == barred ? throw new UnauthorizedAccessException(path.Text) : base.OpenToPass(parent, entry, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the system is asked no name of a place a walk reaches: each
    /// is named by the name the walk reached it by.
    /// </summary>
    private sealed class Unnamed : PassThroughNative
    {
        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => path.Text;

        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path) => name;
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the system cannot be asked the name it gives a root, where
    /// <paramref name="root"/>, or else the name a directory keeps for an entry: each raised, saying which.
    /// </summary>
    /// <param name="root">Whether the root's name is the one not to be asked.</param>
    private sealed class Untold(bool root) : PassThroughNative
    {
        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => root ? throw new IOException("root") : base.FinalPathOf(handle, path);

        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path) => root ? base.KeptNameAt(parent, name, path) : throw new IOException("entry");
    }

    /// <summary>A file system that follows no link and holds nothing anywhere: each place told by its own name alone, nothing asked of the system.</summary>
    private sealed class Unasked() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override string ResolveLinks(string path) => path;

        public override bool DirectoryExists(string path) => false;

        public override bool FileExists(string path) => false;
    }

    /// <summary>
    /// A file system that holds no root - so that none of what a test names is ever reached - saying nothing is there, and
    /// which it was asked to hold.
    /// </summary>
    private sealed class Refusing() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public List<string> Asked { get; } = [];

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Asked.Add(anchor);

            throw new DirectoryNotFoundException(anchor);
        }
    }

    /// <summary>
    /// A file system that asks nothing of any machine: each path's links lead nowhere else, and only a path
    /// <paramref name="final"/> names is there, opened as it names it; at any other the system says nothing is there. One
    /// that is no whole path is never opened: refused as the real one refuses it (<see cref="WholePlaces"/>).
    /// </summary>
    internal sealed class Bare(Func<string, string?> final) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override string ResolveLinks(string path) => path;

        public override bool DirectoryExists(string path) => final(path) is not null;

        public override bool FileExists(string path) => final(path) is not null;

        public override string FinalPathAt(string directory) => final(WholePlaces.Asked(directory)) ?? throw new FileNotFoundException($"Could not find '{directory}'.", directory);
    }

    /// <summary>
    /// A file system that asks nothing of another machine, and which places it was asked to hold: a share's root by its
    /// name, and - where <paramref name="home"/> is given - every root but that one, a letter's among them, which no test
    /// maps and none may reach, are each said to hold nothing.
    /// </summary>
    /// <param name="home">The one root to hold, the test's own volume; null to hold each but a share's.</param>
    private sealed class Answering(string? home = null) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public List<string> Asked { get; } = [];

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Asked.Add(anchor);

            return anchor.StartsWith(@"\\", StringComparison.Ordinal) || (home is not null && !string.Equals(anchor, home, StringComparison.OrdinalIgnoreCase))
                ? throw new DirectoryNotFoundException(anchor)
                : base.Hold(anchor, directory, make, asked);
        }
    }
}
