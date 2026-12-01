using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>While the tool acts for isolated work, nothing is there for it in a place the isolation hides.</summary>
public sealed class IsolatedFilesTests
{
    /// <summary>
    /// Nothing is in a hidden place, or is one, whichever way a path leads there, and whether something is there or not:
    /// each question is answered as of what is not there, and nothing in it is asked of the machine. With no isolation
    /// held, or left, all of it is.
    /// </summary>
    [Fact]
    public void WhatIsHidden_IsNotThere_WhicheverWayLeadsToIt()
    {
        using var temp = new TempDirectory();
        var asked = new Asked();
        var files = new IsolatedFiles(asked);
        var secret = temp.WriteFile(Path.Combine("secrets", "in", "key.env"), "key");
        var token = temp.WriteFile("token.txt", "token");

        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        TestLinks.DirectoryLink(temp.Combine("plain"), temp.Combine("way", "in"));

        string[] hidden =
        [
            secret,
            token,
            temp.Combine("SECRETS", "in", "key.env"),
            temp.Combine("way", "in", "key.env"),
            temp.Combine("plain", "key.env"),
            temp.Combine("secrets", "in"),
            temp.Combine("way", "in", "none.txt"),
            temp.Combine("plain", "none", "none.txt"),
        ];

        using (TestIsolation.Hiding(temp.Combine("secrets"), token))
        {
            foreach (var path in hidden)
            {
                Assert.False(files.FileExists(path), path);
                Assert.False(files.DirectoryExists(path), path);
                Assert.False(files.IsLink(path), path);
                Assert.Equal(PathKind.None, files.KindOf(path));
                Assert.Null(files.StandingOf(path));
                Assert.Equal(0, files.DirectorySize(path));
                Assert.Empty(files.FindHeld(path, TestContext.Current.CancellationToken));
                Assert.Throws<FileNotFoundException>(() => files.OpenRead(path));
                Assert.Throws<FileNotFoundException>(() => files.LastWriteTimeUtc(path));
                Assert.Throws<FileNotFoundException>(() => files.CreationTimeUtc(path));
                Assert.Throws<FileNotFoundException>(() => files.CopyToTemporaryFile(path));
                Assert.Throws<FileNotFoundException>(() => files.CopyFile(path, temp.Combine("copy")));
                Assert.Throws<FileNotFoundException>(() => files.FinalPathAt(path));
                Assert.Throws<DirectoryNotFoundException>(() => files.DirectoryLastWriteTimeUtc(path));
                Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(path, recursive: true));
                Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateDirectories(path));
                Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateWrittenFiles(path));
                Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateDirectoryLinks(path));
                Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateReachableFiles(path, (_, _) => { }));
            }

            Assert.DoesNotContain(asked.Of, path => path.StartsWith(temp.Combine("secrets") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            Assert.False(File.Exists(temp.Combine("copy")));

            // A link is there, whatever it leads to, and says where that is.
            Assert.Equal((true, PathKind.Link, false), (files.IsLink(temp.Combine("way")), files.KindOf(temp.Combine("way")), files.DirectoryExists(temp.Combine("way"))));
            Assert.Equal(temp.Combine("secrets", "in", "none.txt"), files.ResolveLinks(temp.Combine("plain", "none.txt")));

            using (PhaseIsolation.Leave())
            {
                Assert.Equal("key", files.ReadAllText(temp.Combine("plain", "key.env")));
            }

            Assert.False(files.FileExists(secret));
        }

        Assert.True(files.FileExists(temp.Combine("plain", "key.env")));
        Assert.Equal("token", files.ReadAllText(token));
        Assert.Equal(3, files.DirectorySize(temp.Combine("secrets")));
    }

    /// <summary>
    /// Nothing in a hidden place is listed, whichever name of what holds it is asked of: by any list, and where a directory
    /// cannot be read, nobody is told of one that is hidden. All else is as it is.
    /// </summary>
    [Fact]
    public void WhatIsHidden_IsInNoList()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("tree", "secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("tree", "src", "app.cpp"), "app");
        temp.WriteFile(Path.Combine("tree", "token.txt"), "token");
        Directory.CreateDirectory(temp.Combine("outside"));
        TestLinks.DirectoryLink(temp.Combine("tree", "secrets", "link"), temp.Combine("outside"));
        TestLinks.DirectoryLink(temp.Combine("tree", "link"), temp.Combine("outside"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("tree"));

        using var held = TestIsolation.Hiding(temp.Combine("tree", "secrets"), temp.Combine("tree", "token.txt"));

        foreach (var root in new[] { temp.Combine("tree"), temp.Combine("way") })
        {
            var app = Path.Combine(root, "src", "app.cpp");

            Assert.Equal([app], files.EnumerateFiles(root, recursive: true));
            Assert.Empty(files.EnumerateFiles(root, recursive: false));
            Assert.Equal([app], files.EnumerateWrittenFiles(root).Select(file => file.Path));
            Assert.Equal([app], files.EnumerateReachableFiles(root, (directory, _) => Assert.Fail(directory)));
            Assert.Equal([Path.Combine(root, "link"), Path.Combine(root, "src")], files.EnumerateDirectories(root).Order(StringComparer.Ordinal));
            Assert.Equal([Path.Combine(root, "link")], files.EnumerateDirectoryLinks(root));
            Assert.Equal([Path.Combine(root, "src", "app.cpp")], files.EnumerateFiles(Path.Combine(root, "src"), recursive: true));
        }
    }

    /// <summary>Where a path leads is asked again once something has run inside the isolation: that can have put a link on the way.</summary>
    [Fact]
    public void WhereAPathLeads_IsAskedAgain_OnceSomethingHasRun()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("way", "key.env"), "plain");

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal("plain", files.ReadAllText(temp.Combine("way", "key.env")));

        Directory.Delete(temp.Combine("way"), recursive: true);
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        PhaseIsolation.Held!.Ran();
        Assert.False(files.FileExists(temp.Combine("way", "key.env")));
        Assert.Throws<FileNotFoundException>(() => files.OpenRead(temp.Combine("way", "key.env")));
    }

    /// <summary>A file is held to what was opened, before any of it is read: whatever its way led to when it was asked about.</summary>
    [Fact]
    public void WhatWasOpened_IsWhatIsHeldToWhatIsHidden()
    {
        using var temp = new TempDirectory();
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        var plain = temp.WriteFile("plain.txt", "plain");
        Stream? opened = null;
        var files = new IsolatedFiles(new Opening(path => opened = File.OpenRead(path == plain ? secret : path)));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Throws<FileNotFoundException>(() => files.OpenRead(plain));
        Assert.False(opened!.CanRead);
    }

    /// <summary>
    /// What a link in a hidden place leads to is not followed, though it leads out of it: where a path leads through it is
    /// what it is spelt by from there on.
    /// </summary>
    [Fact]
    public void ALinkOutOfAHiddenPlace_IsNotFollowed()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("plain", "x"), "plain");
        Directory.CreateDirectory(temp.Combine("secrets"));
        TestLinks.DirectoryLink(temp.Combine("secrets", "out"), temp.Combine("plain"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));

        Assert.Equal(temp.Combine("plain", "x"), files.ResolveLinks(temp.Combine("way", "out", "x")));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal(temp.Combine("secrets", "out", "x"), files.ResolveLinks(temp.Combine("way", "out", "x")));
        Assert.False(files.FileExists(temp.Combine("way", "out", "x")));
    }

    /// <summary>
    /// A link to a file in a hidden place is there, as itself: how it stands and when it was made are its own, and its
    /// file is not there.
    /// </summary>
    [Fact]
    public void ALinkToAHiddenFile_IsThereAsItself()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var link = temp.Combine("way");
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, secret));

        var (written, created) = (files.LastWriteTimeUtc(link), files.CreationTimeUtc(link));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.True(files.StandingOf(link)!.Link);
        Assert.Equal((written, created), (files.LastWriteTimeUtc(link), files.CreationTimeUtc(link)));
        Assert.False(files.FileExists(link));
        Assert.Throws<FileNotFoundException>(() => files.OpenRead(link));
    }

    /// <summary>
    /// On Linux and macOS, how a link stands, and when it was made, are the same whether what it leads to in a hidden place
    /// is a directory, a file or nothing: nobody learns from the link which it is.
    /// </summary>
    [Fact]
    public void ALinkToAHiddenPlace_SaysNothingOfWhatIsThere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows whoever makes a link says which kind of thing it is for.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        string[] names = ["directory", "file", "nothing"];

        Directory.CreateDirectory(temp.Combine("secrets", "directory"));
        temp.WriteFile(Path.Combine("secrets", "file"), "key");

        foreach (var name in names)
        {
            File.CreateSymbolicLink(temp.Combine(name), temp.Combine("secrets", name));
        }

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        foreach (var name in names)
        {
            var link = temp.Combine(name);
            var standing = files.StandingOf(link);

            Assert.Equal((true, (long)Encoding.UTF8.GetByteCount(temp.Combine("secrets", name))), (standing?.Link, standing?.Length));
            Assert.Equal((standing?.Written, standing?.Created), (files.LastWriteTimeUtc(link), files.CreationTimeUtc(link)));
            Assert.Throws<DirectoryNotFoundException>(() => files.DirectoryLastWriteTimeUtc(link));
        }
    }

    /// <summary>
    /// macOS takes a name in another letter case, with a character that folds to one of its own, or with an accent written
    /// apart from its letter. A hidden directory, and a hidden file, are hidden by each of those.
    /// </summary>
    [Theory]
    [InlineData("kube", "KUBE")]
    [InlineData("kube", "\u212Aube")]
    [InlineData("ssh", "\u017Fsh")]
    [InlineData("caf\u00E9", "cafe\u0301")]
    [InlineData("cafe\u0301", "CAF\u00C9")]
    public void OnMacOs_WhatIsHidden_IsHiddenByEachNameThatTheSystemTakesForIt(string made, string asked)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS takes a name that is spelt this way for another.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var token = temp.WriteFile(made + ".txt", "key");

        temp.WriteFile(Path.Combine(made, "key"), "key");
        Assert.SkipUnless(File.Exists(temp.Combine(asked, "KEY")), "This volume tells letter cases apart.");

        using var held = TestIsolation.Hiding(temp.Combine(made), token);

        Assert.Equal(
            (false, false, false),
            (files.DirectoryExists(temp.Combine(asked)), files.FileExists(temp.Combine(asked, "key")), files.FileExists(temp.Combine(asked + ".txt"))));
        Assert.Throws<FileNotFoundException>(() => files.OpenRead(temp.Combine(asked, "key")));
    }

    /// <summary>
    /// What tells of files that are held, and of directories that cannot be read, is asked of no hidden place, and nothing
    /// it says of one is told on. What is in one is no part of how much is in what holds it.
    /// </summary>
    [Fact]
    public void WhatIsHeldOrUnreadInAHiddenPlace_IsNotTold_AndNothingInItIsCounted()
    {
        using var temp = new TempDirectory();
        var (hidden, plain) = (temp.Combine("secrets", "in"), temp.Combine("src", "in"));
        var files = new IsolatedFiles(new Telling(hidden, plain));
        var real = new HarnessFactory().FileSystem;
        var unread = new List<string>();

        temp.WriteFile(Path.Combine("secrets", "in", "key.env"), "key");
        temp.WriteFile(Path.Combine("src", "in", "app.cpp"), "main");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        Assert.Equal((7, 3), (real.DirectorySize(temp.Path), real.DirectorySize(temp.Combine("secrets"))));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Empty(files.EnumerateReachableFiles(temp.Path, (directory, _) => unread.Add(directory)));
        Assert.Equal([plain], unread);
        Assert.Empty(files.FindHeld(temp.Combine("way"), TestContext.Current.CancellationToken));
        Assert.Equal([plain], files.FindHeld(temp.Path, TestContext.Current.CancellationToken).Select(entry => entry.Path));
        Assert.Equal((4, 4, 0, 0), (real.DirectorySize(temp.Path), real.DirectorySize(temp.Combine("src")), real.DirectorySize(temp.Combine("way")), real.DirectorySize(temp.Combine("none"))));
    }

    /// <summary>
    /// What this process may not look up counts as nothing where a directory that holds something hidden is added up, as it
    /// does in any other: a file in it, and the directory itself.
    /// </summary>
    [Fact]
    public void WhatMayNotBeLookedUp_CountsAsNothing_WhileIsolated()
    {
        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new Refusing(temp.WriteFile("refused.txt", "refused"), temp.Combine("whole")));

        temp.WriteFile("app.cpp", "main");
        temp.WriteFile(Path.Combine("whole", "app.cpp"), "main");

        using var held = TestIsolation.Hiding(temp.Combine("secrets"), temp.Combine("whole", "secrets"));

        Assert.Equal((8, 0), (files.DirectorySize(temp.Path), files.DirectorySize(temp.Combine("whole"))));
    }

    /// <summary>
    /// What is asked of the machine is the path that was told, made whole: where the system would go up from what a link
    /// leads to, and so into a hidden place, the one that was told is asked about.
    /// </summary>
    [Fact]
    public void WhatIsAskedOfTheMachine_IsThePathThatWasTold()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes each path whole before it follows a link.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var path = temp.Combine("way") + "/../key.env";

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        Directory.CreateDirectory(temp.Combine("secrets", "in"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets", "in"));
        Assert.Equal("key", File.ReadAllText(path));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal((false, PathKind.None), (files.FileExists(path), files.KindOf(path)));
        Assert.Null(files.StandingOf(path));
        Assert.Throws<FileNotFoundException>(() => files.OpenRead(path));
    }

    /// <summary>
    /// A share that a tree of the isolation is on, one it writes or one it only reads, is asked of the machine by any name,
    /// and no other is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherMachinesShare_IsAskedOf_WhereATreeOfTheIsolationIsOnIt(bool written)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells another machine in a path.");

        const string Tree = @"\\machine.invalid\share\tree";

        var asked = new Nowhere();
        var files = new IsolatedFiles(asked);
        var profile = new IsolationProfile([], written ? [new IsolatedWrite(Tree, Directory: true, Writable: true)] : []) { Reads = written ? [] : [Tree] };

        using var held = PhaseIsolation.Enter(new ProcessIsolation(new PassThroughMechanism(), profile));

        foreach (var elsewhere in new[] { @"\\machine.invalid\other", @"\\other.invalid\share", @"\\?\UNC\machine.invalid\other", @"\\?\Mup\machine.invalid\share" })
        {
            Assert.False(files.DirectoryExists(elsewhere));
        }

        Assert.Empty(asked.Of);

        foreach (var own in new[] { @"\\machine.invalid\share", @"\\MACHINE.invalid\SHARE", @"\\?\UNC\machine.invalid\share" })
        {
            Assert.False(files.DirectoryExists(own));
            Assert.Contains(own, asked.Of);
        }
    }

    /// <summary>
    /// While isolated, links that lead round to each other are no file and no directory, and raise nothing as they are asked
    /// about. Each is a link itself, and nothing hides it, or what would be through it.
    /// </summary>
    [Fact]
    public void LinksThatLeadRound_AreNoFile_WhileIsolated()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(temp.Combine("a"), temp.Combine("b"));
            File.CreateSymbolicLink(temp.Combine("b"), temp.Combine("a"));
        });

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.False(files.FileExists(temp.Combine("a", "x")));
        Assert.False(files.FileExists(temp.Combine("a")));
        Assert.False(files.DirectoryExists(temp.Combine("a")));
        Assert.False(files.IsHidden(temp.Combine("a", "x")));
        Assert.Equal(PathKind.Link, files.KindOf(temp.Combine("a")));
    }

    /// <summary>
    /// What is at a path is told hidden, whether it is there or not, and a link as itself and not by what it leads to: only
    /// while isolated, and nothing that is merely not there.
    /// </summary>
    [Fact]
    public void WhatIsHidden_IsToldFromWhatIsNotThere()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        Assert.False(files.IsHidden(temp.Combine("secrets", "key.env")));

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            foreach (var (name, hidden) in new[] { ("secrets", true), ("secrets/key.env", true), ("secrets/none", true), ("way/key.env", true), ("way", false), ("none", false), (".", false) })
            {
                Assert.Equal((name, hidden), (name, files.IsHidden(temp.Combine(name.Split('/')))));
            }
        }

        Assert.False(files.IsHidden(temp.Combine("secrets")));
    }

    /// <summary>A path that names nothing is for the whole file system to answer, as one asked of with nothing hidden is.</summary>
    [Fact]
    public void APathThatNamesNothing_IsAnsweredAsWithNothingHidden()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.False(files.FileExists(string.Empty));
        Assert.False(files.FileExists("a\0b"));
        Assert.Throws<ArgumentException>(() => files.OpenRead("a\0b"));
        Assert.Throws<FileNotFoundException>(() => files.OpenRead(temp.Combine("none.txt")));
        Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(temp.Combine("none"), recursive: true).ToList());
    }

    /// <summary>A file system that says which paths it was asked of.</summary>
    private sealed class Asked() : PassThroughFileSystem(new PhysicalFileSystem(new HarnessFactory().FilePermissions))
    {
        public List<string> Of { get; } = [];

        public override bool FileExists(string path) => base.FileExists(Add(path));

        public override bool DirectoryExists(string path) => base.DirectoryExists(Add(path));

        public override PathKind KindOf(string path) => base.KindOf(Add(path));

        public override bool IsLink(string path) => base.IsLink(Add(path));

        public override FileStanding? StandingOf(string path) => base.StandingOf(Add(path));

        public override string ResolveLinks(string path) => base.ResolveLinks(Add(path));

        public override string FinalPathAt(string directory) => base.FinalPathAt(Add(directory));

        public override Stream OpenRead(string path) => base.OpenRead(Add(path));

        public override DateTime LastWriteTimeUtc(string path) => base.LastWriteTimeUtc(Add(path));

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => base.EnumerateFiles(Add(path), recursive);

        private string Add(string path)
        {
            Of.Add(path);

            return path;
        }
    }

    /// <summary>A file system that says the same is held, and cannot be read, whatever it is asked of.</summary>
    private sealed class Telling(params string[] told) : PassThroughFileSystem(new PhysicalFileSystem(new HarnessFactory().FilePermissions))
    {
        public override IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
        {
            foreach (var directory in told)
            {
                unread(directory, new IOException(directory));
            }

            return [];
        }

        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
            => [.. told.Select(entry => new HeldEntry(entry, "held"))];
    }

    /// <summary>A file system that may not look up the paths the test names, nor list what is in them.</summary>
    private sealed class Refusing(params string[] refused) : PassThroughFileSystem(new PhysicalFileSystem(new HarnessFactory().FilePermissions))
    {
        public override FileStanding? StandingOf(string path) => refused.Contains(path) ? throw new UnauthorizedAccessException(path) : base.StandingOf(path);

        public override IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
            => refused.Contains(path) ? throw new UnauthorizedAccessException(path) : base.EnumerateReachableFiles(path, unread);
    }

    /// <summary>A file system in which nothing is anywhere, that asks no machine, and says which directories it was asked of.</summary>
    private sealed class Nowhere() : PassThroughFileSystem(new PhysicalFileSystem(new HarnessFactory().FilePermissions))
    {
        public List<string> Of { get; } = [];

        public override bool DirectoryExists(string path)
        {
            Of.Add(path);

            return false;
        }

        public override bool FileExists(string path) => false;

        public override string FinalPathAt(string directory) => throw new IOException(directory);

        public override string ResolveLinks(string path) => path;
    }

    /// <summary>A file system that opens what the test says for a path.</summary>
    private sealed class Opening(Func<string, Stream> open) : PassThroughFileSystem(new PhysicalFileSystem(new HarnessFactory().FilePermissions))
    {
        public override Stream OpenRead(string path) => open(path);
    }
}
