using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// A tree's manifest is read by one walk on a stack of its own, each directory once, however deep the tree is and however
/// many directories it holds - and the search for rooted sync.neverTransfer entries that match nothing is made as the
/// manifest is read, never by a walk of its own with a depth or a count it stops at; a directory read by a list, the
/// files listed alone.
/// </summary>
public sealed class SyncManifestTests
{
    /// <summary>How deep the trees these read go: past what a walk by a call for each directory holds on a small stack.</summary>
    private const int Deep = 5_000;

    /// <summary>
    /// A tree five thousand directories deep is in its manifest, the file at its bottom among it, read on a thread of a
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
        var tree = new VirtualTree();
        tree.File(tree.Chain("d", Deep), "deep.c", "int deep;");

        var manifest = SmallStack.Run(() => new ManifestBuilder(tree.FileSystem, new HostPlatform())
            .BuildSettledAsync(tree.Root, _ => false)
            .GetAwaiter()
            .GetResult());

        return string.Create(CultureInfo.InvariantCulture, $"{manifest.Entries.Count} {manifest.Entries.Keys.Single().Split('/').Length}");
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
    /// once besides - as the manifest is read: it finds a name five thousand directories down, past twenty-five thousand
    /// directories beside it, and the one in the harness's own directory the manifest withholds. Held to a depth of sixty
    /// four and to twenty thousand directories, it named neither, and said on every sync that it had stopped looking.
    /// </summary>
    [Fact]
    public async Task TheAbsentNameSearch_ReadsEveryDirectoryOnce()
        => Assert.Equal(
            new ChildRunAnswer(0, ".env,.secrets 1", string.Empty),
            await ChildRun.MethodAsync(typeof(SyncManifestTests), nameof(AnAbsentNameSearchOfAWideDeepTree), TestContext.Current.CancellationToken));

    /// <summary>
    /// The names the search finds in a tree <see cref="Deep"/> directories deep and twenty-five thousand wide, and the most
    /// times any directory of it was listed.
    /// </summary>
    internal static string AnAbsentNameSearchOfAWideDeepTree()
    {
        var tree = new VirtualTree();

        for (var wide = 0; wide < 25_000; wide++)
        {
            tree.Directory(tree.Root, string.Create(CultureInfo.InvariantCulture, $"s{wide:D5}"));
        }

        tree.File(tree.Chain("d", Deep), ".env", "KEY=value\n");
        tree.Directory(tree.Directory(tree.Directory(tree.Directory(tree.Root, ".harness-config"), "sshItems"), "vps"), ".secrets");

        var exclusions = new SyncExclusions(new SyncConfig { NeverTransfer = [".env", ".secrets"] }, worktreesRoot: ".worktrees");
        var search = exclusions.SearchRootedEntries(tree.FileSystem, tree.Root);

        _ = SmallStack.Run(() => new ManifestBuilder(tree.FileSystem, new HostPlatform())
            .BuildAsync(tree.Root, exclusions.IsWithheldFromTransfer, search)
            .GetAwaiter()
            .GetResult());

        var listed = tree.Listed.Values.Max();

        return $"{string.Join(",", search.Report().MatchingNothing)} {listed.ToString(CultureInfo.InvariantCulture)}";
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

    /// <summary>
    /// A tree held in memory, answered through a file system it stands behind: as deep and as wide as a test makes it,
    /// with no path the disk refuses, and every listing of a directory counted.
    /// </summary>
    private sealed class VirtualTree
    {
        private readonly Dictionary<string, List<string>> _directories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> _contents = new(StringComparer.Ordinal);

        /// <summary>A tree holding nothing but its root, which no disk holds.</summary>
        public VirtualTree()
        {
            Root = Path.GetFullPath(Path.Combine(TestHost.TemporaryRoot, "virtual-" + Guid.NewGuid().ToString("N")));
            (_directories[Root], _files[Root]) = ([], []);

            var written = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Utc);

            FileSystem.DirectoryExists(Arg.Any<string>()).Returns(call => _directories.ContainsKey(call.Arg<string>()));
            FileSystem.FileExists(Arg.Any<string>()).Returns(call => _contents.ContainsKey(call.Arg<string>()));
            FileSystem.KindOf(Arg.Any<string>()).Returns(call => _directories.ContainsKey(call.Arg<string>()) ? PathKind.Directory
                : _contents.ContainsKey(call.Arg<string>()) ? PathKind.File
                : PathKind.None);
            FileSystem.ResolveLinks(Arg.Any<string>()).Returns(call => Path.GetFullPath(call.Arg<string>()));
            FileSystem.EnumerateFiles(Arg.Any<string>(), false).Returns(call => _files[call.Arg<string>()]);
            FileSystem.EnumerateDirectories(Arg.Any<string>()).Returns(call =>
            {
                var directory = call.Arg<string>();
                Listed[directory] = Listed.GetValueOrDefault(directory) + 1;
                return _directories[directory];
            });
            FileSystem.OpenRead(Arg.Any<string>()).Returns(call => new MemoryStream(_contents[call.Arg<string>()], writable: false));
            FileSystem.StandingOf(Arg.Any<string>()).Returns(call => new FileStanding(_contents[call.Arg<string>()].Length, written, written));
        }

        /// <summary>The tree's root.</summary>
        public string Root { get; }

        /// <summary>The file system the tree stands behind.</summary>
        public IFileSystem FileSystem { get; } = Substitute.For<IFileSystem>();

        /// <summary>How many times each directory was listed.</summary>
        public Dictionary<string, int> Listed { get; } = new(StringComparer.Ordinal);

        /// <summary>A directory <paramref name="name"/> in <paramref name="parent"/>, made.</summary>
        public string Directory(string parent, string name)
        {
            var path = Path.Combine(parent, name);

            (_directories[path], _files[path]) = ([], []);
            _directories[parent].Add(path);

            return path;
        }

        /// <summary>A chain of <paramref name="depth"/> directories named <paramref name="name"/>, one in the next, from the root; its deepest.</summary>
        public string Chain(string name, int depth)
        {
            var at = Root;

            for (var level = 0; level < depth; level++)
            {
                at = Directory(at, name);
            }

            return at;
        }

        /// <summary>A file <paramref name="name"/> in <paramref name="directory"/>, holding <paramref name="contents"/>.</summary>
        public void File(string directory, string name, string contents)
        {
            var path = Path.Combine(directory, name);

            _contents[path] = System.Text.Encoding.UTF8.GetBytes(contents);
            _files[directory].Add(path);
        }
    }
}
