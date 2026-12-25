using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>Where a WSL distribution reaches the drives of the Windows machine it runs on.</summary>
public sealed class WindowsDriveMountsTests
{
    /// <summary>
    /// What a distribution lists as mounted, as Linux writes <c>/proc/self/mountinfo</c>: the drives' lines among the
    /// distribution's own, a bind mount of a folder of the drive listed first, and WSL's share of the GPU's drivers.
    /// </summary>
    private const string Mounts =
        "30 25 0:27 / /mnt/wsl rw,relatime shared:1 - tmpfs none rw\n"
        + "60 25 0:50 /Users /home/u/win rw,noatime shared:5 - 9p C:\\134 rw,dirsync,aname=drvfs;path=C:\\;uid=1000\n"
        + "40 25 0:40 / /usr/lib/wsl/drivers ro,nosuid,nodev,noatime - 9p drivers ro,dirsync,aname=drivers;fmask=222;dmask=222,mmap,access=client\n"
        + "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,dirsync,aname=drvfs;path=C:\\;uid=1000;gid=1000;symlinkroot=/mnt/,mmap,access=client,msize=65536,trans=fd,rfd=5,wfd=5\n"
        + "51 25 0:51 / /mnt/data\\040drive rw,noatime - 9p D:\\134 rw,aname=drvfs;path=D:\\\n";

    /// <summary>
    /// A drive is found by the line that mounts the whole of it - named as Windows names it, in either case, with or without
    /// its backslash - and its mount read back as it is, a space in it written as the system writes one; a bind mount of one
    /// of its folders, listed before it, is no mount of it; one no line mounts is found nowhere.
    /// </summary>
    [Theory]
    [InlineData("C:\\", "/mnt/c")]
    [InlineData("c:", "/mnt/c")]
    [InlineData("D:\\", "/mnt/data drive")]
    [InlineData("E:\\", null)]
    [InlineData("none", null)]
    public void ADrive_IsFoundByTheLineThatMountsTheWholeOfIt(string drive, string? mount)
        => Assert.Equal(mount, WindowsDriveMounts.In(Mounts, drive));

    /// <summary>
    /// A drive WSL mounts by 9p over virtio is listed with a tag for its source, the drive named only by the <c>path=</c> of
    /// its <c>aname</c>, which 9p writes as it stands - so it is read as it stands, a backslash and three digits there a
    /// folder's name and never a character - and is found by that path; a folder of a drive mounted on its own is no mount of
    /// the drive.
    /// </summary>
    [Theory]
    [InlineData("C:\\", "/mnt/c")]
    [InlineData("d:", "/mnt/d")]
    [InlineData("E:\\", null)]
    [InlineData("F:\\", null)]
    public void ADriveMountedByATag_IsFoundByThePathItsAnameNames_ReadAsItStands(string drive, string? mount)
    {
        const string Tagged =
            "50 25 0:50 / /mnt/c rw,noatime - 9p drvfs rw,dirsync,aname=drvfs;path=C:\\;uid=1000;gid=1000;symlinkroot=/mnt/,mmap,access=client,msize=262144,trans=virtio\n"
            + "51 25 0:51 / /mnt/d rw,noatime - 9p drvfsa rw,aname=drvfs;path=D:\\;uid=1000;gid=1000\n"
            + "52 25 0:52 / /mnt/shared rw,noatime - 9p drvfs rw,aname=drvfs;path=E:\\shared;uid=1000;gid=1000\n"
            + "53 25 0:53 / /mnt/n rw,noatime - 9p drvfs rw,aname=drvfs;path=F:\\134;uid=1000\n";

        Assert.Equal(mount, WindowsDriveMounts.In(Tagged, drive));
    }

    /// <summary>
    /// A hidden place of the Windows machine is hidden below every mount whose place there - what it mounts, and below that
    /// the folder its root is - is it or holds it, by the rest of its path, a slash before each name; a mount whose place lies
    /// inside it, a bind of one of its folders or files elsewhere, is hidden whole; places compared whatever the letter case
    /// and either separator read; a place no mount reaches is hidden nowhere, and a folder's name that only begins as a
    /// mounted folder's does is no place in it. Judged by what a double says of the machine: nothing is asked of any.
    /// </summary>
    [Theory]
    [InlineData(@"C:\Users\u\.ssh", new[] { "/mnt/c/Users/u/.ssh", "/home/u/win/.ssh", "/srv/deploy-keys" })]
    [InlineData(@"C:\Users\other", new[] { "/mnt/c/Users/other" })]
    [InlineData(@"C:\Users\u", new[] { "/mnt/c/Users/u", "/home/u/win", "/srv/deploy-keys" })]
    [InlineData("c:/work/keys/", new[] { "/mnt/c/work/keys", "/work/keys", "/mnt/k" })]
    [InlineData(@"C:\work", new[] { "/mnt/c/work", "/work", "/mnt/k" })]
    [InlineData(@"C:\workshop", new[] { "/mnt/c/workshop" })]
    [InlineData(@"C:\", new[] { "/mnt/c", "/work", "/home/u/win", "/srv/deploy-keys", "/mnt/k", "/mnt/my dir" })]
    [InlineData(@"C:\My Dir\x", new[] { "/mnt/c/My Dir/x", "/mnt/my dir/x" })]
    [InlineData(@"\\Server\Share\keys", new[] { "/mnt/share/keys" })]
    [InlineData(@"D:\keys", new[] { "/mnt/data drive/keys" })]
    [InlineData(@"E:\keys", new string[] { })]
    public void AHiddenPlace_IsHiddenBelowEveryMountReachingIt_AndAMountInsideItWhole(string place, string[] reached)
    {
        const string Reaching =
            "30 25 0:27 / /mnt/wsl rw,relatime - tmpfs none rw\n"
            + "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000;gid=1000\n"
            + "51 25 0:51 / /work rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\work;uid=1000\n"
            + "52 25 0:52 / /mnt/share rw,noatime - 9p \\134\\134server\\134share rw,aname=drvfs;path=\\\\server\\share\n"
            + "53 25 0:53 / /mnt/data\\040drive rw,noatime - 9p D:\\134 rw,aname=drvfs;path=D:\\\n"
            + "60 25 0:50 /Users/u /home/u/win rw,noatime shared:5 - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "61 25 0:50 /Users/u/.ssh/deploy /srv/deploy-keys rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "62 25 0:51 /keys /mnt/k rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\work;uid=1000\n"
            + "63 25 0:62 / /mnt/my\\040dir rw - 9p drvfs rw,aname=drvfs;path=C:\\My Dir;uid=1000\n";

        Assert.Equal(
            [.. reached.Select(one => new IsolatedPath(one, Directory: true))],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Reaching, null), [new IsolatedPath(place, Directory: true)], Opening, Machine()));
    }

    /// <summary>
    /// A path of the distribution lies on the place of the Windows machine the deepest mount holding it gives - a drive's,
    /// a bind mount of one of its folders deeper than the drive's - by the rest of the path below it, a backslash before each
    /// name; a mount of the distribution's own as deep, listed after one of that machine's, or deeper, hides that machine's
    /// files there, and a path no mount of that machine holds lies on none of its places; and a place of that machine is
    /// reached by its deepest mount, whatever the letter case it is named in, one hidden by a mount of the distribution's own
    /// reached by none. A mount elsewhere whose place the table does not say changes none of it.
    /// </summary>
    [Theory]
    [InlineData("/mnt/d/work/repo", @"D:\work\repo")]
    [InlineData("/mnt/d/work/repo/", @"D:\work\repo")]
    [InlineData("/mnt/d", @"D:\")]
    [InlineData("/home/u/win/repo", @"C:\Users\u\repo")]
    [InlineData("/mnt/d/scratch/x", null)]
    [InlineData("/mnt/dd/x", null)]
    [InlineData("/home/u/repo", null)]
    [InlineData(@"D:\work\repo", null)]
    public void APathOfTheDistribution_LiesOnThePlaceItsDeepestMountGives(string path, string? place)
    {
        const string Listed =
            "20 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
            + "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "51 25 0:51 / /mnt/d rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n"
            + "60 25 0:50 /Users/u /home/u/win rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "70 51 0:70 / /mnt/d/scratch rw,relatime - tmpfs none rw\n";
        var table = WindowsMountTable.Read(Listed);

        Assert.Equal(place, table.PlaceOf(path));
        Assert.Equal(place, WindowsMountTable.Read(Listed + "80 25 0:80 / /mnt/e rw - virtiofs drvfsE rw\n").PlaceOf(path));

        if (place is not null)
        {
            // Reached back by the deepest mount of the place, its letter case as the place names it.
            Assert.Equal(path.TrimEnd('/'), table.PathOf(place));
            Assert.Equal(path.TrimEnd('/'), table.PathOf(place.ToLowerInvariant()));
        }
    }

    /// <summary>
    /// The table tells three answers apart by the deepest mount holding a path: the place of the Windows machine it is, the
    /// distribution's own files, or why neither can be told - a mount of that machine's whose place it does not say, both of
    /// two mounts WSL 1 made of one place, which no reader can tell apart, and, for every path, a line that does not read. A
    /// mount of the distribution's own inside an untold one is its own, and every other path is told as it was. Red where an
    /// untold path is answered as the distribution's own (WindowsMountTable.OnWindows).
    /// </summary>
    [Fact]
    public void WhoseFilesAPathLiesOn_IsToldByItsDeepestMount_UntoldApartFromTheDistributionsOwn()
    {
        const string Listed =
            "20 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
            + "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "80 25 0:80 / /mnt/e rw - virtiofs drvfsE rw\n"
            + "81 80 0:81 / /mnt/e/own rw - tmpfs none rw\n"
            + "90 25 0:90 / /mnt/f rw - drvfs F:\\134 rw\n"
            + "91 25 0:90 / /home/u/f rw - drvfs F:\\134 rw\n"
            + "92 25 0:92 / /mnt/v rw - 9p drvfs rw,aname=drvfs;path=\\\\?\\Volume{6c8b3b2a-1111-4222-8333-944455556666}\\x;uid=1000\n";
        var table = WindowsMountTable.Read(Listed);

        Assert.Equal((@"C:\work", null), Told("/mnt/c/work"));
        Assert.Null(table.OnWindows("/home/u/app"));
        Assert.Null(table.OnWindows("/mnt/e/own/app"));
        Assert.Equal((null, "'/mnt/e' mounts that machine's files as virtiofs from 'drvfsE', and the table does not say which place of that machine it mounts"), Told("/mnt/e/app"));
        Assert.StartsWith(@"WSL 1's drvfs mounts 'F:\' from its root at both '/mnt/f' and '/home/u/f'", Told("/mnt/f/app").Why, StringComparison.Ordinal);
        Assert.Equal(Told("/mnt/f/app"), Told("/home/u/f/app"));
        Assert.StartsWith("'/mnt/v' mounts that machine's files from ", Told("/mnt/v/app").Why, StringComparison.Ordinal);

        var torn = WindowsMountTable.Read(Listed + "torn\n");

        Assert.All(["/mnt/c/work", "/home/u/app"], path => Assert.StartsWith("line 8 of '/proc/self/mountinfo' is in no shape", torn.OnWindows(path)?.Why, StringComparison.Ordinal));

        (string? Place, string? Why) Told(string path) => (table.OnWindows(path)?.Place, table.OnWindows(path)?.Why);
    }

    /// <summary>
    /// A place of the Windows machine a mount of the distribution's own hides - mounted at a folder of a drive's mount, or at
    /// the drive's own point after it - is reached by no path of the distribution, and a place no mount reaches by none.
    /// </summary>
    [Theory]
    [InlineData(@"D:\scratch\x")]
    [InlineData(@"E:\x")]
    [InlineData("/mnt/d/x")]
    public void APlaceAMountOfTheDistributionsOwnHides_IsReachedByNoPath(string place)
    {
        const string Listed =
            "51 25 0:51 / /mnt/d rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n"
            + "70 51 0:70 / /mnt/d/scratch rw,relatime - tmpfs none rw\n";

        Assert.Null(WindowsMountTable.Read(Listed).PathOf(place));
        Assert.Null(WindowsMountTable.Read(Listed + "71 25 0:71 / /mnt/d rw,relatime - tmpfs none rw\n").PathOf(@"D:\work"));
    }

    /// <summary>
    /// A mount's source or the <c>path=</c> its <c>aname</c> gives, spelt by a device's prefix, is read as the drive or the
    /// share that prefix names, as every one is read, so a place below it is hidden there; one whose device names no drive
    /// and no share - a volume by its number - leaves every place untold, and the pull is refused naming the mount.
    /// </summary>
    [Fact]
    public void AMountByADevicesPrefix_IsReadAsTheDriveOrShareItNames_AndOneNamingNeitherIsRefused()
    {
        const string Devices =
            "50 25 0:50 / /home/u/win rw - 9p \\134\\134?\\134C:\\134Users\\134u rw,aname=drvfs;path=\\\\?\\C:\\Users\\u;uid=1000\n"
            + "51 25 0:51 / /mnt/s rw - 9p drvfs rw,aname=drvfs;path=\\\\?\\UNC\\server\\share;uid=1000\n";
        IsolatedPath keys = new(@"C:\Users\u\.ssh", Directory: true);
        IsolatedPath shared = new(@"\\server\share\keys", Directory: false);

        Assert.Equal(
            [new IsolatedPath("/home/u/win/.ssh", Directory: true), new IsolatedPath("/mnt/s/keys", Directory: false)],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Devices, null), [keys, shared], Opening, Machine()));

        var volume = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            new SyncMountsAnswer(Devices + "52 25 0:52 / /mnt/v rw - 9p drvfs rw,aname=drvfs;path=\\\\?\\Volume{6c8b3b2a-1111-4222-8333-944455556666}\\x;uid=1000\n", null),
            [keys],
            Opening,
            Machine()));

        Assert.Equal(
            (HarnessExit.Refused, @"Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for '/mnt/v' mounts that machine's files from '\\?\Volume{6c8b3b2a-1111-4222-8333-944455556666}\x', a device whose place on a drive or a share its name cannot tell, and no read may reach a place the isolation hides."),
            (volume.ExitCode, volume.Message));
    }

    /// <summary>
    /// A mount of a share this machine serves - by a drive letter mapped to it, or by its own path, its server named
    /// <c>localhost</c> or by this machine's own name - opens the folder the share holds, so a hidden place in that folder is
    /// hidden below the mount; a share of another machine holds no place of this one's; a server whose name cannot be
    /// resolved leaves the mount untold, and the pull is refused naming it.
    /// </summary>
    [Fact]
    public void AMountOfAShareOfThisMachine_OpensTheFolderItServes_AndOneOfAServerNoOneCanTellIsRefused()
    {
        const string Shares =
            "50 25 0:50 / /mnt/z rw - 9p drvfs rw,aname=drvfs;path=Z:\\;uid=1000\n"
            + "51 25 0:51 / /mnt/u rw - 9p drvfs rw,aname=drvfs;path=\\\\MYPC\\Users;uid=1000\n"
            + "52 25 0:52 / /mnt/nas rw - 9p drvfs rw,aname=drvfs;path=\\\\nas\\Users;uid=1000\n";
        var machine = Machine();
        machine.Devices["Z:"] = @"\Device\LanmanRedirector\;Z:0000000000012345\localhost\C$";
        machine.Servers["localhost"] = ServerIs.ThisMachine;
        machine.Servers["MYPC"] = ServerIs.ThisMachine;
        machine.Servers["gone"] = ServerIs.Untold;
        machine.Shares["C$"] = @"C:\";
        machine.Shares["Users"] = @"C:\Users";

        Assert.Equal(
            [new IsolatedPath("/mnt/z/Users/u/.ssh", Directory: true), new IsolatedPath("/mnt/u/u/.ssh", Directory: true)],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Shares, null), [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)], Opening, machine));

        var gone = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            new SyncMountsAnswer(Shares + "53 25 0:53 / /mnt/g rw - 9p drvfs rw,aname=drvfs;path=\\\\gone\\x;uid=1000\n", null),
            [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)],
            Opening,
            machine));

        Assert.Equal(
            (HarnessExit.Refused, @"Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for '/mnt/g' mounts '\\gone\x', and which place of this machine that opens cannot be told: whether its server 'gone' is this machine cannot be told: its name could not be read: the call failed, and no read may reach a place the isolation hides."),
            (gone.ExitCode, gone.Message));
    }

    /// <summary>
    /// For a WSL distribution, which cannot tell a short name from any other, a hidden place is held from each place its
    /// volume is mounted at - a drive's root or an NTFS folder mount point - by its long spelling, and, for each of its names with a short form of its own, by the long names before it then that
    /// short one, hidden whole: k names with short forms give k + 1 spellings from each mount point, each name asked once.
    /// A mount whose source is spelt by short names is judged by the long names the system opens it as.
    /// </summary>
    [Fact]
    public void AHiddenPlace_IsHeldByItsLongSpelling_AndWholeByEachShortNameOnItsWay_FromEveryMountPointOfItsVolume()
    {
        const string Names =
            "50 25 0:50 / /mnt/c rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "51 25 0:51 / /mnt/d rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n"
            + "52 25 0:52 / /home/u/win rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\Users\\LONGUS~1;uid=1000\n";
        var machine = Machine();
        machine.Volumes.Add([@"D:\", @"C:\data\"]);
        machine.Names.Add((@"C:\Users\LongUserName", @"C:\Users\LONGUS~1"));
        machine.Names.Add((@"C:\Users\LongUserName\.ssh", @"C:\Users\LongUserName\SSH~1"));
        var opening = new HiddenPlacesTests.Bare(path => path.Replace("LONGUS~1", "LongUserName", StringComparison.OrdinalIgnoreCase));
        var spelt = new PlaceSpellings(opening, machine).All([new IsolatedPath(@"C:\Users\LongUserName\.ssh", Directory: false), new IsolatedPath(@"C:\data\keys", Directory: false)]);

        Assert.Equal(
            [
                (@"C:\Users\LongUserName\.ssh", false), (@"C:\data\keys", false), (@"D:\keys", false),
                (@"C:\Users\LONGUS~1", true), (@"C:\Users\LongUserName\SSH~1", true),
            ],
            spelt.WholeByShortNames.Select(place => (place.Path, place.Directory)));
        Assert.Equal([(@"C:\Users\LongUserName\.ssh", false), (@"C:\data\keys", false), (@"D:\keys", false)], spelt.Places.Select(place => (place.Path, place.Directory)));
        Assert.Equal([new ShortenedName(@"C:\Users\LongUserName", "LONGUS~1"), new ShortenedName(@"C:\Users\LongUserName\.ssh", "SSH~1")], spelt.Shortened);
        Assert.Equal([@"C:\Users", @"C:\Users\LongUserName", @"C:\Users\LongUserName\.ssh", @"C:\data", @"C:\data\keys", @"D:\keys"], machine.Asked);
        Assert.Equal(
            [
                ("/mnt/c/Users/LongUserName/.ssh", false), ("/mnt/c/data/keys", false), ("/mnt/c/Users/LONGUS~1", true), ("/mnt/c/Users/LongUserName/SSH~1", true),
                ("/mnt/d/keys", false), ("/home/u/win/.ssh", false), ("/home/u/win/SSH~1", true),
            ],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Names, null), spelt.WholeByShortNames, opening, machine).Select(place => (place.Path, place.Directory)));
    }

    /// <summary>
    /// A hidden place whose spellings cannot all be told - a name on its way whose short form the system cannot tell: on a
    /// disk of this machine's, at a share's root this account may not list behind a mapped letter, or at a drive's folder it
    /// may not list behind a link - is held by every spelling told before the one that cannot be, and as it was given, and is
    /// untold, naming the place and why, with what to do, which the isolation refuses wherever it would hide it.
    /// </summary>
    [Theory]
    [InlineData(@"C:\Users\u\.ssh", @"C:\Users\u", new[] { @"C:\Users\u\.ssh" })]
    [InlineData(@"H:\AppData\Roaming\GitHub CLI", @"\\fs\users$\u", new[] { @"\\fs\users$\u\AppData\Roaming\GitHub CLI", @"H:\AppData\Roaming\GitHub CLI" })]
    [InlineData(@"C:\Users\u\.aws\credentials", @"D:\sync", new[] { @"D:\sync\aws\credentials", @"C:\Users\u\.aws\credentials" })]
    public void ASpellingThatCannotBeTold_LeavesThePlaceUntold_NamingIt_HeldByEverySpellingToldBefore(string place, string untold, string[] held)
    {
        const string Why = "this account may not list the folder holding it";
        var machine = Machine();
        machine.Devices["H:"] = @"\Device\LanmanRedirector\;H:0000000000012345\fs\users$\u";
        machine.Untold[untold] = Why;
        var opening = new HiddenPlacesTests.Bare(path => path.StartsWith(@"C:\Users\u\.aws", StringComparison.OrdinalIgnoreCase) ? @"D:\sync\aws" + path[15..] : path);
        IsolatedPath hidden = new(place, Directory: true);

        var spelt = new PlaceSpellings(opening, machine).All([hidden]);

        Assert.Equal([.. held.Select(path => hidden with { Path = path })], spelt.Places);
        Assert.Equal(new UnplacedPlace(place, $"the short name of '{untold}', on the way to the hidden place '{place}', cannot be told: {Why}", PlaceSpellings.Remedy), spelt.Untold);
    }

    /// <summary>
    /// A hidden place spelt by a share this machine serves - by its own path, or by a letter mapped to it - is the folder the
    /// share opens, so a mount of that folder's drive hides it below the mount, as the place spelt by the drive is.
    /// </summary>
    [Fact]
    public void AHiddenPlaceSpeltByAShareOfThisMachine_IsHiddenWhereItsFoldersDriveIsMounted()
    {
        var machine = Machine();
        machine.Devices["Z:"] = @"\Device\LanmanRedirector\;Z:0000000000012345\localhost\D$";
        machine.Servers["localhost"] = ServerIs.ThisMachine;
        machine.Shares["D$"] = @"D:\";
        var spelt = new PlaceSpellings(Opening, machine).All([new IsolatedPath(@"\\localhost\D$\keys", Directory: false), new IsolatedPath(@"Z:\keys", Directory: false)]);

        Assert.Equal([new IsolatedPath(@"D:\keys", Directory: false)], spelt.Places);
        Assert.Equal(
            [new IsolatedPath("/mnt/data drive/keys", Directory: false)],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Mounts, null), spelt.Places, Opening, machine));
    }

    /// <summary>
    /// What a mount mounts and each hidden place are read as the system opens them: a junction a mount's source is, into a
    /// hidden place, hides the mount whole; one on a hidden place's own way is read where it leads, so the place is hidden
    /// below the mount of where it really is. A source that is there but cannot be opened leaves the place it reaches untold,
    /// and the pull is refused naming it.
    /// </summary>
    [Fact]
    public void AJunctionOnAMountsSourceOrAHiddenPlacesWay_IsReadWhereItLeads_AndASourceThatCannotBeOpenedIsRefused()
    {
        const string Junctions =
            "50 25 0:50 / /mnt/c rw - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n"
            + "51 25 0:51 / /mnt/j rw - 9p drvfs rw,aname=drvfs;path=C:\\j;uid=1000\n";
        var opening = new HiddenPlacesTests.Bare(path => path.StartsWith(@"C:\j", StringComparison.OrdinalIgnoreCase) ? @"C:\Users\u\.ssh" + path[4..]
            : path.StartsWith(@"C:\link", StringComparison.OrdinalIgnoreCase) ? @"C:\Users\u" + path[7..]
            : path);
        var machine = Machine();
        var spelt = new PlaceSpellings(opening, machine).All([new IsolatedPath(@"C:\link\.ssh", Directory: true)]);

        Assert.Equal(
            [new IsolatedPath("/mnt/c/Users/u/.ssh", Directory: true), new IsolatedPath("/mnt/j", Directory: true)],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Junctions, null), spelt.Places, opening, machine));

        var locked = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            new SyncMountsAnswer(Junctions + "52 25 0:52 / /mnt/x rw - 9p drvfs rw,aname=drvfs;path=C:\\locked;uid=1000\n", null),
            spelt.Places,
            new Locked(opening, @"C:\locked"),
            machine));

        Assert.Equal(
            (HarnessExit.Refused, @"Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for '/mnt/x' mounts 'C:\locked', and which place of this machine that opens cannot be told: 'C:\locked' could not be opened and named: Access to the path 'C:\locked' is denied, and no read may reach a place the isolation hides."),
            (locked.ExitCode, locked.Message));
    }

    /// <summary>
    /// A drive letter mapped to a folder below a share keeps that folder: one mapped to a folder of a share this machine
    /// serves opens that folder of its own, one mapped to a folder of another machine's share is that folder there, never the
    /// share's root; and a letter defined onto a folder of a volume of this machine is read where the system opens it.
    /// </summary>
    [Fact]
    public void ALetterMappedOrDefinedOntoAFolder_OpensThatFolder_NeverTheRootAbove()
    {
        const string Letters =
            "50 25 0:50 / /mnt/h rw - 9p drvfs rw,aname=drvfs;path=H:\\;uid=1000\n"
            + "51 25 0:51 / /mnt/m rw - 9p drvfs rw,aname=drvfs;path=M:\\;uid=1000\n"
            + "52 25 0:52 / /mnt/r rw - 9p drvfs rw,aname=drvfs;path=R:\\;uid=1000\n";
        var machine = Machine();
        machine.Devices["H:"] = @"\Device\LanmanRedirector\;H:0000000000012345\localhost\C$\Users\u";
        machine.Devices["M:"] = @"\Device\LanmanRedirector\;M:0\nas\share\folder";
        machine.Devices["R:"] = @"\Device\HarddiskVolume3\Users\u";
        machine.Servers["localhost"] = ServerIs.ThisMachine;
        machine.Shares["C$"] = @"C:\";
        var opening = new HiddenPlacesTests.Bare(path => path.StartsWith(@"R:\", StringComparison.OrdinalIgnoreCase) ? @"C:\Users\u" + path[2..] : path);

        Assert.Equal(
            [new IsolatedPath("/mnt/h/.ssh", Directory: true), new IsolatedPath("/mnt/m/keys", Directory: false), new IsolatedPath("/mnt/r/.ssh", Directory: true)],
            WindowsMountReach.Of(
                "wsl Ubuntu",
                new SyncMountsAnswer(Letters, null),
                [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true), new IsolatedPath(@"\\nas\share\folder\keys", Directory: false), new IsolatedPath(@"\\nas\share\keys", Directory: false)],
                opening,
                machine));
    }

    /// <summary>
    /// A hidden place that is not there, behind a link on its way that leads where nothing is yet, is held where the link
    /// leads too, for the place made there is it.
    /// </summary>
    [Fact]
    public void AHiddenPlaceNotThere_IsHeldWhereALinkOnItsWayLeads()
    {
        var bare = new HiddenPlacesTests.Bare(path => path.EndsWith(".ssh", StringComparison.Ordinal) ? null : path);
        IsolatedPath keys = new(@"C:\Users\u\.ssh", Directory: true);

        Assert.Equal(
            [keys, new IsolatedPath(@"D:\vault", Directory: true)],
            new PlaceSpellings(new Dangling(bare, keys.Path, @"D:\vault"), Machine()).Of(keys).Places);

        // Where a link on its way's text cannot be read, or leads past a place the walk cannot see past, where the place is
        // cannot be told: it is untold, held as it is, and said to whoever would hide it, never raised past it.
        (Exception Raised, string Why)[] unread =
        [
            (new IOException($"The link at '{keys.Path}' could not be read."), @"The link at 'C:\Users\u\.ssh' could not be read"),
            (new UntoldPathException(keys.Path, @"C:\Users\u", "is a link whose target could not be read"), @"Where 'C:\Users\u\.ssh' leads cannot be told past 'C:\Users\u', which is a link whose target could not be read"),
        ];

        foreach (var (raised, why) in unread)
        {
            var told = new PlaceSpellings(new Dangling(bare, keys.Path, target: null, raised), Machine()).Of(keys);

            Assert.Equal([keys], told.Places);
            Assert.Equal(
                new UnplacedPlace(keys.Path, @"where the hidden place 'C:\Users\u\.ssh' is cannot be told: where the links on the way to 'C:\Users\u\.ssh' lead could not be read: " + why, PlaceSpellings.Remedy),
                told.Untold);
        }
    }

    /// <summary>
    /// An entry the system will not open is no entry it says is not there: where a hidden place behind it is, and which place
    /// a mount of it opens, cannot be told, so the place is untold - which the isolation refuses - and a pull through the
    /// mount refused, naming what would not open and why.
    /// Only what the system says is not there is passed over as missing.
    /// </summary>
    [Fact]
    public void AnEntryTheSystemWillNotOpen_IsNoMissingOne_SoWhereItLeadsIsUntold_AndThePullRefused()
    {
        var opening = new Unopenable(Opening, @"C:\Users\u\link");
        var hidden = new PlaceSpellings(opening, Machine()).Of(new IsolatedPath(@"C:\Users\u\link\.ssh", Directory: true));

        Assert.Equal([new IsolatedPath(@"C:\Users\u\link\.ssh", Directory: true)], hidden.Places);
        Assert.Equal(
            @"where the hidden place 'C:\Users\u\link\.ssh' is cannot be told: 'C:\Users\u\link\.ssh' could not be opened and named: Access to the path 'C:\Users\u\link\.ssh' is denied",
            hidden.Untold?.Why);

        // One whose way leads past a place that cannot be seen past is there too, and told the same way, naming the place.
        var unseen = new UntoldPathException(@"C:\Users\u\link\.ssh", @"C:\Users\u\link", "is a link whose target could not be read");
        Assert.Equal(
            @"where the hidden place 'C:\Users\u\link\.ssh' is cannot be told: 'C:\Users\u\link\.ssh' could not be opened and named: Where 'C:\Users\u\link\.ssh' leads cannot be told past 'C:\Users\u\link', which is a link whose target could not be read",
            new PlaceSpellings(new Unopenable(Opening, @"C:\Users\u\link", unseen), Machine()).Of(new IsolatedPath(@"C:\Users\u\link\.ssh", Directory: true)).Untold?.Why);

        var refused = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            new SyncMountsAnswer(Mounts + "70 25 0:70 / /mnt/l rw - 9p drvfs rw,aname=drvfs;path=C:\\Users\\u\\link;uid=1000\n", null),
            [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)],
            opening,
            Machine()));

        Assert.Equal(
            (HarnessExit.Refused, @"Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for '/mnt/l' mounts 'C:\Users\u\link', and which place of this machine that opens cannot be told: 'C:\Users\u\link' could not be opened and named: Access to the path 'C:\Users\u\link' is denied, and no read may reach a place the isolation hides."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A share of this machine whose folder this account may not read from the share table refuses the pull through any
    /// mount of it, and leaves any hidden place spelt by it untold - which the isolation refuses - each naming the share and
    /// what lets an account read it; the drives WSL mounts by default are drive letters, which need no share table, so a pull
    /// through them goes on.
    /// </summary>
    [Fact]
    public void AShareOfThisMachineThisAccountMayNotRead_RefusesThePull_NamingTheShare_WhileTheDrivesNeedNone()
    {
        var machine = Machine();
        machine.Devices["Z:"] = @"\Device\LanmanRedirector\;Z:0000000000012345\localhost\C$";
        machine.Servers["localhost"] = ServerIs.ThisMachine;
        machine.Denied.UnionWith(["C$", "D$"]);
        static string Denied(string share) => $"this account may not read which folder the share '{share}' holds - Windows tells it to an account logged on to this machine, and to any other only as a member of its Administrators, Power Users, Print Operators or Server Operators group";

        Assert.Equal(
            [new IsolatedPath("/home/u/win/u/.ssh", Directory: true), new IsolatedPath("/mnt/c/Users/u/.ssh", Directory: true)],
            WindowsMountReach.Of("wsl Ubuntu", new SyncMountsAnswer(Mounts, null), [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)], Opening, machine));

        var mounted = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            new SyncMountsAnswer(Mounts + "70 25 0:70 / /mnt/z rw - 9p drvfs rw,aname=drvfs;path=Z:\\;uid=1000\n", null),
            [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)],
            Opening,
            machine));
        var spelt = new PlaceSpellings(Opening, machine).All([new IsolatedPath(@"\\localhost\D$\keys", Directory: false)]);

        Assert.Equal(
            (HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for '/mnt/z' mounts 'Z:\\', and which place of this machine that opens cannot be told: {Denied("C$")}, and no read may reach a place the isolation hides."),
            (mounted.ExitCode, mounted.Message));
        Assert.Equal([new IsolatedPath(@"\\localhost\D$\keys", Directory: false)], spelt.Places);
        Assert.Equal(new UnplacedPlace(@"\\localhost\D$\keys", $@"where the hidden place '\\localhost\D$\keys' is cannot be told: {Denied("D$")}", PlaceSpellings.Remedy), spelt.Untold);
    }

    /// <summary>
    /// What the system's share table answers of a share is read as its documentation says it: the folder it holds; or why that
    /// cannot be told, naming the share - none of that name, this account not let read it with what lets one, no folder, or
    /// another error by its number.
    /// </summary>
    [Theory]
    [InlineData(0, @"C:\", @"C:\", null)]
    [InlineData(0, null, null, "the share 'C$' holds no folder of this machine")]
    [InlineData(0, "", null, "the share 'C$' holds no folder of this machine")]
    [InlineData(2310, null, null, "this machine serves no share named 'C$'")]
    [InlineData(5, null, null, "this account may not read which folder the share 'C$' holds - Windows tells it to an account logged on to this machine, and to any other only as a member of its Administrators, Power Users, Print Operators or Server Operators group")]
    [InlineData(53, null, null, "which folder the share 'C$' holds could not be read (error 53)")]
    public void TheShareTablesAnswer_IsReadAsItsDocumentationSaysIt_NamingTheShare(int status, string? stored, string? folder, string? why)
    {
        var told = SharedFolderAnswer.Of("C$", status, stored);

        Assert.Equal((folder, why), (told.Place, told.Why));
    }

    /// <summary>
    /// A drive letter that is no disk of this machine's and stands for nothing it can tell - no device at all, or one no
    /// mapping or <c>subst</c> names - opens no place that can be told, said naming the letter and its device, so a mount of
    /// it refuses the pull; and letters, and shares of this machine's, read through each other round to one read already
    /// stand for nothing, said as such, never read round again.
    /// </summary>
    [Fact]
    public void ALetterThatStandsForNothingThisMachineCanTell_OrLettersAndSharesReadRoundToThemselves_OpenNoPlace()
    {
        var machine = Machine();
        machine.Devices["V:"] = @"\Device\VeraCryptVolumeV";
        machine.Devices["H:"] = @"\Device\LanmanRedirector\;H:0000000000012345\localhost\T";
        machine.Devices["M:"] = @"\Device\LanmanRedirector\;M:0000000000012345\localhost\S";
        machine.Servers["localhost"] = ServerIs.ThisMachine;
        machine.Shares["T"] = @"H:\";
        machine.Shares["S"] = @"M:\";

        Assert.Equal(
            [
                WindowsTold.Not("the drive letter X: stands for nothing this machine can tell (no device)"),
                WindowsTold.Not(@"the drive letter V: stands for nothing this machine can tell (\Device\VeraCryptVolumeV)"),
                WindowsTold.Not("the drive letters it is read through stand for each other"),
                WindowsTold.Not("the shares it is read through serve each other"),
            ],
            new[] { @"X:\keys", @"V:\keys", @"H:\keys", @"\\localhost\S\keys" }.Select(place => WindowsMountReach.Opened(place, Opening, machine)));

        var refused = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            new SyncMountsAnswer(Mounts + "70 25 0:70 / /mnt/x rw - 9p drvfs rw,aname=drvfs;path=X:\\;uid=1000\n", null),
            [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)],
            Opening,
            machine));

        Assert.Equal(
            (HarnessExit.Refused, "Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for '/mnt/x' mounts 'X:\\', and which place of this machine that opens cannot be told: the drive letter X: stands for nothing this machine can tell (no device), and no read may reach a place the isolation hides."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// On Windows, this machine's own names - <c>localhost</c>, its name, its loopback address and the unspecified addresses
    /// - are told to be this machine by the one owner of which host is (<see cref="MachineNames.Tell(string)"/>), none of them asked
    /// of any other: red where the unspecified address, which reaches this machine, is read as another's; and the administrative share Windows makes by default for the system's drive holds
    /// that drive's root where this account may read the share table, and is told why where it may not, naming the share.
    /// </summary>
    [Fact]
    public void ThisMachinesOwnNames_AreThisMachine_AndTheSystemDrivesAdminShare_HoldsItsRoot_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows serves shares by the names its paths give them.");

        var windows = new WindowsPlaces();
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        var share = $"{drive[0]}$";

        Assert.Equal(
            [ServerTold.ThisMachine, ServerTold.ThisMachine, ServerTold.ThisMachine, ServerTold.ThisMachine, ServerTold.ThisMachine],
            new[] { "localhost", Environment.MachineName, "127.0.0.1", "0.0.0.0", "::" }.Select(windows.Server));

        var told = windows.SharedFolder(share);

        if (told.Place is { } folder)
        {
            Assert.Equal(drive, folder, ignoreCase: true);
        }
        else
        {
            Assert.Contains(
                told,
                new[] { SharedFolderAnswer.AccessDenied, SharedFolderAnswer.NoSuchShare }.Select(status => SharedFolderAnswer.Of(share, status, null)));
        }
    }

    /// <summary>
    /// A drive mounted whole - by its letter, or by a share of this machine that serves its root - is judged at the drive's
    /// root, never at the directory current on it, which Windows reads a drive's letter and colon alone as: with this
    /// process standing in <c>C:\work\repo</c>, <c>/mnt/c</c> and a mount of <c>\\localhost\C$</c> each hide
    /// <c>C:\Users\u\.ssh</c> below them. A place that is no whole path - a letter alone, a disk's or one <c>subst</c> put
    /// over a folder, <c>C:x</c>, <c>\x</c> - is never opened, at any step, told why. The file system here reads such a path
    /// as Windows does, so code that hands one on is judged where the system would judge it.
    /// </summary>
    [Fact]
    public void ADriveMountedWhole_IsJudgedAtItsRoot_NeverAtTheDirectoryCurrentOnIt()
    {
        var machine = Machine();
        machine.Devices["Z:"] = @"\??\C:\work";
        machine.Servers["localhost"] = ServerIs.ThisMachine;
        machine.Shares["C$"] = @"C:\";
        var current = new CurrentOnEachDrive();
        string[] notWhole = ["C:", "C:x", @"\x", "Z:"];

        Assert.Equal(
            [new IsolatedPath("/home/u/win/u/.ssh", Directory: true), new IsolatedPath("/mnt/c/Users/u/.ssh", Directory: true), new IsolatedPath("/mnt/s/Users/u/.ssh", Directory: true)],
            WindowsMountReach.Of(
                "wsl Ubuntu",
                new SyncMountsAnswer(Mounts + "70 25 0:70 / /mnt/s rw - 9p drvfs rw,aname=drvfs;path=\\\\localhost\\C$;uid=1000\n", null),
                [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)],
                current,
                machine));
        Assert.Equal(
            [.. notWhole.Select(place => WindowsTold.Not($"'{place}' is no whole path, which is read against whatever directory is current, so it is never opened"))],
            notWhole.Select(place => WindowsMountReach.Opened(place, current, machine)));
    }

    /// <summary>
    /// On Windows, a drive mounted whole is judged at its root through the real file system, never at the directory current
    /// on it: with this process standing in a folder of its drive, a place at that drive's root is hidden below the mount.
    /// A place that is no whole path on Windows - one from <c>/</c>, which it reads on the current drive - is never opened,
    /// told why. The reading on every system is <see cref="ADriveMountedWhole_IsJudgedAtItsRoot_NeverAtTheDirectoryCurrentOnIt"/>.
    /// </summary>
    [Fact]
    public void ADriveMountedWhole_IsJudgedAtItsRootByTheRealFileSystem_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a drive's letter alone as the directory current on it.");

        var root = Path.GetPathRoot(Environment.CurrentDirectory)!;
        var files = new HarnessFactory().FileSystem;
        var windows = new WindowsPlaces();
        var name = Guid.NewGuid().ToString("N");

        Assert.Equal(
            [new IsolatedPath($"/mnt/x/{name}", Directory: true)],
            WindowsMountReach.Of(
                "wsl Ubuntu",
                new SyncMountsAnswer($"50 25 0:50 / /mnt/x rw - 9p drvfs rw,aname=drvfs;path={root};uid=1000\n", null),
                [new IsolatedPath(root + name, Directory: true)],
                files,
                windows));
        Assert.Equal(
            WindowsTold.Not("'/x' is no whole path, which is read against whatever directory is current, so it is never opened"),
            WindowsMountReach.Opened("/x", files, windows));
    }

    /// <summary>
    /// A file system that asks nothing of any machine and opens a place as Windows reads its text: a drive's letter and colon
    /// with no separator after them - the letter alone, <c>C:x</c> - from the directory current on that drive,
    /// <c>&lt;letter&gt;:\work\repo</c>, and a path rooted on no drive, <c>\x</c>, on the drive current, <c>C:</c>; every other
    /// place is there, opened as it is spelt.
    /// </summary>
    private sealed class CurrentOnEachDrive() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override string ResolveLinks(string path) => path;

        public override bool DirectoryExists(string path) => true;

        public override bool FileExists(string path) => true;

        public override string FinalPathAt(string directory)
            => PlatformPaths.NamesADrive(directory) && !PlatformPaths.IsWindowsAbsolute(directory) ? PlatformPaths.WindowsPlaceBelow($@"{directory[..2]}\work\repo", [directory[2..]])
                : directory.StartsWith('\\') && !PlatformPaths.NamesAShare(directory) ? PlatformPaths.WindowsPlaceBelow(@"C:\", [directory])
                : directory;
    }

    /// <summary>A file system whose link at <paramref name="link"/> leads to <paramref name="target"/>, by what it says; one that raises <paramref name="raised"/> where that is null.</summary>
    private sealed class Dangling(IFileSystem inner, string link, string? target, Exception? raised = null) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => string.Equals(path, link, StringComparison.OrdinalIgnoreCase)
                ? target ?? throw raised!
                : base.ResolveLinks(path);
    }

    /// <summary>
    /// A file system that opens places as another does, but where the entry <paramref name="entry"/>, and what is below it, will
    /// not open: the system refuses this account, or <paramref name="raised"/> where given, and says it is not there to a
    /// question that cannot tell.
    /// </summary>
    private sealed class Unopenable(IFileSystem inner, string entry, Exception? raised = null) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => !Behind(path) && base.DirectoryExists(path);

        public override bool FileExists(string path) => !Behind(path) && base.FileExists(path);

        public override string FinalPathAt(string directory)
            => Behind(directory) ? throw raised ?? new UnauthorizedAccessException($"Access to the path '{directory}' is denied.") : base.FinalPathAt(directory);

        private bool Behind(string path)
            => string.Equals(path, entry, StringComparison.OrdinalIgnoreCase) || path.StartsWith(entry + @"\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file system that asks nothing of any machine, which opens places as another does, but one that is there and will not open.</summary>
    private sealed class Locked(IFileSystem inner, string locked) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => string.Equals(path, locked, StringComparison.OrdinalIgnoreCase) || base.DirectoryExists(path);

        public override string FinalPathAt(string directory)
            => string.Equals(directory, locked, StringComparison.OrdinalIgnoreCase)
                ? throw new UnauthorizedAccessException($"Access to the path '{locked}' is denied.")
                : base.FinalPathAt(directory);
    }

    /// <summary>A file system that asks nothing of any machine: every place is there, opened as it is spelt.</summary>
    private static readonly HiddenPlacesTests.Bare Opening = new(path => path);

    /// <summary>
    /// A table that could not be read, one holding a mount of that machine's files whose place it does not say, and one where
    /// WSL 1's <c>drvfs</c> mounts a place more than once from its root - which its table writes a bind mount of a folder of it
    /// as too - leave where a read reaches a hidden place untold: the pull is refused, naming why.
    /// </summary>
    [Theory]
    [InlineData(null, "its mount table could not be read")]
    [InlineData("80 25 0:80 / /mnt/e rw,relatime - virtiofs a1b2 rw\n", "'/mnt/e' mounts that machine's files as virtiofs from 'a1b2', and the table does not say which place of that machine it mounts")]
    [InlineData("90 25 0:90 / /mnt/c rw - drvfs C:\\134 rw,uid=1000\n91 25 0:90 / /home/u/win rw - drvfs C:\\134 rw,uid=1000\n", @"WSL 1's drvfs mounts 'C:\' from its root at both '/mnt/c' and '/home/u/win', and its table writes a bind mount of a folder of it so too, so which folder each mounts cannot be told")]
    public void ATableThatCannotTellWhereAPlaceIsReached_RefusesThePull_NamingWhy(string? table, string why)
    {
        var refused = Assert.Throws<HarnessException>(() => WindowsMountReach.Of(
            "wsl Ubuntu",
            table is null ? new SyncMountsAnswer(null, "its mount table could not be read") : new SyncMountsAnswer(Mounts + table, null),
            [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)],
            Opening,
            Machine()));

        Assert.Equal(
            (HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: where wsl Ubuntu reaches the places this machine's isolation hides cannot be told, for {why}, and no read may reach a place the isolation hides."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A mount of the Windows machine's files whose place there the table does not say - a <c>virtiofs</c> mount, sourced by
    /// a tag; a 9p share of <c>drvfs</c> naming no <c>path=</c>; WSL 1's <c>drvfs</c> from no Windows path - and a line in no
    /// shape the system writes one in leave where a place of that machine is reached untold, said with why, where a share of WSL's own
    /// served under another name (the GPU's drivers) mounts no place a path names; a drive's own mount is still found, and
    /// each mount the table places is listed with the place it starts at.
    /// </summary>
    [Theory]
    [InlineData("80 25 0:80 / /mnt/e rw,relatime - virtiofs 6c8b3b2a-1111-4222-8333-944455556666 rw", "'/mnt/e' mounts that machine's files as virtiofs from '6c8b3b2a-1111-4222-8333-944455556666', and the table does not say which place of that machine it mounts")]
    [InlineData("81 25 0:81 / /mnt/f rw,noatime - 9p drvfs rw,aname=drvfs;uid=1000", "'/mnt/f' mounts that machine's files as 9p from 'drvfs', and the table does not say which place of that machine it mounts")]
    [InlineData("82 25 0:82 / /mnt/g rw,noatime - drvfs drvfs rw,uid=1000", "'/mnt/g' mounts that machine's files as drvfs from 'drvfs', and the table does not say which place of that machine it mounts")]
    [InlineData("83 25 0:83 / /mnt/h rw shared:9 9p drvfs rw", "line 6 of '/proc/self/mountinfo' is in no shape the system writes one in, so whether it mounts that machine's files cannot be told")]
    [InlineData("84 25 0:84 / /mnt/i rw - 9p", "line 6 of '/proc/self/mountinfo' is in no shape the system writes one in, so whether it mounts that machine's files cannot be told")]
    [InlineData("40 25 0:40 / /usr/lib/wsl/drivers ro - 9p drivers ro,aname=drivers;fmask=222", null)]
    public void AMountOfThatMachinesFilesTheTableCannotPlace_LeavesEveryPlaceUntold(string line, string? untold)
    {
        var table = WindowsMountTable.Read(Mounts + line + "\n");

        Assert.Equal(untold, table.Untold);
        Assert.Equal(
            [new WindowsMount(@"C:\Users", "/home/u/win"), new WindowsMount(@"C:\", "/mnt/c"), new WindowsMount(@"D:\", "/mnt/data drive")],
            table.Mounts);
        Assert.Equal("/mnt/c", table.Drive("C:"));
    }

    /// <summary>
    /// A 9p share's <c>aname</c> is read as the kernel writes it - as it holds it, then 9p's own options alone - so it runs
    /// to the last option after it that is none of 9p's, a comma in it its own; and a <c>drvfs</c> share's path as WSL
    /// writes it - raw, then WSL's own items alone - so it runs to the first of those, a semicolon in it its own. A path
    /// whose comma cut WSL's options when they were mounted is what the kernel holds, and what the share serves.
    /// </summary>
    [Theory]
    [InlineData(@"rw,aname=drvfs;path=C:\a,b;uid=1000;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfdno=8,wfdno=8", @"C:\a,b")]
    [InlineData(@"rw,aname=drvfs;path=C:\a;b;metadata;case=dir;symlinkroot=/mnt/,cache=0x5,access=client,trans=virtio", @"C:\a;b")]
    [InlineData(@"rw,aname=drvfs;path=C:\a,b;c;symlinkroot=/mnt/,trans=virtio", @"C:\a,b;c")]
    [InlineData(@"rw,aname=drvfs;path=C:\a,cache=0x5,trans=fd,rfdno=8,wfdno=8", @"C:\a")]
    public void APathHoldingACommaOrASemicolon_IsReadAsTheKernelAndWslWriteIt(string options, string place)
    {
        var table = WindowsMountTable.Read(Mounts + $"85 25 0:85 / /mnt/w rw,noatime - 9p drvfs {options}\n");

        Assert.Null(table.Untold);
        Assert.Contains(new WindowsMount(place, "/mnt/w"), table.Mounts);
    }

    /// <summary>The machine a row judges on, as a double says it: its drives C: and D: disks of its own, each mounted at its letter alone.</summary>
    internal static WindowsDouble Machine() => new()
    {
        Devices = new(StringComparer.OrdinalIgnoreCase) { ["C:"] = @"\Device\HarddiskVolume3", ["D:"] = @"\Device\HarddiskVolume4" },
        Volumes = [[@"C:\"], [@"D:\"]],
    };

    /// <summary>What is mounted, read from where the system lists it; a list that cannot be read is said, with why.</summary>
    [Fact]
    public void TheMounts_AreReadWhereTheSystemListsThem_AndAListThatCannotBeReadIsSaid()
    {
        var harness = new HarnessFactory();

        Assert.Equal(("/mnt/c", null), WindowsDriveMounts.Of(new Listing(harness.FileSystem, () => Mounts), "C:\\"));
        Assert.Equal((null, "'/proc/self/mountinfo' lists no mount of it"), WindowsDriveMounts.Of(new Listing(harness.FileSystem, () => Mounts), "E:\\"));
        Assert.Equal(
            (null, "what is mounted here could not be read from '/proc/self/mountinfo': Access to the path is denied"),
            WindowsDriveMounts.Of(new Listing(harness.FileSystem, () => throw new UnauthorizedAccessException("Access to the path is denied.")), "C:\\"));
    }

    /// <summary>
    /// A system is WSL's by WSL's own marks of one: its interop entry among the kernel's handlers of formats, as WSL
    /// registers it at the start or late; the directory it keeps its state in; or a mount of a drive of the Windows machine
    /// by whatever type - 9p's drvfs share, a virtiofs mount of a drvfs tag, WSL 1's drvfs, a drive's letter for a source.
    /// Never by the kernel's name alone, which a container run on WSL's kernel carries too and is no distribution of that
    /// Windows machine; nor by a share of some Windows machine any system may mount; nor on any system but Linux, every mark
    /// there - Windows reads <c>/run/WSL</c> from its current drive - so Windows is never told it is WSL.
    /// </summary>
    [Fact]
    public void ASystemIsWsls_ByWslsOwnMarks_NeverByItsKernelsNameAlone()
    {
        var harness = new HarnessFactory();
        const string virtiofs = "80 25 0:80 / /mnt/c rw,relatime - virtiofs drvfsC rw\n";
        const string drvfs = "70 25 0:70 / /mnt/c rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n";
        const string wsl1 = "60 25 0:60 / /mnt/c rw,noatime - drvfs C:\\ rw\n";
        const string share = "90 25 0:90 / /mnt/nas rw,relatime - cifs //nas/share rw\n";
        const string otherVirtiofs = "95 25 0:95 / /mnt/shared rw,relatime - virtiofs hostshare rw\n";
        bool Wsl(string mounts, string? marker = null, bool stateDirectory = false, PlatformId platform = PlatformId.Linux)
            => WslKernel.Says(platform, new Kernel(harness.FileSystem, mounts, marker, stateDirectory));

        Assert.Equal(
            (true, true, true, true, true, true),
            (Wsl(string.Empty, WslKernel.InteropMarker),
                Wsl(share, WslKernel.LateInteropMarker),
                Wsl(string.Empty, stateDirectory: true),
                Wsl(drvfs),
                Wsl(virtiofs),
                Wsl(wsl1)));
        Assert.Equal(
            (false, false, false),
            (Wsl(string.Empty), Wsl(share), Wsl(otherVirtiofs)));
        Assert.Equal(
            (false, false),
            (Wsl(drvfs, WslKernel.InteropMarker, stateDirectory: true, PlatformId.Windows), Wsl(drvfs, WslKernel.InteropMarker, stateDirectory: true, PlatformId.MacOs)));
    }

    /// <summary>
    /// The real file system, except that what is mounted reads as <paramref name="mounts"/>, the kernel's name as WSL's own
    /// kernels say it - as a container on WSL's kernel reads it too - WSL's interop entry is there only as
    /// <paramref name="marker"/> names it, WSL's state directory only where <paramref name="stateDirectory"/> says, and the
    /// root file system gives its identifier as <paramref name="rootId"/> answers (<see cref="RootId"/> where none is given).
    /// </summary>
    internal sealed class Kernel(IFileSystem inner, string mounts, string? marker, bool stateDirectory, Func<string>? rootId = null) : PassThroughFileSystem(inner)
    {
        /// <summary>The identifier a root file system gives itself where a row names none.</summary>
        public const string RootId = "8e4f0c2a7b1d3956";

        public override string FileSystemIdOf(string path)
            => path == "/" ? (rootId ?? (() => RootId))() : base.FileSystemIdOf(path);

        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? Reading(mounts)
                : path == "/proc/sys/kernel/osrelease" ? Reading("5.15.167.4-microsoft-standard-WSL2\n")
                : base.OpenRead(path);

        public override bool FileExists(string path)
            => path is WslKernel.InteropMarker or WslKernel.LateInteropMarker ? path == marker : base.FileExists(path);

        public override bool DirectoryExists(string path)
            => path == WslKernel.StateDirectory ? stateDirectory : base.DirectoryExists(path);
    }

    /// <summary>The real file system, except that what is mounted reads as <paramref name="mounts"/> answers.</summary>
    internal sealed class Listing(IFileSystem inner, Func<string> mounts) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? Reading(mounts()) : base.OpenRead(path);
    }
}
