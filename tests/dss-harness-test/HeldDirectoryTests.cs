using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// A directory held by its handle is listed and emptied by the system's own calls, on every system - the listing that every
/// walk of a tree stands on, so that a call the runtime does not export is found by one short test rather than by every
/// test's clean-up. Nothing of <c>UnixHeld</c> and <c>UnixFiles</c> had run before the first WSL run found such a call in the
/// listing (release/10.0 exports <c>SystemNative_ReadDir</c>, not <c>ReadDirR</c>).
/// </summary>
public sealed class HeldDirectoryTests
{
    private const string Why = "Only Linux and macOS list through the runtime's System.Native; on Windows the listing is Win32's own, and AHeldDirectory_IsListedAndEmptied_ByTheSystemsOwnCalls runs there.";

    /// <summary>
    /// A directory made below a held anchor, with a file, a directory holding a file, a link and - where a pipe can be made
    /// in a directory - a pipe, is listed whole, each entry once with its kind as itself (the link as a link, never what it
    /// leads to; a pipe as no directory and no link), and then removed through the handle by a walk of that listing: gone
    /// from its anchor afterwards, with everything in it.
    /// </summary>
    [Fact]
    public void AHeldDirectory_IsListedAndEmptied_ByTheSystemsOwnCalls()
    {
        using var temp = new TempDirectory();
        using var anchor = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        var tree = anchor.Below("tree", make: true);
        tree.Write("a.txt", stream => stream.WriteByte(1));
        using (var below = tree.Below("d", make: true))
        {
            below.Write("b.txt", stream => stream.WriteByte(2));
        }

        TestLinks.DirectoryLink(Path.Combine(temp.Path, "tree", "l"), Path.Combine(temp.Path, "tree", "d"));

        if (!OperatingSystem.IsWindows())
        {
            TestLinks.Fifo(Path.Combine(temp.Path, "tree", "p"));
        }

        var listed = tree.Entries();

        Assert.Equal(
            OperatingSystem.IsWindows() ? Files : FilesWithPipe,
            listed.Select(entry => (entry.Name, entry.Kind)).OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray());
        Assert.Equal(PathKind.File, tree.KindOf("a.txt"));
        Assert.Equal(PathKind.Directory, tree.KindOf("d"));
        Assert.Equal(PathKind.Link, tree.KindOf("l"));
        tree.Dispose();

        anchor.DeleteDirectory("tree", TestContext.Current.CancellationToken);

        Assert.Equal(PathKind.None, anchor.KindOf("tree"));
        Assert.False(Directory.Exists(temp.Combine("tree")));
        Assert.DoesNotContain(anchor.Entries(), entry => entry.Name == "tree");
    }

    /// <summary>
    /// On Linux a name may be any bytes, and a tree can hold one that is no UTF-8. Such a tree is emptied, and then removed
    /// from the directory it is in, whole: each entry by the bytes the system gave its name - a file so named, and a
    /// directory so named holding a file so named and one whose name is UTF-8. What such a name reads as, each byte that is
    /// no UTF-8 a U+FFFD, is no name the system takes, and is asked of nothing: not opened by, not looked up by, not removed
    /// by. So what isolated work names so is deleted as anything else is, never left standing behind a failure. macOS keeps
    /// no such name; on Windows every name is told (<see cref="OnWindows_EveryNameIsTold_SoNothingIsAskedByBytes"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinux_ATreeHoldingANameThatIsNoUtf8_IsEmptiedAndRemoved_ByItsBytes_NeverByTheNameItReadsAs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows see OnWindows_EveryNameIsTold_SoNothingIsAskedByBytes.");

        using var temp = new TempDirectory();
        var tree = Encoding.UTF8.GetBytes(temp.Combine("tree"));

        // The names' bytes as the system keeps them: 0xE9, 0xFE and 0xFF are no UTF-8. Not string literals, whose \xE9 is
        // the character it names, which UTF-8 spells in two bytes.
        var odd = Under(tree, [0x63, 0x61, 0x66, 0xE9, 0x2E, 0x74, 0x78, 0x74]);
        var named = Under(tree, [0x63, 0x61, 0x66, 0xFE, 0x2E, 0x64]);
        var inner = Under(named, [0x63, 0x61, 0x66, 0xFF, 0x2E, 0x74, 0x78, 0x74]);
        var inside = Under(named, "inside.txt"u8.ToArray());
        var asked = new Asking();

        try
        {
            Assert.SkipUnless(Scene(), "This file system keeps no name that is no UTF-8, as macOS's keeps none.");

            // Emptied: the directory so named is entered by its bytes and emptied with the rest, and nothing is left in the tree.
            using (var anchor = HeldDirectory.Hold(asked, temp.Path, temp.Path, make: false))
            using (var held = anchor.Below("tree", make: false))
            {
                held.Empty();

                Assert.Empty(held.Entries());
            }

            Assert.Equal(["open tree", "remove file inside.txt", "remove file told.txt"], Said(asked.ByName));
            Assert.Equal(["open caf\\xFE.d", "remove directory caf\\xFE.d", "remove file caf\\xE9.txt", "remove file caf\\xFF.txt"], Said(asked.ByBytes));

            // Removed whole from the directory it is in, by what each entry is as listed; the last question is whether it is gone.
            Assert.True(Scene());
            asked.ByName.Clear();
            asked.ByBytes.Clear();

            using (var anchor = HeldDirectory.Hold(asked, temp.Path, temp.Path, make: false))
            {
                anchor.DeleteDirectory("tree", TestContext.Current.CancellationToken);

                Assert.Equal(PathKind.None, anchor.KindOf("tree"));
            }

            Assert.Equal(["kind tree", "kind tree", "open tree", "remove directory tree", "remove file inside.txt", "remove file told.txt"], Said(asked.ByName));
            Assert.Equal(["open caf\\xFE.d", "remove directory caf\\xFE.d", "remove file caf\\xE9.txt", "remove file caf\\xFF.txt"], Said(asked.ByBytes));
        }
        finally
        {
            // By their bytes, whatever the test left: the runtime's own removal of the temporary directory cannot name them.
            foreach (var left in new[] { odd, inner, inside }.Where(TestLinks.ThereByBytes))
            {
                TestLinks.RemoveByBytes(left);
            }

            if (TestLinks.ThereByBytes(named))
            {
                TestLinks.RemoveDirectoryByBytes(named);
            }
        }

        static byte[] Under(byte[] directory, byte[] name) => [.. directory, (byte)'/', .. name];

        static List<string> Said(List<(string Asked, string Name)> asked) => [.. asked.Select(one => $"{one.Asked} {one.Name}").Order(StringComparer.Ordinal)];

        bool Scene()
        {
            Directory.CreateDirectory(temp.Combine("tree"));
            File.WriteAllText(temp.Combine("tree", "told.txt"), "told");

            return TestLinks.FileByBytes(odd, "odd"u8.ToArray()) && TestLinks.DirectoryByBytes(named)
                && TestLinks.FileByBytes(inner, "x"u8.ToArray()) && TestLinks.FileByBytes(inside, "in"u8.ToArray());
        }
    }

    /// <summary>
    /// On Windows every name is told: a listing names each entry in UTF-16, which is always whole, so no entry is named by
    /// its bytes and nothing is asked of them - the three acts that could take a name so are refused, saying why, before
    /// anything reaches the system. Linux and macOS keep a name that is no UTF-8; see
    /// <see cref="OnLinux_ATreeHoldingANameThatIsNoUtf8_IsEmptiedAndRemoved_ByItsBytes_NeverByTheNameItReadsAs"/>.
    /// </summary>
    [Fact]
    public void OnWindows_EveryNameIsTold_SoNothingIsAskedByBytes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names every entry in UTF-16; on Linux and macOS see OnLinux_ATreeHoldingANameThatIsNoUtf8_IsEmptiedAndRemoved_ByItsBytes_NeverByTheNameItReadsAs.");

        using var temp = new TempDirectory();
        var folder = temp.Combine("caf\u00e9");

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "\u00e9.txt"), "\u00e9");

        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        using var below = held.Below("caf\u00e9", make: false);
        using var nothing = new SafeFileHandle();

        Assert.Equal([("\u00e9.txt", PathKind.File)], below.Entries().Select(entry => (entry.Name, entry.Kind)).ToArray());
        Assert.Equal([("\u00e9.txt", true, "\u00e9.txt")], below.Entries().Select(entry => (entry.Name, entry.Told, entry.Said)).ToArray());

        const string refused = "A name that is no UTF-8 is kept by Linux and macOS alone; this system's listings give none, so nothing here is asked by bytes.";

        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => HeldDirectory.SystemNative.Remove(nothing, [0x63, 0x61, 0x66, 0xE9], directory: false, temp.Combine("caf\uFFFD.txt"))).Message);
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => HeldDirectory.SystemNative.OpenDirectory(nothing, [0x63, 0x61, 0x66, 0xE9], temp.Combine("caf\uFFFD.txt"))).Message);
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => HeldDirectory.SystemNative.StandingAt(nothing, [0x63, 0x61, 0x66, 0xE9], temp.Combine("caf\uFFFD.txt"))).Message);
    }

    /// <summary>
    /// On Windows an entry is hard-linked by its handle, opened relative to its directory as itself, into a directory named by
    /// its own handle: the link is the very file, told by the same identity - its volume's serial and its file id - and what
    /// is written through either is the other's; a directory is never linked, refused as an I/O failure that says so, and an
    /// entry that is not there is not found. The identity of an entry is read by it opened relative to its directory, and
    /// none is told where nothing is there.
    /// </summary>
    [Fact]
    public void OnWindows_AnEntryIsHardLinkedByItsHandle_TheVeryFile_ADirectoryNever()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux and macOS link by linkat; the mirror's tests hold it there.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("into"));
        Directory.CreateDirectory(temp.Combine("d"));
        File.WriteAllText(temp.Combine("a.txt"), "first");

        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        using var into = held.Below("into", make: false);

        held.Link("a.txt", into, "b.txt");
        File.AppendAllText(temp.Combine("a.txt"), " and more");

        Assert.NotNull(held.IdentityOf("a.txt"));
        Assert.Equal(held.IdentityOf("a.txt"), into.IdentityOf("b.txt"));
        Assert.NotEqual(held.IdentityOf("a.txt"), held.IdentityOf("d"));
        Assert.Equal("first and more", File.ReadAllText(temp.Combine("into", "b.txt")));
        Assert.Null(held.IdentityOf("absent"));
        Assert.Equal(
            $"'{temp.Combine("d")}' is a directory, which is never hard-linked",
            Assert.Throws<IOException>(() => held.Link("d", into, "e")).Message);
        Assert.Throws<FileNotFoundException>(() => held.Link("absent", into, "f"));
        Assert.Equal(["b.txt"], Directory.GetFileSystemEntries(temp.Combine("into")).Select(Path.GetFileName).ToArray());
    }

    private static readonly (string Name, PathKind Kind)[] Files = [("a.txt", PathKind.File), ("d", PathKind.Directory), ("l", PathKind.Link)];

    private static readonly (string Name, PathKind Kind)[] FilesWithPipe = [.. Files, ("p", PathKind.File)];

    /// <summary>
    /// On Linux and macOS the listing is the runtime's own - <c>SystemNative_OpenDir</c>, <c>SystemNative_ReadDir</c> and
    /// <c>SystemNative_CloseDir</c>, three exports of <c>libSystem.Native</c> - and gives each entry's name as the bytes the
    /// system spelt it, with the type the listing gives (<c>d_type</c>: 8 a file, 4 a directory, 10 a link, 1 a pipe),
    /// <c>.</c> and <c>..</c> left out; a directory that is not there is refused, never listed as empty. It is by a
    /// descriptor's link under <c>/proc</c> that the held listing reads on Linux, a path as short however deep the directory
    /// is, and a path that no command of the work can swap.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinuxAndMacOs_ADirectory_IsListedByTheRuntimesOwnExports()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("d"));
        File.WriteAllText(temp.Combine("a.txt"), "a");
        File.WriteAllText(temp.Combine("\u00e9.txt"), "\u00e9");
        File.CreateSymbolicLink(temp.Combine("l"), "d");
        TestLinks.Fifo(temp.Combine("p"));

        Assert.Equal(
            new (string Name, int Type)[] { ("a.txt", 8), ("d", 4), ("l", 10), ("p", 1), ("\u00e9.txt", 8) },
            UnixFiles.Listed(temp.Path).Select(entry => (Name: Encoding.UTF8.GetString(entry.Name), entry.Type)).OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray());

        Assert.ThrowsAny<IOException>(() => UnixFiles.Listed(temp.Combine("none")));
    }

    /// <summary>
    /// A pipe is refused before anything opens it, by a told name and by one of bytes that are no UTF-8 alike: an open of
    /// one acts on it even where it waits on nothing - the writer it waits for let through - so a witness of each counts no
    /// reader, and each refusal names the pipe.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void APipe_IsRefusedBeforeAnythingOpensIt_ByAToldNameAndByOneOfBytes()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Only Linux and macOS keep a pipe under a name in a directory.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("into"));
        byte[] name = [.. "p"u8, 0xFF];
        var told = TestLinks.Witnessed(temp.Combine("p"));
        var bytes = TestLinks.Witnessed([.. Encoding.UTF8.GetBytes(temp.Path), (byte)'/', .. name]);
        Exception? byTold, byBytes = null;
        int openedTold, openedBytes = 0;

        try
        {
            using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
            using var into = held.Below("into", make: false);
            byTold = Record.Exception(() => held.OpenRead("p").Dispose());

            if (bytes is not null)
            {
                var entry = Assert.Single(held.Entries(), one => one.Bytes is { } spelt && spelt.AsSpan().SequenceEqual(name));
                byBytes = Record.Exception(() => held.CopyInto(entry, into, "copy"));
            }
        }
        finally
        {
            openedTold = told.Release();
            openedBytes = bytes?.Release() ?? 0;
        }

        Assert.Equal((0, 0), (openedTold, openedBytes));
        Assert.Equal($"'{temp.Combine("p")}' is a pipe, which is no file to read", Assert.IsType<IOException>(byTold).Message);
        Assert.SkipWhen(bytes is null, "This file system keeps no name that is no UTF-8, as macOS's keeps none.");
        Assert.EndsWith(" is a pipe, which is no file to read", Assert.IsType<IOException>(byBytes).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Combine("into")));
    }
}
