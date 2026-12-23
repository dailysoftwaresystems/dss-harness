using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// How a path reads on each platform, from its text alone: one reading, which the validator and the
/// survey ask and the machine that starts the program shares, so none of them can come to disagree
/// about a path.
/// </summary>
public sealed class PlatformPathsTests
{
    /// <summary>
    /// A path is absolute only where its platform reads it so: on Windows a drive, a share or a device by two separators,
    /// and the object manager's own names by a separator and a <c>?</c> (<c>\??\</c>), as .NET reads a fully qualified path
    /// there - never a root with no drive before it.
    /// </summary>
    [Theory]
    [InlineData("/opt/homebrew/bin/cmake", "macos", true)]
    [InlineData("/usr/bin/gcc-13", "linux", true)]
    [InlineData(@"C:\tools\cmake.exe", "windows", true)]
    [InlineData("C:/tools/cmake.exe", "windows", true)]
    [InlineData(@"\\server\share\cmake.exe", "windows", true)]
    [InlineData("//server/share/cmake.exe", "windows", true)]
    [InlineData(@"\\?\C:\tools\cmake.exe", "windows", true)]
    [InlineData(@"\??\C:\tools\cmake.exe", "windows", true)]
    [InlineData("/??/C:/tools/cmake.exe", "windows", true)]
    [InlineData(@"\??\C:\tools\cmake.exe", "linux", false)]
    [InlineData(@"\tools\cmake.exe", "windows", false)]
    [InlineData(@"C:\tools\cmake.exe", "linux", false)]
    [InlineData("/opt/tools/cmake", "windows", false)]
    [InlineData("C:tools", "windows", false)]
    [InlineData("tools/cmake", "linux", false)]
    [InlineData("./cmake", "macos", false)]
    public void APath_IsAbsoluteOnlyWhereItsPlatformReadsItSo(string path, string platform, bool absolute)
        => Assert.Equal(absolute, PlatformPaths.IsAbsoluteOn(path, platform));

    /// <summary>
    /// A Windows path's root is one reading of its text, in every spelling Windows reads as whole and by either separator:
    /// a drive's, a share's, either of them by a device's or the object manager's prefix, and a volume by its number by such
    /// a prefix; a separator alone where no drive is named, and none where it is relative. A prefix naming any other
    /// device, or none, and a separator and a '?' that begin no prefix, start from a root the text cannot place, which is
    /// not known. A path may name a root alone where nothing follows it but separators, '.' parts and '..' parts that take
    /// back what came before them, or where its root is not known.
    /// </summary>
    [Theory]
    [InlineData(@"C:\", @"C:\", true)]
    [InlineData("C:", "C:", true)]
    [InlineData("c:/x", "c:/", false)]
    [InlineData("C:x", "C:", false)]
    [InlineData(@"\\server\share", @"\\server\share", true)]
    [InlineData(@"\\server\share\\", @"\\server\share", true)]
    [InlineData("//server/share/x", "//server/share", false)]
    [InlineData(@"\\server", @"\\server", true)]
    [InlineData(@"\\?\C:\", @"\\?\C:\", true)]
    [InlineData(@"\\?\C:", @"\\?\C:", true)]
    [InlineData(@"\\.\C:\x", @"\\.\C:\", false)]
    [InlineData(@"\??\C:\", @"\??\C:\", true)]
    [InlineData(@"\??\C:", @"\??\C:", true)]
    [InlineData("/??/C:/", "/??/C:/", true)]
    [InlineData("//?/C:/x", "//?/C:/", false)]
    [InlineData(@"\\?\UNC\server\share", @"\\?\UNC\server\share", true)]
    [InlineData(@"\??\unc\server\share\x", @"\??\unc\server\share", false)]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\", @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", true)]
    [InlineData(@"\??\Volume{00000000-0000-0000-0000-000000000000}\x", @"\??\Volume{00000000-0000-0000-0000-000000000000}\", false)]
    [InlineData(@"\\?\volume{0C1D3A5E-0000-0000-0000-100000000000}", @"\\?\volume{0C1D3A5E-0000-0000-0000-100000000000}", true)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x", null, true)]
    [InlineData(@"\??\GLOBALROOT\Device\HarddiskVolume3", null, true)]
    [InlineData("//?/GLOBALROOT/Device/HarddiskVolume3/x", null, true)]
    [InlineData(@"\\.\pipe\x", null, true)]
    [InlineData(@"\\.\PhysicalDrive0", null, true)]
    [InlineData(@"\\?\Volume{x}\", null, true)]
    [InlineData(@"\\?\C:x", null, true)]
    [InlineData(@"\\?\UNC", null, true)]
    [InlineData(@"\\?\", null, true)]
    [InlineData(@"\?x", null, true)]
    [InlineData("/??", null, true)]
    [InlineData(@"\", @"\", true)]
    [InlineData(@"\x", @"\", false)]
    [InlineData("x", "", false)]
    [InlineData("", "", false)]
    [InlineData(@"C:\.", @"C:\", true)]
    [InlineData(@"C:\x\..\", @"C:\", true)]
    [InlineData(@"C:\..", @"C:\", true)]
    [InlineData(@"C:\x\.", @"C:\", false)]
    [InlineData("C:.", "C:", true)]
    [InlineData("/.", "/", true)]
    [InlineData(@"\\server\share\.\", @"\\server\share", true)]
    [InlineData(@"\\.\C:\.", @"\\.\C:\", true)]
    [InlineData(@"C:\ ", @"C:\", true)]
    [InlineData(@"C:\...", @"C:\", true)]
    [InlineData(@"C:\x\..\ ", @"C:\", true)]
    [InlineData(@"C:\.../", @"C:\", false)]
    [InlineData(@"\\server\share\ ", @"\\server\share", true)]
    [InlineData(@"\\.\C:\...", @"\\.\C:\", true)]
    public void AWindowsPathsRoot_IsOneReading_InEverySpellingWindowsReadsAsWhole(string path, string? root, bool alone)
    {
        Assert.Equal(root, PlatformPaths.WindowsRoot(path));
        Assert.Equal(alone, PlatformPaths.MayNameAWindowsRoot(path));
    }

    /// <summary>
    /// A path by a device's or the object manager's prefix, either separator, is the place on a drive or a share it names
    /// - a drive's path after the prefix, a share's after its <c>UNC</c> in any case, by the two separators that name a
    /// share - and a path with no such prefix is itself, the very string; a prefix naming no drive and no share names a
    /// place the text cannot tell, which is none.
    /// </summary>
    [Theory]
    [InlineData(@"\\?\C:\x", @"C:\x")]
    [InlineData("//?/C:/x", "C:/x")]
    [InlineData(@"\??\C:", "C:")]
    [InlineData(@"\\.\C:\x", @"C:\x")]
    [InlineData(@"\??\UNC\server\share\x", @"\\server\share\x")]
    [InlineData(@"\\.\unc\server\share", @"\\server\share")]
    [InlineData(@"C:\x", @"C:\x")]
    [InlineData(@"\\server\share\x", @"\\server\share\x")]
    [InlineData("/home/x", "/home/x")]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\x", null)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x", null)]
    [InlineData(@"\\.\pipe\x", null)]
    [InlineData(@"\\?\C:x", null)]
    [InlineData(@"\\?\", null)]
    public void APathByADevicesPrefix_IsThePlaceItNames_WhereThatIsADriveOrAShare(string path, string? undeviced)
    {
        var read = PlatformPaths.WindowsUndeviced(path);

        Assert.Equal(undeviced, read);
        Assert.Equal(string.Equals(undeviced, path, StringComparison.Ordinal), ReferenceEquals(read, path));
    }

    /// <summary>
    /// A path's root on this machine is one reading of its text: on Windows its Windows root - a share by a device's prefix
    /// and UNC in any case, and none known where its text cannot place one - and elsewhere '/' where it begins with one,
    /// and none where it does not.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x", @"C:\", "")]
    [InlineData("/x/y", "/", "/")]
    [InlineData("//machine/share/x", "//machine/share", "/")]
    [InlineData(@"\\?\unc\machine\share\x", @"\\?\unc\machine\share", "")]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x", null, "")]
    [InlineData(@"\\.\pipe\x", null, "")]
    [InlineData("x/y", "", "")]
    [InlineData("", "", "")]
    public void APathsRootHere_IsTheOneReadingOfItsText_OnThisMachinesSystem(string path, string? windows, string elsewhere)
        => Assert.Equal(OperatingSystem.IsWindows() ? windows : elsewhere, PlatformPaths.Root(path));

    /// <summary>
    /// A device's prefix is its four characters by either separator: two separators and a '?' or a '.', or a separator and
    /// two '?' - then a separator; nothing shorter, and no share by two separators alone.
    /// </summary>
    [Theory]
    [InlineData(@"\\?\x", true)]
    [InlineData(@"\\.\x", true)]
    [InlineData(@"\??\x", true)]
    [InlineData("//./x", true)]
    [InlineData("/??/", true)]
    [InlineData(@"\??", false)]
    [InlineData(@"\?\x", false)]
    [InlineData(@"\\?x", false)]
    [InlineData(@"\\server\share", false)]
    [InlineData(@"C:\x", false)]
    public void ADevicesPrefix_IsReadByItsFourCharacters_EitherSeparator(string path, bool prefixed)
        => Assert.Equal(prefixed, PlatformPaths.HasWindowsDevicePrefix(path));

    /// <summary>
    /// A path read from where it starts names that place itself where its parts, as a system takes them making a whole path,
    /// leave none: '.' parts dropped and each '..' taking the part before it away, none where there is none, as at a root -
    /// as Windows reads it at either separator, and its last part trimmed of its dots and spaces where no separator ends it,
    /// none left where that is all it is; as Linux and macOS read it at '/' alone, and nothing trimmed.
    /// </summary>
    [Theory]
    [InlineData("", true, true)]
    [InlineData("", false, true)]
    [InlineData(".", true, true)]
    [InlineData(".", false, true)]
    [InlineData("./", false, true)]
    [InlineData(@"x\..\.", true, true)]
    [InlineData(@"x\..\.", false, false)]
    [InlineData("x/y/../..", true, true)]
    [InlineData("x/y/../..", false, true)]
    [InlineData("..", true, true)]
    [InlineData("x", true, false)]
    [InlineData("./x", false, false)]
    [InlineData("x/../y", true, false)]
    [InlineData(@"x\y\..", true, false)]
    [InlineData("...", true, true)]
    [InlineData("...", false, false)]
    [InlineData(". ", true, true)]
    [InlineData(". ", false, false)]
    [InlineData(" ", true, true)]
    [InlineData(" ", false, false)]
    [InlineData("x/../ ", true, true)]
    [InlineData("x/../ ", false, false)]
    [InlineData("x./..", true, true)]
    [InlineData(".../", true, false)]
    [InlineData(" /", true, false)]
    public void APath_StaysWhereItStarts_WhereItsPartsAsItsSystemTakesThemLeaveNone(string path, bool windows, bool stays)
        => Assert.Equal(stays, PlatformPaths.StaysWhereItStarts(path, windows));

    /// <summary>
    /// What a symbolic link on Windows says from where it is is read as Windows follows it, on every system: from the root
    /// the link's directory is on where a separator of either kind comes first, its names at either separator, <c>.</c> and
    /// empty ones dropped, each <c>..</c> taken off with the name before it, and those past its own names counted, each to
    /// take a name off the link's directory. Red where a <c>..</c> past its own names is lost, or a path from the root of no
    /// drive is read from the link's directory.
    /// </summary>
    [Theory]
    [InlineData("a", false, new[] { "a" }, 0)]
    [InlineData(@"..\a", false, new[] { "a" }, 1)]
    [InlineData(@"..\..\a\.\b\..\c", false, new[] { "a", "c" }, 2)]
    [InlineData(@"a\..\..\b", false, new[] { "b" }, 1)]
    [InlineData(@"way\..\deep\..", false, new string[0], 0)]
    [InlineData(@"a\\b\", false, new[] { "a", "b" }, 0)]
    [InlineData("a/../../b", false, new[] { "b" }, 1)]
    [InlineData(@"\x\y", true, new[] { "x", "y" }, 0)]
    [InlineData("/x", true, new[] { "x" }, 0)]
    public void WhatALinkOnWindowsSaysFromWhereItIs_IsReadAsWindowsFollowsIt(string said, bool fromRoot, string[] names, int climbs)
    {
        var read = PlatformPaths.WindowsLinkSays(said);

        Assert.Equal(fromRoot, read.FromRoot);
        Assert.Equal(names, read.Names);
        Assert.Equal(climbs, read.Climbs);
    }

    /// <summary>
    /// A path is made whole as its system makes a whole path of its text: on Windows from a drive's root or a share's, a
    /// device's prefix naming either read as the place it names, each separator a backslash, its parts walked, a part a
    /// separator follows that ends in one dot after anything but another losing that dot, and its last part trimmed of its
    /// dots and spaces where no separator ends it, a drive by a device's prefix read from its root; on Linux and macOS from
    /// '/', its parts walked and nothing trimmed. No separator at its end but a drive's root's; none where it is not whole in
    /// that form, names a device that is no drive and no share, or is a form Windows reads as another place - one whose
    /// last name ends in a dot or a space that a separator after it kept, or by '\\?\' or '\??\' one a name of which Windows
    /// reads otherwise without that - which no reader is handed.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x\. ", true, @"C:\x")]
    [InlineData(@"C:\a.\b\..", true, @"C:\a")]
    [InlineData(@"C:\...", true, @"C:\")]
    [InlineData(@"C:\ ", true, @"C:\")]
    [InlineData(@"c:/x/", true, @"c:\x")]
    [InlineData(@"C:\x\...\", true, null)]
    [InlineData(@"C:\ \", true, null)]
    [InlineData(@"C:\x\gh \", true, null)]
    [InlineData(@"C:\x\gh \hosts.yml", true, @"C:\x\gh \hosts.yml")]
    [InlineData(@"C:\a..\b", true, @"C:\a..\b")]
    [InlineData(@"C:\a. .\b", true, @"C:\a. \b")]
    [InlineData(@"\\server\share\ ", true, @"\\server\share")]
    [InlineData("//server/share/x/", true, @"\\server\share\x")]
    [InlineData(@"\\?\C:\x", true, @"C:\x")]
    [InlineData(@"\\?\C:\x\", true, @"C:\x")]
    [InlineData(@"\\?\C:\x.", true, null)]
    [InlineData(@"\\.\C:\x.", true, @"C:\x")]
    [InlineData(@"\\.\C:\...", true, @"C:\")]
    [InlineData(@"\\.\C:", true, @"C:\")]
    [InlineData("//./c:", true, @"c:\")]
    [InlineData(@"\??\UNC\server\share\x.", true, null)]
    [InlineData(@"\??\UNC\server\share\x", true, @"\\server\share\x")]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\x", true, null)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x", true, null)]
    [InlineData("C:x", true, null)]
    [InlineData("C:", true, null)]
    [InlineData(@"\x", true, null)]
    [InlineData("/home/u/x", true, null)]
    [InlineData("x", true, null)]
    [InlineData("/home/u/./x/../y/", false, "/home/u/y")]
    [InlineData("/home/u/x. ", false, "/home/u/x. ")]
    [InlineData("/..", false, "/")]
    [InlineData("/", false, "/")]
    [InlineData("~/x", false, null)]
    [InlineData(@"C:\x", false, null)]
    [InlineData("x", false, null)]
    public void APathMadeWhole_IsAsItsSystemMakesAWholePathOfItsText(string path, bool windows, string? whole)
        => Assert.Equal(whole, PlatformPaths.MadeWhole(path, windows, directory: false));

    /// <summary>
    /// A path tidied of what its system takes for no part of it is one text for each spelling of one path, read as either
    /// system reads it on every system: whole where it is, and where it is not from where it starts, with nothing of this
    /// process's own directory or drive put before it. One Windows reads from a place its text cannot tell is as spelt.
    /// </summary>
    [Theory]
    [InlineData(@"C:\c\bin\gcc.exe", true, @"C:\c\bin\gcc.exe")]
    [InlineData("C:/c/./lib/../bin//gcc.exe", true, @"C:\c\bin\gcc.exe")]
    [InlineData("/opt/gcc/bin/../bin//gcc", true, @"\opt\gcc\bin\gcc")]
    [InlineData("tools/../../gcc", true, @"..\gcc")]
    [InlineData("C:tools/../gcc", true, @"C:tools\..\gcc")]
    [InlineData("//./pipe/x", true, @"\\.\pipe\x")]
    [InlineData("/opt/gcc/bin/../bin//gcc", false, "/opt/gcc/bin/gcc")]
    [InlineData(@"C:\c\bin\gcc.exe", false, @"C:\c\bin\gcc.exe")]
    [InlineData("C:/c//bin/./gcc.exe", false, "C:/c/bin/gcc.exe")]
    [InlineData("tools/../../gcc", false, "../gcc")]
    public void APathTidied_IsOneTextForEachSpellingOfIt_AsItsSystemReadsIt(string path, bool windows, string tidied)
        => Assert.Equal(tidied, PlatformPaths.Tidied(path, windows));

    /// <summary>
    /// Every place a path may be read as, made whole: the one place where it makes one; a form Windows reads as another place
    /// both its names as spelt, as a program joining a name to it reaches them, and that text as Windows reads it whole -
    /// a last name ending in a space or a dot, by a device's prefix too; none where no reading can be told - no whole path,
    /// or a device that is no drive and no share. Read as either system reads it, on every system.
    /// </summary>
    [Theory]
    [InlineData("C:/w/feat ", true, new[] { @"C:\w\feat ", @"C:\w\feat" })]
    [InlineData(@"\\?\C:\w\x.", true, new[] { @"C:\w\x.", @"C:\w\x" })]
    [InlineData(@"C:\w\feat", true, new[] { @"C:\w\feat" })]
    [InlineData("feat ", true, null)]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\x", true, null)]
    [InlineData("/w/feat ", false, new[] { "/w/feat " })]
    [InlineData("feat", false, null)]
    public void EveryReadingOfAPlace_IsItsOneWholePath_OrBothWhereWindowsReadsItAsAnother(string path, bool windows, string[]? readings)
        => Assert.Equal(readings, PlatformPaths.Readings(path, windows, directory: true));

    /// <summary>
    /// The one reading of a place that is refused where it is none hands back the place made whole and no why, or no place
    /// and why in the one reading's words; and every refusal of such a place says, in one shape, what names it, why, and
    /// what no one can do therefore - by default that no place of it can be told; and a remedy puts a directory where every
    /// reader can tell it in the words of the system it is read on.
    /// </summary>
    [Fact]
    public void TryMadeWhole_HandsBackThePlaceOrWhy_AndUntoldSaysEveryRefusalInOneShape()
    {
        var whole = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "x"));

        Assert.Equal(
            (true, (string?)whole, (string?)null),
            (PlatformPaths.TryMadeWhole(whole, OperatingSystem.IsWindows(), directory: true, out var made, out var why), made, why));
        Assert.Equal(
            (false, (string?)null, (string?)"which is no whole path, read from wherever each program reading it starts"),
            (PlatformPaths.TryMadeWhole("x", OperatingSystem.IsWindows(), directory: true, out made, out why), made, why));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(
                (false, (string?)null, (string?)"which Windows reads as another place wherever it is read whole"),
                (PlatformPaths.TryMadeWhole(@"C:\x\gh ", windows: true, directory: true, out made, out why), made, why));
        }

        Assert.Equal("the entry 'x', which is no whole path, so no place of it can be told", PlatformPaths.Untold("the entry 'x'", "which is no whole path"));
        Assert.Equal("the entry 'x', why, so it cannot be hidden", PlatformPaths.Untold("the entry 'x'", "why", "it cannot be hidden"));
        Assert.Equal(
            [
                "a directory on a drive or a share whose names Windows keeps as they are spelt", "a directory a whole path names",
                "a whole path on a drive or a share whose names Windows keeps as they are spelt", "a whole path",
            ],
            [
                PlatformPaths.WholePlace(windows: true, directory: true), PlatformPaths.WholePlace(windows: false, directory: true),
                PlatformPaths.WholePlace(windows: true, directory: false), PlatformPaths.WholePlace(windows: false, directory: false),
            ]);
    }

    /// <summary>
    /// What a path on a drive or a share is made whole as is what Windows itself makes of it, its separator at the end left
    /// off but a drive's root's: its dots and spaces trimmed, its '.' and '..' parts walked, each spelling alike - where
    /// Windows, reading that again, leaves it as it is; where it does not (a last name ending in a dot or a space, which
    /// only the separator after it kept), the path is one Windows reads as another place, and none is made of it.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x\. ")]
    [InlineData(@"C:\a.\b\..")]
    [InlineData(@"C:\x\a. .")]
    [InlineData(@"\\machine.invalid\share\ ")]
    [InlineData(@"C:\...\x")]
    [InlineData(@"C:\x.\ ")]
    [InlineData(@"C:\x\.. ")]
    [InlineData("//machine.invalid/share/x")]
    [InlineData(@"C:\x\...\")]
    [InlineData(@"C:\a.\b")]
    [InlineData(@"C:\a \b")]
    [InlineData(@"C:\a...\b")]
    [InlineData(@"C:\x. \")]
    [InlineData(@"C:\x\y.\ .")]
    [InlineData(@"C:\x.")]
    [InlineData(@"C:\x.\..\y")]
    [InlineData(@"C:\ ")]
    [InlineData(@"C:\...")]
    [InlineData(@"\\machine.invalid\share\...")]
    [InlineData(@"\\machine.invalid\share.\x")]
    [InlineData(@"C:\x\. \y")]
    [InlineData(@"C:\...\ ")]
    [InlineData(@"C:\ \ ")]
    [InlineData(@"C:\x\ .\ ")]
    [InlineData(@"C:\a..\b")]
    [InlineData(@"C:\a. .\b")]
    [InlineData(@"C:\a .\b")]
    [InlineData(@"C:\x\. .")]
    [InlineData(@"C:\x\..\ ")]
    [InlineData(@"C:\x\a.\. ")]
    [InlineData(@"C:\a \b\..")]
    [InlineData(@"C:\x\...\.")]
    [InlineData(@"C:\x\a .\..")]
    [InlineData(@"C:\x\a \.")]
    [InlineData(@"C:\x\a..")]
    [InlineData(@"C:\x\a..\")]
    [InlineData(@"C:\x\.a.\b")]
    [InlineData(@"C:\x\a \")]
    [InlineData(@"C:\x\.\.")]
    [InlineData(@"C:\x\.. \y")]
    [InlineData(@"C:\ \")]
    [InlineData(@"C:\x\gh \")]
    [InlineData(@"C:\x\gh \hosts.yml")]
    [InlineData(@"\\machine.invalid\share\ \")]
    [InlineData(@"C:\x\a. \")]
    public void APathMadeWhole_IsWhatWindowsMakesOfIt(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows makes a whole path of its own by these rules.");

        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var again = Path.TrimEndingDirectorySeparator(Path.GetFullPath(whole));
        var another = !string.Equals(whole, again, StringComparison.Ordinal);

        Assert.Equal(another ? null : whole, PlatformPaths.MadeWhole(path, windows: true, directory: false));
        Assert.Equal(another, PlatformPaths.ReadAsAnother(path, windows: true, directory: false));
    }

    /// <summary>
    /// A directory is made whole as every program that reads what it holds reaches it - a name joined after its last, as
    /// gh joins hosts.yml to GH_CONFIG_DIR - and so as Windows reads that path, which keeps a last name ending in a space or
    /// in two dots ('gh ', 'gh..') and reads one ending in one dot after anything else without it ('gh.' is 'gh'): where
    /// Windows, reading that again whole, leaves it as it is, it is the place; where it does not, the directory is one
    /// Windows reads as another place, and none is made of it.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x\gh ")]
    [InlineData(@"C:\x\gh..")]
    [InlineData(@"C:\x\gh. ")]
    [InlineData(@"C:\x\gh.")]
    [InlineData(@"C:\x\gh")]
    [InlineData(@"C:\x\gh\")]
    [InlineData(@"C:\x\gh \")]
    [InlineData(@"C:\x\...")]
    [InlineData(@"C:\x\a .")]
    [InlineData(@"C:\x\a. .")]
    [InlineData(@"C:\a \b")]
    [InlineData(@"C:\a..\b")]
    [InlineData(@"C:\")]
    [InlineData("C:/x/gh /")]
    public void ADirectoryMadeWhole_IsWhatWindowsMakesOfANameJoinedAfterIt(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows makes a whole path of its own by these rules.");

        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path + @"\"));
        var again = Path.TrimEndingDirectorySeparator(Path.GetFullPath(whole));
        var another = !string.Equals(whole, again, StringComparison.Ordinal);

        Assert.Equal(another ? null : whole, PlatformPaths.MadeWhole(path, windows: true, directory: true));
        Assert.Equal(another, PlatformPaths.ReadAsAnother(path, windows: true, directory: true));
    }

    /// <summary>
    /// A directory is judged as every program reading what it holds reaches it, its last name read as an inner one, before
    /// the separator that program joins a name with: on Windows 'C:\x\gh ', 'C:\x\gh..' and 'C:\x\gh. ' are read as another
    /// place and made into none, 'C:\x\gh.' is 'C:\x\gh', from a drive, a device's prefix, the home or the root of whichever
    /// drive reads it alike; a drive with no separator stays read from a current directory, whole in no form; Linux and
    /// macOS keep every name as spelt.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x\gh ", true, null, true)]
    [InlineData(@"C:\x\gh..", true, null, true)]
    [InlineData(@"C:\x\gh. ", true, null, true)]
    [InlineData(@"C:\x\gh.", true, @"C:\x\gh", false)]
    [InlineData(@"C:\x\gh", true, @"C:\x\gh", false)]
    [InlineData(@"C:\x\gh\", true, @"C:\x\gh", false)]
    [InlineData(@"C:\x\gh \", true, null, true)]
    [InlineData(@"C:\x\...", true, null, true)]
    [InlineData(@"C:\", true, @"C:\", false)]
    [InlineData("C:", true, null, false)]
    [InlineData(@"\\.\C:", true, @"C:\", false)]
    [InlineData(@"\\.\C:\x.", true, @"C:\x", false)]
    [InlineData(@"\\?\C:\x", true, @"C:\x", false)]
    [InlineData(@"\\?\C:\x.", true, null, true)]
    [InlineData("~/x ", true, null, true)]
    [InlineData("~/x.", true, null, false)]
    [InlineData("/srv/repo..", true, null, true)]
    [InlineData("/srv/repo.", true, null, false)]
    [InlineData("/home/u/x ", false, "/home/u/x ", false)]
    [InlineData("/home/u/x..", false, "/home/u/x..", false)]
    public void ADirectory_IsJudgedAsEveryProgramReadingItReachesIt(string path, bool windows, string? whole, bool another)
    {
        Assert.Equal(whole, PlatformPaths.MadeWhole(path, windows, directory: true));
        Assert.Equal(another, PlatformPaths.ReadAsAnother(path, windows, directory: true));
    }

    /// <summary>
    /// A path is read by Windows as another place than the one it names wherever a reader is handed it made whole: where its
    /// last name made whole ends in a dot or a space, kept by a separator after it, from a drive, a share, the home or the
    /// root of whichever drive reads it ('/ /' that root); or by
    /// '\\?\' or '\??\', by which Windows reads every name as spelt, where a name is one Windows reads otherwise without it -
    /// trimmed, a '.', or holding a '/'. Never one Linux or macOS reads, nor one Windows reads whole in no form, nor one
    /// whose names Windows keeps - a last name trimmed alike by every reading, a device's '\\.\' or a '/' prefix tidied as a
    /// path with none, an inner name ending in a space.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x\...\", true, true)]
    [InlineData(@"C:\ \", true, true)]
    [InlineData("~/.../", true, true)]
    [InlineData("~/ /", true, true)]
    [InlineData(@"~/x\a. \", true, true)]
    [InlineData(@"\\machine.invalid\share\ \", true, true)]
    [InlineData(@"C:\x\gh \", true, true)]
    [InlineData(@"\\?\C:\x.", true, true)]
    [InlineData(@"\??\C:\x.", true, true)]
    [InlineData(@"\\?\C:\x.\credentials.toml", true, true)]
    [InlineData(@"\\?\C:\x\.\y", true, true)]
    [InlineData(@"\\?\C:/x", true, true)]
    [InlineData(@"\\?\UNC\machine.invalid\share\x ", true, true)]
    [InlineData(@"\\?\C:\x \", true, true)]
    [InlineData(@"C:\x\...", true, false)]
    [InlineData(@"C:\x.", true, false)]
    [InlineData(@"C:\a.\b", true, false)]
    [InlineData(@"C:\x\gh \hosts.yml", true, false)]
    [InlineData(@"\\.\C:\x.", true, false)]
    [InlineData("//?/C:/x.", true, false)]
    [InlineData(@"\\?\C:\x\", true, false)]
    [InlineData(@"\\?\C:\x", true, false)]
    [InlineData(@"\\?\C:", true, false)]
    [InlineData(@"\\?\UNC\machine.invalid\share\x", true, false)]
    [InlineData("~/...", true, false)]
    [InlineData("~/x/", true, false)]
    [InlineData("~/", true, false)]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\x.", true, false)]
    [InlineData("/home/u/.../", true, true)]
    [InlineData("/ /", true, true)]
    [InlineData(@"\x \", true, true)]
    [InlineData("/home/u/x.", true, false)]
    [InlineData("/home/u/x/", true, false)]
    [InlineData("x/.../", true, false)]
    [InlineData("~/.../", false, false)]
    [InlineData("/home/u/x. /", false, false)]
    public void APath_IsReadAsAnother_WhereWindowsReadsItsWholeFormAsAnotherPlace(string path, bool windows, bool another)
        => Assert.Equal(another, PlatformPaths.ReadAsAnother(path, windows, directory: false));

    /// <summary>
    /// The directory a path is in is read from its root as this machine reads it: up to its last separator, never shorter
    /// than its root, a drive's keeping its separator; none at a root itself - a share's by a device's prefix and 'unc' in
    /// lower case among them, which .NET's own reading takes for the directory a machine's name is in - nor where the text
    /// cannot place its root. A relative name is in the directory it is relative to, spelt by nothing.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x", @"C:\", "")]
    [InlineData(@"C:\a\b", @"C:\a", "")]
    [InlineData(@"C:\", null, "")]
    [InlineData("/a", "/", "/")]
    [InlineData("/a/b/", "/a/b", "/a/b")]
    [InlineData("/", null, null)]
    [InlineData(@"\\machine\share", null, "")]
    [InlineData(@"\\?\unc\machine\share", null, "")]
    [InlineData(@"\\?\unc\machine\share\", null, "")]
    [InlineData(@"\\?\unc\machine\share\x", @"\\?\unc\machine\share", "")]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\x", null, "")]
    [InlineData("x/y", "x", "x")]
    [InlineData("x", "", "")]
    public void TheDirectoryAbove_IsReadFromThePathsRoot_AndNoneAboveARoot(string path, string? windows, string? elsewhere)
        => Assert.Equal(OperatingSystem.IsWindows() ? windows : elsewhere, PlatformPaths.DirectoryAbove(path));

    /// <summary>
    /// Absolute somewhere is absolute on one platform or the other: what a setting read on any
    /// machine, for a machine it cannot tell, may be. '~/' is the home of whoever reads it, and only
    /// with its slash.
    /// </summary>
    [Theory]
    [InlineData("/opt/tools", true, false)]
    [InlineData(@"C:\tools", true, false)]
    [InlineData(@"\\server\share", true, false)]
    [InlineData("C:tools", false, false)]
    [InlineData("tools", false, false)]
    [InlineData("~/bin", false, true)]
    [InlineData("~bin", false, false)]
    [InlineData("~", false, false)]
    public void APath_IsAbsoluteSomewhere_OrFromTheHome_ByItsTextAlone(string path, bool absolute, bool home)
    {
        Assert.Equal(absolute, PlatformPaths.IsAbsoluteOnAnyPlatform(path));
        Assert.Equal(home, PlatformPaths.IsHomeRelative(path));
    }

    /// <summary>
    /// A program carrying a separator or a drive is a path, started where it points and looked for
    /// nowhere else; anything else is a name the PATH is asked about.
    /// </summary>
    [Theory]
    [InlineData("cmake", false)]
    [InlineData("cmake.exe", false)]
    [InlineData("./cmake", true)]
    [InlineData("tools/cmake", true)]
    [InlineData(@"tools\cmake", true)]
    [InlineData("C:cmake", true)]
    [InlineData(@"C:\tools\cmake.exe", true)]
    public void AProgramIsAPath_WhenItCarriesASeparatorOrADrive(string program, bool path)
        => Assert.Equal(path, ProcessRunner.IsPath(program));

    /// <summary>
    /// A path a tool wrote is placed in a tree by its own text, read in the form it is written in, and the same answer
    /// comes on every machine: both forms of path against both forms of root, on whichever system the suite runs - a
    /// Windows path is never read as relative where a POSIX machine reads it, and never joined to that machine's own
    /// directory. Windows' form ignores case and takes either slash; the POSIX form compares exactly and parts at '/'
    /// alone; '..' resolves by the text, a relative path inside unless it climbs out; a file URI is the path it names, and
    /// a URI of another scheme - a runtime's own module - is in no tree; a place the text cannot tell is in none.
    /// </summary>
    [Theory]
    [InlineData(@"C:\work\tree", @"C:\work\tree\src\a.cs", true)]
    [InlineData(@"C:\work\tree", "c:/WORK/Tree/src/a.cs", true)]
    [InlineData(@"C:\work\tree", @"C:\work\tree", false)]
    [InlineData(@"C:\work\tree", @"C:\work\treehouse\a.cs", false)]
    [InlineData(@"C:\work\tree", @"C:\work\tree\..\other\a.cs", false)]
    [InlineData(@"C:\work\tree", @"C:\work\other\..\tree\a.cs", true)]
    [InlineData(@"C:\work\tree", @"D:\work\tree\a.cs", false)]
    [InlineData(@"C:\work\tree", "/work/tree/a.cs", false)]
    [InlineData(@"C:\work\tree", "C:a.cs", false)]
    [InlineData(@"C:\work\tree", @"\work\tree\a.cs", false)]
    [InlineData(@"C:\work\tree", "file:///C:/work/tree/src/a%20b.cs", true)]
    [InlineData(@"\\server\share\tree", "//server/share/tree/a.cs", true)]
    [InlineData(@"\\server\share\tree", @"\\server\share\..\tree\a.cs", true)]
    [InlineData(@"\\?\UNC\server\share\tree", @"\\?\UNC\server\share\..\..\tree\a.cs", true)]
    [InlineData(@"\\.\C:\tree", @"\\.\C:\tree\src\a.cs", true)]
    [InlineData(@"\\.\C:\tree", @"\\.\C:\tree\..\other\a.cs", false)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\tree", @"\\?\GLOBALROOT\Device\HarddiskVolume3\tree\a.cs", false)]
    [InlineData("/home/u/tree", "/home/u/tree/src/a.c", true)]
    [InlineData("/home/u/tree", "/home/u/Tree/src/a.c", false)]
    [InlineData("/home/u/tree", "/home/u/tree/../other/a.c", false)]
    [InlineData("/home/u/tree", "/../home/u/tree/a.c", true)]
    [InlineData("/home/u/tree", "C:/home/u/tree/a.c", false)]
    [InlineData("/home/u/tree", @"C:\src\a.c", false)]
    [InlineData("/home/u/tree", "d:/src/test/charge_test.dart", false)]
    [InlineData("/home/u/tree", "file:///home/u/tree/test/a.dart", true)]
    [InlineData("/home/u/tree", "file:///d:/src/test/a.dart", false)]
    [InlineData("/home/u/tree", "dart:isolate-patch/isolate_patch.dart", false)]
    [InlineData("/home/u/tree", "node:internal/process/task_queues", false)]
    [InlineData("/home/u/tree", "src/a.c", true)]
    [InlineData(@"C:\work\tree", @"src\a.cs", true)]
    [InlineData("/home/u/tree", "../a.c", false)]
    [InlineData(@"C:\work\tree", @"src\..\..\a.cs", false)]
    [InlineData("/home/u/tree", "./", false)]
    public void APathAToolWrote_IsInsideATree_ByItsOwnForm_OnEveryMachine(string root, string path, bool inside)
        => Assert.Equal(inside, PlatformPaths.RelativeAsWritten(root, path) is not null);

    /// <summary>
    /// A path inside a tree is named below its root by '/' on every machine, whichever form and separators it was written
    /// in, '.' and '..' resolved by the text and never above a root, a device's prefix and all, a file URI as the path it
    /// names; a relative path is read from the directory
    /// the tool that wrote it ran in - a compiler in the build directory writing <c>../../src/a.c</c> names the tree's
    /// <c>src/a.c</c> - and from the root where none is given; where no rooted place is known to be the tree's, only a
    /// relative path is inside it; a path not strictly inside is named nothing.
    /// </summary>
    [Theory]
    [InlineData(@"C:\work\tree", @"C:\work\tree\src\a.cs", null, "src/a.cs")]
    [InlineData(@"C:\work\tree", "c:/WORK/Tree/src/a.cs", null, "src/a.cs")]
    [InlineData(@"C:\work\tree", @"..\..\src\a.cs", @"C:\work\tree\build\debug", "src/a.cs")]
    [InlineData(@"C:\work\tree", @"..\..\..\a.cs", @"C:\work\tree\build\debug", null)]
    [InlineData(@"C:\work\tree", @"src\a.cs", null, "src/a.cs")]
    [InlineData(@"\\.\C:\tree", @"\\.\C:\tree\..\..\tree\a.cs", null, "a.cs")]
    [InlineData("/home/u/tree", @"src\a.cs", null, "src/a.cs")]
    [InlineData("/home/u/tree", "../../src/a.c", "/home/u/tree/build/debug", "src/a.c")]
    [InlineData("/home/u/tree", "a.c", "/home/u/elsewhere", null)]
    [InlineData("/home/u/tree", "/home/u/tree/src/./a.c", "/home/u/tree/build", "src/a.c")]
    [InlineData("/home/u/tree", "/home/u/tree/./src/../lib/a.c", null, "lib/a.c")]
    [InlineData("/home/u/tree", "file:///home/u/tree/test/a%20b.dart", null, "test/a b.dart")]
    [InlineData("/home/u/tree", "/home/u/other/a.c", null, null)]
    [InlineData("/home/u/tree", "/home/u/tree", null, null)]
    [InlineData(null, "/home/u/tree/a.c", null, null)]
    [InlineData(null, "src/a.c", null, "src/a.c")]
    [InlineData(null, "../a.c", null, null)]
    public void APathInsideATree_IsNamedBelowItsRootBySlashes_ARelativeOneFromWhereItsToolRan(string? root, string path, string? from, string? named)
        => Assert.Equal(named, PlatformPaths.RelativeAsWritten(root, path, from));

    /// <summary>
    /// The directory a rooted path lies under whose last names are given is found in the path's own form, spelt as the
    /// path spells it - a CI runner's workspace, <c>&lt;work&gt;/&lt;repository&gt;/&lt;repository&gt;</c>, in a path a
    /// tool there wrote: the first along the path with anything below it, its names compared as the path's form compares
    /// them; none in a relative path, a path the text cannot place, or one where nothing lies below it.
    /// </summary>
    [Theory]
    [InlineData(@"D:\a\app\app\tests\A.cs", @"D:\a\app\app")]
    [InlineData(@"D:\a\App\APP\src\x.cs", @"D:\a\App\APP")]
    [InlineData("/home/runner/work/app/app/src/a.c", "/home/runner/work/app/app")]
    [InlineData("/w/app/app/app/a.c", "/w/app/app")]
    [InlineData("file:///home/runner/work/app/app/a.dart", "/home/runner/work/app/app")]
    [InlineData("/home/runner/work/App/app/src/a.c", null)]
    [InlineData("/home/runner/work/app/app", null)]
    [InlineData("src/app/app/a.c", null)]
    [InlineData(@"\app\app\a.c", null)]
    public void TheDirectoryAPathLiesUnder_IsFoundByItsLastNames_InThePathsOwnForm(string path, string? directory)
        => Assert.Equal(directory, PlatformPaths.DirectoryEndingAsWritten(path, ["app", "app"]));
}
