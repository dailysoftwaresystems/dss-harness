using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// What a link on Windows leads to is what its own data says, read as Windows reads it: from data made here, so that none
/// leads to a device, or to another machine, that this machine would be asked for.
/// </summary>
public sealed class WindowsLinksTests
{
    private const uint Junction = 0xA0000003;

    /// <summary>The tag Windows keeps on a symbolic link.</summary>
    internal const uint SymbolicLink = 0xA000000C;

    /// <summary>The volume that some of these lead to, by a number no volume has.</summary>
    private const string Volume = @"\??\Volume{00000000-0000-0000-0000-000000000000}\";

    /// <summary>A link that says a path from where it is, whole on Windows: what it says is told from its directory.</summary>
    private const string Link = @"C:\links\way";

    /// <summary>
    /// A whole path on a drive or a share is that path, whichever kind of link says it, and a volume by its number is one
    /// to ask Windows about. Whatever else a whole one says is no place, whichever way it is spelt, and so is a name that
    /// Windows would read another way where it is asked for it: a stream, a machine or a share named with a colon, and one
    /// the system takes for another (<see cref="ANameTheSystemTakesForAnother_IsNoPlace_AndOneWindowsKeepsIsAPlace"/>).
    /// </summary>
    [Theory]
    [InlineData(@"\??\C:\a\b", nameof(LinkTargetKind.Whole), @"C:\a\b")]
    [InlineData(@"\??\c:\", nameof(LinkTargetKind.Whole), @"c:\")]
    [InlineData(@"\??\C:\a\..\.\b", nameof(LinkTargetKind.Whole), @"C:\a\..\.\b")]
    [InlineData(@"\??\UNC\machine.invalid\share\a", nameof(LinkTargetKind.Whole), @"\\machine.invalid\share\a")]
    [InlineData(@"\??\unc\machine.invalid\share", nameof(LinkTargetKind.Whole), @"\\machine.invalid\share")]
    [InlineData(Volume + "a", nameof(LinkTargetKind.MountedVolume), Volume + "a")]
    [InlineData(@"\??\volume{x}\", nameof(LinkTargetKind.MountedVolume), @"\??\volume{x}\")]
    [InlineData("", nameof(LinkTargetKind.NoPlace), "")]
    [InlineData(@"C:\a", nameof(LinkTargetKind.NoPlace), @"C:\a")]
    [InlineData(@"\\machine.invalid\share", nameof(LinkTargetKind.NoPlace), @"\\machine.invalid\share")]
    [InlineData(@"\??\", nameof(LinkTargetKind.NoPlace), @"\??\")]
    [InlineData(@"\??\C:", nameof(LinkTargetKind.NoPlace), @"\??\C:")]
    [InlineData(@"\??\C:a", nameof(LinkTargetKind.NoPlace), @"\??\C:a")]
    [InlineData(@"\??\1:\a", nameof(LinkTargetKind.NoPlace), @"\??\1:\a")]
    [InlineData(@"\??\C:\a.txt:stream", nameof(LinkTargetKind.NoPlace), @"\??\C:\a.txt:stream")]
    [InlineData(@"\??\GLOBALROOT\Device\HarddiskVolume3\a", nameof(LinkTargetKind.NoPlace), @"\??\GLOBALROOT\Device\HarddiskVolume3\a")]
    [InlineData(@"\??\HarddiskVolume3\a", nameof(LinkTargetKind.NoPlace), @"\??\HarddiskVolume3\a")]
    [InlineData(@"\Device\Mup\machine.invalid\share", nameof(LinkTargetKind.NoPlace), @"\Device\Mup\machine.invalid\share")]
    [InlineData(@"\??\UNC\machine.invalid", nameof(LinkTargetKind.NoPlace), @"\??\UNC\machine.invalid")]
    [InlineData(@"\??\UNC\\share", nameof(LinkTargetKind.NoPlace), @"\??\UNC\\share")]
    [InlineData(@"\??\UNC\?\share", nameof(LinkTargetKind.NoPlace), @"\??\UNC\?\share")]
    [InlineData(@"\??\UNC\.\share", nameof(LinkTargetKind.NoPlace), @"\??\UNC\.\share")]
    [InlineData(@"\??\UNC\m:x\share\a", nameof(LinkTargetKind.NoPlace), @"\??\UNC\m:x\share\a")]
    [InlineData(@"\??\UNC\machine.invalid\s:x\a", nameof(LinkTargetKind.NoPlace), @"\??\UNC\machine.invalid\s:x\a")]
    [InlineData(@"\??\UNC\machine.invalid\share\a:b", nameof(LinkTargetKind.NoPlace), @"\??\UNC\machine.invalid\share\a:b")]
    public void AWholePath_IsOnADriveOrAShare_OrAVolumeByItsNumber_AndOtherwiseNoPlace(string said, string kind, string path)
    {
        foreach (var tag in new[] { Junction, SymbolicLink })
        {
            Assert.Equal(new LinkTarget(path, Enum.Parse<LinkTargetKind>(kind)) with { Junction = tag == Junction }, WindowsLinks.Parse(Data(tag, said), WalkedPath.Whole("way")));
        }
    }

    /// <summary>
    /// What a symbolic link says is a path from where it is only where its data says so, and where it is names alone: no
    /// drive or stream, and nothing Windows reads as a whole path wherever it is said - a share, by either separator, a
    /// device by <c>\\?\</c> or <c>\\.\</c>, or any form of the object manager's names (<c>\??\</c>), by either separator
    /// too (<see cref="PlatformPaths.IsWindowsAbsolute"/>) - each of which is never opened from where the link is. What a
    /// junction says never is a path from where it is, whatever it reads as.
    /// </summary>
    [Theory]
    [InlineData(@"..\a", nameof(LinkTargetKind.Relative))]
    [InlineData("a/b", nameof(LinkTargetKind.Relative))]
    [InlineData(@"\a", nameof(LinkTargetKind.Relative))]
    [InlineData("", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\\machine.invalid\share", nameof(LinkTargetKind.NoPlace))]
    [InlineData("//machine.invalid/share/a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\\.\pipe\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\\?\C:\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"C:\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData("C:a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\??\C:\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\??\UNC\machine.invalid\share\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(Volume + "a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\??\GLOBALROOT\Device\HarddiskVolume3\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData(@"\??\a", nameof(LinkTargetKind.NoPlace))]
    [InlineData("/??/a", nameof(LinkTargetKind.NoPlace))]
    [InlineData("a.txt:stream", nameof(LinkTargetKind.NoPlace))]
    [InlineData("a/b:c", nameof(LinkTargetKind.NoPlace))]
    public void APathFromWhereTheLinkIs_IsSaidSoByTheLink_AndNeverByAJunction(string said, string kind)
    {
        Assert.Equal(new LinkTarget(said, Enum.Parse<LinkTargetKind>(kind)), WindowsLinks.Parse(Data(SymbolicLink, said, flags: 1), WalkedPath.Whole(Link)));

        if (!said.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            foreach (var tag in new[] { Junction, SymbolicLink })
            {
                Assert.Equal(new LinkTarget(said, LinkTargetKind.NoPlace) with { Junction = tag == Junction }, WindowsLinks.Parse(Data(tag, said), WalkedPath.Whole("way")));
            }
        }
    }

    /// <summary>
    /// The system follows a link by what it says, and the walks here ask for that by a path, which Windows makes whole by
    /// its own rule: so a link that says a name the one rule of such a name finds the system takes for another where it is
    /// asked for (<see cref="SpeltPath.TakesForAnother(string)"/>) - on Windows one with a dot at its end, and one with a
    /// space or every dot at its end where it ends the path - is no place, from where the link is, on a drive or on a
    /// share; one Windows keeps as it is, a space or two dots before another name, leads there. On Linux and macOS, where
    /// the rule takes no name for another, each leads there.
    /// </summary>
    [Theory]
    [InlineData("a.", true)]
    [InlineData(@"a.\b", true)]
    [InlineData(@"a \.", true)]
    [InlineData(@"..\x..", true)]
    [InlineData("a /b", false)]
    [InlineData(@"x..\y", false)]
    [InlineData(@"a.\..\b", false)]
    public void ANameTheSystemTakesForAnother_IsNoPlace_AndOneWindowsKeepsIsAPlace(string names, bool takenOnWindows)
    {
        var taken = takenOnWindows && OperatingSystem.IsWindows();

        Assert.Equal(new LinkTarget(names, taken ? LinkTargetKind.NoPlace : LinkTargetKind.Relative), WindowsLinks.Parse(Data(SymbolicLink, names, flags: 1), WalkedPath.Whole(Link)));

        foreach (var tag in new[] { Junction, SymbolicLink })
        {
            var drive = taken ? new LinkTarget(@"\??\C:\" + names, LinkTargetKind.NoPlace) : new LinkTarget(@"C:\" + names, LinkTargetKind.Whole);
            var share = taken
                ? new LinkTarget(@"\??\UNC\machine.invalid\share\" + names, LinkTargetKind.NoPlace)
                : new LinkTarget(@"\\machine.invalid\share\" + names, LinkTargetKind.Whole);

            Assert.Equal(drive with { Junction = tag == Junction }, WindowsLinks.Parse(Data(tag, @"\??\C:\" + names), WalkedPath.Whole("way")));
            Assert.Equal(share with { Junction = tag == Junction }, WindowsLinks.Parse(Data(tag, @"\??\UNC\machine.invalid\share\" + names), WalkedPath.Whole("way")));
        }
    }

    /// <summary>
    /// The one rule of a name taken for another is asked of what a link says where the walks make it whole - what it says
    /// from where it is from the root of the link's own path, as the walks take its <c>..</c> off the link's directory by its
    /// names, never past that root, so nothing of the directory's own names is read; a drive's or a share's path from its
    /// root - and never from where this process is. Windows makes a path whole below a share as on a drive, and takes
    /// nothing off a name below a path given as it is (<c>\\?\</c>), so on Windows a link there that says a name with a dot
    /// at its end leads to it. Red where what a link says from where it is is told from the link's directory, whose text a
    /// walk would make again for each link it reads.
    /// </summary>
    [Fact]
    public void WhatALinkSays_IsToldWhereTheWalksMakeItWhole_NeverFromWhereThisProcessIs()
    {
        var windows = OperatingSystem.IsWindows();
        var link = WalkedPath.Whole(windows ? @"\\?\C:\links\way" : "/links/way");
        var asked = new List<(string Names, string Directory)>();

        bool Recorded(string names, string directory)
        {
            asked.Add((names, directory));
            return false;
        }

        _ = WindowsLinks.Parse(Data(SymbolicLink, @"..\a.", flags: 1), link, Recorded);
        _ = WindowsLinks.Parse(Data(SymbolicLink, @"\??\C:\a\b."), link, Recorded);
        _ = WindowsLinks.Parse(Data(Junction, @"\??\UNC\machine.invalid\share\a\b."), link, Recorded);

        Assert.Equal(new[] { (@"..\a.", windows ? @"\\?\C:\" : "/"), (@"a\b.", @"C:\"), (@"a\b.", @"\\machine.invalid\share") }, asked);

        Assert.Equal(new LinkTarget("a.", windows ? LinkTargetKind.NoPlace : LinkTargetKind.Relative), WindowsLinks.Parse(Data(SymbolicLink, "a.", flags: 1), WalkedPath.Whole(@"\\machine.invalid\share\links\way")));
        Assert.Equal(new LinkTarget("a.", LinkTargetKind.Relative), WindowsLinks.Parse(Data(SymbolicLink, "a.", flags: 1), WalkedPath.Whole(@"\\?\C:\links\way")));
    }

    /// <summary>
    /// The name Windows follows is read wherever the data says it is, and not the one it shows people; and what is kept on
    /// an entry that is neither kind of link is none.
    /// </summary>
    [Fact]
    public void TheNameWindowsFollows_IsTheOneThatIsRead_AndNothingElseIsALink()
    {
        // A junction says a whole path as a symbolic link with a whole target does: the tag alone tells them apart, and is said.
        Assert.Equal(new LinkTarget(@"C:\a", LinkTargetKind.Whole) with { Junction = true }, WindowsLinks.Parse(Data(Junction, @"\??\C:\a", shown: @"D:\shown"), WalkedPath.Whole("way")));
        Assert.Equal(new LinkTarget("a", LinkTargetKind.Relative), WindowsLinks.Parse(Data(SymbolicLink, "a", flags: 1, shown: "shown", shownFirst: true), WalkedPath.Whole(Link)));
        Assert.Equal(new LinkTarget("a", LinkTargetKind.Relative), WindowsLinks.Parse(Data(SymbolicLink, "a", flags: 0x8000_0001), WalkedPath.Whole(Link)));

        // Of a deduplicated file, of one a cloud service keeps, and of a link that only Linux follows.
        foreach (var tag in new[] { 0x80000013, 0x9000001A, 0xA000001D })
        {
            Assert.Null(WindowsLinks.Parse(Data(tag, "a"), WalkedPath.Whole("way")));
            Assert.Null(WindowsLinks.Parse(Data(tag, "a").AsSpan(0, 4), WalkedPath.Whole("way")));
        }
    }

    /// <summary>Data that is cut short, says a name past its end or of half a character, or one that can be no path, is refused.</summary>
    [Fact]
    public void DataThatCannotBeRead_IsRefused()
    {
        foreach (var tag in new[] { Junction, SymbolicLink })
        {
            var whole = Data(tag, @"\??\C:\a");

            foreach (var length in new[] { 0, 3, 4, (tag == Junction ? 16 : 20) - 1, whole.Length - 1 })
            {
                Assert.Equal("What the link at 'way' keeps is cut short.", Assert.Throws<IOException>(() => WindowsLinks.Parse(whole.AsSpan(0, length), WalkedPath.Whole("way"))).Message);
            }

            foreach (var (at, value) in new[] { (8, (ushort)2), (8, ushort.MaxValue), (10, (ushort)15), (10, ushort.MaxValue) })
            {
                var changed = whole.ToArray();

                BinaryPrimitives.WriteUInt16LittleEndian(changed.AsSpan(at), value);
                Assert.Equal("What the link at 'way' keeps is cut short.", Assert.Throws<IOException>(() => WindowsLinks.Parse(changed, WalkedPath.Whole("way"))).Message);
            }

            Assert.Equal("The link at 'way' leads to what can be no path.", Assert.Throws<IOException>(() => WindowsLinks.Parse(Data(tag, "a\0b"), WalkedPath.Whole("way"))).Message);
        }
    }

    /// <summary>
    /// A link whose data could not be read is raised as the one reading of a failed Windows file call raises it
    /// (<see cref="Win32Files.Failed"/>), naming it - a denial an <see cref="UnauthorizedAccessException"/>, a hold told as one
    /// (<see cref="FileHolds.HeldElsewhere"/>) - and a path the system would not look up at once, whether the read or the look
    /// again says so, a <see cref="PathTooLongException"/>, as <see cref="LinkPaths.TargetOf"/> promises, never taken for no
    /// link. Only what says nothing is there - the error, or the look again - or that the entry is no link, is none.
    /// </summary>
    [Theory]
    [InlineData(5, "link", "denied")]
    [InlineData(32, "link", "held")]
    [InlineData(206, "link", "too long")]
    [InlineData(1, "too long", "too long")]
    [InlineData(1, "gone", "none")]
    [InlineData(1, "folder gone", "none")]
    [InlineData(1, "no link", "none")]
    [InlineData(2, "link", "none")]
    [InlineData(4390, "link", "none")]
    [SupportedOSPlatform("windows")]
    public void ALinkWhoseDataCouldNotBeRead_IsRaisedAsTheOneReadingRaisesIt_AndOnlyNothingThereIsNone(int error, string look, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a link this way.");

        Func<string, FileAttributes> attributesOf = look switch
        {
            "link" => _ => FileAttributes.Directory | FileAttributes.ReparsePoint,
            "no link" => _ => FileAttributes.Directory,
            "gone" => _ => throw new FileNotFoundException("nothing is there"),
            "folder gone" => _ => throw new DirectoryNotFoundException("no folder is there"),
            _ => _ => throw new PathTooLongException("the look is too long"),
        };

        var raised = Record.Exception(() => WindowsLinks.Unread(Link, error, attributesOf));

        var read = raised switch
        {
            null => "none",
            UnauthorizedAccessException => "denied",
            PathTooLongException => "too long",
            IOException refusal when FileHolds.HeldElsewhere(refusal) => "held",
            _ => $"{raised.GetType().Name}: {raised.Message}",
        };

        Assert.Equal(expected, read);
        Assert.True(raised is null || look != "link" || raised.Message.EndsWith($"'{Link}'", StringComparison.Ordinal), raised?.Message);
    }

    /// <summary>
    /// A link that cannot be read is a link, whatever refuses it or ends its reading, the system's abort of a call among it:
    /// a denial of its data too, where the look at the entry says one is there - a walk that took it for none would follow it. None is told where none is read, where the look says the
    /// entry is no link or is gone, and where this process may not look either.
    /// </summary>
    [Theory]
    [InlineData("none", "link", false)]
    [InlineData("failed", "link", true)]
    [InlineData("denied", "link", true)]
    [InlineData("denied", "no link", false)]
    [InlineData("denied", "gone", false)]
    [InlineData("denied", "denied", false)]
    [InlineData("denied", "failed", true)]
    [InlineData("aborted", "no link", true)]
    [InlineData("denied", "aborted", true)]
    public void ALinkThatCannotBeRead_IsALink_WhateverRefusesIt(string read, string look, bool expected)
    {
        Func<string, LinkTarget?> targetOf = read switch
        {
            "none" => _ => null,
            "failed" => _ => throw new IOException("the link's data does not read"),
            "aborted" => _ => throw new OperationCanceledException("the system ended the read."),
            _ => _ => throw new UnauthorizedAccessException("the link's data is denied"),
        };
        Func<string, FileAttributes> attributesOf = look switch
        {
            "link" => _ => FileAttributes.Directory | FileAttributes.ReparsePoint,
            "no link" => _ => FileAttributes.Directory,
            "gone" => _ => throw new FileNotFoundException("nothing is there"),
            "denied" => _ => throw new UnauthorizedAccessException("the look is denied"),
            "aborted" => _ => throw new OperationCanceledException("the system ended the look."),
            _ => _ => throw new IOException("the look failed"),
        };

        Assert.Equal(expected, WindowsLinks.IsLink(Link, targetOf, attributesOf));
    }

    /// <summary>
    /// A link that Windows keeps is read as it says it, by its path and by a handle of it, and a junction and a symbolic
    /// link alike are links; a file, a directory and what is not there are none.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void ALinkOnThisMachine_IsReadAsItSaysIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a link this way.");

        using var temp = new TempDirectory();
        var file = temp.WriteFile(Path.Combine("held", "f.txt"), "f");

        TestLinks.Junction(temp.Combine("junction"), temp.Combine("held"));
        Assert.Equal(new LinkTarget(temp.Combine("held"), LinkTargetKind.Whole) with { Junction = true }, WindowsLinks.TargetOf(temp.Combine("junction")));
        Assert.True(WindowsLinks.IsLink(temp.Combine("junction")));

        foreach (var none in new[] { file, temp.Combine("held"), temp.Combine("absent"), temp.Combine("absent", "f.txt"), Path.Combine(file, "f.txt") })
        {
            Assert.Null(WindowsLinks.TargetOf(none));
            Assert.False(WindowsLinks.IsLink(none), none);
        }

        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(temp.Combine("near"), Path.Combine("held", "f.txt"));
            File.CreateSymbolicLink(temp.Combine("whole"), file);
            File.CreateSymbolicLink(temp.Combine("short"), "f");
            File.CreateSymbolicLink(temp.Combine("stream"), "f.txt:stream");
        });

        Assert.Equal(new LinkTarget(@"held\f.txt", LinkTargetKind.Relative), WindowsLinks.TargetOf(temp.Combine("near")));
        Assert.Equal(new LinkTarget(file, LinkTargetKind.Whole), WindowsLinks.TargetOf(temp.Combine("whole")));
        Assert.Equal(new LinkTarget("f", LinkTargetKind.Relative), WindowsLinks.TargetOf(temp.Combine("short")));
        Assert.Equal(new LinkTarget("f.txt:stream", LinkTargetKind.NoPlace), WindowsLinks.TargetOf(temp.Combine("stream")));
        Assert.True(WindowsLinks.IsLink(temp.Combine("stream")));
    }

    /// <summary>
    /// What an app execution alias keeps is read as the program it starts, its third name; data of another tag is of no alias, and data that names no program's file, or is of another form or cut short, is refused with what to
    /// do of it, never read as no alias.
    /// </summary>
    [Fact]
    public void AnAppExecutionAlias_SaysTheProgramItStarts_OrIsRefusedWithWhatToDo()
    {
        const string Program = @"C:\Program Files\WindowsApps\Some.Python_1.0_x64__a\python.exe";
        const string Alias = @"C:\apps\python.exe";
        var whole = Aliased(3, "Some.Python_a", "Some.Python_a!Python.Exe", Program, "0");

        Assert.Equal(Program, WindowsLinks.ParseAlias(whole, Alias));
        Assert.Null(WindowsLinks.Parse(whole, WalkedPath.Whole("way")));
        Assert.Null(WindowsLinks.ParseAlias(Data(SymbolicLink, @"\??\C:\a"), Alias));
        Assert.Null(WindowsLinks.ParseAlias([], Alias));

        foreach (var (data, why) in new[]
        {
            (Aliased(4, "a", "b", Program, "0"), "Its data is of a form this tool does not know."),
            (whole[..8], "Its data is of a form this tool does not know."),
            (Aliased(3, "a", "b", "python.exe", "0"), "Its data names no program's file."),
            (Aliased(3, "a", "b"), "Its data names no program's file."),
            (whole[..60], "Its data names no program's file."),
        })
        {
            Assert.Equal(
                $"'{Alias}' is an app execution alias of Windows, and which program it starts could not be read. {why} Name the program by its whole path, or turn the alias off in Windows' settings, under App execution aliases",
                Assert.ThrowsAny<IOException>(() => WindowsLinks.ParseAlias(data, Alias)).Message);
        }
    }

    /// <summary>
    /// An alias this machine holds is the entry it is to whoever asks where a path stands, though no open passes it, and says the program it starts; and neither it nor that program lies under a directory of another drive.
    /// </summary>
    [Fact]
    public void AnAliasOfThisMachine_IsTheEntryItIs_AndLeadsIntoNoDownloads()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps an app execution alias.");
        var files = new HarnessFactory().FileSystem;
        var apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
        var alias = Directory.Exists(apps) ? Directory.EnumerateFiles(apps, "*.exe").FirstOrDefault(file => files.AliasTargetOf(file) is { } starts && files.FileExists(starts)) : null;
        Assert.SkipWhen(alias is null, "This machine holds no app execution alias.");
        var starts = files.AliasTargetOf(alias)!;

        Assert.False(files.IsLink(alias));
        Assert.Equal(alias, files.ResolveLinks(alias), ignoreCase: true);
        Assert.Equal((alias, alias), (files.FinalPathAt(alias), files.OpensAt(alias)));
        Assert.Null(files.AliasTargetOf(starts));

        var places = new AgentProgramPlaces(new Downloads(files, @"?:\repo\.downloads", _ => null), apps, @"?:\repo\.downloads", windows: true);
        Assert.False(places.Leads(alias));

        // Python's, where the machine has it, is run by its name past every rule, where a tree of another drive holds a .downloads.
        if (files.FileExists(Path.Combine(apps, "python.exe")))
        {
            using var temp = new TempDirectory();
            var ground = new ProgramGround(new Downloads(files, @"?:\repo\.downloads", _ => null), Windows: true, apps, temp.Path, _ => true, [temp.Path]) { Tree = temp.Path, Downloads = @"?:\repo\.downloads" };
            var judged = AgentProgramRule.Judge("python", ["a.py"], ground);
            Assert.Equal((Path.Combine(apps, "python.exe"), null, true), (judged.File, judged.Refusal, judged.Known));
        }
    }

    /// <summary>An alias that starts a file under the directory leads into it, whichever drive it stands on and though its own path does not; one whose program cannot be told is raised.</summary>
    [Fact]
    public void AnAliasThatStartsWhatWasFetched_LeadsIntoTheDownloads()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var downloads = Path.GetDirectoryName(temp.WriteFile(Path.Combine(".downloads", "a", "tool.exe"), "a"))!;
        var (alias, other, unread) = (temp.WriteFile("tool.exe", ""), temp.WriteFile("other.exe", ""), temp.WriteFile("unread.exe", ""));
        var places = new AgentProgramPlaces(
            new Downloads(files, null, path => path == alias ? Path.Combine(downloads, "tool.exe") : path == other ? temp.Combine("elsewhere", "tool.exe") : path == unread ? throw new IOException("not told") : null),
            temp.Path, Path.GetDirectoryName(downloads)!, windows: true);

        Assert.Equal((true, true, false), (places.Leads(alias), places.Leads("tool.exe"), places.Leads(other)));
        Assert.Equal("not told", Assert.Throws<IOException>(() => places.Leads(unread)).Message);
    }

    /// <summary>
    /// What an alias starts is asked as a word that names it is: a target that a link leads into the downloads, and one behind another alias, lead there; one on a share is asked for nothing; and aliases that lead back to one
    /// another are raised.
    /// </summary>
    [Fact]
    public void WhatAnAliasStarts_IsFollowedByItsLinksAndItsAliases_AndNoShareIsAsked()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var fetched = temp.WriteFile(Path.Combine(".downloads", "a", "tool.exe"), "a");
        TestLinks.DirectoryLink(temp.Combine("way"), Path.GetDirectoryName(fetched)!);
        string Made(string name) => temp.WriteFile(name, "");
        var (linked, chained, far, one, two) = (Made("linked.exe"), Made("chained.exe"), Made("far.exe"), Made("one.exe"), Made("two.exe"));
        const string Share = @"\\machine.invalid\s\x.exe";
        var asked = new Downloads(files, null, path => path == linked ? temp.Combine("way", "tool.exe") : path == chained ? linked : path == far ? Share : path == one ? two : path == two ? one : null);
        var places = new AgentProgramPlaces(asked, temp.Path, temp.Combine(".downloads"), windows: true);

        Assert.Equal((true, true, false), (places.Leads(linked), places.Leads(chained), places.Leads(far)));
        Assert.Equal(Share, AgentProgramPlaces.Started(asked, far, PlatformPaths.NamesAShare));
        Assert.EndsWith($"which lead back to '{one}': name the program itself by its whole path", Assert.Throws<IOException>(() => places.Leads(one)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A folder named as the Store's is one a user can make on most drives, so its links are followed as any: a word, and an alias' program, that a junction there leads into the downloads lead there, and one a link there leads to a
    /// share is asked for nothing. Only the program of an alias, in one that lets no one look in it, is taken by the place the system opens, never by its text, and only where no link stands on the way.
    /// </summary>
    [Fact]
    public void AFolderNamedAsTheStores_IsFollowedByItsLinks_AndOnlyAnAliasPassesOneThatIsShut()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps the Store's programs in a folder.");
        using var temp = new TempDirectory();
        const string Fetched = @"X:\.downloads\a.py", Share = @"\\machine.invalid\s\a.py";

        foreach (var store in new[] { @"X:\WindowsApps\", @"X:\Program Files\WindowsApps\" })
        {
            var shut = store + @"shut\";
            var files = new Stored(
                new HarnessFactory().FileSystem,
                shut,
                led: new() { [store + @"j\a.py"] = Fetched, [store + @"s\a.py"] = Share },
                aliases: new()
                {
                    [@"X:\in.exe"] = store + @"j\a.py", [@"X:\far.exe"] = store + @"s\a.py", [@"X:\own.exe"] = shut + "own.exe", [@"X:\other.exe"] = shut + "other.exe", [@"X:\linked.exe"] = shut + @"link\a.exe",
                },
                opens: new() { [shut + "own.exe"] = shut + "own.exe", [shut + "other.exe"] = Fetched },
                link: shut + "link");
            var places = new AgentProgramPlaces(files, temp.Path, @"X:\.downloads", windows: true);

            Assert.Equal((true, false), (places.Leads(store + @"j\a.py"), places.Leads(store + @"s\a.py")));
            Assert.Equal((true, false), (places.Leads(@"X:\in.exe"), places.Leads(@"X:\far.exe")));
            Assert.Equal((false, true), (places.Leads(@"X:\own.exe"), places.Leads(@"X:\other.exe")));
            Assert.Throws<UntoldPathException>(() => places.Leads(@"X:\linked.exe"));
            Assert.Empty(files.Past);
            Assert.Throws<UntoldPathException>(() => places.Leads(shut + "own.exe"));
        }
    }

    /// <summary>A drive the machine need not have: where its links lead, a folder no one may look in, a link there, its aliases and what the system opens; nothing of a share, nor past that link, is asked for.</summary>
    private sealed class Stored(IFileSystem inner, string shut, Dictionary<string, string> led, Dictionary<string, string> aliases, Dictionary<string, string> opens, string link) : PassThroughFileSystem(inner)
    {
        public override OpenedPath Opened(string spelt, string directory)
            => spelt.StartsWith(shut, StringComparison.Ordinal) ? throw new UntoldPathException(spelt, shut, "which is a directory this process may not look in", new UnauthorizedAccessException())
                : new OpenedPath(led.GetValueOrDefault(spelt, spelt), []);

        public override PathKind KindOf(string path) => Path.HasExtension(Asked(path)) && !path.EndsWith(".downloads", StringComparison.Ordinal) ? PathKind.File : PathKind.Directory;

        public override bool IsLink(string path) => Asked(path) == link;

        public override string FinalPathAt(string path) => Asked(path);

        public override string? AliasTargetOf(string path) => aliases.GetValueOrDefault(Asked(path));

        public override string? OpensAt(string path) => opens[Asked(path)];

        /// <summary>What was asked for past the link that stands in the shut folder.</summary>
        public List<string> Past { get; } = [];

        private string Asked(string path)
        {
            if (path.StartsWith(link + @"\", StringComparison.Ordinal))
            {
                Past.Add(path);
            }

            return PlatformPaths.NamesAShare(path) ? throw new InvalidOperationException(path) : path;
        }
    }

    /// <summary>What could not be looked at is told in the system's own words, never as an alias; what is no reparse point, or not there, is none.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void WhatCouldNotBeLookedAt_IsNoAliasSaid()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives such an error.");
        const string Entry = @"C:\apps\python.exe";

        Assert.DoesNotContain("alias", Assert.ThrowsAny<UnauthorizedAccessException>(() => WindowsLinks.AliasUnread(Entry, 5, _ => FileAttributes.ReparsePoint)).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("alias", Assert.ThrowsAny<IOException>(() => WindowsLinks.AliasUnread(Entry, 32, _ => FileAttributes.ReparsePoint)).Message, StringComparison.Ordinal);
        Assert.Null(WindowsLinks.AliasUnread(Entry, 4390, _ => FileAttributes.Normal));
        Assert.Null(WindowsLinks.AliasUnread(Entry, 5, _ => FileAttributes.Normal));
    }

    /// <summary>The machine's files, but for a directory of a drive it need not hold and the aliases said.</summary>
    private sealed class Downloads(IFileSystem inner, string? directory, Func<string, string?> aliased) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => path == directory ? PathKind.Directory : base.KindOf(NoShare(path));

        public override string FinalPathAt(string path) => path == directory ? path : base.FinalPathAt(path);

        public override string? AliasTargetOf(string path) => aliased(NoShare(path)) ?? base.AliasTargetOf(path);

        public override string? OpensAt(string path) => base.OpensAt(NoShare(path));

        public override OpenedPath Opened(string spelt, string directory) => base.Opened(NoShare(spelt), directory);

        private static string NoShare(string path) => PlatformPaths.NamesAShare(path) ? throw new InvalidOperationException(path) : path;
    }

    /// <summary>What Windows keeps on an app execution alias: its tag, the length of the rest, its form's version and its names, each ended by a zero.</summary>
    internal static byte[] Aliased(uint version, params string[] names)
    {
        var said = Encoding.Unicode.GetBytes(string.Concat(names.Select(name => name + "\0")));
        var data = new byte[12 + said.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0x8000001B);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)(data.Length - 8));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), version);
        said.CopyTo(data, 12);
        return data;
    }

    /// <summary>
    /// What Windows keeps on a link with <paramref name="tag"/> that it follows to <paramref name="said"/>: the tag, the
    /// length of the rest, where each of its two names begins and how long it is, a symbolic link's
    /// <paramref name="flags"/>, and the names, the one it shows people after the other unless
    /// <paramref name="shownFirst"/>.
    /// </summary>
    internal static byte[] Data(uint tag, string said, uint flags = 0, string shown = "", bool shownFirst = false)
    {
        var names = tag == SymbolicLink ? 20 : 16;
        var (followed, other) = (Encoding.Unicode.GetBytes(said), Encoding.Unicode.GetBytes(shown));
        var data = new byte[names + followed.Length + other.Length];
        var (first, second) = shownFirst ? (other, followed) : (followed, other);

        BinaryPrimitives.WriteUInt32LittleEndian(data, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)(data.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)(shownFirst ? other.Length : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)followed.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)(shownFirst ? 0 : followed.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)other.Length);

        if (tag == SymbolicLink)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16), flags);
        }

        first.CopyTo(data, names);
        second.CopyTo(data, names + first.Length);

        return data;
    }
}
