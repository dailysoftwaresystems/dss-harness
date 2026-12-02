using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// A mirror of a tree, for a program that opens files by name to be asked over (<see cref="TreeMirror"/>), holds every entry
/// by its inode's kind: what an open would wait on is left out and said, a link is made again only where it leads somewhere
/// safe, and nothing else changes - the very files, the same answers.
/// </summary>
public sealed class TreeMirrorTests
{
    private const string NotRegular = "a pipe, a socket or a device, which an open would wait on or that would act as it is opened";
    private const string LinkToNotRegular = "a link to a pipe, a socket or a device";

    private const string NotUtf8 = "a name that is no UTF-8, as the system gave it: taken nothing of it, as no name the system takes for it can be told";

    /// <summary>
    /// The mirror holds the tree's entries as the very files, told by their identity, and the tree's own .git as a link to the
    /// tree's git directory: so a program asked over it reads what the tree holds. Let go, the mirror is gone and the tree
    /// is as it was.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AMirror_HoldsTheTreesEntries_AsTheVeryFiles_AndItsGitAsALinkToTheTrees()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "top.txt", "top");
        Write(temp, "d/a.txt", "a");
        Write(temp, "d/e/b.txt", "b");

        using (var mirror = Hold(tree, place))
        {
            mirror.Sync(Token);

            Assert.Equal(["d/a.txt", "d/e/b.txt", "top.txt"], Mirror(place));
            Assert.Empty(mirror.LeftOut);

            foreach (var file in new[] { ("", "top.txt"), ("d", "a.txt"), ("d/e", "b.txt") })
            {
                using var real = HeldDirectory.Hold(HeldDirectory.SystemNative, Path.Combine(tree, file.Item1), Path.Combine(tree, file.Item1), make: false);
                using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, Path.Combine(place, "tree", file.Item1), Path.Combine(place, "tree", file.Item1), make: false);

                Assert.Equal(real.IdentityOf(file.Item2), held.IdentityOf(file.Item2));
            }

            Assert.Equal(Path.Combine(tree, ".git"), new FileInfo(Path.Combine(place, "tree", GitFile.Name)).LinkTarget);
        }

        Assert.False(Directory.Exists(place));
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "d", "a.txt")));
    }

    /// <summary>
    /// A pipe among the tree's files is left out of the mirror, said: an open of one with no writer waits for ever. A socket
    /// and a device are the same by their inode; neither is made here, as a socket's name is laid out differently on Linux
    /// and macOS, and a device may be made by root alone.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void APipe_IsLeftOut_AndSaidSo()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        TestLinks.Fifo(Path.Combine(tree, "pipe"));
        Write(temp, "plain.txt", "plain");

        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        Assert.Equal(["plain.txt"], Mirror(place));
        Assert.Equal([("pipe", NotRegular)], Sorted(mirror.LeftOut));
        Assert.Equal("plain", File.ReadAllText(Path.Combine(place, "tree", "plain.txt")));
    }

    /// <summary>
    /// A link is made again in the mirror only where the tree's leads to a regular file, a directory or nothing that is
    /// visible: git follows links to read .gitattributes and .gitmodules, so one to a pipe would be waited on, and one into
    /// a hidden place would have the tool read what the work is kept from. The ones made again say what the tree's say.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALink_IsMadeAgain_OnlyWhereItLeadsToARegularFileADirectoryOrNothingVisible()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "plain.txt", "plain");
        Directory.CreateDirectory(Path.Combine(tree, "dir"));
        TestLinks.Fifo(Path.Combine(tree, "pipe"));
        Write(temp, "hidden/secret.txt", "key");
        File.CreateSymbolicLink(Path.Combine(tree, "to-file"), "plain.txt");
        File.CreateSymbolicLink(Path.Combine(tree, "to-dir"), "dir");
        File.CreateSymbolicLink(Path.Combine(tree, "to-nothing"), "absent");
        File.CreateSymbolicLink(Path.Combine(tree, "to-pipe"), "pipe");
        File.CreateSymbolicLink(Path.Combine(tree, "to-hidden"), Path.Combine("hidden", "secret.txt"));

        using var mirror = Hold(tree, place, new HiddenPlaces(new HarnessFactory().FileSystem, [new IsolatedPath(Path.Combine(tree, "hidden"), Directory: true)]));
        mirror.Sync(Token);

        Assert.Equal(["hidden/secret.txt", "plain.txt"], Mirror(place));
        Assert.Equal([("pipe", NotRegular), ("to-hidden", "a link into a hidden place"), ("to-pipe", LinkToNotRegular)], Sorted(mirror.LeftOut));

        foreach (var name in new[] { "to-file", "to-dir", "to-nothing" })
        {
            Assert.Equal(new FileInfo(Path.Combine(tree, name)).LinkTarget, new FileInfo(Path.Combine(place, "tree", name)).LinkTarget);
        }

        Assert.DoesNotContain("to-pipe", Directory.GetFileSystemEntries(Path.Combine(place, "tree")), StringComparer.Ordinal);
        Assert.DoesNotContain("to-hidden", Directory.GetFileSystemEntries(Path.Combine(place, "tree")), StringComparer.Ordinal);
    }

    /// <summary>
    /// A .git file below the tree is kept where the repository it names is inside the tree, where the mirror holds every file
    /// by its kind, and left out, said, where it names one out of the tree: git would read what nothing verified.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AGitFileBelow_IsKeptWhereItNamesARepositoryInsideTheTree_AndLeftOutWhereItNamesOneOut()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "git-of-sub/HEAD", "ref: refs/heads/main\n");
        Write(temp, "sub/.git", "gitdir: ../git-of-sub\n");
        Write(temp, "out/.git", $"gitdir: {temp.Combine(".git")}\n");

        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        Assert.Contains("sub/.git", Mirror(place));
        Assert.DoesNotContain("out/.git", Mirror(place));
        Assert.Equal([("out/.git", "a .git file naming a git directory out of the tree")], Sorted(mirror.LeftOut));
        Assert.Equal("gitdir: ../git-of-sub\n", File.ReadAllText(Path.Combine(place, "tree", "sub", ".git")));
    }

    /// <summary>
    /// A sync takes again what changed and removes what the tree no longer holds, and keeps what stands without linking it
    /// again; a directory found at the times the last sync found it at is not walked into. So a sync costs as what changed,
    /// not as the tree.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASync_TakesAgainWhatChanged_RemovesWhatIsGone_KeepsWhatStands_AndWalksAChangedDirectoryOnly()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "top.txt", "top");
        Write(temp, "d/a.txt", "a");
        Write(temp, "d/b.txt", "b");
        Write(temp, "e/c.txt", "c");
        var native = new Timed();
        var d = Path.Combine(tree, "d");
        var e = Path.Combine(tree, "e");
        native.Times[d] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Times[e] = (new DateTime(2000, 2, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 2, 1, 0, 0, 0, DateTimeKind.Utc));

        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);

        Assert.Equal(["d/a.txt", "d/b.txt", "e/c.txt", "top.txt"], Mirror(place));
        Assert.Equal([Path.Combine(tree, "d/a.txt"), Path.Combine(tree, "d/b.txt"), Path.Combine(tree, "e/c.txt"), Path.Combine(tree, "top.txt")], Sorted(native.Links));
        Assert.Equal([tree, d, e], Sorted(Listings(native, tree, place)));

        // The work goes on: a file replaced, one made, one gone, in d and e; top.txt edited in place is the mirror's by its inode.
        // The directory e stands empty in the tree, and so in the mirror.
        Replaced(Path.Combine(tree, "d", "a.txt"), "new a");
        Write(temp, "d/new.txt", "new");
        File.Delete(Path.Combine(tree, "e", "c.txt"));
        File.WriteAllText(Path.Combine(tree, "top.txt"), "edited top");
        native.Times[d] = (new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Times[e] = (new DateTime(2001, 2, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2001, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Links.Clear();
        native.Listed.Clear();
        mirror.Sync(Token);

        Assert.Equal(["d/a.txt", "d/b.txt", "d/new.txt", "top.txt"], Mirror(place));
        Assert.True(Directory.Exists(Path.Combine(place, "tree", "e")));
        Assert.Equal([Path.Combine(tree, "d/a.txt"), Path.Combine(tree, "d/new.txt")], Sorted(native.Links));
        Assert.Equal("new a", File.ReadAllText(Path.Combine(place, "tree", "d", "a.txt")));
        Assert.Equal("edited top", File.ReadAllText(Path.Combine(place, "tree", "top.txt")));

        // Nothing changed since: the root alone is listed, and nothing is linked again.
        native.Links.Clear();
        native.Listed.Clear();
        mirror.Sync(Token);

        Assert.Empty(native.Links);
        Assert.Equal([tree], Sorted(Listings(native, tree, place)));
        Assert.Equal(["d/a.txt", "d/b.txt", "d/new.txt", "top.txt"], Mirror(place));
    }

    /// <summary>
    /// On Linux a name may be any bytes. One that is no UTF-8 is listed as itself - its bytes kept, the name it reads as
    /// standing for no name the system takes - and the mirror takes nothing of it: nothing could reach it through a told
    /// name, and git would be handed a wrong one. It is said in <see cref="TreeMirror.LeftOut"/>, its bytes as the system
    /// gave them, escaped, at the root and below a told directory alike; the told names beside it are taken as ever, and
    /// nothing of it is in the mirror.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinux_ANameThatIsNoUtf8_IsListedAsItself_SaidInLeftOut_AndTakenNothingOf()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows see OnWindows_NoMirrorIsMade_AsAnOpenWaitsOnNothing.");

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "top.txt", "top");
        Write(temp, "d/told.txt", "told");
        var odd = new byte[] { 0x63, 0x61, 0x66, 0xE9, 0x2E, 0x74, 0x78, 0x74 };
        var other = new byte[] { 0x63, 0x61, 0x66, 0xFF, 0x2E, 0x74, 0x78, 0x74 };
        byte[] root = [.. Encoding.UTF8.GetBytes(tree), (byte)'/', .. odd];
        byte[] below = [.. Encoding.UTF8.GetBytes(Path.Combine(tree, "d")), (byte)'/', .. other];

        Assert.SkipUnless(TestLinks.FileByBytes(root) && TestLinks.FileByBytes(below), "This file system keeps no name that is no UTF-8, as macOS's keeps none.");

        try
        {
            // Listed as itself: the bytes the system gave, and not told.
            using (var held = HeldDirectory.Hold(HeldDirectory.SystemNative, tree, tree, make: false))
            {
                var listed = Assert.Single(held.Entries(), entry => !entry.Told);

                Assert.Equal(odd, listed.Bytes);
                Assert.Equal(PathKind.File, listed.Kind);
                Assert.False(listed.Told);
                Assert.Equal("caf\uFFFD.txt", listed.Name);
            }

            using (var mirror = Hold(tree, place))
            {
                mirror.Sync(Token);

                Assert.Equal(["d/told.txt", "top.txt"], Mirror(place));
                Assert.Equal(
                    [("caf\\xE9.txt", NotUtf8), ("d/caf\\xFF.txt", NotUtf8)],
                    Sorted(mirror.LeftOut));
                Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(Path.Combine(place, "tree"), "*", new EnumerationOptions { RecurseSubdirectories = true }), entry => Path.GetFileName(entry).Contains('\uFFFD'));
            }
        }
        finally
        {
            // By their bytes, as they were made: the told name of either would reach nothing.
            TestLinks.RemoveByBytes(root);
            TestLinks.RemoveByBytes(below);
        }
    }

    /// <summary>
    /// The mirror keeps a copy of the tree's index beside its work tree, never in it, where a question reads it by name
    /// instead of the tree's own: taken where the tree's index is new or changed and then said fresh, for the owner to refresh
    /// once; not taken again while the tree's index stands as it did, nor where git rewrote it with the same bytes; and none
    /// where the tree has none.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AnIndexCopy_IsTakenWhereTheTreeIndexChanged_AndSaidFreshOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var index = Path.Combine(tree, ".git", "index");
        Write(temp, "a.txt", "a");
        using var mirror = Hold(tree, place);

        mirror.Sync(Token);

        // No index of the tree's: none of the mirror's, and nothing fresh.
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Assert.False(File.Exists(mirror.IndexPath));

        // Made: fresh, the tree's bytes, beside the work tree and not in it.
        File.WriteAllBytes(index, [1, 2, 3]);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: true), mirror.TakeIndex());
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(mirror.IndexPath));
        Assert.Equal(Path.Combine(place, "index"), mirror.IndexPath);
        Assert.Equal(["a.txt"], Mirror(place));

        // Stands as it did: not taken again.
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());

        // Rewritten under another inode with the same bytes: not taken again; with other bytes: taken again, fresh.
        Replaced(index, [1, 2, 3]);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Replaced(index, [1, 2, 3, 4]);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: true), mirror.TakeIndex());
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(mirror.IndexPath));

        // Gone from the tree: gone from the mirror.
        File.Delete(index);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Assert.False(File.Exists(mirror.IndexPath));
    }

    /// <summary>
    /// What a crash left is removed whole before a mirror is made anew: the mirror is the tree's as the tree is now, never
    /// what an earlier one held.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatACrashLeft_IsRemovedWhole_BeforeAMirrorIsMadeAnew()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "top.txt", "top");
        Directory.CreateDirectory(Path.Combine(place, "stale"));
        File.WriteAllText(Path.Combine(place, "stale", "file.txt"), "stale");

        using (var mirror = Hold(tree, place))
        {
            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(place));
        }
    }

    /// <summary>
    /// A directory the walk cannot enter is held by the mirror no longer: one the work made unreadable between two syncs -
    /// open to pass through on Linux, not to be listed - is removed from the mirror with what it held, so the program asked
    /// over the mirror is told nothing of what the work keeps from it, and the tree's own word of why is said
    /// (<see cref="TreeMirror.LeftOut"/>). Readable again, it is taken as the tree has it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatCannotBeEntered_IsHeldNoLonger_AndSaidSo()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "d/a.txt", "a");
        Write(temp, "top.txt", "top");
        var d = Path.Combine(tree, "d");
        using var mirror = Hold(tree, place);

        mirror.Sync(Token);
        Assert.Equal(["d/a.txt", "top.txt"], Mirror(place));

        File.SetUnixFileMode(d, UnixFileMode.UserExecute);

        try
        {
            Assert.SkipWhen(Listable(d), "This process lists what it may not, as root does.");

            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(place));
            var said = Assert.Single(mirror.LeftOut);
            Assert.Equal("d", said.Path);
            Assert.StartsWith("a directory that could not be entered: ", said.Why, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        mirror.Sync(Token);

        Assert.Equal(["d/a.txt", "top.txt"], Mirror(place));
        Assert.Empty(mirror.LeftOut);

        static bool Listable(string directory)
        {
            try
            {
                _ = Directory.GetFileSystemEntries(directory);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// On Linux a mirror made and synced while a span watches the tree tells that watch nothing: the tree is read by
    /// handles alone, and every entry is linked into the mirror's directory, which lies outside what any watch covers. A
    /// link moves the linked file's change time; the hub, which watches directories alone and words a change of time as a
    /// write, hears of it nowhere. Asked of the kernel's own inotify through the hub (<see cref="InotifyHub"/>): a file the
    /// work makes is heard arriving, then written; a file made before the watch began, which the mirror links in between,
    /// is heard of never - the proof, for the kernel can word a file's own write more than once.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ASync_TellsNoWatchOfTheTree()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), WhyLinux);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var heard = new RecordingWatchSink();
        var token = TestContext.Current.CancellationToken;
        var calls = LibcInotifyCalls.TryBind(out var why);

        Assert.SkipUnless(calls is not null, $"inotify cannot be called directly on this machine: {why}; see InotifyHubTests, which run everywhere over calls a test answers.");

        using (new InotifyHub(calls!, () => InotifyUses.Of()).Watch([WatchTarget.Entries(tree)], heard))
        {
            // The watch is live: a file the work makes is heard arriving, then written.
            Write(temp, "b.txt", "b");
            await heard.WaitForAsync(RecordingWatchSink.WasWritten, Path.Combine(tree, "b.txt"), token);

            // The mirror links a.txt and b.txt: both change time, and the watch on their directory is told nothing of it.
            using (var mirror = Hold(tree, place))
            {
                mirror.Sync(token);
                mirror.Sync(token);
            }

            // Live after, and told of all that happened in between: inotify queues what it says in order, so a word of the
            // mirror's would have come before the last of these.
            Write(temp, "c.txt", "c");
            await heard.WaitForAsync(RecordingWatchSink.WasWritten, Path.Combine(tree, "c.txt"), token);

            var told = heard.Heard.ToArray();
            var (a, b, c) = (Path.Combine(tree, "a.txt"), Path.Combine(tree, "b.txt"), Path.Combine(tree, "c.txt"));

            // The kernel can word a file's own write more than once, so the count of words is not the proof. a.txt is: it was
            // written before the watch began, and the mirror linked it in between, so nothing but the mirror could say a word
            // of it - and the mirror's place lies under the tree's .git, which no watch covers, so no other name is told of.
            Assert.DoesNotContain(told, one => one.Path == a);
            Assert.Equal([b, c], [.. told.Select(one => one.Path).Distinct(StringComparer.Ordinal)]);
            Assert.Equal((RecordingWatchSink.WasNamed, b), told[0]);
            Assert.Equal((RecordingWatchSink.WasNamed, c), told.First(one => one.Path == c));
            Assert.Contains((RecordingWatchSink.WasWritten, b), told);
            Assert.Contains((RecordingWatchSink.WasWritten, c), told);
        }
    }

    /// <summary>
    /// On Windows no mirror is made: no file an open waits on is kept among a directory's entries there, so a program is
    /// asked over the tree itself (<see cref="HeldDirectory.SystemNative"/>).
    /// </summary>
    [Fact]
    public void OnWindows_NoMirrorIsMade_AsAnOpenWaitsOnNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps no file an open waits on; see the tests of the mirror, which skip here.");

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);

        Assert.False(HeldDirectory.SystemNative.WaitsOnOpens);
        Assert.Throws<ArgumentException>(() => Hold(tree, place));
        Assert.False(Directory.Exists(place));
    }

    private const string Why = "An open of a pipe waits for ever on Linux and macOS alone; on Windows see OnWindows_NoMirrorIsMade_AsAnOpenWaitsOnNothing.";

    private const string WhyLinux = "The one inotify instance is Linux's alone; InotifyHubTests run everywhere over calls a test answers.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A tree of its own with an empty git directory, and the place its mirror is made at.</summary>
    private static (string Tree, string Place) Scene(TempDirectory temp)
    {
        var tree = temp.Combine("tree");

        Directory.CreateDirectory(Path.Combine(tree, ".git"));
        return (tree, Path.Combine(tree, ".git", "dssharness-mirror"));
    }

    private static TreeMirror Hold(string tree, string place, HiddenPlaces? hidden = null, IHeldNative? native = null)
        => TreeMirror.Hold(native ?? HeldDirectory.SystemNative, hidden ?? new HiddenPlaces(new HarnessFactory().FileSystem, []), tree, Path.Combine(tree, ".git"), place);

    private static void Write(TempDirectory temp, string relative, string text)
    {
        var file = Path.Combine(temp.Path, "tree", relative);

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    /// <summary>Puts other bytes at <paramref name="path"/> under a new inode: written beside it, then renamed over it.</summary>
    private static void Replaced(string path, string text)
    {
        File.WriteAllText(path + ".new", text);
        File.Move(path + ".new", path, overwrite: true);
    }

    /// <summary><see cref="Replaced(string, string)"/>, with bytes.</summary>
    private static void Replaced(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".new", bytes);
        File.Move(path + ".new", path, overwrite: true);
    }

    /// <summary>The mirror's files by their paths from its work tree, directories and links left out, in ordinal order.</summary>
    private static string[] Mirror(string place)
    {
        var work = Path.Combine(place, "tree");

        return [.. Directory.EnumerateFiles(work, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(entry => Path.GetRelativePath(work, entry).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)];
    }

    private static (string Path, string Why)[] Sorted(IReadOnlyList<LeftOutOf> left)
        => [.. left.Select(one => (one.Path, one.Why)).OrderBy(one => one.Path, StringComparer.Ordinal)];

    private static string[] Sorted(IEnumerable<string> paths) => [.. paths.Order(StringComparer.Ordinal)];

    /// <summary>The directories of the tree the double was asked to list: the mirror's, which it lists to remove what the tree no longer holds, left out.</summary>
    private static IEnumerable<string> Listings(Timed native, string tree, string place)
        => native.Listed.Where(path => (path == tree || path.StartsWith(tree + Path.DirectorySeparatorChar, StringComparison.Ordinal)) && !path.StartsWith(place, StringComparison.Ordinal));

    /// <summary>
    /// This system's way of acting on held directories, counting each hard link it is asked to make and each directory it is
    /// asked to list, and telling the times of the directories the test names as the test says: so a sync finds a directory
    /// changed, or stood, whatever the clock says.
    /// </summary>
    private sealed class Timed : PassThroughNative
    {
        public List<string> Links { get; } = [];

        public List<string> Listed { get; } = [];

        public Dictionary<string, (DateTime Written, DateTime Changed)> Times { get; } = new(StringComparer.Ordinal);

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            Links.Add(path);
            base.Link(parent, name, into, newName, path);
        }

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
        {
            Listed.Add(path);
            return base.Entries(directory, path);
        }

        public override HeldStanding StandingOf(SafeFileHandle handle, string path) => Told(base.StandingOf(handle, path), path);

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
            => base.StandingAt(parent, name, path) is { } standing ? Told(standing, path) : null;

        private HeldStanding Told(HeldStanding standing, string path)
            => Times.TryGetValue(path, out var times) ? standing with { Written = times.Written, Changed = times.Changed } : standing;
    }
}
