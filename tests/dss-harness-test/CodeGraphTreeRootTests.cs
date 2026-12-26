using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>What an absolute path of the machine is, and which file of a tree one names, as the tree's root says (<see cref="CodeGraphTreeRoot"/>).</summary>
public sealed class CodeGraphTreeRootTests
{
    /// <summary>
    /// A file is the tree's by whichever path a tool names it: as the root is given, as its links lead, and as the system names what it opens there, a letter put over a folder undone. One of neither is none
    /// of the tree's; a system that names nothing leaves the others, and it is asked of none where the root as given begins the path.
    /// </summary>
    [Fact]
    public void AFile_IsTheTrees_ByEachPathThatLeadsToItsRoot()
    {
        var files = Substitute.For<IFileSystem>();
        var root = Path.GetFullPath(OperatingSystem.IsWindows() ? "X:\\shop" : "/x/shop");
        var (linked, named) = OperatingSystem.IsWindows() ? ("D:\\linked\\shop", "D:\\code\\a shop") : ("/linked/shop", "/code/a shop");
        files.ResolveLinks(root).Returns(linked);
        files.FinalPathAt(root).Returns(named);
        var tree = CodeGraphTreeRoot.Of(files, root);

        Assert.Equal("src/cart.ts", tree.PathOf(Path.Combine(root, "src", "cart.ts")));
        files.DidNotReceive().FinalPathAt(Arg.Any<string>());
        Assert.Equal("src/cart.ts", tree.PathOf(Path.Combine(linked, "src", "cart.ts")));
        Assert.Equal("src/cart.ts", tree.PathOf(Path.Combine(named, "src", "cart.ts")));
        Assert.Equal(string.Empty, tree.FolderOf(named));
        Assert.Null(tree.PathOf(Path.Combine(Path.GetDirectoryName(named)!, "another", "cart.ts")));
        files.Received(1).FinalPathAt(Arg.Any<string>());

        files.FinalPathAt(root).Returns(_ => throw new IOException("The volume has no name."));
        var unnamed = CodeGraphTreeRoot.Of(files, root);
        Assert.Equal("src/cart.ts", unnamed.PathOf(Path.Combine(linked, "src", "cart.ts")));
        Assert.Null(unnamed.PathOf(Path.Combine(named, "src", "cart.ts")));
    }

    /// <summary>
    /// What a tool wrote of the tree by another path that leads to its root is written by the path it was given by, in a path alone and in a command line, each place of it; a folder beside it whose name
    /// goes on, and what names no such place, are as they were.
    /// </summary>
    [Fact]
    public void WhatAToolWroteByAnotherPathOfTheRoot_IsWrittenAsTheRootIsGiven()
    {
        var files = Substitute.For<IFileSystem>();
        var root = Path.GetFullPath(OperatingSystem.IsWindows() ? "X:\\shop" : "/x/shop");
        var (linked, named) = OperatingSystem.IsWindows() ? ("D:\\linked\\shop", "D:\\code\\a shop") : ("/linked/shop", "/code/a shop");
        files.ResolveLinks(root).Returns(linked);
        files.FinalPathAt(root).Returns(named);
        var tree = CodeGraphTreeRoot.Of(files, root);
        var cart = Path.Combine("src", "cart.cs");

        Assert.Equal(root, tree.AsGiven(linked));
        Assert.Equal(Path.Combine(root, cart), tree.AsGiven(Path.Combine(linked, cart)));
        Assert.Equal($"/additionalfile:\"{Path.Combine(root, cart)}\"", tree.AsGiven($"/additionalfile:\"{Path.Combine(named, cart)}\""));
        Assert.Equal($"/pathmap:{root}=/_/,{root}=/b/", tree.AsGiven($"/pathmap:{linked}=/_/,{linked}=/b/"));

        foreach (var text in new[] { Path.Combine(root, cart), Path.Combine(linked + "s", cart), cart, "/nologo", string.Empty })
        {
            Assert.Equal(text, tree.AsGiven(text));
        }

        // A root given by a link that stands in the tree it leads to: what is written by it already stays so.
        var inner = Path.Combine(linked, "now");
        files.ResolveLinks(inner).Returns(linked);
        files.FinalPathAt(inner).Returns(linked);
        var within = CodeGraphTreeRoot.Of(files, inner);
        Assert.Equal($"{Path.Combine(inner, cart)};{Path.Combine(inner, cart)}", within.AsGiven($"{Path.Combine(inner, cart)};{Path.Combine(linked, cart)}"));
    }

    /// <summary>A root that is a disk's own, given by one or led to by one, is written with one separator after it.</summary>
    [Fact]
    public void WhatAToolWroteOfARootOfADisk_IsWrittenWithOneSeparator()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has disks by a letter.");
        var files = Substitute.For<IFileSystem>();

        foreach (var (given, named) in new[] { ("X:\\", "D:\\code"), ("C:\\linked", "D:\\") })
        {
            files.ResolveLinks(given).Returns(named);
            files.FinalPathAt(given).Returns(named);
            var tree = CodeGraphTreeRoot.Of(files, given);
            Assert.Equal(Path.Combine(given, "a.cs"), tree.AsGiven(Path.Combine(named, "a.cs")));
            Assert.Equal(Path.Combine(given, "a.cs"), tree.AsGiven(Path.Combine(given, "a.cs")));
            Assert.Equal(Path.TrimEndingDirectorySeparator(given), Path.TrimEndingDirectorySeparator(tree.AsGiven(named)));
        }
    }

    /// <summary>
    /// An absolute path of the machine is one a separator begins, or a disk's letter, a colon and a separator - either
    /// separator - and no other: a disk's path with no separator after its colon is relative to that disk's own directory.
    /// </summary>
    [Fact]
    public void AnAbsolutePathOfTheMachine_IsOneASeparatorOrADisksLetterColonAndSeparatorBegins()
    {
        (string Written, bool Absolute)[] expected =
        [
            ("/etc/x", true),
            ("\\etc\\x", true),
            ("C:/x", true),
            ("c:\\x", true),
            ("C:x", false),
            ("C:", false),
            ("1:/x", false),
            ("./x", false),
            ("x/y", false),
            (string.Empty, false),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, CodeGraphTreeRoot.IsAbsolute(row.Written))));
    }

    /// <summary>
    /// A network path - an address with no scheme to a browser - is one two separators begin, either one first and either
    /// second, and no other: one, two further on, or a disk's letter and a colon before two, begin none, nor does a separator
    /// alone or nothing. Read by its text alone.
    /// </summary>
    [Fact]
    public void ANetworkPath_IsOneTwoSeparatorsBegin()
    {
        (string Written, bool Network)[] expected =
        [
            ("//machine.invalid/share/f.js", true),
            ("\\\\machine.invalid\\share\\f.js", true),
            ("/\\machine.invalid/share/f.js", true),
            ("\\/machine.invalid/share/f.js", true),
            ("//", true),
            ("/machine.invalid//share/f.js", false),
            ("\\machine.invalid\\share", false),
            ("C://machine.invalid/share", false),
            ("x//machine.invalid", false),
            ("/", false),
            ("\\", false),
            (string.Empty, false),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, CodeGraphTreeRoot.IsNetwork(row.Written))));
    }

    /// <summary>
    /// A network path stands on no disk, so it names nothing of a tree on one, though the names after its separators are those
    /// of the tree's root, where one separator before them names the tree's file from that disk's root; of a tree a separator
    /// begins, two are read as one is. Each is told by the path's text: no file system is asked.
    /// </summary>
    [Fact]
    public void ANetworkPath_NamesNothingOfATreeOnADisk()
    {
        var disk = new CodeGraphTreeRoot("D:\\machine.invalid\\share", () => StringComparer.OrdinalIgnoreCase);
        var posix = new CodeGraphTreeRoot("/machine.invalid/share", () => StringComparer.Ordinal);

        (string Written, string? File, string? Folder)[] expected =
        [
            ("//machine.invalid/share/a/b.json", null, null),
            ("\\\\machine.invalid\\share\\a\\b.json", null, null),
            ("/\\machine.invalid/share/a/b.json", null, null),
            ("\\/machine.invalid/share/a/b.json", null, null),
            ("//machine.invalid/share", null, null),
            ("\\\\machine.invalid\\share", null, null),
            ("/machine.invalid/share/a/b.json", "a/b.json", "a/b.json"),
            ("\\machine.invalid\\share\\a\\b.json", "a/b.json", "a/b.json"),
            ("/machine.invalid/share", null, string.Empty),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, disk.PathOf(row.Written), disk.FolderOf(row.Written))));
        Assert.Equal(
            ["a/b.json", "a/b.json", "a/b.json"],
            new[] { "//machine.invalid/share/a/b.json", "\\\\machine.invalid\\share\\a\\b.json", "/machine.invalid/share/a/b.json" }.Select(posix.PathOf));
    }

    /// <summary>
    /// A path begins at a root of the machine rather than at a directory of the tree where it is absolute, or a disk's letter
    /// and a colon begin it with no separator after them - a path from that disk's own current directory, which no tree says;
    /// any other is read from a directory of the tree, one a digit and a colon begin among them. Only one its letter and its
    /// colon begin is on a disk by name.
    /// </summary>
    [Fact]
    public void APathBegunAtARootOfTheMachine_IsAnAbsoluteOne_OrOneADisksLetterAndAColonBegin()
    {
        (string Written, bool Rooted, bool OnDisk)[] expected =
        [
            ("/etc/x", true, false),
            ("\\x", true, false),
            ("//machine.invalid/share/x", true, false),
            ("C:/x", true, true),
            ("C:x", true, true),
            ("c:", true, true),
            ("1:x", false, false),
            (":x", false, false),
            ("./x", false, false),
            ("x/y", false, false),
            ("C", false, false),
            (string.Empty, false, false),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, CodeGraphTreeRoot.IsRooted(row.Written), CodeGraphTreeRoot.IsOnDisk(row.Written))));
    }

    /// <summary>
    /// A tree stands somewhere: a root that is no absolute path is refused as it is made, naming it, so no link or read of a
    /// view holds a root that names nothing.
    /// </summary>
    [Fact]
    public void ARootThatIsNoAbsolutePath_IsRefused()
    {
        var refused = Assert.Throws<ArgumentException>(() => new CodeGraphTreeRoot("work/tree", () => StringComparer.Ordinal));

        Assert.Equal(("directory", "a tree's root is an absolute path, and 'work/tree' is none (Parameter 'directory')"), (refused.ParamName, refused.Message));
    }

    /// <summary>
    /// Two roots stand for one tree where their directories, made whole, are written alike - a separator at the end, a
    /// <c>.</c> or a <c>..</c> of either changes nothing - and for two where a name differs, its case among them.
    /// </summary>
    [Fact]
    public void TwoRoots_AreOne_WhereTheirDirectoriesMadeWholeAreWrittenAlike()
    {
        static CodeGraphTreeRoot Root(string directory) => new(directory, () => StringComparer.Ordinal);

        Assert.Equal(
            [true, true, true, false, false, false],
            new[] { ("/one", "/one/"), ("/one", "/x/../one/."), ("C:\\one", "C:/one"), ("/one", "/two"), ("/one", "/One"), ("/one", "C:/one") }
                .Select(pair => CodeGraphTreeRoot.Same(Root(pair.Item1), Root(pair.Item2))));
    }

    /// <summary>
    /// An absolute path names the tree's file at the path from the tree's root, made whole as a tool makes it - each <c>.</c>
    /// passed over, each <c>..</c> taking off the name before it and none above the machine's root, either separator read -
    /// where the tree's root begins it, compared as paths compare where the tree stands - on a tree on a disk, one a single
    /// separator begins from that disk's root, as Node's <c>path.win32.resolve</c> and Python's <c>ntpath.abspath</c> read
    /// it there; none where it is the root itself, above it, beside it, or relative.
    /// </summary>
    [Fact]
    public void AnAbsolutePath_NamesTheTreesFileThere_WhereTheTreesRootBeginsIt()
    {
        var posix = new CodeGraphTreeRoot("/work/tree", () => StringComparer.Ordinal);
        var disk = new CodeGraphTreeRoot("C:\\work\\tree\\", () => StringComparer.OrdinalIgnoreCase);

        (string Root, string Written, string? Path)[] expected =
        [
            ("posix", "/work/tree/a/b.json", "a/b.json"),
            ("posix", "/work/tree", null),
            ("posix", "/work/tree/", null),
            ("posix", "/work", null),
            ("posix", "/work/trees/a", null),
            ("posix", "/work/Tree/a", null),
            ("posix", "/../work/tree/a", "a"),
            ("posix", "/work/other/../tree/./a", "a"),
            ("posix", "\\work\\tree\\a", "a"),
            ("posix", "work/tree/a", null),
            ("posix", "C:/work/tree/a", null),
            ("disk", "c:/WORK/tree/a/B.json", "a/B.json"),
            ("disk", "/work/tree/a", "a"),
            ("disk", "\\work\\tree\\a\\b.json", "a/b.json"),
            ("disk", "/WORK/Tree/a", "a"),
            ("disk", "/../work/tree/./a", "a"),
            ("disk", "/work/other/a", null),
            ("disk", "/work/tree", null),
        ];

        CodeGraphTreeRoot Of(string root) => root == "posix" ? posix : disk;

        Assert.Equal(expected, expected.Select(row => (row.Root, row.Written, Of(row.Root).PathOf(row.Written))));
    }

    /// <summary>
    /// An absolute path names the tree's folder there as it names a file - the root itself the tree's root folder, empty,
    /// on a tree on a disk one a single separator begins from that disk's root - and none where the root does not begin it
    /// or it is no absolute path.
    /// </summary>
    [Fact]
    public void AnAbsolutePath_NamesTheTreesFolderThere_TheRootItselfEmpty()
    {
        var root = new CodeGraphTreeRoot("/work/tree", () => StringComparer.Ordinal);
        var disk = new CodeGraphTreeRoot("D:/work/tree", () => StringComparer.OrdinalIgnoreCase);

        (string Written, string? Folder)[] expected =
        [
            ("/work/tree/tests", "tests"),
            ("/work/tree/a/../tests/", "tests"),
            ("/work/tree", string.Empty),
            ("/work/tree/", string.Empty),
            ("/work", null),
            ("/work/trees", null),
            ("tests", null),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, root.FolderOf(row.Written))));
        Assert.Equal(["tests", string.Empty, null, "tests"], new[] { "/work/tree/tests", "\\work\\tree", "/work", "d:/work/tree/tests" }.Select(disk.FolderOf));
    }

    /// <summary>
    /// How paths compare where the tree stands is asked once, and only where a path is read: a root no path was read from
    /// never asks the file system.
    /// </summary>
    [Fact]
    public void HowPathsCompareWhereTheTreeStands_IsAskedOnce_OnlyWhereAPathIsRead()
    {
        var asked = 0;
        var root = new CodeGraphTreeRoot("/work/tree", () =>
        {
            asked++;
            return StringComparer.Ordinal;
        });

        Assert.Equal(0, asked);

        Assert.Equal(("a", "b"), (root.PathOf("/work/tree/a"), root.PathOf("/work/tree/b")));
        Assert.Equal(1, asked);
    }
}
