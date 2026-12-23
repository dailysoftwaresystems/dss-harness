using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Text;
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
