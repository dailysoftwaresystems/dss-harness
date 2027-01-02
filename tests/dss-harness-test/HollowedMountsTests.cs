using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The table of how the places the isolation hides on the Windows machine's files are held in a WSL distribution
/// (<see cref="HollowedMounts"/>): which mounts open one, told by what each letter stands for there, and which path alone is
/// given up - over a distribution's paths kept in a directory of the test's own, on every system.
/// </summary>
public sealed class HollowedMountsTests : IDisposable
{
    private const string Ssh = "/mnt/c/Users/u/.ssh";

    private readonly TempDirectory _root = new();

    public void Dispose() => _root.Dispose();

    /// <summary>
    /// A mount opens a place where it mounts what the place is in, by a second mount of the drive too, and where its letter is
    /// put over the place or a folder in it, hidden whole at its point; never where a path on it only ends as the place's does.
    /// Red where a mount was told by the end of a path: an SDK's gcloud was hidden, and the letter over the place was not.
    /// </summary>
    /// <param name="over">What <c>S:</c> stands for.</param>
    /// <param name="opened">What of it opens a place.</param>
    [Theory]
    [InlineData(@"C:\Users\u\.ssh", "/mnt/s")]
    [InlineData(@"C:\Users\u\.ssh\old", "/mnt/s")]
    [InlineData(@"C:\Users\u", "/mnt/s/.ssh")]
    [InlineData(@"C:\tools", null)]
    public void AMount_OpensAPlace_ByWhatItsLetterStandsFor_NeverByTheEndOfAPath(string over, string? opened)
    {
        Make($"{Ssh}/id", "/mnt/c/gcloud/sdk", "/mnt/d/gcloud/sdk", "/mnt/d/.ssh/id", "/mnt/c/Users/u/AppData/Roaming/gcloud/key", "/mnt/s/.ssh/id", "/home/me/win/.ssh/id");

        var made = Of([Ssh, "/mnt/c/Users/u/AppData/Roaming/gcloud"], [("/mnt/c", @"C:\"), ("/mnt/d", @"D:\"), ("/mnt/s", @"S:\"), ("/home/me/win", @"C:\Users\u")], over);

        Assert.Empty(made.Untold);
        Assert.Equal(
            new[] { Ssh, "/mnt/c/Users/u/AppData/Roaming/gcloud", "/home/me/win/.ssh", opened }.OfType<string>().Order(StringComparer.Ordinal),
            made.Openings.Where(opening => opening.Why is null).Select(opening => opening.Path).Order(StringComparer.Ordinal));
        Assert.Equal(opened == "/mnt/s" ? ["/mnt/s"] : [], made.Openings.Where(opening => opening.Whole).Select(opening => opening.Path));
        Assert.Contains(new HollowedEntry("/mnt/c/gcloud", HollowedAs.Read, null), Assert.Single(made.Mounts, mount => mount.Point == "/mnt/c").Entries);
    }

    /// <summary>
    /// A main checkout on a Windows drive, worked from a WSL distribution, keeps what a run downloaded read where the drive's
    /// mount is made anew without the user's credentials: the directory that holds it is bound back whole, whatever is
    /// downloaded after the launch among it.
    /// </summary>
    [Fact]
    public void WhatARunDownloaded_OnADriveMadeAnew_IsReadStill()
    {
        Make($"{Ssh}/id", "/mnt/c/Users/u/app/.downloads/r1-20261225-123005/a.zip");

        var made = Of([Ssh], [("/mnt/c", @"C:\")], over: null);

        var mount = Assert.Single(made.Mounts);
        Assert.Contains(new HollowedEntry("/mnt/c/Users/u/app", HollowedAs.Read, null), mount.Entries);
        Assert.DoesNotContain(mount.Entries, entry => entry.Path.Contains(".ssh", StringComparison.Ordinal));

        // Work that writes in the checkout keeps the drive as it is: the credentials alone are hidden, at their own spelling.
        var standing = Of([Ssh], [("/mnt/c", @"C:\")], over: null, stands: ["/mnt/c/Users/u/app"]);
        Assert.Empty(standing.Mounts);
        Assert.Equal([Ssh], standing.Openings.Select(opening => opening.Path));
    }

    /// <summary>
    /// What a mount opens that nothing tells is said, never guessed: a letter where that machine told none, and a share whose
    /// machine is not told - and what stands on it at the end of a place's path is hidden all the same, as no better word is
    /// there, which is said too, of no place that is not there; the place's own drive, whose letter is one with the place's, is told.
    /// Red where such a path was read, and where a folder of the user's own was empty to the work with nothing said.
    /// </summary>
    [Fact]
    public void AMountNothingTells_IsSaid_AndThePlacesOwnDriveIsHeld()
    {
        Make($"{Ssh}/id", "/mnt/s/id", "/mnt/n/.ssh/id", "/mnt/n/doc", "/mnt/n/gcloud/tool");

        // Of one that is not there nothing on that mount is taken: what stands there by its name is something else.
        var made = Of([Ssh, "/mnt/c/Users/u/gcloud"], [("/mnt/c", @"C:\"), ("/mnt/s", @"S:\"), ("/mnt/n", @"\\nas\home")], over: null);

        Assert.Equal([new(Ssh, Ssh, Whole: false), new HollowedOpening(Ssh, "/mnt/n/.ssh", Whole: false) { Guessed = true }], made.Openings.Where(opening => !opening.Absent));
        Assert.Equal(["'/mnt/n' mounts '", "'/mnt/s' mounts '"], made.Untold.Select(why => why[..17]).Order(StringComparer.Ordinal));
        Assert.Contains("told no letters", made.Untold[0], StringComparison.Ordinal);
        Assert.EndsWith(", so '/mnt/n/.ssh', spelt as one ends, is hidden from it, whatever it is", Assert.Single(made.Untold, why => why.StartsWith("'/mnt/n'", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>
    /// A place that is not there is held by what is listed on the way to it, whichever name of the way is the first not there,
    /// and nothing stands in the mount for it; one whose way is spelt by a short name, which stands, is given up with why.
    /// Red where a place that is not there was passed over: what comes to be there while the work runs was read.
    /// </summary>
    [Fact]
    public void APlaceThatIsNotThere_IsHeldByWhatIsListedOnItsWay()
    {
        Make("/mnt/c/Users/u/doc", "/mnt/c/Users/longname/doc");

        var files = new Distribution(_root.Path) { Short = ("/mnt/c/Users/LONGNA~1", "/mnt/c/Users/longname") };
        var made = Of([Ssh, "/mnt/c/gone/deep/keys", "/mnt/c/Users/LONGNA~1/.aws"], [("/mnt/c", @"C:\")], over: null, files: files);
        var mount = Assert.Single(made.Mounts);

        Assert.Equal([Ssh, "/mnt/c/gone/deep/keys"], made.Openings.Where(opening => opening is { Why: null, Absent: true }).Select(opening => opening.Path));
        Assert.Contains("may be a short name", Assert.Single(made.Openings, opening => opening.Why is not null).Why, StringComparison.Ordinal);
        Assert.Contains(new HollowedEntry("/mnt/c/Users/u/doc", HollowedAs.Read, null), mount.Entries);
        Assert.Contains(new HollowedEntry("/mnt/c/Users/u", HollowedAs.Way, null), mount.Entries);
        Assert.DoesNotContain(mount.Entries, entry => entry.Path.Contains("gone", StringComparison.Ordinal) || entry.Path.Contains(".ssh", StringComparison.Ordinal));
    }

    /// <summary>
    /// A path no mount is made anew for is hidden at its own spelling, saying why another reads it: what the work needs is on its
    /// mount, or its mount is inside what the work writes; a name of it is a short one; or a directory on its way cannot be listed.
    /// Red where each such path was read.
    /// </summary>
    [Fact]
    public void APathWhoseMountIsNotMadeAnewForIt_IsHiddenAtItsOwnSpellingAlone_SayingWhy()
    {
        Make($"{Ssh}/id", "/mnt/c/Users/v/.ssh/id", "/mnt/c/Users/longname/.aws/key", "/home/me/repo/win/.ssh/id", "/mnt/w/Users/u/.ssh/id", "/mnt/w/tree/file");

        var files = new Distribution(_root.Path) { Unlisted = "/mnt/c/Users/v", Short = ("/mnt/c/Users/LONGNA~1", "/mnt/c/Users/longname") };
        var made = Of(
            [Ssh, "/mnt/c/Users/v/.ssh", "/mnt/c/Users/LONGNA~1/.aws"],
            [("/mnt/c", @"C:\"), ("/home/me/repo/win", @"C:\Users\u"), ("/mnt/w", @"C:\")],
            over: null,
            files,
            stands: ["/mnt/w/tree"],
            written: ["/home/me/repo"]);

        Assert.Equal(
            [
                (Ssh, null),
                ("/mnt/c/Users/LONGNA~1/.aws", "'/mnt/c/Users' lists no 'LONGNA~1', which may be a short name"),
                ("/mnt/c/Users/v/.ssh", "'/mnt/c/Users/v', on the way to them, could not be listed: Access to the path is denied"),
                ("/home/me/repo/win/.ssh", "'/home/me/repo/win', a mount that reaches them, is inside '/home/me/repo', which the work writes"),
                ("/mnt/w/Users/u/.ssh", "the work writes '/mnt/w/tree', on a mount that reaches them"),
            ],
            made.Openings.Select(opening => (opening.Path, opening.Covered)).Where(opening => !opening.Path.StartsWith("/mnt/w/Users/", StringComparison.Ordinal) || opening.Path == "/mnt/w/Users/u/.ssh").OrderBy(opening => opening.Path == Ssh ? 0 : opening.Path.StartsWith("/mnt/c", StringComparison.Ordinal) ? 1 : 2).ThenBy(opening => opening.Path, StringComparer.Ordinal).ToList());

        Assert.DoesNotContain(made.Openings, opening => opening.Why is not null);

        var mount = Assert.Single(made.Mounts);

        Assert.Equal(("/mnt/c", $"{Ssh} /mnt/c/Users/LONGNA~1/.aws"), (mount.Point, string.Join(' ', mount.LeftOut.Order(StringComparer.Ordinal).Reverse())));
        Assert.Contains(new HollowedEntry("/mnt/c/Users/v", HollowedAs.Read, null), mount.Entries);
    }

    /// <summary>
    /// An entry on the way that this process may not look at, as C:\'s own pagefile.sys, or a link it may not read, is left out
    /// alone. Red where one kept every place from being hidden.
    /// </summary>
    /// <param name="unread">What may not be read.</param>
    [Theory]
    [InlineData("/mnt/c/pagefile.sys")]
    [InlineData("/mnt/c/Documents and Settings")]
    public void AnEntryThatMayNotBeRead_IsLeftOutAlone(string unread)
    {
        Make($"{Ssh}/id", "/mnt/c/sdk/sdk.h", "/mnt/c/pagefile.sys");
        TestLinks.DirectoryLink(_root.Path + "/mnt/c/Documents and Settings", _root.Path + "/mnt/c/Users");

        var made = Of([Ssh], [("/mnt/c", @"C:\")], over: null, new Distribution(_root.Path) { Unread = unread });
        var entries = Assert.Single(made.Mounts).Entries.Select(entry => entry.Path).ToList();

        Assert.Equal([new HollowedOpening(Ssh, Ssh, Whole: false)], made.Openings);
        Assert.Equal((true, true, false), (entries.Contains("/mnt/c/sdk"), entries.Contains("/mnt/c/Users/u"), entries.Contains(unread)));
    }

    /// <summary>
    /// A hidden place on a mount made anew that was not left out of it is hidden by its own rule, laid after the mount; one left
    /// out, or below it, is named by none, for it is not there. Red where a mount made anew took every rule on it away.
    /// </summary>
    [Fact]
    public void AHiddenPlaceOnAMountMadeAnew_KeepsItsOwnRule_UnlessItWasLeftOut()
    {
        var profile = new IsolationProfile([new(Ssh, Directory: true), new($"{Ssh}/old", Directory: true), new("/mnt/c/keys/2024", Directory: true)], [])
        {
            Hollowed = [new HollowedMount("/mnt/c", [new("/mnt/c/keys", HollowedAs.Read, null)]) { LeftOut = [Ssh] }],
        };
        var line = string.Join(' ', new Bubblewrap("bwrap", "0.8.0", []).Command(profile, "program", []).Arguments);

        Assert.Contains("--remount-ro /mnt/c --tmpfs /mnt/c/keys/2024 --remount-ro /mnt/c/keys/2024", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Ssh, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory of more names than the command line has room for is known by its listing alone: only the name on the way is
    /// looked at, it is read as it stands, and the place in it - no other on the drive - is hidden at its own spelling, saying
    /// so. Red where each of its names was looked at, and where every place on the drive was then read.
    /// </summary>
    [Fact]
    public void ADirectoryOfMoreNamesThanTheCommandLineTakes_IsKnownByItsListingAlone_AndNoOtherPlaceIsReadForIt()
    {
        Make($"{Ssh}/id", "/mnt/c/Users/u/big/keys/id", "/mnt/c/Users/u/doc");

        var files = new Distribution(_root.Path) { Full = ("/mnt/c/Users/u/big", 70000) };
        var made = Of([Ssh, "/mnt/c/Users/u/big/keys"], [("/mnt/c", @"C:\")], over: null, files, bounds: Bounds(room: 8900));
        var mount = Assert.Single(made.Mounts);

        Assert.Equal(
            [(Ssh, null, null), ("/mnt/c/Users/u/big/keys", null, "'/mnt/c/Users/u/big' holds more names than bubblewrap takes on one command line")],
            made.Openings.Select(opening => (opening.Path, opening.Why, opening.Covered)));
        Assert.Contains(new HollowedEntry("/mnt/c/Users/u/big", HollowedAs.Read, null), mount.Entries);
        Assert.Equal([Ssh], mount.LeftOut);
        Assert.Equal(["/mnt/c/Users/u/big/keys"], files.Looked.Where(path => path.StartsWith("/mnt/c/Users/u/big/", StringComparison.Ordinal)).Distinct());
    }

    /// <summary>
    /// A directory made anew name by name is said to slow a start where it holds some hundred names, with how many and the place
    /// it is for; one of fewer, one read as it stands and one with no place in it, which is one name, are not. Red where none was said.
    /// </summary>
    /// <param name="more">How many names it lists beside the place.</param>
    /// <param name="room">How many arguments there is room for.</param>
    /// <param name="said">Whether it is said.</param>
    [Theory]
    [InlineData(299, 8900, false)]
    [InlineData(300, 8900, true)]
    [InlineData(300, 600, false)]
    public void ADirectoryOfHundredsOfNames_IsSaidToSlowAStart_WithHowMany(int more, int room, bool said)
    {
        Make("/mnt/c/big/keys/id", "/mnt/c/other/doc");

        var made = Of(["/mnt/c/big/keys"], [("/mnt/c", @"C:\")], over: null, new Distribution(_root.Path) { Full = ("/mnt/c/big", more) }, bounds: Bounds(room));

        Assert.Equal(said ? [new HollowedSlow("/mnt/c/big", more + 1, "/mnt/c/big/keys")] : [], made.Slow);
        Assert.Contains(new HollowedEntry("/mnt/c/other", HollowedAs.Read, null), made.Mounts[0].Entries);
    }

    /// <summary>
    /// Where the names of every directory on the way together are more than there is room for, the largest is read as it stands,
    /// one on no way to this user's own place before one that is on it, and no more of them than need be. Red where the whole
    /// mount was given up.
    /// </summary>
    [Fact]
    public void DirectoriesOfMoreNamesTogetherThanThereIsRoomFor_AreGivenUpOneByOne_ThisUsersOwnLast()
    {
        Make("/mnt/c/a/keys/id", "/mnt/c/b/keys/id", "/mnt/c/own/keys/id");
        Make([.. Enumerable.Range(0, 20).Select(at => $"/mnt/c/a/{at}"), .. Enumerable.Range(0, 10).Select(at => $"/mnt/c/b/{at}"), .. Enumerable.Range(0, 40).Select(at => $"/mnt/c/own/{at}")]);

        HollowedMounts With(int room) => Of(["/mnt/c/own/keys", "/mnt/c/a/keys", "/mnt/c/b/keys"], [("/mnt/c", @"C:\")], over: null, bounds: Bounds(room, own: "/mnt/c/own/keys"));
        static string Covered(HollowedMounts made) => string.Join(' ', made.Openings.Where(opening => opening.Covered is not null).Select(opening => opening.Path));

        Assert.Equal(
            ["", "/mnt/c/a/keys", "/mnt/c/a/keys /mnt/c/b/keys", "/mnt/c/own/keys"],
            new[] { 4 + 9 + 210, 4 + 9 + 209, 4 + 9 + 150 + 3, 4 + 9 + 119 + 8 }.Select(room => Covered(With(room))));

        var whole = With(4 + 9 + 210);

        Assert.DoesNotContain(whole.Mounts[0].Entries, entry => entry.Path.EndsWith("/keys", StringComparison.Ordinal));
        Assert.Contains("'/mnt/c/a' holds 21 names, more than bubblewrap's command line has room for beside the others", With(4 + 9 + 209).Openings.Select(opening => opening.Covered));
        Assert.All(With(-1).Openings, opening => Assert.Equal((null, "'/mnt/c' holds more names than bubblewrap takes on one command line"), (opening.Why, opening.Covered)));
        Assert.Empty(With(-1).Mounts);
    }

    /// <summary>
    /// A directory the work has no business in is empty inside where a place is in it, and never listed; and no rule is laid at
    /// or below it, for nothing is there. Red where it was made anew name by name.
    /// </summary>
    [Fact]
    public void ADirectoryTheWorkHasNoBusinessIn_IsEmptyInside_AndNeverListed()
    {
        const string temporary = "/mnt/c/Users/u/AppData/Local/Temp";
        Make($"{temporary}/deep/keys/id", $"{temporary}/other", "/mnt/c/Users/u/doc");

        var files = new Distribution(_root.Path) { Unlisted = temporary };
        var made = Of([$"{temporary}/deep/keys"], [("/mnt/c", @"C:\")], over: null, files, bounds: Bounds(room: null, idle: temporary));
        var mount = Assert.Single(made.Mounts);

        Assert.Equal((null, null, temporary), (made.Openings[0].Why, made.Openings[0].Covered, Assert.Single(made.Emptied)));
        Assert.Equal(temporary, mount.Entries[^1].Path);
        Assert.Equal(HollowedAs.Way, mount.Entries[^1].As);
        Assert.Contains(temporary, mount.LeftOut);
    }

    /// <summary>
    /// What a directory on the way lists, and what stands at its names, is asked of the Windows machine once for the process, and
    /// again once the directory is written: a name made since is there for the next leg, and one removed is not. Red where each
    /// leg asked every name again.
    /// </summary>
    [Fact]
    public void WhatIsOnTheWay_IsLookedAtOnce_UntilItsDirectoryIsWritten()
    {
        Make($"{Ssh}/id", "/mnt/c/Users/u/doc", "/mnt/c/Users/u/old", "/mnt/c/tools/tool");

        var files = new Distribution(_root.Path);
        var listings = new WindowsListings(files);
        List<string> Read() => [.. Assert.Single(Of([Ssh], [("/mnt/c", @"C:\\")], over: null, files, listings: listings).Mounts).Entries.Where(entry => entry.As == HollowedAs.Read).Select(entry => entry.Path).Order(StringComparer.Ordinal)];

        Assert.Equal(["/mnt/c/Users/u/doc", "/mnt/c/Users/u/old", "/mnt/c/tools"], Read());
        files.Looked.Clear();
        Assert.Equal(3, Read().Count);
        Assert.Equal([Ssh], files.Looked.Where(path => path != "/mnt/c").Distinct());

        File.Delete(_root.Path + "/mnt/c/Users/u/old");
        Make("/mnt/c/Users/u/new");
        Directory.SetLastWriteTimeUtc(_root.Path + "/mnt/c/Users/u", DateTime.UtcNow.AddMinutes(1));

        Assert.Equal(["/mnt/c/Users/u/doc", "/mnt/c/Users/u/new", "/mnt/c/tools"], Read());

        // A FAT folder's date is the same whatever is made in it: a mount no link was seen on is listed each time.
        var dated = Directory.GetLastWriteTimeUtc(_root.Path + "/mnt/c/Users/u");
        Make("/mnt/c/Users/u/unsaid");
        Directory.SetLastWriteTimeUtc(_root.Path + "/mnt/c/Users/u", dated);
        files.Listings = 0;

        Assert.Contains("/mnt/c/Users/u/unsaid", Read());
        Assert.Equal(3, files.Listings);

        // One a link was seen on dates its folders, and is listed once.
        TestLinks.DirectoryLink(_root.Path + "/mnt/c/Documents and Settings", _root.Path + "/mnt/c/Users");
        Directory.SetLastWriteTimeUtc(_root.Path + "/mnt/c", DateTime.UtcNow.AddMinutes(2));
        _ = Read();
        files.Listings = 0;
        _ = Read();

        Assert.Equal(0, files.Listings);
    }

    /// <summary>
    /// A full directory on the way to this user's own place, on one drive, takes nothing from a place on another: it is over the
    /// room by itself, so it is read as it stands first, and the other drive's are held as if it were not there. Red where every
    /// directory on no way to an own place was given up before it.
    /// </summary>
    [Fact]
    public void AFullDirectoryOnTheWayToThisUsersOwnPlace_GivesUpNoPlaceOfAnotherDrive()
    {
        Make($"{Ssh}/id", "/mnt/d/archive/2024/id", "/mnt/d/doc");

        var files = new Distribution(_root.Path) { Full = ("/mnt/d/archive", 3500) };
        var made = Of(["/mnt/d/archive/2024", Ssh], [("/mnt/c", @"C:\"), ("/mnt/d", @"D:\")], over: null, files, bounds: Bounds(8900, own: "/mnt/d/archive/2024"));

        Assert.Equal(
            [("/mnt/d/archive/2024", null, "'/mnt/d/archive' holds more names than bubblewrap takes on one command line"), (Ssh, null, null)],
            made.Openings.Where(opening => !opening.Absent).Select(opening => (opening.Path, opening.Why, opening.Covered)));
        Assert.Equal(["/mnt/c", "/mnt/d"], made.Mounts.Select(mount => mount.Point).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A mount's own point is a directory as any other: of more names than there is room for, the mount is left as it is, and a
    /// place in it is hidden at its own spelling, saying so. Red where nothing in it was hidden.
    /// </summary>
    [Fact]
    public void AMountsOwnPointOfTooManyNames_LeavesAPlaceInItHiddenAtItsOwnSpelling()
    {
        Make("/win/.ssh/id");

        var made = Of(["/win/.ssh"], [("/win", @"C:\Users\u")], over: null, new Distribution(_root.Path) { Full = ("/win", 3200) }, bounds: Bounds(8900));

        Assert.Empty(made.Mounts);
        Assert.Equal(("/win/.ssh", null, "'/win' holds more names than bubblewrap takes on one command line"), (made.Openings[0].Path, made.Openings[0].Why, made.Openings[0].Covered));
    }

    /// <summary>
    /// A command line over what the mechanism takes on one, the program's own arguments counted, gives up what must be of the
    /// directories made anew and no more, each hidden place keeping its own rule, says it once, and starts; one whose arguments
    /// fit gives up nothing; and one that fits with nothing made anew neither starts nothing. A hidden place that is gone as the
    /// line is made has no rule on it, and one that is another kind by then has that one's. Red where the program's arguments
    /// were not counted, and where the whole mount and its rules went.
    /// </summary>
    [Fact]
    public void ACommandLineWithTheProgramsArguments_ThatDoesNotFit_GivesUpADirectoryAlone_AndSaysIt()
    {
        Make(["/mnt/c/.ssh/id", "/mnt/d/.ssh/id", "/mnt/d/npmrc", .. Enumerable.Range(0, 300).Select(at => $"/mnt/c/{at}")]);

        var made = Of(["/mnt/c/.ssh", "/mnt/d/.ssh"], [("/mnt/c", @"C:\"), ("/mnt/d", @"D:\")], over: null, bounds: Bounds(8900));
        HollowedShorter? Shorter(HollowedMounts from, int over) => from.Within!(from.Taken - over) is var less
            ? new(less.Mounts, [.. less.Openings.Where(opening => opening.Covered is not null).Select(opening => opening.Path)], less.Within is null ? null : more => Shorter(less, more)) : null;

        var said = new List<string>();
        var profile = new IsolationProfile([new("/mnt/c/.ssh", Directory: true), new("/mnt/d/.ssh", Directory: true)], []) { Hollowed = made.Mounts, Shorter = over => Shorter(made, over) };
        var isolation = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), profile) { Says = said.Add };
        var bare = isolation.Mechanism.Command(IsolationProfile.Nothing, "program", []).Arguments.Count;
        var none = isolation.Command("program", []).Arguments.Count;

        Assert.Equal((900 + 3 + (2 * 4), 900 + 3 + (2 * 4)), (none - bare, made.Taken));
        Assert.Equal(9000, isolation.Command("program", [.. Enumerable.Repeat("a", 9000 - none)]).Arguments.Count);
        Assert.Empty(said);

        var line = isolation.Command("program", [.. Enumerable.Repeat("a", 9001 - none)]).Arguments;

        // The mount's 904 arguments for the place's own rule.
        Assert.Equal((9001 - 900, "/mnt/c/.ssh"), (line.Count, Assert.Single(said)));
        Assert.Equal((true, true, false), (line.Contains("/mnt/d/npmrc"), string.Join(' ', line).Contains("--tmpfs /mnt/c/.ssh --remount-ro /mnt/c/.ssh", StringComparison.Ordinal), line.Contains("/mnt/c")));
        Assert.Contains("more than the 9000 bubblewrap takes on one", Assert.Throws<ProgramStartException>(() => isolation.Command("program", [.. Enumerable.Repeat("a", 9000)])).Message, StringComparison.Ordinal);

        var now = isolation with { Profile = profile with { Hollowed = [], Shorter = null, Standing = () => place => place.Path == "/mnt/c/.ssh" ? HiddenNow.NothingThere("gone") : HiddenNow.Held([new HiddenRule(place with { Directory = false })]) } };

        var stands = string.Join(' ', now.Command("program", []).Arguments);

        Assert.Contains("--ro-bind /dev/null /mnt/d/.ssh", stands, StringComparison.Ordinal);
        Assert.DoesNotContain("/mnt/c/.ssh", stands, StringComparison.Ordinal);
    }

    /// <summary>
    /// However many places come to be in one directory while the work runs, each directory on their way is listed once for a command
    /// line, and the mounts looked at once, on a drive whose folders' dates tell nothing. Red where each place listed them again.
    /// </summary>
    [Fact]
    public void PlacesThatCameToBe_ListEachDirectoryOnTheirWayOnce_ForOneCommand()
    {
        string[] places = [.. Enumerable.Range(0, 12).Select(at => $"/mnt/c/Users/u/place{at}")];
        Make([.. places.Select(place => $"{place}/id")]);

        var files = new Distribution(_root.Path);
        var listings = new WindowsListings(files);

        for (var command = 1; command <= 2; command++)
        {
            var (once, listed) = (new HollowedOnce(), listings.ForOneCommand());
            files.Looked.Clear();

            foreach (var place in places)
            {
                Assert.Equal([place], Of([place], [("/mnt/c", @"C:\")], over: null, files, listings: listed, late: "late", once: once).Openings.Select(opening => opening.Path));
            }

            Assert.Equal(3 * command, files.Listings);
            Assert.Single(files.Looked, path => path == "/mnt/c");
        }
    }

    /// <summary>
    /// Commands that start at once over one directory look at each of its names once, and no more looks wait at once than for
    /// one command alone. Red where each command looked beside the others.
    /// </summary>
    [Fact]
    public void CommandsAtOnce_LookAtEachNameOnce_AndNoMoreAtOnceThanOne()
    {
        string[] names = [.. Enumerable.Range(0, 200).Select(at => $"/mnt/c/Users/u/name{at}")];
        Make(names);

        var files = new Watched(new Distribution(_root.Path));
        var listings = new WindowsListings(files);
        var listing = listings.Of("/mnt/c/Users/u", "/mnt/c");

        using var ready = new Barrier(6);
        List<TestThread> commands = [.. Enumerable.Range(0, ready.ParticipantCount).Select(_ => TestThread.Start(() =>
        {
            var one = listings.ForOneCommand();
            ready.SignalAndWait(TestContext.Current.CancellationToken);
            one.Look(listing.Names.Select(name => (listing, name)));
        }))];

        commands.ForEach(command => command.Join());

        Assert.Equal(names.Order(StringComparer.Ordinal), files.Looks.Order(StringComparer.Ordinal));
        Assert.InRange(files.Most, 2, 16);
    }

    /// <summary>Counts the looks at names, and how many were under way at once.</summary>
    private sealed class Watched(IFileSystem files) : PassThroughFileSystem(files)
    {
        private int _now;
        private int _most;

        public System.Collections.Concurrent.ConcurrentQueue<string> Looks { get; } = new();

        public int Most => _most;

        public override PathKind KindOf(string path)
        {
            Looks.Enqueue(path);
            var now = Interlocked.Increment(ref _now);

            for (var most = _most; now > most && Interlocked.CompareExchange(ref _most, now, most) != most; most = _most)
            {
            }

            // Long enough for the others to come: a look waits on the machine.
            Thread.Sleep(2);
            Interlocked.Decrement(ref _now);

            return base.KindOf(path);
        }
    }

    private HollowedMounts Of(
        IReadOnlyList<string> places,
        (string Point, string Place)[] mounts,
        string? over,
        Distribution? files = null,
        IReadOnlyList<string>? stands = null,
        IReadOnlyList<string>? written = null,
        HollowedBounds? bounds = null,
        WindowsListings? listings = null,
        string? late = null,
        HollowedOnce? once = null)
    {
        files ??= new Distribution(_root.Path);

        var table = WindowsMountTable.Read("25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
            + string.Concat(mounts.Select((mount, at) => $"{50 + at} 25 0:{50 + at} / {mount.Point} rw,noatime - 9p {mount.Place.Replace(@"\", @"\134", StringComparison.Ordinal)} rw,aname=drvfs;path={mount.Place}\n")));
        var letters = WindowsDouble.Disks();

        if (over is not null)
        {
            letters.Devices["S:"] = $@"\??\{over}";
        }

        var told = new WindowsHostTold("windows", null, null) { Letters = over is null ? null : letters, LettersWhy = over is null ? "that machine told no letters" : null };

        // The one rule walks the way to what a letter stands for, which this system can only where whole paths begin with '/'.
        string? OnWindows(string path) => OperatingSystem.IsWindows() && over is not null && table.PlaceOf(path) is { } there
            ? SpeltPath.FromWhatItsLetterStandsFor(there, letters) ?? there
            : TreeMachines.PlaceOnWindows(files, table, path, () => told);

        return HollowedMounts.Of(files, listings ?? new WindowsListings(files), table, places, OnWindows, stands ?? [], written ?? [], unseen: _ => false, bounds ?? Bounds(room: null), late, once: once);
    }

    /// <summary>What bubblewrap takes: <paramref name="room"/> arguments of names, <paramref name="own"/> this user's own place and <paramref name="idle"/> a directory the work has no business in.</summary>
    private static HollowedBounds Bounds(int? room, string? own = null, string? idle = null) => new("bubblewrap", room, place => place == own, directory => directory == idle);

    private void Make(params string[] paths)
    {
        foreach (var file in paths)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_root.Path + file)!);
            File.WriteAllText(_root.Path + file, "text");
        }
    }

    /// <summary>A distribution's files, each whole path of it kept below <paramref name="root"/>.</summary>
    private sealed class Distribution(string root) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        /// <summary>An entry this process may not look at, nor read as a link.</summary>
        public string? Unread { get; init; }

        /// <summary>A directory this process may not list.</summary>
        public string? Unlisted { get; init; }

        /// <summary>A directory's short name, which nothing lists, and its long one.</summary>
        public (string Name, string Long) Short { get; init; } = ("/none", "/none");

        /// <summary>A directory that lists so many names more than are there.</summary>
        public (string Directory, int Names) Full { get; init; }

        /// <summary>Each path that was looked at.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Looked { get; } = new();

        public override string ResolveLinks(string path) => path;

        public override PathKind KindOf(string path)
        {
            Looked.Enqueue(path);

            return Kind(path);
        }

        private PathKind Kind(string path) => path == Unread && !base.IsLink(At(path)) ? throw Denied() : base.KindOf(At(path));

        public override DateTime DirectoryLastWriteTimeUtc(string path) => base.DirectoryLastWriteTimeUtc(At(path));

        public override bool DirectoryExists(string path) => base.DirectoryExists(At(path));

        public override bool FileExists(string path) => base.FileExists(At(path));

        public override string? SymbolicLinkTarget(string path) => path == Unread ? throw Denied() : base.SymbolicLinkTarget(At(path));

        /// <summary>How many times a directory was listed.</summary>
        public int Listings { get; set; }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            Listings++;

            return FilesIn(path, recursive);
        }

        private IEnumerable<string> FilesIn(string path, bool recursive) => Named(path, base.EnumerateFiles(At(path), recursive))
            .Concat(path == Full.Directory ? Enumerable.Range(0, Full.Names).Select(at => $"{path}/n{at}") : []);

        public override IEnumerable<string> EnumerateDirectories(string path) => Named(path, base.EnumerateDirectories(At(path)));

        private IEnumerable<string> Named(string path, IEnumerable<string> entries)
            => path == Unlisted ? throw Denied() : entries.Select(entry => $"{path}/{Path.GetFileName(entry)}");

        private string At(string path) => root + (path.StartsWith(Short.Name, StringComparison.Ordinal) ? Short.Long + path[Short.Name.Length..] : path);

        private static UnauthorizedAccessException Denied() => new("Access to the path is denied.");
    }
}
