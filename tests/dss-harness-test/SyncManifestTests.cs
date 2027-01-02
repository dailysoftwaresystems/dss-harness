using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// A tree's manifest is read by one walk on a stack of its own, each directory once, however deep the tree is and however
/// many directories it holds - and the search for rooted sync.neverTransfer entries that match nothing is made as the
/// manifest is read, never by a walk of its own with a depth or a count it stops at; a directory read by a list, the
/// files listed alone.
/// </summary>
public sealed class SyncManifestTests
{
    /// <summary>
    /// How deep the trees these read go: past what a walk by a call for each directory holds on <see cref="Stack"/>, which
    /// leaves each of them about a hundred bytes.
    /// </summary>
    private const int Deep = 2_500;

    /// <summary>The stack a deep tree is read on, a quarter of a megabyte: room for a walk that keeps its own.</summary>
    private const int Stack = 256 * 1024;

    /// <summary>
    /// A tree thousands of directories deep is in its manifest, the file at its bottom among it, read on a thread of a
    /// small stack, the settled reading's second look as well as its first. Walked by a call for each directory, a tree
    /// that deep overflowed the stack and ended the process.
    /// </summary>
    [Fact]
    public async Task ATreeThousandsDeep_IsInTheManifest()
        => Assert.Equal(
            new ChildRunAnswer(0, $"1 {Deep + 1}", string.Empty),
            await ChildRun.MethodAsync(typeof(SyncManifestTests), nameof(AManifestThousandsDeep), TestContext.Current.CancellationToken));

    /// <summary>How many files the manifest of a tree <see cref="Deep"/> directories deep holds, and how many parts its file's path has.</summary>
    internal static string AManifestThousandsDeep()
    {
        using var tree = new TempDirectory();
        Chain(tree.Path, Deep, bottom => bottom.Write("deep.c", stream => stream.WriteByte(1)));

        var manifest = TestThread.Run(() => new ManifestBuilder(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform())
            .BuildSettledAsync(tree.Path, _ => false)
            .GetAwaiter()
            .GetResult(), Stack);

        return string.Create(CultureInfo.InvariantCulture, $"{manifest.Entries.Count} {manifest.Entries.Keys.Single().Split('/').Length}");
    }

    /// <summary>
    /// A settled reading asks the system the same questions of each file and of each directory whatever stands above them: as
    /// many more for each file more, and not one more for a tree that lies ten directories deeper - and none of them walks a
    /// path from its root for a link on it. Red where a file's way is walked again (<see cref="IFileSystem.ResolveLinks(string)"/>)
    /// or its directory is opened again for it.
    /// </summary>
    [Fact]
    public async Task ATreesReading_AsksAsMuchOfEachFile_HoweverDeepItLies()
    {
        using var temp = new TempDirectory();

        var one = await AskedAsync("near", files: 10);
        var two = await AskedAsync("near2", files: 20);
        var three = await AskedAsync("near3", files: 30);
        var deep = await AskedAsync(Path.Combine([.. Enumerable.Repeat("down", 10), "far"]), files: 10);

        Assert.Equal(two - one, three - two);
        Assert.True(two - one <= 10 * 4 * 5, $"{two - one} questions for 40 files more");
        Assert.Equal(one, deep);

        // Four directories of so many files each, and what a settled reading of them asks of the system.
        async Task<int> AskedAsync(string at, int files)
        {
            foreach (var (directory, file) in Enumerable.Range(0, 4).SelectMany(directory => Enumerable.Range(0, files).Select(file => (directory, file))))
            {
                temp.WriteFile(Path.Combine(at, $"d{directory}", $"f{file}.c"), "int x;");
            }

            var counted = new CountedReading(new PhysicalFileSystem(FilePermissionsFactory.Create()));
            var manifest = await new ManifestBuilder(counted, new HostPlatform()).BuildSettledAsync(temp.Combine(at), _ => false, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal((4 * files, 0), (manifest.Entries.Count, counted.WaysWalked));

            return counted.Asked;
        }
    }

    /// <summary>
    /// A directory another replaces with a link while the tree is read leads the reading nowhere: what is read is what the
    /// directory held as it was entered, and never what the link leads to. Red where a file is opened by its path.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatBecomesALink_WhileItIsRead_LeadsTheReadingNowhere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link is a right this account may not have on Windows.");

        using var temp = new TempDirectory();
        temp.WriteFile("tree/a/one.txt", "the tree's");
        temp.WriteFile("outside/one.txt", "another's");

        var files = new CountedReading(new PhysicalFileSystem(FilePermissionsFactory.Create()))
        {
            Opening = () =>
            {
                Directory.Move(temp.Combine("tree", "a"), temp.Combine("tree", "moved"));
                Directory.CreateSymbolicLink(temp.Combine("tree", "a"), temp.Combine("outside"));
            },
        };
        var manifest = await new ManifestBuilder(files, new HostPlatform()).BuildAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(FileContentHash.OfText("the tree's"), manifest.Entries["a/one.txt"].ContentHash);
    }

    /// <summary>
    /// Whoever works in the tree as it is read goes on working: the directory being read, and one already read, are renamed
    /// meanwhile, on Windows too, where a directory opened otherwise than to be shared could not be. And a tree however deep
    /// is read with the handles of three directories open at most, never one for each level.
    /// </summary>
    [Fact]
    public async Task ATreeRead_LetsItsDirectoriesBeRenamed_AndHoldsNoneForEachLevel()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("tree/a/one.txt", "one");
        var renamed = false;
        var files = new CountedReading(new PhysicalFileSystem(FilePermissionsFactory.Create()))
        {
            Opening = () =>
            {
                Directory.Move(temp.Combine("tree", "a"), temp.Combine("tree", "b"));
                renamed = true;
            },
        };

        var manifest = await new ManifestBuilder(files, new HostPlatform()).BuildAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(renamed);
        Assert.Equal(["a/one.txt"], manifest.Entries.Keys);

        temp.WriteFile(Path.Combine(["deep", .. Enumerable.Repeat("d", 20), "end.txt"]), "end");
        var deep = new CountedReading(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        _ = await new ManifestBuilder(deep, new HostPlatform()).BuildSettledAsync(temp.Combine("deep"), _ => false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.InRange(deep.MostHeld, 1, 3);
    }

    /// <summary>
    /// A reading made for work held inside the isolation reads nothing it is kept from: no file of a hidden place is in the
    /// manifest, by its name or its content, nor is the place told of - a directory that holds nothing else is hollow, as it
    /// is to that work - while a link of the tree that leads into one is a link, by its own name, followed by nobody. Red where the walk, which holds the machine's own directories, does not ask what is hidden.
    /// </summary>
    [Fact]
    public async Task AReadingInsideTheIsolation_HoldsNothingHidden()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("tree/src/a.c", "a");
        temp.WriteFile("tree/secrets/key.env", "key");
        temp.WriteFile("tree/kept/token.txt", "token");
        string[] links = OperatingSystem.IsWindows() ? [] : ["way"];

        foreach (var link in links)
        {
            File.CreateSymbolicLink(temp.Combine("tree", link), temp.Combine("tree", "secrets"));
        }

        var harness = new HarnessFactory();
        var builder = new ManifestBuilder(harness.FileSystem, harness.Platform);

        using var held = TestIsolation.Hiding(temp.Combine("tree", "secrets"), temp.Combine("tree", "kept", "token.txt"));

        foreach (var manifest in new[]
        {
            await builder.BuildAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken),
            await builder.BuildSettledAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken),
        })
        {
            Assert.Equal(["src/a.c"], manifest.Entries.Keys);
            Assert.Equal(links, manifest.Links);
            Assert.Equal(["kept"], manifest.Hollow);
            Assert.Empty(manifest.Withholding);
        }
    }

    /// <summary>
    /// A file that is another kind of thing by the time it is opened is a tree that moved, naming what it became - never a file
    /// that could not be read, which whoever reads it would look for a cause of.
    /// </summary>
    [Theory]
    [InlineData("directory")]
    [InlineData("link")]
    public async Task AFileThatBecameAnotherKind_IsATreeThatMoved(string kind)
    {
        Assert.SkipWhen(kind == "link" && OperatingSystem.IsWindows(), "A symbolic link is a right this account may not have on Windows.");

        using var temp = new TempDirectory();
        var file = temp.WriteFile("tree/a.txt", "a");
        var files = new CountedReading(new PhysicalFileSystem(FilePermissionsFactory.Create()))
        {
            Opening = () =>
            {
                File.Delete(file);
                _ = kind == "link" ? File.CreateSymbolicLink(file, temp.Combine("elsewhere")) : (FileSystemInfo)Directory.CreateDirectory(file);
            },
        };

        var moved = await Assert.ThrowsAsync<HarnessException>(
            () => new ManifestBuilder(files, new HostPlatform()).BuildSettledAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, false, $"'{temp.Combine("tree")}' changed while it was read: 'a.txt' became a {kind}. Let it settle, then run again."),
            (moved.ExitCode, moved.Unmeasured, moved.Message));
    }

    /// <summary>
    /// A file that could not be opened, and whose way cannot be walked any more as it is looked at again, is said with both: what
    /// the opening met first, then the place - and the reading ends refused, as every untold place ends what met it.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeOpened_WhoseWayIsUntoldSince_IsSaidWithThePlace()
    {
        using var temp = new TempDirectory();
        _ = temp.WriteFile("tree/a.txt", "a");
        var file = temp.Combine("tree", "a.txt");
        var untold = new UntoldPathException(file, temp.Combine("tree"), "is a directory this process may not look in");
        var files = new UntoldAt(new PhysicalFileSystem(FilePermissionsFactory.Create()), file, untold);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => new ManifestBuilder(files, new HostPlatform()).BuildSettledAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.Refused, untold), (refused.ExitCode, KnownCauses.PlaceAmong(refused)));
        Assert.StartsWith($"'a.txt' could not be read in '{temp.Combine("tree")}'", refused.Message, StringComparison.Ordinal);
        Assert.Contains(untold.Place, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>The real file system, but that no file is opened in a held directory, and what stands at <paramref name="file"/> is <paramref name="untold"/>.</summary>
    private sealed class UntoldAt(IFileSystem inner, string file, UntoldPathException untold) : HeldThrough(inner, new Unopened())
    {
        public override PathKind KindOf(string path) => path == file ? throw untold : base.KindOf(path);

        private sealed class Unopened : PassThroughNative
        {
            public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path) => throw new IOException("The device is not ready.");
        }
    }

    /// <summary>
    /// The first file whose bytes could not be read ends the reading, which names it: not one file more is opened once that
    /// is known, however many the tree holds, and every file opened is closed.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeRead_EndsTheReading_BeforeTheRestIsRead()
    {
        using var temp = new TempDirectory();

        for (var file = 0; file < 50; file++)
        {
            temp.WriteFile($"tree/f{file:D2}.txt", "a");
        }

        var native = new FirstUnreadable();
        var unread = await Assert.ThrowsAsync<HarnessException>(
            () => new ManifestBuilder(new HeldThrough(new PhysicalFileSystem(FilePermissionsFactory.Create()), native), new HostPlatform())
                .BuildSettledAsync(temp.Combine("tree"), _ => false, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((LegExit.InputsMoved, true), (unread.ExitCode, unread.Unmeasured));
        Assert.StartsWith($"'{native.Opened[0].Name}' could not be read in '{temp.Combine("tree")}'", unread.Message, StringComparison.Ordinal);

        // The one after it was on its way or was not, as the walk had come to it by then: never one begun once the failure was known.
        Assert.InRange(native.Opened.Count, 1, 2);
        Assert.All(native.Opened, opened => Assert.True(opened.Handle.IsClosed, opened.Name));
    }

    /// <summary>This system's own way, but that the first file opened gives none of its bytes, and the next is opened only once that one is closed.</summary>
    private sealed class FirstUnreadable : PassThroughNative
    {
        /// <summary>Each file opened, in order.</summary>
        public List<(string Name, SafeFileHandle Handle)> Opened { get; } = [];

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        {
            SafeFileHandle opened;

            if (Opened.Count == 0)
            {
                // Opened to write alone, so a read of it is refused.
                opened = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            }
            else
            {
                TestWaits.Until(() => Opened[0].Handle.IsClosed);
                opened = base.OpenFile(parent, name, path);
            }

            Opened.Add((name, opened));

            return opened;
        }
    }

    /// <summary>
    /// A file whose name is no UTF-8, which no manifest can name, is refused by what its name is - never as a tree that moved,
    /// which no run after it would find settled - and one in a directory withheld is passed over with it.
    /// </summary>
    [Fact]
    public async Task AFileWhoseNameIsNoUtf8_IsRefusedByThat_AndNoneWithheldIs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A file named in no UTF-8 is made on Linux alone.");

        using var temp = new TempDirectory();
        temp.WriteFile("tree/a.txt", "a");
        temp.WriteFile("tree/build/b.txt", "b");
        Named("tree/build/");
        var builder = new ManifestBuilder(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform());

        Assert.Equal(["a.txt"], (await builder.BuildSettledAsync(temp.Combine("tree"), path => path is "build", cancellationToken: TestContext.Current.CancellationToken)).Entries.Keys);

        Named("tree/");
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => builder.BuildSettledAsync(temp.Combine("tree"), path => path is "build", cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(refused.Unmeasured);
        Assert.Contains("is no UTF-8, which no copy can be given a file by", refused.Message, StringComparison.Ordinal);

        void Named(string directory)
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.True(TestLinks.FileByBytes([.. System.Text.Encoding.UTF8.GetBytes(temp.Path + "/" + directory), (byte)'x', 0xFF]));
            }
        }
    }

    /// <summary>Makes <paramref name="depth"/> directories named <c>d</c>, one in the next, below <paramref name="root"/>, and has <paramref name="bottom"/> act on the last, held.</summary>
    private static void Chain(string root, int depth, Action<HeldDirectory> bottom)
    {
        var level = HeldDirectory.Hold(root, root, make: false);

        for (var at = 0; at < depth; at++)
        {
            var below = level.Below("d", make: true);
            level.Dispose();
            level = below;
        }

        using (level)
        {
            bottom(level);
        }
    }

    /// <summary>The real file system, every question of a held directory counted, and every path walked for the links on it.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    private sealed class CountedReading(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private readonly Native _native = new();

        /// <summary>How many questions were asked of held directories and what they hold, the way to the first of each hold left out.</summary>
        public int Asked => _native.Asked;

        /// <summary>The most directories held open at once.</summary>
        public int MostHeld => _native.MostHeld;

        /// <summary>How many paths were walked for the links on them.</summary>
        public int WaysWalked { get; private set; }

        /// <summary>The directories listed, by their paths, each with how many times.</summary>
        public Dictionary<string, int> Listed => _native.Listed;

        /// <summary>What happens once, as the first file is about to be opened.</summary>
        public Action? Opening { init => _native.Opening = value; }

        public override string ResolveLinks(string path)
        {
            WaysWalked++;
            return base.ResolveLinks(path);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => HeldDirectory.Hold(_native, anchor, directory, make, asked);

        private sealed class Native : PassThroughNative
        {
            public int Asked { get; private set; }

            public Dictionary<string, int> Listed { get; } = new(StringComparer.Ordinal);

            public Action? Opening { get; set; }

            public int MostHeld { get; private set; }

            private readonly List<SafeFileHandle> _held = [];

            public override SafeFileHandle OpenAnchor(string path) => Held(base.OpenAnchor(path));

            private SafeFileHandle Held(SafeFileHandle handle)
            {
                _held.RemoveAll(held => held.IsClosed);
                _held.Add(handle);
                MostHeld = Math.Max(MostHeld, _held.Count);

                return handle;
            }

            public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path)
            {
                Asked++;
                var opened = base.OpenDirectory(parent, name, path);

                if (opened.Handle is { } handle)
                {
                    _ = Held(handle);
                }

                return opened;
            }

            public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
            {
                Asked++;
                return Held(base.OpenAbove(child, identity, path));
            }

            public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
            {
                Asked++;
                Listed[path] = Listed.GetValueOrDefault(path) + 1;
                return base.Entries(directory, path);
            }

            public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
            {
                Asked++;
                var opening = Opening;
                Opening = null;
                opening?.Invoke();
                return base.OpenFile(parent, name, path);
            }

            public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
            {
                Asked++;
                return base.StandingAt(parent, name, path);
            }

            public override HeldStanding StandingOf(SafeFileHandle handle, string path)
            {
                Asked++;
                return base.StandingOf(handle, path);
            }

            public override PathKind KindOf(SafeFileHandle parent, string name, string path)
            {
                Asked++;
                return base.KindOf(parent, name, path);
            }
        }
    }

    /// <summary>
    /// A copy's reading names each directory it goes into that holds nothing at all - no file, no directory - and no other:
    /// one holding only an empty directory is named by that directory, one holding a file the reading withholds holds
    /// something, and nothing in a directory it does not go into is named. What a removal cut off left is then found by the
    /// next sync, which removes it from the bottom up, each directory above it it leaves holding nothing with it.
    /// </summary>
    [Fact]
    public async Task ADirectoryHoldingNothing_IsHollow_AndNoOtherIs()
    {
        using var tree = new TempDirectory();
        Directory.CreateDirectory(tree.Combine("empty"));
        Directory.CreateDirectory(tree.Combine("nested", "a", "b"));
        Directory.CreateDirectory(tree.Combine("out", "empty"));
        tree.WriteFile(Path.Combine("full", "kept.c"), "k");
        tree.WriteFile(Path.Combine("unread", "w.bin"), "w");

        var manifest = await new ManifestBuilder(new HarnessFactory().FileSystem, new HostPlatform())
            .BuildAsync(tree.Path, path => path is "out" or "unread/w.bin", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["empty", "nested/a/b"], manifest.Hollow);
        Assert.Equal(["full/kept.c"], manifest.Entries.Keys);
    }

    /// <summary>
    /// A copy's reading names each directory it goes into that holds only what it withholds - a withheld file, or a withheld
    /// directory it does not go into - and that holds no directory it goes into: so how the copy spells every directory the
    /// walk went into is known, one holding only what <c>sync.neverTransfer</c> keeps included. None is named that holds a
    /// file or a link the reading names, that holds nothing at all (hollow), that holds a directory the reading goes into,
    /// or that the reading withholds. Red where the reading named only files, links and hollow directories: a directory
    /// holding only withheld files was unknown to a plan, which then never renamed it before a write below it.
    /// </summary>
    [Fact]
    public async Task ADirectoryHoldingOnlyWhatTheReadingWithholds_IsWithholding_AndNoOtherIs()
    {
        using var tree = new TempDirectory();
        tree.WriteFile(Path.Combine("Src", "cache.pyc"), "c");
        tree.WriteFile(Path.Combine("Lib", "Deep", "gen", "x.pyc"), "x");
        tree.WriteFile(Path.Combine("Pkg", "out", "o.bin"), "o");
        tree.WriteFile(Path.Combine("full", "kept.c"), "k");
        tree.WriteFile(Path.Combine("mixed", "kept.c"), "k");
        tree.WriteFile(Path.Combine("mixed", "w.pyc"), "w");
        tree.WriteFile(Path.Combine("out", "o.bin"), "o");
        Directory.CreateDirectory(tree.Combine("empty"));

        var manifest = await new ManifestBuilder(new HarnessFactory().FileSystem, new HostPlatform())
            .BuildAsync(tree.Path, path => path.EndsWith(".pyc", StringComparison.Ordinal) || path is "out" or "Pkg/out", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["Lib/Deep/gen", "Pkg", "Src"], manifest.Withholding);
        Assert.Equal(["empty"], manifest.Hollow);
        Assert.Equal(["full/kept.c", "mixed/kept.c"], manifest.Entries.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The search for an absent name reads every directory the sync reads once - and those of the harness's own directory
    /// once besides - as the manifest is read: it finds a name thousands of directories down, past a thousand
    /// directories beside it, and the one in the harness's own directory the manifest withholds. Held to a depth of sixty
    /// four and to a count of directories, it named neither, and said on every sync that it had stopped looking.
    /// </summary>
    [Fact]
    public async Task TheAbsentNameSearch_ReadsEveryDirectoryOnce()
        => Assert.Equal(
            new ChildRunAnswer(0, ".env,.secrets 1", string.Empty),
            await ChildRun.MethodAsync(typeof(SyncManifestTests), nameof(AnAbsentNameSearchOfAWideDeepTree), TestContext.Current.CancellationToken));

    /// <summary>
    /// The names the search finds in a tree <see cref="Deep"/> directories deep and a thousand wide, and the most
    /// times any directory of it was listed.
    /// </summary>
    internal static string AnAbsentNameSearchOfAWideDeepTree()
    {
        using var tree = new TempDirectory();

        for (var wide = 0; wide < 1_000; wide++)
        {
            Directory.CreateDirectory(tree.Combine(string.Create(CultureInfo.InvariantCulture, $"s{wide:D5}")));
        }

        Chain(tree.Path, Deep, bottom => bottom.Write(".env", stream => stream.WriteByte(1)));
        Directory.CreateDirectory(tree.Combine(".harness-config", "sshItems", "vps", ".secrets"));

        var files = new CountedReading(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var exclusions = new SyncExclusions(new SyncConfig { NeverTransfer = [".env", ".secrets"] }, worktreesRoot: ".worktrees");
        var search = exclusions.SearchRootedEntries(files, tree.Path);

        _ = TestThread.Run(() => new ManifestBuilder(files, new HostPlatform())
            .BuildAsync(tree.Path, exclusions.IsWithheldFromTransfer, search)
            .GetAwaiter()
            .GetResult(), Stack);

        return $"{string.Join(",", search.Report().MatchingNothing)} {files.Listed.Values.Max().ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// A reading of a directory by a list reads each file listed and no other the directory holds: one the predicate
    /// withholds is left out, and one that is a link - or is reached through one - is listed among the links, never read.
    /// Red where the listed reading reads a link's target under its name (ManifestBuilder.BuildListedAsync), or reads a
    /// file not listed, or one withheld.
    /// </summary>
    [Fact]
    public async Task AListedReading_ReadsEachFileListedAndNoOther_ALinkAmongThemNeverRead()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("a/kept.txt", "kept");
        temp.WriteFile("a/linked.txt", "linked");
        temp.WriteFile("a/left.txt", "left");
        temp.WriteFile("a/stray.txt", "stray");

        var files = new LeadsElsewhere(new PhysicalFileSystem(FilePermissionsFactory.Create()), temp.Combine("a", "linked.txt"));
        var manifest = await new ManifestBuilder(files, new HostPlatform()).BuildListedAsync(
            temp.Path,
            ["a/kept.txt", "a/linked.txt", "a/left.txt"],
            path => path == "a/left.txt",
            TestContext.Current.CancellationToken);

        Assert.Equal(["a/kept.txt"], manifest.Paths);
        Assert.Equal(["a/linked.txt"], manifest.Links);
    }

    /// <summary>
    /// A file listed that cannot be read as it is, or went before it was opened, ends the reading of a list as it ends a
    /// tree's, naming it: one there that the system would not open is a reading nobody can take, unmeasured; one gone is a
    /// directory that moved. Red where what the system raised leaves a listed reading as it came (ManifestBuilder.BuildListedAsync).
    /// </summary>
    [Theory]
    [InlineData(true, "'a/kept.txt' could not be read in '{0}': Access to the path is denied. Run again once it can be read.")]
    [InlineData(false, "'{0}' changed while it was read: 'a/kept.txt' went. Let it settle, then run again.")]
    public async Task AFileListedThatCannotBeRead_OrWent_IsSaidAsATreesIs(bool there, string said)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("a/first.txt", "first");
        temp.WriteFile("a/kept.txt", "kept");

        var files = new Unopened(
            new PhysicalFileSystem(FilePermissionsFactory.Create()),
            temp.Combine("a", "kept.txt"),
            there ? new UnauthorizedAccessException("Access to the path is denied.") : new FileNotFoundException("Could not find the file."));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new ManifestBuilder(files, new HostPlatform()).BuildListedAsync(
            temp.Path,
            ["a/first.txt", "a/kept.txt"],
            _ => false,
            TestContext.Current.CancellationToken));

        Assert.Equal((LegExit.InputsMoved, there, string.Format(CultureInfo.InvariantCulture, said, temp.Path)), (refused.ExitCode, refused.Unmeasured, refused.Message));
    }

    /// <summary>The real file system, save that the opening of <paramref name="file"/> ends as <paramref name="raised"/> says.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="file">The file not opened, whole.</param>
    /// <param name="raised">What its opening raises.</param>
    private sealed class Unopened(IFileSystem inner, string file, Exception raised) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), file, StringComparison.OrdinalIgnoreCase) ? throw raised : base.OpenRead(path);
    }

    /// <summary>The real file system, save that <paramref name="linked"/> leads elsewhere, as a link there would.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="linked">The file that leads elsewhere, whole.</param>
    private sealed class LeadsElsewhere(IFileSystem inner, string linked) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => string.Equals(Path.GetFullPath(path), linked, StringComparison.Ordinal) ? linked + ".elsewhere" : base.ResolveLinks(path);
    }
}
