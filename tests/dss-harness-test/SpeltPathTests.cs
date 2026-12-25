using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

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

    /// <summary>
    /// The directory this process is in is read only for a path that is not whole: a whole one, with a short name's mark in it
    /// or not, is made whole though it cannot be read, and one that needs it raises what kept it from being read.
    /// </summary>
    [Fact]
    public void ThisProcesssDirectory_IsReadOnlyForAPathThatIsNotWhole()
    {
        using var temp = new TempDirectory();
        var unreadable = () => new UnreadableProcessContext().CurrentDirectory;

        Assert.Equal(temp.Combine("a", "c.h"), SpeltPath.ByNameFrom(Path.Combine(temp.Combine("a", "b"), "..", "c.h"), unreadable));
        Assert.Equal(temp.Combine("a~1", "c.h"), SpeltPath.ByNameFrom(temp.Combine("a~1", "c.h"), unreadable));
        Assert.Equal(temp.Combine("a", "c.h"), SpeltPath.ByNameFrom(Path.Combine("a", "c.h"), () => temp.Path));
        Assert.Equal(UnreadableProcessContext.Why, Assert.Throws<FileNotFoundException>(() => SpeltPath.ByNameFrom("a", unreadable)).Message);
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
    /// A name the system takes for another where the path is asked for is told: on Windows one that ends in a dot or a space
    /// where it ends the path, and one that ends in a single dot before another name too, in a whole path, or in one from a
    /// whole directory - from its root, or below it. Never a <c>.</c> or a <c>..</c>, which are steps of a path and no names
    /// - a name before a <c>.</c> ends the path, and one before a <c>..</c> is not asked for - nor any on Linux and macOS,
    /// where every name is as it is spelt.
    /// </summary>
    [Theory]
    [InlineData("x.", true, true)]
    [InlineData("x ", true, false)]
    [InlineData("x..", true, false)]
    [InlineData("x", false, false)]
    [InlineData(".x", false, false)]
    [InlineData(".", false, false)]
    [InlineData("..", false, false)]
    public void ANameTheSystemTakesForAnother_IsToldByTheSystemsOwnRule(string name, bool atTheEnd, bool beforeAnother)
    {
        using var temp = new TempDirectory();
        var windows = OperatingSystem.IsWindows();

        Assert.Equal(atTheEnd && windows, SpeltPath.TakesForAnother(Path.Combine(temp.Path, name)));
        Assert.Equal(atTheEnd && windows, SpeltPath.TakesForAnother(temp.Path + "/sub/../" + name));
        Assert.Equal(atTheEnd && windows, SpeltPath.TakesForAnother("/from-no-drive/" + name, temp.Path));
        Assert.Equal(atTheEnd && windows, SpeltPath.TakesForAnother(Path.Combine("sub", name), temp.Path));
        Assert.Equal(atTheEnd && windows, SpeltPath.TakesForAnother(Path.Combine(temp.Path, name, ".")));
        Assert.Equal(beforeAnother && windows, SpeltPath.TakesForAnother(Path.Combine(temp.Path, name, "a")));
        Assert.False(SpeltPath.TakesForAnother(Path.Combine(temp.Path, name, "..")));
    }

    /// <summary>
    /// A name is told from a whole path, or from a whole directory, and never from where this process is: on Windows a
    /// path that is not whole, or a directory that is not, is refused naming it. On Linux and macOS no name is taken for
    /// another, and nothing is read.
    /// </summary>
    [Fact]
    public void APathOrADirectoryThatIsNotWhole_IsRefused_AndNothingIsReadOfWhereThisProcessIs()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.False(SpeltPath.TakesForAnother("sub/x."));
            Assert.False(SpeltPath.TakesForAnother("x.", "sub"));
            return;
        }

        Assert.Equal(
            @"'sub\x.' is no whole path, and a name is told from no directory this process is in. (Parameter 'path')",
            Assert.Throws<ArgumentException>(() => SpeltPath.TakesForAnother(@"sub\x.")).Message);
        Assert.Equal(
            @"'\x.' is no whole path, and a name is told from no directory this process is in. (Parameter 'path')",
            Assert.Throws<ArgumentException>(() => SpeltPath.TakesForAnother(@"\x.")).Message);
        Assert.Equal(
            @"'\from-no-drive' is no whole path, and a name is told from no directory this process is in. (Parameter 'directory')",
            Assert.Throws<ArgumentException>(() => SpeltPath.TakesForAnother("x.", @"\from-no-drive")).Message);
    }

    /// <summary>
    /// A device's name, with any extension, where it ends a path is taken for the device by the reading of a name Windows'
    /// device test made before Windows 11 (<see cref="BeforeWindows11"/>), and so for another; before another name it is a
    /// name, as that test reads the last name alone. Pins that reading on every system, as no runner of this suite has it:
    /// the rule's one comparison is given it in place of this system's.
    /// </summary>
    [Theory]
    [InlineData("aux.cy.js")]
    [InlineData("con.txt")]
    [InlineData("COM1.log")]
    [InlineData("nul.")]
    public void ADeviceName_WithAnyExtension_IsTakenForTheDevice_ByTheReadingBeforeWindows11(string name)
    {
        var directory = Path.GetTempPath();

        Assert.True(SpeltPath.TakesForAnother(name, directory, BeforeWindows11));
        Assert.False(SpeltPath.TakesForAnother(Path.Combine(name, "a"), directory, BeforeWindows11));
    }

    /// <summary>
    /// A device's name is told as this system reads it: taken for another where it ends a path on a Windows that makes it
    /// the device's, and one with a dot at its end on every Windows. Pins this system's own reading - on Windows 11, this
    /// machine's and every runner's, one with an extension, or with none in a directory, is no device; the reading before
    /// it is pinned by <see cref="ADeviceName_WithAnyExtension_IsTakenForTheDevice_ByTheReadingBeforeWindows11"/> alone.
    /// </summary>
    [Theory]
    [InlineData("con", false)]
    [InlineData("CONIN$", false)]
    [InlineData("aux.cy.js", false)]
    [InlineData("COM1.log", false)]
    [InlineData("nul.", true)]
    public void ADeviceName_IsToldAsThisSystemReadsIt(string name, bool everyWindows)
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(Path.GetFullPath(temp.Path), name);
        var windows = OperatingSystem.IsWindows();

        Assert.Equal(windows && (everyWindows || !string.Equals(Path.GetFullPath(path), path, StringComparison.Ordinal)), SpeltPath.TakesForAnother(path));
        Assert.Equal(windows && everyWindows, SpeltPath.TakesForAnother(Path.Combine(path, "a")));
    }

    /// <summary>
    /// A path Windows is given as it is, by <c>\\?\</c>, takes no name for another, and one on a share does as one on a
    /// drive; one from a root its text cannot place takes every name for another, given whole or from a directory, as
    /// nothing tells what is there. Pins this system's own reading; on Linux and macOS each is a name.
    /// </summary>
    [Fact]
    public void APathGivenAsItIs_TakesNoNameForAnother_AndOneOnAShareDoesAsOnADrive()
    {
        using var temp = new TempDirectory();
        var whole = Path.GetFullPath(temp.Path);

        Assert.False(SpeltPath.TakesForAnother(@"\\?\" + Path.Combine(whole, "x.")));
        Assert.Equal(OperatingSystem.IsWindows(), SpeltPath.TakesForAnother($@"\\localhost\{whole[0]}${whole[2..]}\x."));
        Assert.Equal(OperatingSystem.IsWindows(), SpeltPath.TakesForAnother(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x"));
        Assert.Equal(OperatingSystem.IsWindows(), SpeltPath.TakesForAnother(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x", whole));
    }

    /// <summary>
    /// <paramref name="path"/> from <paramref name="directory"/>, read as Windows' device test read a path before Windows
    /// 11: where its last name alone, up to its first dot and with the spaces at that end off, is a device's, whatever
    /// extension it has, the path is that device's; otherwise it is as it is spelt. Windows' "Naming Files, Paths, and
    /// Namespaces" says <c>NUL.txt</c> and <c>NUL.tar.gz</c> are <c>NUL</c>. .NET's "File path formats on Windows
    /// systems" reads <c>COM1.TXT\file1.txt</c> as <c>\\.\COM1</c> too, a device's name before another; the device test
    /// reads the last name alone, and so does this reading. The device names are this project's list
    /// (<see cref="ConfinedPaths.DeviceNames"/>).
    /// </summary>
    private static string BeforeWindows11(string path, string directory)
    {
        var spelt = Path.Join(directory, path);
        var name = Path.GetFileName(spelt);
        var device = name[..(name.IndexOf('.', StringComparison.Ordinal) is var dot and >= 0 ? dot : name.Length)].TrimEnd(' ');

        return ConfinedPaths.DeviceNames.Contains(device, StringComparer.OrdinalIgnoreCase) ? @"\\.\" + device : spelt;
    }

    /// <summary>
    /// What another machine's share or a device is spelt by is told with either separator, and each way Windows takes to
    /// spell a share is that share. A drive or a volume by a device's prefix is that device, by its root; a path from a root
    /// its text cannot place - any other device, though a share can be reached through it - is its own whole spelling. A
    /// drive of this machine, and what is from where it is said, are none of them.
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
    [InlineData(@"\\?\unc\machine.invalid\share\a", @"\\machine.invalid\share")]
    [InlineData(@"\\.\uNc\machine.invalid\share\a", @"\\machine.invalid\share")]
    [InlineData(@"\\?\Mup\machine.invalid\share\a", @"\\?\Mup\machine.invalid\share\a")]
    [InlineData(@"\??\Mup\machine.invalid\share\a", @"\??\Mup\machine.invalid\share\a")]
    [InlineData("//?/Mup/machine.invalid/share/a", @"\\?\Mup\machine.invalid\share\a")]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\machine.invalid\share\a", @"\\?\GLOBALROOT\Device\Mup\machine.invalid\share\a")]
    [InlineData(@"\\.\pipe\a", @"\\.\pipe\a")]
    [InlineData(@"\?a", @"\?a")]
    [InlineData(@"\\?\C:\a", @"\\?\C:\")]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\a", @"\\?\Volume{00000000-0000-0000-0000-000000000000}\")]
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

        Assert.Equal(machine, SpeltPath.Machine(path, WindowsDouble.Disks()));
    }

    /// <summary>
    /// A drive letter is this machine's only where its device is a disk's as Windows names one; every other device is
    /// another machine's - a redirector's of any name, by the share it names where it names one, so a place is the same
    /// machine's however it is spelt; one that names no share, and a device this tool cannot tell, by what it is called; and a
    /// letter with no device by its root. What a letter's device is linked to is asked of a lookup that opens nothing; here of
    /// a double, as no test maps a drive.
    /// </summary>
    [Theory]
    [InlineData(@"Z:\Users\me\notes.txt", @"\Device\LanmanRedirector\;Z:0\machine.invalid\share", @"\\machine.invalid\share")]
    [InlineData("z:/notes.txt", @"\Device\LanmanRedirector\;Z:0\machine.invalid\share", @"\\machine.invalid\share")]
    [InlineData("Z:notes.txt", @"\Device\LanmanRedirector\;Z:0\machine.invalid\share", @"\\machine.invalid\share")]
    [InlineData(@"Z:\a", @"\device\lanmanredirector\;Z:0\machine.invalid\share\folder", @"\\machine.invalid\share")]
    [InlineData(@"Z:\a", @"\Device\Mup\;Z:0\machine.invalid\share", @"\\machine.invalid\share")]
    [InlineData(@"Z:\a", @"\Device\Mup\machine.invalid\share", @"\\machine.invalid\share")]
    [InlineData(@"Z:\a", @"\Device\WebDavRedirector\;Z:0\dav.invalid@SSL\files", @"\\dav.invalid@SSL\files")]
    [InlineData(@"Z:\a", @"\Device\AnotherVendorsRedirector\machine.invalid\share", @"\\machine.invalid\share")]
    [InlineData(@"Z:\a", @"\Device\LanmanRedirector\;Z:0", @"\Device\LanmanRedirector\;Z:0")]
    [InlineData(@"Z:\a", @"\Device\VendorDisk\Volume0", @"\Device\VendorDisk\Volume0")]
    [InlineData(@"Q:\a", null, @"Q:\")]
    [InlineData(@"C:\a", @"\Device\HarddiskVolume3", null)]
    [InlineData(@"C:\a", @"\Device\Harddisk0\DP(1)0-0+2", null)]
    [InlineData(@"C:\a", @"\Device\CdRom0", null)]
    [InlineData(@"C:\a", @"\Device\Ramdisk", null)]
    [InlineData(@"C:\a", @"\Device\Floppy0", null)]
    public void ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks(string path, string? linked, string? machine)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows links a drive letter to a device.");

        Assert.Equal(machine, SpeltPath.Machine(path, new WindowsDouble { Devices = { [path[..2]] = linked } }));
    }

    /// <summary>
    /// A letter another letter stands for by <c>subst</c> is judged again by the same rule: a directory of a disk's is the
    /// disk's, a directory of a mapped drive is that share's, and two that stand for each other are neither's - a device the
    /// tool cannot tell, by what each is called. No test substitutes a drive: the devices are a double's.
    /// </summary>
    [Fact]
    public void ALetterAnotherStandsForBySubst_IsJudgedAgainByTheSameRule()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a letter stand for a directory.");

        var devices = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["C:"] = @"\Device\HarddiskVolume3",
            ["Z:"] = @"\Device\LanmanRedirector\;Z:0\machine.invalid\share",
            ["X:"] = @"\??\C:\temp",
            ["Y:"] = @"\??\Z:\net",
            ["P:"] = @"\??\Q:\loop",
            ["Q:"] = @"\??\P:\loop",
        };
        var windows = new WindowsDouble { Devices = devices };

        Assert.Null(SpeltPath.Machine(@"X:\a", windows));
        Assert.Equal(@"\\machine.invalid\share", SpeltPath.Machine(@"Y:\a", windows));
        Assert.Equal(@"\??\Q:\loop", SpeltPath.Machine(@"P:\a", windows));
        Assert.Equal(@"\??\P:\loop", SpeltPath.Machine(@"Q:\a", windows));
    }

    /// <summary>
    /// A letter <c>subst</c> put over a directory of a mapped drive is mapped to the share that drive is, and to what that
    /// drive is mapped to whole with the directory's folders below it - read through every letter on the way, a drive's root
    /// adding none - never to the share alone: what a path by the letter is read below, as the place it stands for is. One
    /// over a disk's directory is the disk's, mapped to nothing. No test substitutes or maps a drive: the devices are a double's.
    /// </summary>
    [Fact]
    public void ALetterSubstPutOverAMappedDrivesDirectory_IsMappedToWhatThatDirectoryIs()
    {
        var windows = new WindowsDouble
        {
            Devices =
            {
                ["C:"] = @"\Device\HarddiskVolume3",
                ["H:"] = @"\Device\LanmanRedirector\;H:0\machine.invalid\share\folder",
                ["S:"] = @"\??\H:\work",
                ["T:"] = @"\??\S:\deeper",
                ["R:"] = @"\??\H:\",
                ["X:"] = @"\??\C:\temp",
            },
        };
        string[] letters = ["S:", "T:", "R:", "X:"];

        Assert.Equal(
            [
                (false, @"\\machine.invalid\share", @"\\machine.invalid\share\folder\work"),
                (false, @"\\machine.invalid\share", @"\\machine.invalid\share\folder\work\deeper"),
                (false, @"\\machine.invalid\share", @"\\machine.invalid\share\folder"),
                (true, null, null),
            ],
            letters.Select(letter => SpeltPath.DriveOf(letter, windows)).Select(told => (told.Disk, told.Share, told.Mapped)));
        Assert.Equal(letters[..3].Select(letter => SpeltPath.StandsFor(letter, windows)), letters[..3].Select(letter => SpeltPath.DriveOf(letter, windows).Mapped));
    }

    /// <summary>
    /// A path by a letter that stands for another place is spelt from that place - a folder <c>subst</c> put it over, through
    /// another such letter among them, or a share it is mapped to - and any other path from none: a disk's, a device's of its
    /// own, a letter that stands for nothing, and one from <c>/</c>. A letter standing for what cannot be told is no place's
    /// spelling: raised, naming the letter and why. By the letters' text alone, so on every system. Red where a letter is taken
    /// as spelt (SpeltPath.FromWhatItsLetterStandsFor).
    /// </summary>
    [Fact]
    public void APathByALetterStandingForAnotherPlace_IsSpeltFromThatPlace_OrRaisedWhereItIsUntold()
    {
        var windows = new WindowsDouble
        {
            Devices =
            {
                ["D:"] = @"\Device\HarddiskVolume4",
                ["S:"] = @"\??\D:\work",
                ["T:"] = @"\??\S:\deep",
                ["H:"] = @"\Device\LanmanRedirector\;H:0\machine.invalid\share\folder",
                ["R:"] = @"\Device\ImDisk0",
                ["V:"] = @"\??\Volume{6c8b3b2a-1111-4222-8333-944455556666}",
                ["X:"] = @"\??\Y:\a",
                ["Y:"] = @"\??\X:\b",
            },
        };

        Assert.Equal(
            new[] { @"D:\work\repo", @"D:\work\deep\repo", @"\\machine.invalid\share\folder\repo", null, null, null, null },
            new[] { @"S:\repo", @"t:\repo", @"H:\repo", @"D:\repo", @"R:\repo", @"Q:\repo", "/mnt/s/repo" }.Select(path => SpeltPath.FromWhatItsLetterStandsFor(path, windows)));
        Assert.Equal(
            [
                ("V:", @"stands for '\??\Volume{6c8b3b2a-1111-4222-8333-944455556666}', which names no drive and no share"),
                ("X:", "stands for a drive letter that stands for it in turn"),
            ],
            new[] { @"V:\repo", @"X:\repo" }
                .Select(path => Assert.Throws<DssHarness.Core.FileSystem.UntoldPathException>(() => SpeltPath.FromWhatItsLetterStandsFor(path, windows)))
                .Select(untold => (untold.Place, untold.Why)));
    }

    /// <summary>
    /// What Windows stores for a device it is asked of is a list of strings, each ended by a null and the last by one more,
    /// all counted: the device's mapping is the first string alone - with one string, several, or none.
    /// </summary>
    [Fact]
    public void TheAnswerForADevice_IsItsFirstString_EndedByItsNull()
    {
        Assert.Equal(
            [@"\Device\HarddiskVolume3", @"\??\C:\Users\u", null, null],
            new[] { "\\Device\\HarddiskVolume3\0\0", "\\??\\C:\\Users\\u\0\\??\\D:\\old\0\0", "\0\0", "\\Device\\HarddiskVolume3" }
                .Select(stored => DosDeviceAnswer.Mapping(stored)));
    }

    /// <summary>
    /// On Windows, the letter of the system's own drive is linked to a device the system names whole, with nothing of the
    /// nulls that end the answer kept in it.
    /// </summary>
    [Fact]
    public void TheSystemDrivesLetter_IsLinkedToADeviceNamedWhole_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows links a drive letter to a device.");

        var device = new WindowsPlaces().DosDevice(Path.GetPathRoot(Environment.SystemDirectory)![..2]);

        Assert.NotNull(device);
        Assert.StartsWith(@"\Device\", device, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', device);
    }

    /// <summary>
    /// A drive letter stands for the directory <c>subst</c> put it over, read through what the letter that directory is spelt
    /// by stands for in turn, or for the share it is mapped to with every folder below it the mapping names - this machine's
    /// share or another's - while the machine it is on is the share's where Windows reads the path, and none on a system that
    /// spells no machine in one; a letter of a disk of this machine's, one with no
    /// device, one behind a device the tool cannot tell, and letters that stand for each other stand for nothing. What one
    /// stands for is whole: a drive's root by its backslash, never its letter and colon alone, which Windows reads as the
    /// directory current on it. No test substitutes or maps a drive: the devices are a double's.
    /// </summary>
    [Fact]
    public void ADriveLetter_StandsForWhatSubstOrAMappingPutItOver_ReadThroughEachLetter()
    {
        var windows = new WindowsDouble
        {
            Devices =
            {
                ["C:"] = @"\Device\HarddiskVolume3",
                ["S:"] = @"\??\C:\Users\u",
                ["T:"] = @"\??\S:\work",
                ["U:"] = @"\??\UNC\machine.invalid\other\keys",
                ["W:"] = @"\Device\VendorDisk\Volume0",
                ["Z:"] = @"\Device\LanmanRedirector\;Z:0\machine.invalid\share",
                ["H:"] = @"\Device\LanmanRedirector\;H:0000000000012345\localhost\C$\Users\u",
                ["M:"] = @"\Device\LanmanRedirector\;M:0\machine.invalid\share\folder",
                ["P:"] = @"\??\Q:\loop",
                ["Q:"] = @"\??\P:\loop",
                ["E:"] = @"\??\D:",
                ["F:"] = @"\??\S:",
            },
        };

        Assert.Equal(
            [
                null, @"C:\Users\u", @"C:\Users\u\work", @"\\machine.invalid\other\keys", null, @"\\machine.invalid\share",
                @"\\localhost\C$\Users\u", @"\\machine.invalid\share\folder", null, null, null, @"D:\", @"C:\Users\u",
            ],
            new[] { "C:", "S:", "t:", "U:", "W:", "Z:", "H:", "M:", "P:", "Q:", "R:", "E:", "F:" }.Select(letter => SpeltPath.StandsFor(letter, windows)));

        // Which machine a path is on is read as this machine reads the path: only Windows spells another in one.
        Assert.Equal(OperatingSystem.IsWindows() ? @"\\machine.invalid\share" : null, SpeltPath.Machine(@"M:\x", windows));
    }

    /// <summary>
    /// On Linux the kernel's own file systems are a device's, by their names alone: a path under <c>/proc</c> or <c>/sys</c>
    /// is another machine's as a device path is, so it is never followed while isolation is held - not to this process's own
    /// environment, nor to another's. <c>/dev</c> is not: <c>/dev/null</c> is a name work writes in earnest. A name that
    /// merely starts like one is no device's.
    /// </summary>
    [Fact]
    public void OnLinux_TheKernelFileSystems_AreADevices()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux mounts /proc and /sys; no other system has the names to judge.");

        Assert.Equal("/proc", SpeltPath.Machine("/proc/self/environ", WindowsDouble.Disks()));
        Assert.Equal("/proc", SpeltPath.Machine("/proc", WindowsDouble.Disks()));
        Assert.Equal("/proc", SpeltPath.Machine("/proc/1/fd/0", WindowsDouble.Disks()));
        Assert.Equal("/sys", SpeltPath.Machine("/sys/kernel/vmcoreinfo", WindowsDouble.Disks()));
        Assert.Null(SpeltPath.Machine("/dev/null", WindowsDouble.Disks()));
        Assert.Null(SpeltPath.Machine("/procraft/x", WindowsDouble.Disks()));
        Assert.Null(SpeltPath.Machine("/home/me/a", WindowsDouble.Disks()));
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
    /// in there: the directory itself is, and one whose name only begins with its name is not. Their roots are read as
    /// every root is - a share by a device's prefix and UNC in any case - and one from a root its text cannot place is said
    /// as it is.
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

            // Said from a directory of the same device, a path from a root its text cannot place is itself still.
            const string Device = @"\\?\GLOBALROOT\Device\HarddiskVolume3\tree";

            Assert.Equal(Device + @"\a", SpeltPath.Relative(Device, Device + @"\a", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("a", SpeltPath.Relative(@"\\?\unc\machine.invalid\share\tree", @"\\?\UNC\machine.invalid\share\tree\a", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// While isolated work is acted for, one on another machine, or a device, names nothing, unless it is said on that
    /// machine: by how it is spelt, with either separator, a share by a device's prefix and UNC in any case.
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
    [InlineData(@"\\?\unc\machine.invalid\share\a", @"\\machine.invalid\share\tree", false)]
    [InlineData(@"\\.\uNc\machine.invalid\other\a", @"\\machine.invalid\share\tree", true)]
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
