using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>While the tool acts for isolated work, nothing is there for it in a place the isolation hides.</summary>
public sealed class IsolatedFilesTests
{
    /// <summary>
    /// Nothing is in a hidden place, or is one, whichever way a path leads there, and whether something is there or not:
    /// each question is answered as of what is not there, and nothing in it is asked of the machine - by a path, or by what
    /// a walk of one holds. With no isolation held, or left, all of it is.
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
    /// A directory looked in once is looked in again as it stands, however often it was judged before: where a link to a hidden place is put in its place, or in the place of one above it, nothing is
    /// there; where another directory is, what that one holds; and once it stands there again, what it holds. Red where a look trusts what one before it found of the way.
    /// </summary>
    /// <param name="moved">The directory put aside, of the way to the file.</param>
    [Theory]
    [InlineData("tree")]
    [InlineData("tree/src")]
    [InlineData("tree/src/deep")]
    public void ADirectoryJudgedBefore_IsLookedInAsItStandsNow(string moved)
    {
        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new Asked());
        var parts = moved.Split('/');
        var way = temp.Combine(parts);
        string[] below = [.. new[] { "tree", "src", "deep" }.Skip(parts.Length), "a.txt"];
        var file = temp.WriteFile(Path.Combine("tree", "src", "deep", "a.txt"), "own");
        temp.WriteFile(Path.Combine(["secrets", .. below]), "secret");
        temp.WriteFile(Path.Combine(["other", .. below]), "other");

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            for (var turn = 0; turn < 3; turn++)
            {
                Assert.Equal((true, "own"), (files.FileExists(file), files.ReadAllText(file)));

                Directory.Move(way, temp.Combine("aside"));
                Assert.False(files.FileExists(file));
                TestLinks.DirectoryLink(way, temp.Combine("secrets"));
                Assert.False(files.FileExists(file));
                Assert.Null(files.StandingOf(file));
                Assert.ThrowsAny<IOException>(() => files.OpenRead(file));
                Directory.Delete(way);

                Directory.Move(temp.Combine("other"), way);
                Assert.Equal((true, "other"), (files.FileExists(file), files.ReadAllText(file)));
                Directory.Move(way, temp.Combine("other"));

                TestLinks.DirectoryLink(way, temp.Combine("other"));
                Assert.Equal((true, "other"), (files.FileExists(file), files.ReadAllText(file)));
                Assert.Equal(Path.Combine([temp.Combine("other"), .. below]), files.ResolveLinks(file));
                Directory.Delete(way);
                Directory.Move(temp.Combine("aside"), way);
            }
        }
    }

    /// <summary>
    /// A look answers the same, and names the same place, of an entry in a directory judged before as of one judged now: a file, a directory, a link to each, one that leads above where it is, one to a hidden
    /// place, and what is not there. Red where the look begun at the directory it is in tells anything otherwise than one walked from the root.
    /// </summary>
    [Fact]
    public void ALookInADirectoryJudgedBefore_AnswersAsOneWalkedFromTheRoot()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "src", "a.txt"), "a");
        temp.WriteFile(Path.Combine("tree", "b.txt"), "b");
        temp.WriteFile(Path.Combine("secrets", "key.txt"), "key");
        Directory.CreateDirectory(temp.Combine("tree", "src", "in"));
        TestLinks.DirectoryLink(temp.Combine("tree", "src", "above"), temp.Combine("tree"));
        TestLinks.DirectoryLink(temp.Combine("tree", "src", "hidden"), temp.Combine("secrets"));
        string[] looked = ["a.txt", "in", "none.txt", "above", "hidden", Path.Combine("above", "b.txt"), Path.Combine("hidden", "key.txt"), Path.Combine("above", "src", "a.txt")];

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            var often = new IsolatedFiles(new Asked());

            foreach (var name in looked.Concat(looked).Concat(looked))
            {
                var path = temp.Combine("tree", "src", name);
                Assert.Equal((name, Look(new IsolatedFiles(new Asked()), path)), (name, Look(often, path)));
            }
        }

        static string Look(IsolatedFiles files, string path)
        {
            string text;

            try
            {
                text = files.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                text = $"{ex.GetType().Name}: {ex.Message}";
            }

            return $"{files.KindOf(path)} {files.KindOf(path, linkKind: true)} {files.FileExists(path)} {files.DirectoryExists(path)} {files.IsLink(path)} {files.IsHidden(path)} {files.ResolveLinks(path)} {files.StandingOf(path)?.Length} {text}";
        }
    }

    /// <summary>
    /// An empty directory judged before and made a link in its place, by which it stays the very directory it was, is walked as the link it is: what it leads to is found, and nothing of a hidden place. Red where a look
    /// begins at the link itself.
    /// </summary>
    [Fact]
    public void ADirectoryJudgedBefore_MadeALinkInItsPlace_IsWalkedAsTheLink()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Only Windows makes a link of a directory that is there.");
            return;
        }

        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new Asked());
        temp.WriteFile(Path.Combine("other", "in", "a.txt"), "other");
        temp.WriteFile(Path.Combine("secrets", "in", "a.txt"), "secret");
        var way = temp.Combine("tree", "src");
        var file = Path.Combine(way, "in", "a.txt");
        Directory.CreateDirectory(way);

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            Assert.False(files.FileExists(file));
            Assert.False(files.FileExists(Path.Combine(way, "none", "none.txt")));
            TestLinks.JunctionInPlace(way, temp.Combine("other"));
            Assert.Equal((true, "other"), (files.FileExists(file), files.ReadAllText(file)));
            Directory.Delete(way);
            Directory.CreateDirectory(way);
            Assert.False(files.FileExists(file));
            TestLinks.JunctionInPlace(way, temp.Combine("secrets"));
            Assert.False(files.FileExists(file));
            Assert.ThrowsAny<IOException>(() => files.OpenRead(file));
        }
    }

    /// <summary>
    /// A link in a directory judged before that leads above where a look at it begins, by its parents, is walked there as from the root: to what a plain place holds, and to nothing of a hidden one. Red where a look
    /// begun at a directory takes a <c>..</c> past it by its handle alone, or the names it leads to for judged.
    /// </summary>
    [Fact]
    public void ALinkByItsParents_InADirectoryJudgedBefore_IsWalkedPastWhereTheLookBegins()
    {
        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new Asked());
        temp.WriteFile(Path.Combine("tree", "src", "deep", "a.txt"), "own");
        temp.WriteFile(Path.Combine("plain", "a.txt"), "plain");
        temp.WriteFile(Path.Combine("secrets", "a.txt"), "secret");
        var above = Path.Combine("..", "..", "..");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("tree", "src", "deep", "toPlain"), Path.Combine(above, "plain")));
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("tree", "src", "deep", "toSecrets"), Path.Combine(above, "secrets")));

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            for (var turn = 0; turn < 3; turn++)
            {
                Assert.Equal("own", files.ReadAllText(temp.Combine("tree", "src", "deep", "a.txt")));
                Assert.Equal("plain", files.ReadAllText(temp.Combine("tree", "src", "deep", "toPlain", "a.txt")));
                Assert.Equal(temp.Combine("plain", "a.txt"), files.ResolveLinks(temp.Combine("tree", "src", "deep", "toPlain", "a.txt")));
                Assert.False(files.FileExists(temp.Combine("tree", "src", "deep", "toSecrets", "a.txt")));
                Assert.ThrowsAny<IOException>(() => files.OpenRead(temp.Combine("tree", "src", "deep", "toSecrets", "a.txt")));
            }
        }
    }

    /// <summary>
    /// A directory judged before by a name that later is the short name of a hidden place, which was not there when the isolation began, is another by then: nothing of the hidden place is found by it. What is
    /// told here is the behaviour: the path is spelt out by its long name before a look may begin near it, so this stays green without the comparison of the directory's identity, which
    /// <see cref="ADirectoryJudgedBefore_IsLookedInAsItStandsNow"/> holds by a link put in its place.
    /// </summary>
    [Fact]
    public void ADirectoryJudgedBefore_WhoseNameIsAHiddenPlacesShortOneByNow_IsWalkedAsTheHiddenPlace()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives a name a short one.");

        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new Asked());
        var secret = temp.Combine("longsecretplace");
        var named = temp.Combine("LONGSE~1");
        var file = Path.Combine(named, "sub", "a.txt");

        using (TestIsolation.Hiding(secret))
        {
            temp.WriteFile(Path.Combine("LONGSE~1", "sub", "a.txt"), "own");
            Assert.Equal(("own", "own"), (files.ReadAllText(file), files.ReadAllText(file)));
            Directory.Delete(named, recursive: true);
            temp.WriteFile(Path.Combine("longsecretplace", "sub", "a.txt"), "secret");
            Assert.SkipUnless(string.Equals(Path.GetFileName(TestLinks.ShortOf(secret)), "LONGSE~1", StringComparison.OrdinalIgnoreCase), "This volume gives the hidden place no such short name.");
            Assert.True(File.Exists(file));
            Assert.False(files.FileExists(file));
            Assert.ThrowsAny<IOException>(() => files.OpenRead(file));
        }
    }

    /// <summary>
    /// A directory a look began at that is put into a hidden place before the look answers is not answered of: what the look held is in a hidden place by then. Red where the pass does not look again at the directory it began at.
    /// </summary>
    [Fact]
    public void ADirectoryALookBeginsAt_PutIntoAHiddenPlaceBeforeItAnswers_IsRaisedAsMoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only on Windows does a look begin at a directory judged before.");

        using var temp = new TempDirectory();
        var file = temp.WriteFile(Path.Combine("tree", "src", "a.txt"), "own");
        Directory.CreateDirectory(temp.Combine("secrets"));
        var swapping = new Swapping();
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), swapping));

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            Assert.Equal("own", files.ReadAllText(file));
            swapping.Arm(temp.Combine("tree"), () => Directory.Move(temp.Combine("tree"), temp.Combine("secrets", "tree")), afterThePass: false);
            Assert.ThrowsAny<IOException>(() => files.ReadAllText(file));
            Assert.True(swapping.Swapped);
            Directory.Move(temp.Combine("secrets", "tree"), temp.Combine("tree"));
            Assert.Equal("own", files.ReadAllText(file));
        }
    }

    /// <summary>
    /// A path that is no whole one is never named, whether isolated work's view is held or not: refused before anything is
    /// walked, in the whole file system's words, as the whole file system refuses it - never read against whatever directory
    /// is current.
    /// </summary>
    [Fact]
    public void APathThatIsNoWholeOne_IsRefusedAName_HeldOrNot()
    {
        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new HarnessFactory().FileSystem);
        const string Refusal = "'x' is no whole path, which is read against whatever directory is current, so it is never opened (Parameter 'path')";

        Assert.Equal(((string?)"path", Refusal), Refused());

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            Assert.Equal(((string?)"path", Refusal), Refused());
        }

        (string?, string) Refused()
        {
            var refused = Assert.Throws<ArgumentException>(() => files.FinalPathAt("x"));

            return (refused.ParamName, refused.Message);
        }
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

    /// <summary>
    /// Where a path leads is asked again for each question, though nothing has run inside the isolation since: what isolated
    /// work leaves running, and another leg's work, can put a link on the way between any two.
    /// </summary>
    [Fact]
    public void WhereAPathLeads_IsAskedAgain_ForEachQuestion()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("way", "key.env"), "plain");

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal("plain", files.ReadAllText(temp.Combine("way", "key.env")));
        Assert.Equal([temp.Combine("way", "key.env")], files.EnumerateFiles(temp.Combine("way"), recursive: true));

        Directory.Delete(temp.Combine("way"), recursive: true);
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        Assert.False(files.FileExists(temp.Combine("way", "key.env")));
        Assert.Throws<FileNotFoundException>(() => files.OpenRead(temp.Combine("way", "key.env")));
        Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(temp.Combine("way"), recursive: true));
    }

    /// <summary>
    /// What is copied is what was opened, checked to be what the walk judged before a byte of it is copied, as what is read
    /// is: one swapped for another - a hidden one - as it was opened is raised as moved while it was judged, and nothing is
    /// written of it. Any other is copied as it is.
    /// </summary>
    [Fact]
    public void WhatIsCopied_IsWhatWasOpened_HeldToWhatIsHidden()
    {
        using var temp = new TempDirectory();
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        var plain = temp.WriteFile("plain.txt", "plain");
        var other = temp.WriteFile("other.txt", "other");
        var opened = new List<SafeFileHandle>();
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), new Opening(plain, () =>
        {
            var handle = File.OpenHandle(secret);
            opened.Add(handle);

            return handle;
        })));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        var moved = $"Where '{plain}' leads cannot be told: '{LinkPaths.Resolve(plain)}' moved while it was judged.";
        Assert.Equal(moved, Assert.Throws<IOException>(() => files.CopyFile(plain, temp.Combine("copy"))).Message);
        Assert.Equal(moved, Assert.Throws<IOException>(() => files.CopyToTemporaryFile(plain)).Message);
        Assert.False(File.Exists(temp.Combine("copy")));
        Assert.Equal(2, opened.Count);
        Assert.All(opened, handle => Assert.True(handle.IsClosed));

        files.CopyFile(other, temp.Combine("copy"));
        Assert.Equal("other", File.ReadAllText(temp.Combine("copy")));

        var copied = files.CopyToTemporaryFile(other);

        try
        {
            Assert.Equal("other", File.ReadAllText(copied));
        }
        finally
        {
            File.Delete(copied);
        }
    }

    /// <summary>
    /// The name the system gives what is at a path, and where its links lead, are told by what the system reached as it was
    /// asked, whatever the way led to when it was asked about: a name the system gives that leads to another - a hidden one
    /// - is refused, and a path's links lead no further than where it was told they did. With no isolation held, each is as
    /// the system says.
    /// </summary>
    [Fact]
    public void WhereTheSystemLeads_IsToldByWhatItReached()
    {
        using var temp = new TempDirectory();
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        var file = temp.WriteFile(Path.Combine("dir", "file.txt"), "plain");
        var files = new IsolatedFiles(new Leading(file, secret));

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            Assert.Equal(
                $"'{secret}', the name the system gives, is not taken: another is there.",
                Assert.Throws<IOException>(() => files.FinalPathAt(file)).Message);
            Assert.Equal(LinkPaths.Resolve(file), files.ResolveLinks(file));

            using (PhaseIsolation.Leave())
            {
                Assert.Equal((secret, secret), (files.FinalPathAt(file), files.ResolveLinks(file)));
            }
        }
    }

    /// <summary>
    /// Where the system opens a place, asked of isolated work's view: with no isolation held, the whole file system's answer;
    /// held, the name the system gives what the walk holds there (FinalPathAt), and none where the place is hidden or
    /// nothing is there, as the system opens nothing there for a process the isolation holds (IsolatedFiles.OpensAt). Red
    /// where the held view answers as the whole file system does: a hidden place named, or one that is not there.
    /// </summary>
    [Fact]
    public void WhereTheSystemOpensAPlace_IsWhatTheHeldViewReaches_NothingWhereItIsHiddenOrAbsent()
    {
        using var temp = new TempDirectory();
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        var file = temp.WriteFile(Path.Combine("dir", "file.txt"), "plain");
        var absent = temp.Combine("dir", "none.txt");
        var files = new IsolatedFiles(new OpensElsewhere());

        Assert.Equal<string?>([OpensElsewhere.At(file), OpensElsewhere.At(secret)], new[] { file, secret }.Select(files.OpensAt));

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            var named = files.FinalPathAt(file);

            Assert.NotEqual(OpensElsewhere.At(file), named);
            Assert.Equal<string?>([named, null, null], new[] { file, secret, absent }.Select(files.OpensAt));
        }
    }

    /// <summary>
    /// A link that says what is no UTF-8 cannot be followed by the tool, so nothing through it is there while isolated, and
    /// what is asked through it is untold as a resolution with nothing hidden raises it, naming the link alone - never read as a hidden place,
    /// which the system, following the bytes, does not hide, nor as one that is not: whether what is through it is hidden is
    /// raised the same, as where it leads cannot be told. The runtime reads such a name with a stand-in for each byte it
    /// cannot, which names another path than the one the system follows. It stands as long as what it says, byte for byte.
    /// On Windows a link says UTF-16, which spells each name it can (<see cref="WindowsLinksTests.ALinkOnThisMachine_IsReadAsItSaysIt"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALinkThatSaysNoUtf8_LeadsWhereNothingIsTold()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A link on Windows says UTF-16, never bytes; see the test of what a link on this machine says.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var odd = Encoding.UTF8.GetBytes(temp.Path + Path.DirectorySeparatorChar).Append((byte)0xff).ToArray();
        var data = temp.Combine("data");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        Assert.SkipUnless(TestLinks.ByBytes(Encoding.UTF8.GetBytes(temp.Combine("secrets")), odd), "This file system keeps no name that is no UTF-8, as macOS's keeps none.");

        try
        {
            Assert.True(TestLinks.ByBytes([0xff], Encoding.UTF8.GetBytes(data)));
            Assert.Equal("key", File.ReadAllText(Path.Combine(data, "key.env")));

            // A link stands as long as what it says, byte for byte: one byte here, which a stand-in would make three.
            Assert.Equal((1L, true), FileStanding.Of(data) is { } standing ? (standing.Length, standing.Link) : default);

            using (TestIsolation.Hiding(temp.Combine("secrets")))
            {
                string Nowhere(string asked)
                    => $"Where '{asked}' leads cannot be told past '{Path.Combine(LinkPaths.Resolve(temp.Path), "data")}', which is a link that leads to no place that can be followed.";

                var key = Path.Combine(data, "key.env");

                Assert.False(files.DirectoryExists(data));
                Assert.False(files.FileExists(Path.Combine(data, "key.env")));
                Assert.Equal(Nowhere(key), Assert.Throws<UntoldPathException>(() => files.IsHidden(key)).Message);
                Assert.Equal(Nowhere(key), Assert.Throws<UntoldPathException>(() => files.OpenRead(key)).Message);
                Assert.Equal(Nowhere(data), Assert.Throws<UntoldPathException>(() => files.EnumerateFiles(data, recursive: true)).Message);
                Assert.Equal(Nowhere(key), Assert.Throws<UntoldPathException>(() => files.ResolveLinks(key)).Message);

                // Never answered as nothing held, which would let a deletion go on to stop part-way.
                Assert.Equal(Nowhere(data), Assert.Throws<UntoldPathException>(() => files.FindHeld(data, TestContext.Current.CancellationToken)).Message);
            }

            Assert.Throws<UntoldPathException>(() => LinkPaths.Resolve(Path.Combine(data, "key.env")));
        }
        finally
        {
            TestLinks.RemoveByBytes(odd);
        }
    }

    /// <summary>
    /// A listing that asks is told each entry it leaves out of every list as hidden - a hidden place's own name, and, where
    /// a link is listed by where it leads, a link into one - by its path as the listing spells it, at any depth, and nothing
    /// of what is there. On Windows a link is listed by its own kind, so a directory's link into a hidden place is among the
    /// directories, and told by where it leads when that is asked. Where nothing is held, none is told.
    /// </summary>
    [Fact]
    public void AListingThatAsks_IsToldEachEntryItLeavesOutAsHidden()
    {
        using var temp = new TempDirectory();
        var tree = Path.Combine(LinkPaths.Resolve(temp.Path), "tree");
        var files = new HarnessFactory().FileSystem;
        var told = new List<string>();
        string[] listed = [Path.Combine(tree, "a.txt"), Path.Combine(tree, "sub", "b.txt")];
        string[] hidden = OperatingSystem.IsWindows() ? [Path.Combine(tree, "secrets")] : [Path.Combine(tree, "secrets"), Path.Combine(tree, "sub", "way")];

        temp.WriteFile(Path.Combine("tree", "a.txt"), "a");
        temp.WriteFile(Path.Combine("tree", "secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("tree", "sub", "b.txt"), "b");
        TestLinks.DirectoryLink(Path.Combine(tree, "sub", "way"), Path.Combine(tree, "secrets"));

        Assert.Equal(
            [Path.Combine(tree, "a.txt"), Path.Combine(tree, "secrets", "key.env"), Path.Combine(tree, "sub", "b.txt")],
            [.. files.EnumerateFiles(tree, recursive: true, told.Add).Order(StringComparer.Ordinal)]);
        Assert.Empty(told);

        using (TestIsolation.Hiding(Path.Combine(tree, "secrets")))
        {
            Assert.Equal(listed, files.EnumerateFiles(tree, recursive: true, told.Add).Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(hidden, told.Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(listed, files.EnumerateFiles(tree, recursive: true).Order(StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>
    /// On Linux a name may be any bytes, and a tree can hold one that is no UTF-8. While isolated, a listing hands such a
    /// name on by its bytes escaped, <c>caf\xE9.txt</c> - never as it reads, with a stand-in for each byte, which is no name
    /// the system takes. It is in the lists of files and of directories, at any depth; how long it is and when it was
    /// written are asked by its bytes, and it counts in its directory's size. So nothing a tree holds is passed over by a
    /// listing, and nothing is handed on under a name that is not there. macOS keeps no such name; on Windows every name is
    /// text, and a listing names it as it is.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinux_AListing_SaysANameThatIsNoUtf8_ByItsBytesEscaped_AndAsksHowItStands_ByThem()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows every name is text, and a listing names it as it is.");

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var root = Encoding.UTF8.GetBytes(tree);

        // The names' bytes as the system keeps them: 0xE9, 0xFE and 0xFF are no UTF-8, and no string literal spells them
        // so (its \xE9 is the character it names, which UTF-8 spells in two bytes).
        var odd = Under(root, [0x63, 0x61, 0x66, 0xE9, 0x2E, 0x74, 0x78, 0x74]);
        var named = Under(root, [0x63, 0x61, 0x66, 0xFE, 0x2E, 0x64]);
        var inner = Under(named, [0x63, 0x61, 0x66, 0xFF, 0x2E, 0x74, 0x78, 0x74]);
        var inside = Under(named, "inside.txt"u8.ToArray());
        var asked = new Asking();
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), asked));
        var unread = new List<string>();

        try
        {
            Directory.CreateDirectory(tree);
            temp.WriteFile(Path.Combine("tree", "told.txt"), "told");
            temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
            Assert.SkipUnless(
                TestLinks.FileByBytes(odd, "odd"u8.ToArray()) && TestLinks.DirectoryByBytes(named)
                && TestLinks.FileByBytes(inner, "x"u8.ToArray()) && TestLinks.FileByBytes(inside, "in"u8.ToArray()),
                "This file system keeps no name that is no UTF-8, as macOS's keeps none.");

            using (TestIsolation.Hiding(temp.Combine("secrets")))
            {
                var said = Path.Combine(tree, "caf\\xE9.txt");
                var folder = Path.Combine(tree, "caf\\xFE.d");
                var within = Path.Combine(folder, "inside.txt");
                var unsaid = Path.Combine(folder, "caf\\xFF.txt");
                var told = Path.Combine(tree, "told.txt");
                var whole = new[] { said, unsaid, within, told };

                // Said by its bytes escaped, at the root, and below a directory so named - one file so named and one not; a
                // hidden place in none of them.
                Assert.Equal(whole, files.EnumerateFiles(tree, recursive: true).Order(StringComparer.Ordinal).ToArray());
                Assert.Equal([said, told], [.. files.EnumerateFiles(tree, recursive: false).Order(StringComparer.Ordinal)]);
                Assert.Equal(whole, files.EnumerateReachableFiles(tree, (path, _) => unread.Add(path)).Order(StringComparer.Ordinal).ToArray());
                Assert.Equal([folder], [.. files.EnumerateDirectories(tree).Order(StringComparer.Ordinal)]);
                Assert.Empty(unread);

                // How each stands is asked by its bytes: its length and when it was written, and its share of the size.
                Assert.Equal(
                    [(said, 3L), (unsaid, 1L), (within, 2L), (told, 4L)],
                    [.. files.EnumerateWrittenFiles(tree).OrderBy(file => file.Path, StringComparer.Ordinal).Select(file => (file.Path, file.Length))]);
                Assert.Equal(10L, files.DirectorySize(tree));
            }

            // What they read as was asked of nothing; their bytes were: the directory entered once a walk, each file so named
            // looked up once a listing of what was written and once for the size.
            Assert.DoesNotContain(asked.ByName, one => one.Name.Contains('\uFFFD'));
            Assert.Equal(
                [
                    "look up caf\\xE9.txt", "look up caf\\xE9.txt", "look up caf\\xFF.txt", "look up caf\\xFF.txt",
                    "open caf\\xFE.d", "open caf\\xFE.d", "open caf\\xFE.d", "open caf\\xFE.d",
                ],
                [.. asked.ByBytes.Select(one => $"{one.Asked} {one.Name}").Order(StringComparer.Ordinal)]);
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
    }

    /// <summary>
    /// A file opened is checked to be what the walk judged, before any of it is read: one swapped for another - a hidden one
    /// - as it was opened is raised as moved while it was judged, and let go.
    /// </summary>
    [Fact]
    public void WhatWasOpened_IsWhatIsHeldToWhatIsHidden()
    {
        using var temp = new TempDirectory();
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        var plain = temp.WriteFile("plain.txt", "plain");
        SafeFileHandle? opened = null;
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), new Opening(plain, () => opened = File.OpenHandle(secret))));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal(
            $"Where '{plain}' leads cannot be told: '{LinkPaths.Resolve(plain)}' moved while it was judged.",
            Assert.Throws<IOException>(() => files.OpenRead(plain)).Message);
        Assert.True(opened!.IsClosed);
    }

    /// <summary>
    /// What a link in a hidden place leads to is not followed, though it leads out of it: where a path leads through it is
    /// what it is spelt by from there on. The link itself is no link, as nothing in a hidden place is there to be asked about.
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
        Assert.False(files.IsLink(temp.Combine("secrets", "out")));
    }

    /// <summary>
    /// Where the system opens a path handed it as it stands is walked as a path asked about is: on Linux and macOS a
    /// <c>..</c> after a link taken from where the link leads, on Windows off the text first; and a hidden place ends the
    /// walk, a link in it not followed, the rest of the path as it is spelt from there on - but where a <c>..</c> is still
    /// to be taken past it, placed nowhere, as a link asked about is not. Each directory a name is looked up in on the way
    /// is told, a <c>..</c> looking nothing up.
    /// </summary>
    [Fact]
    public void WhereTheSystemOpensAPathHandedItAsItStands_IsWalkedAsAPathIs_ToAHiddenPlace()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var through = string.Join('/', "way", "out", "x");
        var back = string.Join('/', "secrets", "out", "..", "x");

        Directory.CreateDirectory(temp.Combine("plain", "deep"));
        Directory.CreateDirectory(temp.Combine("secrets"));
        TestLinks.DirectoryLink(temp.Combine("secrets", "out"), temp.Combine("plain", "deep"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));

        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(temp.Combine("up"), string.Join('/', "secrets", "..", "plain"));
        }

        Assert.Equal(temp.Combine("plain", "deep", "x"), files.Opened(through, temp.Path).Path);
        Assert.Equal(OperatingSystem.IsWindows() ? temp.Combine("secrets", "x") : temp.Combine("plain", "x"), files.Opened(back, temp.Path).Path);

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal(temp.Combine("secrets", "out", "x"), files.Opened(through, temp.Path).Path);

        // Each directory a name is looked up in on the way, the link's own names among them, up to the hidden place.
        Assert.Equal([.. LinkPathsTests.LookedUpIn(temp.Combine("way")), .. LinkPathsTests.LookedUpIn(temp.Combine("secrets"))], files.Opened(through, temp.Path).LookedIn.Select(directory => directory.Text));

        // A '..' looks nothing up: the directory it leaves is asked no name.
        Assert.Equal(
            OperatingSystem.IsWindows() ? LinkPathsTests.LookedUpIn(temp.Combine("plain", "x")) : [.. LinkPathsTests.LookedUpIn(temp.Combine("plain", "deep")), temp.Combine("plain")],
            files.Opened(string.Join('/', "plain", "deep", "..", "x"), temp.Path).LookedIn.Select(directory => directory.Text));

        // A '..' still to be taken past a hidden place leads where only what lies in it could tell: placed nowhere where the
        // system opens the path; in the hidden place where a link is asked about, its other names past it as they are spelt.
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(temp.Combine("secrets", "x"), files.Opened(back, temp.Path).Path);
        }
        else
        {
            Assert.Equal(
                $"'{back}' goes on by '..' past '{temp.Combine("secrets")}', a hidden place, and where it then leads cannot be told.",
                Assert.Throws<IOException>(() => files.Opened(back, temp.Path)).Message);
            Assert.Equal(temp.Combine("secrets", "plain"), files.ResolveLinks(temp.Combine("up")));
        }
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
    /// What a link names is read of the link the walk holds, by its handle in the directory it is in, as git stores it -
    /// never of the path again: one outside every hidden place names its target though that target is hidden, and one in a
    /// hidden place, or reached through one, names nothing, where with nothing hidden each names its own.
    /// </summary>
    [Fact]
    public void WhatALinkNames_IsReadOfTheLinkTheWalkHolds_AndOneInAHiddenPlaceNamesNothing()
    {
        using var temp = new TempDirectory();
        var (way, inside, through) = (temp.Combine("way"), temp.Combine("secrets", "out"), temp.Combine("door", "out"));
        var said = temp.Combine("plain", "said");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("plain", "x"), "plain");
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(way, Path.Combine("secrets", "key.env"));
            File.CreateSymbolicLink(inside, Path.Combine("..", "plain", "x"));
        });
        TestLinks.DirectoryLink(temp.Combine("door"), temp.Combine("secrets"));

        var files = new HarnessFactory().FileSystem;
        var saying = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), new Saying(way, said)));

        Assert.Equal<(string?, string?, string?)>(
            ("secrets/key.env", "../plain/x", "../plain/x"),
            (files.SymbolicLinkTarget(way), files.SymbolicLinkTarget(inside), files.SymbolicLinkTarget(through)));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal<(string?, string?, string?)>(
            ("secrets/key.env", null, null),
            (files.SymbolicLinkTarget(way), files.SymbolicLinkTarget(inside), files.SymbolicLinkTarget(through)));

        // The handle the walk holds says another target than the disk: what it says is the answer.
        Assert.Equal(OperatingSystem.IsWindows() ? said.Replace('\\', '/') : said, saying.SymbolicLinkTarget(way));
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
    /// it says of one is told on. What is in one is no part of how much is in what holds it, nor is a link to one, which no
    /// list holds where only where it leads would say whether it is for a directory.
    /// </summary>
    [Fact]
    public void WhatIsHeldOrUnreadInAHiddenPlace_IsNotTold_AndNothingInItIsCounted()
    {
        using var temp = new TempDirectory();
        var (hidden, plain) = (temp.Combine("secrets", "in"), temp.Combine("src", "in"));
        var physical = new PhysicalFileSystem(new HarnessFactory().FilePermissions);
        var unreadable = new IsolatedFiles(new HeldThrough(physical, new Unreadable(hidden, plain)));
        var holding = new IsolatedFiles(new HeldThrough(physical, new Holding(hidden, plain)));
        var real = new HarnessFactory().FileSystem;
        var unread = new List<string>();

        temp.WriteFile(Path.Combine("secrets", "in", "key.env"), "key");
        temp.WriteFile(Path.Combine("src", "in", "app.cpp"), "main");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets"));
        Assert.Equal((7, 3), (real.DirectorySize(temp.Path), real.DirectorySize(temp.Combine("secrets"))));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Empty(unreadable.EnumerateReachableFiles(temp.Path, (directory, _) => unread.Add(directory)));
        Assert.Equal([plain], unread);
        Assert.Empty(holding.FindHeld(temp.Combine("way"), TestContext.Current.CancellationToken));
        Assert.Equal([plain], holding.FindHeld(temp.Path, TestContext.Current.CancellationToken).Select(entry => entry.Path));
        Assert.Equal((4, 4, 0, 0), (real.DirectorySize(temp.Path), real.DirectorySize(temp.Combine("src")), real.DirectorySize(temp.Combine("way")), real.DirectorySize(temp.Combine("none"))));
    }

    /// <summary>
    /// A directory another process removes while a list is below it is passed by while isolated, as one gone since it was
    /// listed is: every list and measure goes on, and holds what stands beside it. Red where the walk ends at a directory
    /// gone (IsolatedFiles.Below): an agent's search then failed over a directory that was not there any more.
    /// </summary>
    [Fact]
    public void ADirectoryThatGoesWhileAListIsBelowIt_IsPassedBy_WhileIsolated()
    {
        foreach (var asking in new Func<IsolatedFiles, string, int>[]
        {
            (files, tree) => files.EnumerateFiles(tree, recursive: true).Count(),
            (files, tree) => files.EnumerateWrittenFiles(tree).Count(),
            (files, tree) => files.EnumerateReachableFiles(tree, (_, _) => { }).Count(),
            (files, tree) => (int)files.DirectorySize(tree),
        })
        {
            using var temp = new TempDirectory();
            var tree = temp.Combine("tree");
            var going = Path.Combine(tree, "a", "b");

            Directory.CreateDirectory(Path.Combine(going, "c"));
            temp.WriteFile(Path.Combine("tree", "a", "k"), "k");
            temp.WriteFile(Path.Combine("tree", "z", "v"), "v");

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));
            var named = LinkPaths.Resolve(going);
            var native = new GoneWhileBelowNative(named, () => Directory.Delete(going, recursive: true));

            Assert.Equal(2, asking(new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), native)), tree));
            Assert.Equal(1, native.Done);
        }
    }

    /// <summary>
    /// What this process may not look up below a directory counts as nothing where the directory is added up while isolated,
    /// as it does in any other - a file in it, a directory in it that cannot be listed - while the directory itself, when it
    /// may not be looked at, is raised, as the whole file system raises it: a failed look is never a size of nothing. Red
    /// where the measure answers the directory's own failure as nothing.
    /// </summary>
    [Fact]
    public void WhatMayNotBeLookedUpBelowADirectory_CountsAsNothing_AndTheDirectoryItself_IsRaised_WhileIsolated()
    {
        using var temp = new TempDirectory();
        var refused = temp.WriteFile("refused.txt", "refused");
        var refusing = new Refusing(refused, temp.Combine("whole"));
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), refusing));

        temp.WriteFile("app.cpp", "main");
        temp.WriteFile(Path.Combine("whole", "app.cpp"), "main");

        using var held = TestIsolation.Hiding(temp.Combine("secrets"), temp.Combine("whole", "secrets"));

        Assert.Equal(4, files.DirectorySize(temp.Path));
        Assert.Equal(temp.Combine("whole"), Assert.Throws<UnauthorizedAccessException>(() => files.DirectorySize(temp.Combine("whole"))).Message);
        Assert.Contains(refused, refusing.Refused);
    }

    /// <summary>
    /// A directory whose open is refused while what it is may still be told - its standing read, no handle held to list it by -
    /// is raised as one that may not be read where it is added up while isolated, as the whole file system raises it: what
    /// it holds is never told to be nothing. Red where a directory that cannot be held is measured as nothing.
    /// </summary>
    [Fact]
    public void ADirectoryWhoseOpenIsRefused_WhileItsStandingReads_IsRaised_NeverMeasuredAsNothing_WhileIsolated()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("whole", "app.cpp"), "main");
        var files = new IsolatedFiles(new HeldThrough(
            new PhysicalFileSystem(new HarnessFactory().FilePermissions),
            new DssHarness.Tests.Refusing { Unpassed = "whole" }));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal(PathKind.Directory, files.KindOf(temp.Combine("whole")));
        Assert.Equal(
            $"Access to the path '{temp.Combine("whole")}' is denied.",
            Assert.Throws<UnauthorizedAccessException>(() => files.DirectorySize(temp.Combine("whole"))).Message);
    }

    /// <summary>
    /// What is asked of the machine is the path that was told, made whole by what it says alone: where the system would go up
    /// from what a link leads to, and so into a hidden place, the one that was told is asked about - and answered as what is
    /// there, a file of the tree's own by that name, never as what the system would reach.
    /// </summary>
    [Fact]
    public void WhatIsAskedOfTheMachine_IsThePathThatWasTold()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes each path whole before it follows a link.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var path = temp.Combine("way") + "/../key.env";

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        temp.WriteFile("key.env", "top");
        Directory.CreateDirectory(temp.Combine("secrets", "in"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("secrets", "in"));

        // The system goes up from where the link leads, into the hidden place. Asked of the system itself, by the path as told:
        // the runtime makes a path whole lexically before it opens one, and so reads the tree's own file ("top", measured on
        // .NET 10 Linux) - which is the point of the rule under test, that the tool asks about the path it was told.
        Assert.Equal("key", new PhysicalFileSystem(new HarnessFactory().FilePermissions).ReadAllText(path));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        // Asked of the path as told, made whole by what it says: the tree's own key.env, three bytes.
        Assert.Equal((true, PathKind.File, 3L), (files.FileExists(path), files.KindOf(path), files.StandingOf(path)?.Length));
        Assert.Equal("top", files.ReadAllText(path));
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

        using var held = PhaseIsolation.Enter(new ProcessIsolation(new PassThroughMechanism(), profile), WindowsDouble.Disks());

        foreach (var elsewhere in new[] { @"\\machine.invalid\other", @"\\other.invalid\share", @"\\?\UNC\machine.invalid\other", @"\\?\Mup\machine.invalid\share", @"\\?\GLOBALROOT\Device\Mup\machine.invalid\share" })
        {
            Assert.False(files.DirectoryExists(elsewhere));
        }

        Assert.Empty(asked.Of);

        // Its root is what is held, the one place taken as it is, by every spelling of the share.
        foreach (var own in new[] { @"\\machine.invalid\share", @"\\MACHINE.invalid\SHARE", @"\\?\UNC\machine.invalid\share", @"\\?\unc\machine.invalid\share" })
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
    /// Whether a place is hidden is never answered "not hidden" where the walk to it cannot tell where it leads: what the
    /// walk raised leaves as it raised it - here that the name the system keeps for a directory on the way cannot be asked,
    /// a short name or another spelling of a hidden one as far as the walk can tell - for the caller to take as hidden or
    /// refuse, naming it. Only links that lead round to each other lead nowhere, where nothing is hidden
    /// (<see cref="LinksThatLeadRound_AreNoFile_WhileIsolated"/>); a place beside, and a hidden one, are told as ever.
    /// </summary>
    [Fact]
    public void WhetherAPlaceIsHidden_IsRaised_WhereTheWalkToItCannotTellWhereItLeads()
    {
        using var temp = new TempDirectory();
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), new Unkept("kept")));

        temp.WriteFile(Path.Combine("kept", "key.env"), "key");
        Assert.False(files.IsHidden(temp.Combine("kept", "key.env")));

        using (TestIsolation.Hiding(temp.Combine("secrets")))
        {
            Assert.Equal(Unkept.Untold, Assert.Throws<IOException>(() => files.IsHidden(temp.Combine("kept", "key.env"))).Message);
            Assert.Equal(Unkept.Untold, Assert.Throws<IOException>(() => files.IsHidden(temp.Combine("kept"))).Message);
            Assert.False(files.IsHidden(temp.Combine("key.env")));
            Assert.True(files.IsHidden(temp.Combine("secrets", "key.env")));
        }
    }

    /// <summary>
    /// On Linux a directory this process may list but not search through hides from it whether a link is in it, which the
    /// system may follow for another: whether a place in it is hidden is raised while isolated, naming the directory and
    /// the name it may not look up - never answered "not hidden" (<see cref="WhetherAPlaceIsHidden_IsRaised_WhereTheWalkToItCannotTellWhereItLeads"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinux_WhetherAPlaceIsHidden_InADirectoryThisProcessMayNotSearch_IsRaised()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux holds a directory it may not search, to look a name up in it; macOS refuses the open itself.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var above = temp.Combine("unsearchable");
        var inside = temp.WriteFile(Path.Combine("unsearchable", "in"), "in");

        File.SetUnixFileMode(above, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(File.Exists(inside), "This user reads past a directory's permissions.");
            Assert.False(files.IsHidden(inside));

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));

            Assert.Equal(
                $"Where '{inside}' leads cannot be told past '{Path.Combine(LinkPaths.Resolve(temp.Path), "unsearchable")}', which is a directory this process may not look up 'in' in, so whether a link is there cannot be told.",
                Assert.Throws<UntoldPathException>(() => files.IsHidden(inside)).Message);
        }
        finally
        {
            File.SetUnixFileMode(above, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A place past which the walk cannot see - on Linux a directory this process may list but not search - is answered
    /// while isolated as the whole file system answers this process for the same place, by one contract: no file and no
    /// directory past it, nothing counted in a measure of what is past it, a link that leads through it no directory in a
    /// list; and what is there itself, and where it leads, raised by both, naming the place - never answered by the one and
    /// raised by the other.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinux_AnUntoldPlace_IsAnsweredWhileIsolated_AsTheWholeFileSystemAnswersIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux holds a directory it may not search, to look a name up in it; macOS refuses the open itself.");

        using var temp = new TempDirectory();
        var whole = new PhysicalFileSystem(new HarnessFactory().FilePermissions);
        var isolated = new IsolatedFiles(whole);
        var unsearchable = temp.Combine("unsearchable");
        var inside = temp.WriteFile(Path.Combine("unsearchable", "in.txt"), "in");
        var below = Directory.CreateDirectory(Path.Combine(unsearchable, "below")).FullName;
        var plain = temp.WriteFile(Path.Combine("listed", "plain.txt"), "plain");
        var through = temp.Combine("listed", "through");

        File.CreateSymbolicLink(through, below);
        File.SetUnixFileMode(unsearchable, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(File.Exists(inside), "This user reads past a directory's permissions.");

            var place = Path.Combine(LinkPaths.Resolve(temp.Path), "unsearchable");

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));

            Assert.Equal((place, place), (Assert.Throws<UntoldPathException>(() => whole.ResolveLinks(inside)).Place, Assert.Throws<UntoldPathException>(() => isolated.ResolveLinks(inside)).Place));
            Assert.Equal(place, Assert.Throws<UntoldPathException>(() => isolated.KindOf(inside)).Place);
            Assert.Throws<UnauthorizedAccessException>(() => whole.KindOf(inside));
            Assert.Equal((false, false), (whole.FileExists(inside), isolated.FileExists(inside)));
            Assert.Equal((false, false), (whole.DirectoryExists(below), isolated.DirectoryExists(below)));
            Assert.Throws<UnauthorizedAccessException>(() => whole.DirectorySize(below));
            Assert.Equal(place, Assert.Throws<UntoldPathException>(() => isolated.DirectorySize(below)).Place);
            Assert.Equal(
                [plain, through],
                whole.EnumerateFiles(temp.Combine("listed"), recursive: false).Order(StringComparer.Ordinal));
            Assert.Equal(
                [plain, through],
                isolated.EnumerateFiles(temp.Combine("listed"), recursive: false).Order(StringComparer.Ordinal));
        }
        finally
        {
            File.SetUnixFileMode(unsearchable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A directory this process may list and not search (mode <c>r--</c>), in which no name can be looked up - its
    /// <c>..</c> among them - never ends a walk that goes into it: the directory it is in is kept held while the walk is
    /// below it, so the walk comes back out and meets every entry past it, nothing below it entered; and a measure of the
    /// tree counts while isolated what the whole file system counts. Linux and macOS each list such a directory through
    /// the descriptor held, no name looked up in it, and go on past it alike.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatMayBeListedAndNotSearched_NeverEndsAWalk_NorAMeasureWhileIsolated()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user from searching it on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var whole = new PhysicalFileSystem(new HarnessFactory().FilePermissions);
        var isolated = new IsolatedFiles(whole);
        var (tree, closed) = ATreeWithADirectoryThatMayOnlyBeListed(temp);

        try
        {
            Assert.SkipWhen(File.Exists(Path.Combine(closed, "in.txt")), "This user reads past a directory's permissions.");

            var met = new List<string>();
            var entered = new List<string>();

            using (var top = HeldDirectory.Hold(HeldDirectory.SystemNative, tree, tree, make: false))
            {
                foreach (var step in HeldDirectory.Walk(top, (_, _) => true, TestContext.Current.CancellationToken))
                {
                    var relative = Path.Join(step.Relative, step.Entry.Said);

                    if (step.Kind == HeldWalkKind.Met)
                    {
                        met.Add(relative);
                    }
                    else if (step.Kind == HeldWalkKind.Entering)
                    {
                        entered.Add(relative);
                    }
                }
            }

            Assert.Contains("first.txt", met);
            Assert.Contains(Path.Join("after", "last.txt"), met);
            Assert.DoesNotContain(Path.Join("closed", "below"), entered);

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));

            Assert.Equal(whole.DirectorySize(tree), isolated.DirectorySize(tree));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// On Linux and macOS, which list a directory this process may not search, such a directory in a tree is listed while
    /// isolated as the whole file system lists it - its own files, and every file past it - never the list ended at it, as
    /// the walk comes back out of it (<see cref="ADirectoryThatMayBeListedAndNotSearched_NeverEndsAWalk_NorAMeasureWhileIsolated"/>):
    /// listed through the descriptor held, never by a name looked up in it, which the system would refuse.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatMayBeListedAndNotSearched_IsListedWhileIsolated_AsTheWholeFileSystemListsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user from searching it on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var whole = new PhysicalFileSystem(new HarnessFactory().FilePermissions);
        var isolated = new IsolatedFiles(whole);
        var (tree, closed) = ATreeWithADirectoryThatMayOnlyBeListed(temp);

        try
        {
            Assert.SkipWhen(File.Exists(Path.Combine(closed, "in.txt")), "This user reads past a directory's permissions.");

            var listed = whole.EnumerateReachableFiles(tree, (_, _) => { }).Order(StringComparer.Ordinal).ToList();

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));

            Assert.Contains(Path.Combine(closed, "in.txt"), listed);
            Assert.Contains(Path.Combine(tree, "after", "last.txt"), listed);
            Assert.Equal(listed, isolated.EnumerateReachableFiles(tree, (_, _) => { }).Order(StringComparer.Ordinal));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// On Linux and macOS a directory this process may pass through and not list (mode <c>--x</c>) is refused a listing while
    /// isolated as the whole file system refuses it, its access denied, naming the directory - never the link under
    /// <c>/proc</c> Linux lists the descriptor held by, nor a bad descriptor, which macOS answers a read of one held to
    /// search alone (<c>O_SEARCH</c>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatMayOnlyBePassedThrough_IsRefusedAListing_AsTheWholeFileSystemRefusesIt_NamingIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user from listing it on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var whole = new PhysicalFileSystem(new HarnessFactory().FilePermissions);
        var isolated = new IsolatedFiles(whole);
        var passed = temp.Combine("passed");
        temp.WriteFile(Path.Combine("passed", "file.txt"), "file");

        File.SetUnixFileMode(passed, UnixFileMode.UserExecute);

        try
        {
            var refusedWhole = Record.Exception(() => whole.EnumerateFiles(passed, recursive: false).ToList());

            Assert.SkipWhen(refusedWhole is null, "This process lists what it may not, as root does.");
            Assert.IsType<UnauthorizedAccessException>(refusedWhole);

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));

            var refused = Assert.Throws<UnauthorizedAccessException>(() => isolated.EnumerateFiles(passed, recursive: false).ToList());

            Assert.Contains($"{Path.DirectorySeparatorChar}passed'", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(passed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A tree whose directory <c>closed</c> this process may list and not search (mode <c>r--</c>), holding a file and a
    /// directory, beside a file and a directory past it: the tree and that directory. The caller gives its mode back.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static (string Tree, string Closed) ATreeWithADirectoryThatMayOnlyBeListed(TempDirectory temp)
    {
        temp.WriteFile(Path.Combine("tree", "first.txt"), "first");
        temp.WriteFile(Path.Combine("tree", "closed", "in.txt"), "in");
        temp.WriteFile(Path.Combine("tree", "after", "last.txt"), "the last");
        Directory.CreateDirectory(temp.Combine("tree", "closed", "below"));

        var closed = temp.Combine("tree", "closed");
        File.SetUnixFileMode(closed, UnixFileMode.UserRead);

        return (temp.Combine("tree"), closed);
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

    /// <summary>
    /// A blank path is held by no isolation: a path that is empty or whitespace names nothing a walk could judge. While
    /// isolation is held it is answered as the whole file system answers it - nothing is there, and what the whole refuses
    /// (an empty path, by the runtime) it refuses - and the held layer, which judges each name by handles, is asked of
    /// nothing: held, such a path would be walked to a root, and answer by that.
    /// </summary>
    [Fact]
    public void ABlankPath_IsAnsweredAsWithNothingHidden_AndNothingIsHeldForIt()
    {
        using var temp = new TempDirectory();
        var secret = temp.WriteFile("secret.env", "key");
        var asked = new Asking();
        var whole = new PhysicalFileSystem(new HarnessFactory().FilePermissions);
        var files = new IsolatedFiles(new HeldThrough(whole, asked));

        using (TestIsolation.Hiding(secret))
        {
            foreach (var blank in new[] { string.Empty, " ", "\t", "\n", " \t" })
            {
                // Answered as the whole file system answers: nothing is there; what the whole refuses, it refuses.
                Assert.Equal(AskedOf(() => whole.FileExists(blank)), AskedOf(() => files.FileExists(blank)));
                Assert.Equal(AskedOf(() => whole.DirectoryExists(blank)), AskedOf(() => files.DirectoryExists(blank)));
                Assert.Equal(AskedOf(() => whole.IsLink(blank)), AskedOf(() => files.IsLink(blank)));
                Assert.False(files.FileExists(blank));
                Assert.False(files.DirectoryExists(blank));
                Assert.False(files.IsHidden(blank));
            }

            // The runtime refuses an empty path outright, and so does the whole file system: no walk is asked to judge it.
            Assert.Equal(typeof(ArgumentException), AskedOf(() => files.IsLink(string.Empty)));
        }

        Assert.Empty(asked.Anchors);
        Assert.Empty(asked.ByName);
        Assert.Empty(asked.ByBytes);

        // What a question answered, or the type of exception it raised, so that two answers compare whatever they are.
        static object? AskedOf(Func<bool> question)
        {
            try
            {
                return question();
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return ex.GetType();
            }
        }
    }

    /// <summary>
    /// A link put in the place of a directory on the way as the walk takes it - to a hidden place, or on Windows to another
    /// machine, which nothing then reaches - is met by the pass that checks every place the walk took before it answers: the
    /// directory the walk took is no longer at its name, so whatever is asked through it is raised as moved while it was
    /// judged, and whether a file is there answered as no file, never read of the directory moved aside. No link to another
    /// machine is made on disk, not even to one that is not there: the link of that case leads to an empty directory of the
    /// test's own, and says a share only as the system is asked what it leads to, and a root on another machine is refused
    /// before anything is asked of it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkPutOnTheWayAsTheWalkTakesIt_IsRaisedAsMoved_NothingAnsweredOfIt(bool toAnotherMachine)
    {
        Assert.SkipWhen(toAnotherMachine && !OperatingSystem.IsWindows(), "Only Windows spells another machine in what a link says it leads to; see the case of a hidden place.");

        using var temp = new TempDirectory();
        var (way, moved) = (temp.Combine("way"), temp.Combine("moved"));
        var plain = temp.WriteFile(Path.Combine("way", "plain.txt"), "plain");
        var placed = LinkPaths.Resolve(way);

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        Directory.CreateDirectory(temp.Combine("empty"));

        var saying = new Saying(way, toAnotherMachine ? @"\\machine.invalid\share\way" : null);
        var swapping = new Swapping(saying);
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), swapping));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal(Moved(way), Asked(() => Assert.Throws<IOException>(() => files.EnumerateFiles(way, recursive: true).ToList()).Message));
        Assert.False(Asked(() => files.FileExists(plain)));
        Assert.Equal(Moved(plain), Asked(() => Assert.Throws<IOException>(() => files.StandingOf(plain)).Message));
        Assert.Equal(Moved(plain), Asked(() => Assert.Throws<IOException>(() => files.LastWriteTimeUtc(plain)).Message));
        Assert.Equal(Moved(plain), Asked(() => Assert.Throws<IOException>(() => files.ReadAllText(plain)).Message));

        // Asked once the link is there, it is what the walk meets: one that says another machine is hidden as it is spelt, and its root never held.
        Swap();
        Assert.Equal((false, PathKind.Link), (files.DirectoryExists(way), files.KindOf(way)));
        Assert.DoesNotContain(saying.Roots, root => root.StartsWith(@"\\", StringComparison.Ordinal));

        // What the walk raises where the directory it took is no longer at its name, as the path asked is told.
        string Moved(string asked) => $"Where '{asked}' leads cannot be told: '{placed}' moved while it was judged.";

        // The directory moved aside, and a link put in its place: to a hidden place, or to one that only says another machine.
        void Swap()
        {
            Directory.Move(way, moved);
            TestLinks.DirectoryLink(way, toAnotherMachine ? temp.Combine("empty") : temp.Combine("secrets"));
        }

        // The question asked with the link put on the way as the walk opened it to pass; the directory put back in its place after.
        T Asked<T>(Func<T> question)
        {
            swapping.Arm(way, Swap, afterThePass: false);

            try
            {
                return question();
            }
            finally
            {
                Assert.True(swapping.Swapped);
                TestLinks.RemoveDirectoryLink(way);
                Directory.Move(moved, way);
            }
        }
    }

    /// <summary>
    /// What is asked of a path is asked of what the walk to it judged and holds, never of the path again: where a link is put
    /// in the place of a directory on the way once the pass that checks every place the walk took has checked it - to a
    /// hidden place, or on Windows to another machine, which nothing then reaches - whether a file is there, how it stands and
    /// when it was written, and what the directory lists are what the directory that was judged holds; and where another file
    /// is put in the place of the one read once the pass has checked it, what is read is the file the walk opened. No link to
    /// another machine is made on disk, as in <see cref="ALinkPutOnTheWayAsTheWalkTakesIt_IsRaisedAsMoved_NothingAnsweredOfIt"/>.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsAsked_IsAskedOfWhatWasJudged_ThoughALinkIsPutOnTheWayOnceThePassHasCheckedIt(bool toAnotherMachine)
    {
        Assert.SkipWhen(toAnotherMachine && !OperatingSystem.IsWindows(), "Only Windows spells another machine in what a link says it leads to; see the case of a hidden place.");

        using var temp = new TempDirectory();
        var (way, moved, aside) = (temp.Combine("way"), temp.Combine("moved"), temp.Combine("aside.txt"));
        var plain = temp.WriteFile(Path.Combine("way", "plain.txt"), "plain");
        var written = File.GetLastWriteTimeUtc(plain);
        var secret = temp.WriteFile(Path.Combine("secrets", "key.env"), "key");

        Directory.CreateDirectory(temp.Combine("empty"));

        var saying = new Saying(way, toAnotherMachine ? @"\\machine.invalid\share\way" : null);
        var swapping = new Swapping(saying);
        var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), swapping));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal([plain], Asked(way, Swap, Back, () => files.EnumerateFiles(way, recursive: true).ToList()));
        Assert.True(Asked(way, Swap, Back, () => files.FileExists(plain)));
        Assert.Equal((5L, written), Asked(way, Swap, Back, () => files.StandingOf(plain) is { } standing ? (standing.Length, standing.Written) : default));
        Assert.Equal(written, Asked(way, Swap, Back, () => files.LastWriteTimeUtc(plain)));

        // The file read is opened before the pass, which checks it last: another put at its name then is never what is read.
        Assert.Equal("plain", Asked(plain, SwapTheFile, PutTheFileBack, () => files.ReadAllText(plain)));

        // Asked once the link is there, it is what the walk meets: one that says another machine is hidden as it is spelt, and its root never held.
        Swap();
        Assert.Equal((false, PathKind.Link), (files.DirectoryExists(way), files.KindOf(way)));
        Assert.DoesNotContain(saying.Roots, root => root.StartsWith(@"\\", StringComparison.Ordinal));

        // The directory moved aside, and a link put in its place: to a hidden place, or to one that only says another machine.
        void Swap()
        {
            Directory.Move(way, moved);
            TestLinks.DirectoryLink(way, toAnotherMachine ? temp.Combine("empty") : temp.Combine("secrets"));
        }

        void Back()
        {
            TestLinks.RemoveDirectoryLink(way);
            Directory.Move(moved, way);
        }

        // The file moved aside, open as it is, and a copy of the hidden one put at its name.
        void SwapTheFile()
        {
            File.Move(plain, aside);
            File.Copy(secret, plain);
        }

        void PutTheFileBack()
        {
            File.Delete(plain);
            File.Move(aside, plain);
        }

        // The question asked with the swap made as the pass has told the entry at 'at' from every other; put back after.
        T Asked<T>(string at, Action swap, Action back, Func<T> question)
        {
            swapping.Arm(at, swap, afterThePass: true);

            try
            {
                return question();
            }
            finally
            {
                Assert.True(swapping.Swapped);
                back();
            }
        }
    }

    /// <summary>
    /// On Linux and macOS a directory this process may pass through but not list is walked through while isolated, as the
    /// system walks it - held for searching alone, by <c>O_PATH</c> on Linux and <c>O_SEARCH</c> on macOS: what is in it is
    /// there. Windows passes one with no access to list it (<see cref="AFileOpenedSharingNothing_IsThere_WhileIsolated"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatMayOnlyBePassedThrough_IsWalkedThrough_OnLinuxAndMacOS()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user from listing it on Linux and macOS alone; see the test of a file opened sharing nothing.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var passed = temp.Combine("passed");
        var file = temp.WriteFile(Path.Combine("passed", "file.txt"), "file");

        File.SetUnixFileMode(passed, UnixFileMode.UserExecute);

        try
        {
            Assert.SkipWhen(Listable(passed), "This process lists what it may not, as root does.");

            using var held = TestIsolation.Hiding(temp.Combine("secrets"));

            Assert.Equal((true, PathKind.File, 4L), (files.FileExists(file), files.KindOf(file), files.StandingOf(file)?.Length));
            Assert.Equal("file", files.ReadAllText(file));
        }
        finally
        {
            File.SetUnixFileMode(passed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        static bool Listable(string directory)
        {
            try
            {
                _ = Directory.GetFileSystemEntries(directory);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A file another program holds sharing nothing of it is there while isolated, and stands as it does, and is listed: a
    /// walk asks nothing of a file that its sharing refuses.
    /// </summary>
    [Fact]
    public void AFileOpenedSharingNothing_IsThere_WhileIsolated()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var file = temp.WriteFile(Path.Combine("dir", "held.txt"), "held");

        using var holder = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal((true, PathKind.File, 4L), (files.FileExists(file), files.KindOf(file), files.StandingOf(file)?.Length));
        Assert.Equal([file], files.EnumerateFiles(temp.Combine("dir"), recursive: false));
    }

    /// <summary>
    /// On Linux and macOS, where a listing says nothing of what a link is for, a link in a list is told by where it leads,
    /// walked as any path is: one to a directory is a directory, one to anything else or to nothing a file - and one to a
    /// hidden place is in no list, so nothing tells whether a directory or a file is there. Windows lists a link as it says
    /// it is (<see cref="WhatIsHidden_IsInNoList"/>).
    /// </summary>
    [Fact]
    public void ALinkInAList_IsToldByWhereItLeads_AndOneToAHiddenPlaceIsInNoList()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A link on Windows says itself whether it is for a directory; see the test of what no list holds.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var note = temp.WriteFile(Path.Combine("plain", "note.txt"), "note");
        var tree = temp.Combine("tree");

        temp.WriteFile(Path.Combine("secrets", "key.env"), "key");
        Directory.CreateDirectory(tree);
        Directory.CreateSymbolicLink(Path.Combine(tree, "dir"), temp.Combine("plain"));
        File.CreateSymbolicLink(Path.Combine(tree, "file"), note);
        File.CreateSymbolicLink(Path.Combine(tree, "gone"), temp.Combine("none"));
        Directory.CreateSymbolicLink(Path.Combine(tree, "hidden"), temp.Combine("secrets"));
        File.CreateSymbolicLink(Path.Combine(tree, "key"), temp.Combine("secrets", "key.env"));

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal([Path.Combine(tree, "file"), Path.Combine(tree, "gone")], files.EnumerateFiles(tree, recursive: true).Order(StringComparer.Ordinal));
        Assert.Equal([Path.Combine(tree, "dir")], files.EnumerateDirectories(tree));
        Assert.Equal([Path.Combine(tree, "dir")], files.EnumerateDirectoryLinks(tree));
        Assert.Equal(Encoding.UTF8.GetByteCount(note) + Encoding.UTF8.GetByteCount(temp.Combine("none")), files.DirectorySize(tree));
    }

    /// <summary>A file system that says which paths it was asked of: by a path, or by what a walk of one holds.</summary>
    private sealed class Asked : HeldThrough
    {
        private readonly Recording _native;

        public Asked()
            : this(new Recording())
        {
        }

        private Asked(Recording native)
            : base(new PhysicalFileSystem(new HarnessFactory().FilePermissions), native)
            => _native = native;

        public List<string> Of => _native.Of;

        public override bool FileExists(string path) => base.FileExists(_native.Add(path));

        public override bool DirectoryExists(string path) => base.DirectoryExists(_native.Add(path));

        public override PathKind KindOf(string path) => base.KindOf(_native.Add(path));

        public override bool IsLink(string path) => base.IsLink(_native.Add(path));

        public override FileStanding? StandingOf(string path) => base.StandingOf(_native.Add(path));

        public override string ResolveLinks(string path) => base.ResolveLinks(_native.Add(path));

        public override string FinalPathAt(string directory) => base.FinalPathAt(_native.Add(directory));

        public override Stream OpenRead(string path) => base.OpenRead(_native.Add(path));

        public override DateTime LastWriteTimeUtc(string path) => base.LastWriteTimeUtc(_native.Add(path));

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => base.EnumerateFiles(_native.Add(path), recursive);
    }

    /// <summary>This system's way of acting on held directories, keeping each path it was asked of.</summary>
    private sealed class Recording : PassThroughNative
    {
        public List<string> Of { get; } = [];

        public override SafeFileHandle OpenAnchor(string path) => base.OpenAnchor(Add(path));

        public override SafeFileHandle? OpenStraight(SafeFileHandle root, string below, string path) => base.OpenStraight(root, below, Add(path));

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
        {
            Add(path.Text);

            return base.OpenToPass(parent, name, path);
        }

        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => base.OpenDirectory(parent, name, Add(path));

        public override PathKind KindOf(SafeFileHandle parent, string name, string path) => base.KindOf(parent, name, Add(path));

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path) => base.Entries(directory, Add(path));

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path) => base.OpenFile(parent, name, Add(path));

        public override LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path)
        {
            Add(path.Text);

            return base.LinkAt(parent, name, path);
        }

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => base.StandingAt(parent, name, Add(path));

        public override string NameAt(SafeFileHandle parent, string name, string path) => base.NameAt(parent, name, Add(path));

        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path)
        {
            Add(path.Text);

            return base.KeptNameAt(parent, name, path);
        }

        public override HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => base.HeldAt(parent, name, isDirectory, Add(path));

        public string Add(string path)
        {
            Of.Add(path);

            return path;
        }
    }

    /// <summary>This system's way of acting on held directories, but that it may not list the directories the test names.</summary>
    private sealed class Unreadable(params string[] unread) : PassThroughNative
    {
        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
            => unread.Contains(path) ? throw new IOException(path) : base.Entries(directory, path);
    }

    /// <summary>This system's way of acting on held directories, but that it says another program holds the entries the test names, on every system.</summary>
    private sealed class Holding(params string[] held) : PassThroughNative
    {
        public override bool TellsHolds => true;

        public override HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path)
            => held.Contains(path) ? new HeldEntry(path, "held") : base.HeldAt(parent, name, isDirectory, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it may not look up the files the test names, nor list the
    /// directories: a listing says nothing of how such a file stands, so it is asked.
    /// </summary>
    private sealed class Refusing(params string[] refused) : PassThroughNative
    {
        /// <summary>Each the test names that was asked how it stands, and refused.</summary>
        public List<string> Refused { get; } = [];

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
        {
            if (refused.Contains(path))
            {
                Refused.Add(path);
                throw new UnauthorizedAccessException(path);
            }

            return base.StandingAt(parent, name, path);
        }

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
            => refused.Contains(path)
                ? throw new UnauthorizedAccessException(path)
                : [.. base.Entries(directory, path).Select(entry => refused.Contains(Path.Join(path, entry.Name)) ? entry with { Standing = null } : entry)];
    }

    /// <summary>A file system in which nothing is anywhere, that asks no machine, and says which places it was asked of, or to hold.</summary>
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

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Of.Add(anchor);

            throw new DirectoryNotFoundException(anchor);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that once armed, a swap runs once: as soon as the place it was
    /// armed at is opened to pass through it - as the walk takes it - or as soon as that entry is told from every other
    /// without opening it, which the walk asks of nothing and its checking pass asks of each place last - once the pass has
    /// checked it. Every other call is passed on to <paramref name="system"/>.
    /// </summary>
    /// <param name="system">The way every call is passed on to; this system's own where left out.</param>
    private sealed class Swapping(IHeldNative? system = null) : PassThroughNative(system)
    {
        private (string At, Action Swap, bool AfterThePass)? _armed;

        /// <summary>Whether it ran since it was last armed.</summary>
        public bool Swapped { get; private set; }

        /// <summary>
        /// Has <paramref name="swap"/> run as soon as <paramref name="at"/> is next opened to pass through it or to begin a look at, or where
        /// <paramref name="afterThePass"/> says so, as soon as it is next told from every other without opening it.
        /// </summary>
        public void Arm(string at, Action swap, bool afterThePass) => (_armed, Swapped) = ((at, swap, afterThePass), false);

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
        {
            var opened = base.OpenToPass(parent, name, path);

            Swap(path, afterThePass: false);
            return opened;
        }

        public override SafeFileHandle? OpenStraight(SafeFileHandle root, string below, string path)
        {
            var opened = base.OpenStraight(root, below, path);

            Swap(WalkedPath.Whole(path), afterThePass: false);
            return opened;
        }

        public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path)
        {
            var identity = base.EntryIdentityOf(parent, name, path);

            Swap(path, afterThePass: true);
            return identity;
        }

        private void Swap(WalkedPath path, bool afterThePass)
        {
            if (_armed is { } armed && armed.AfterThePass == afterThePass && path.Text == armed.At)
            {
                (_armed, Swapped) = (null, true);
                armed.Swap();
            }
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the link at <paramref name="at"/> says it leads to
    /// <paramref name="elsewhere"/> where that is given, as it is asked what it leads to - wherever it leads on disk, which
    /// is never another machine. Each root it is asked to hold is kept, and one on another machine is refused before anything
    /// is asked of it: no test reaches one, whatever the code under test does. Where <paramref name="home"/> is given, every
    /// root but it is refused, a drive letter's among them; where <paramref name="nowhere"/> is, no directory under it is
    /// passed through, each attempt kept.
    /// </summary>
    /// <param name="at">The link that says it leads elsewhere.</param>
    /// <param name="elsewhere">What it says it leads to, as <paramref name="kind"/> says; null to say what it does on disk.</param>
    /// <param name="home">The one root to hold, the test's own volume; null to hold each but a share's.</param>
    /// <param name="nowhere">A place nothing of which may be reached, the place itself among it, as <c>/proc</c> is another process's; null for none.</param>
    /// <param name="kind">What <paramref name="elsewhere"/> is: a whole path, or one from the link's directory by its parents.</param>
    private sealed class Saying(string at, string? elsewhere, string? home = null, string? nowhere = null, LinkTargetKind kind = LinkTargetKind.Whole) : PassThroughNative
    {
        /// <summary>Each root this was asked to hold, by its path.</summary>
        public List<string> Roots { get; } = [];

        /// <summary>Each directory under the place nothing of which may be reached that this was asked to pass through, by its path.</summary>
        public List<string> Passes { get; } = [];

        public override SafeFileHandle OpenAnchor(string path)
        {
            Roots.Add(path);

            // Spelt as Windows spells a share: by its text alone, so that nothing the code under test decides can reach a machine.
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || (home is not null && !string.Equals(path, home, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DirectoryNotFoundException($"'{path}' is on another machine, which no test holds.");
            }

            return base.OpenAnchor(path);
        }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
        {
            if (nowhere is not null && (path.Text == nowhere || path.Text.StartsWith(nowhere + "/", StringComparison.Ordinal)))
            {
                Passes.Add(path.Text);

                throw new IOException($"'{path.Text}' is a place no test reaches.");
            }

            return base.OpenToPass(parent, name, path);
        }

        public override LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path)
        {
            var said = base.LinkAt(parent, name, path);

            return path.Text == at && elsewhere is not null && said is not null ? new LinkTarget(elsewhere, kind) : said;
        }
    }

    /// <summary>
    /// On Windows a link that says a drive letter the user mapped to a share leads where nothing is told, and the letter's
    /// root is never held: to hold it would open the share, as the user, outside the isolation. The link on disk leads to an
    /// empty directory of the test's own and says the letter only as the system is asked what it leads to; what the letter's
    /// device is, is asked of a double, and a root but the test's own volume is refused before anything is asked of it. A
    /// letter of a volume of this machine is followed as any path is: its root is asked for, and nothing is there.
    /// The double says the test's own drive is a disk's, as the system does; a letter it answers nothing for is another
    /// machine's, and the tree of the test would be hidden before a root was held.
    /// </summary>
    /// <param name="linked">What the letter's device is linked to: a redirector's, or a disk's.</param>
    /// <param name="mapped">Whether the letter is mapped to a share.</param>
    [Theory]
    [InlineData(@"\Device\LanmanRedirector\;Z:0\machine.invalid\share", true)]
    [InlineData(@"\Device\HarddiskVolume9", false)]
    public void ALinkThatSaysADriveLetter_LeadsWhereNothingIsTold_WhereTheLetterIsMappedToAShare(string linked, bool mapped)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a drive letter in what a link says it leads to; see SpeltPathTests.ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks.");

        using var temp = new TempDirectory();
        var way = temp.Combine("way");
        Directory.CreateDirectory(temp.Combine("empty"));
        TestLinks.DirectoryLink(way, temp.Combine("empty"));

        try
        {
            var home = Path.GetPathRoot(temp.Path)!;
            var saying = new Saying(way, @"Z:\way", home);

            // The test's own drive is a disk's, as the system would say; a letter the double answers nothing for is another
            // machine's. The double is the held isolation's, the one every path read while it is held is judged by.
            var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), saying));

            using var held = TestIsolation.Hiding(new WindowsDouble { Devices = { ["Z:"] = linked, [home[..2]] = @"\Device\HarddiskVolume3" } });

            // Each question holds the tree's root - held, held again to walk back the name the system gives it, and again by
            // the pass that checks what the walk took - and no other but the letter's: never asked for where it is mapped to
            // a share, asked for - and refused by the double - where it is a volume's.
            Assert.False(files.DirectoryExists(way));
            Assert.Equal(mapped ? [home] : [home, @"Z:\"], saying.Roots.Distinct(StringComparer.Ordinal));

            saying.Roots.Clear();
            Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(way, recursive: true).ToList());
            Assert.Equal(mapped ? [home] : [home, @"Z:\"], saying.Roots.Distinct(StringComparer.Ordinal));
            Assert.Empty(saying.Passes);
        }
        finally
        {
            TestLinks.RemoveDirectoryLink(way);
        }
    }

    /// <summary>
    /// On Linux a link that says a path under <c>/proc</c> - another process's environment, or this tool's own - leads where
    /// nothing is told, and nothing under it is passed through: the kernel's file systems are a device's. The link on disk
    /// leads to an empty directory of the test's own and says the path only as the system is asked what it leads to; the
    /// double refuses any passing into <c>/proc</c> and keeps each attempt, so no test reaches a real process's files.
    /// </summary>
    [Fact]
    public void OnLinux_ALinkThatSaysProc_LeadsWhereNothingIsTold_AndNothingUnderProcIsReached()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux mounts /proc; see HiddenPlacesTests.OnLinux_APathUnderProcOrSys_IsADevices_AndIsFollowedNowhere.");

        using var temp = new TempDirectory();
        var way = temp.Combine("way");
        Directory.CreateDirectory(temp.Combine("empty"));
        TestLinks.DirectoryLink(way, temp.Combine("empty"));

        try
        {
            var saying = new Saying(way, "/proc/1/environ", home: "/", nowhere: "/proc");
            var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), saying));

            using var held = TestIsolation.Hiding();

            Assert.False(files.DirectoryExists(way));
            Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(way, recursive: true).ToList());

            // Nothing under /proc was passed through, and no root but this one was asked for.
            Assert.Empty(saying.Passes);
            Assert.Equal(["/"], saying.Roots.Distinct(StringComparer.Ordinal));
        }
        finally
        {
            TestLinks.RemoveDirectoryLink(way);
        }
    }

    /// <summary>
    /// On Linux a link that says a path under <c>/proc</c> by its parents - <c>../../../proc/1/environ</c>, from wherever
    /// the link is - leads where nothing is told, and nothing under it is passed through, as one that says it whole does
    /// (<see cref="OnLinux_ALinkThatSaysProc_LeadsWhereNothingIsTold_AndNothingUnderProcIsReached"/>): a whole path is
    /// refused as the walk begins, and each step of a relative one is judged as it comes, so the <c>proc</c> step is hidden
    /// before anything under it is passed through. The link on disk leads to an empty directory of the test's own and says
    /// the path only as the system is asked what it leads to; the double refuses any passing into <c>/proc</c> and keeps
    /// each attempt, so no test reaches a real process's files.
    /// </summary>
    [Fact]
    public void OnLinux_ALinkThatSaysProc_ByItsParents_LeadsWhereNothingIsTold_AndNothingUnderProcIsReached()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux mounts /proc; see HiddenPlacesTests.OnLinux_APathUnderProcOrSys_IsADevices_AndIsFollowedNowhere.");

        using var temp = new TempDirectory();
        var way = temp.Combine("way");
        Directory.CreateDirectory(temp.Combine("empty"));
        TestLinks.DirectoryLink(way, temp.Combine("empty"));

        try
        {
            // From the link's directory up to the root, one parent for each name of the test's own directory, then down.
            var parents = string.Join("/", Enumerable.Repeat("..", Path.GetRelativePath("/", temp.Path).Split(Path.DirectorySeparatorChar).Length));
            var saying = new Saying(way, parents + "/proc/1/environ", home: "/", nowhere: "/proc", kind: LinkTargetKind.Relative);
            var files = new IsolatedFiles(new HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), saying));

            using var held = TestIsolation.Hiding();

            Assert.False(files.DirectoryExists(way));
            Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(way, recursive: true).ToList());

            // Nothing under /proc was passed through, and no root but this one was asked for.
            Assert.Empty(saying.Passes);
            Assert.Equal(["/"], saying.Roots.Distinct(StringComparer.Ordinal));
        }
        finally
        {
            TestLinks.RemoveDirectoryLink(way);
        }
    }

    /// <summary>This system's way of acting on held directories, but that it opens what <paramref name="open"/> gives for the file <paramref name="swapped"/>.</summary>
    private sealed class Opening(string swapped, Func<SafeFileHandle> open) : PassThroughNative
    {
        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path) => path == swapped ? open() : base.OpenFile(parent, name, path);
    }

    /// <summary>
    /// This system's file system, save that it says the system opens every place elsewhere (<see cref="At"/>): so what the
    /// whole file system answers of where a place opens is told apart from what a held view's walk reaches.
    /// </summary>
    private sealed class OpensElsewhere() : PassThroughFileSystem(new PhysicalFileSystem(new HarnessFactory().FilePermissions))
    {
        /// <summary>Where this says the system opens <paramref name="path"/>.</summary>
        /// <param name="path">The place asked.</param>
        public static string At(string path) => $"{path}.elsewhere";

        public override string? OpensAt(string path) => At(path);
    }

    /// <summary>
    /// A file system whose links lead from <paramref name="from"/> to <paramref name="to"/> as it is asked to follow them, as
    /// one put on the way after the walk to it would: what is held there is named so too.
    /// </summary>
    /// <param name="from">The path whose links lead elsewhere.</param>
    /// <param name="to">Where.</param>
    private sealed class Leading(string from, string to) : HeldThrough(new PhysicalFileSystem(new HarnessFactory().FilePermissions), new Renaming(from, to))
    {
        public override string FinalPathAt(string directory) => directory == from ? to : base.FinalPathAt(directory);

        public override string ResolveLinks(string path) => path == from ? to : base.ResolveLinks(path);
    }

    /// <summary>This system's way of acting on held directories, but that the name a directory keeps for each entry <paramref name="entry"/> cannot be asked.</summary>
    /// <param name="entry">The entry's name, in whichever directory it is.</param>
    private sealed class Unkept(string entry) : PassThroughNative
    {
        /// <summary>What asking it raises.</summary>
        public const string Untold = "The name kept for this entry cannot be asked.";

        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path)
            => string.Equals(name, entry, StringComparison.Ordinal) ? throw new IOException(Untold) : base.KeptNameAt(parent, name, path);
    }

    /// <summary>This system's way of acting on held directories, but that it names what it reached by <paramref name="from"/> as <paramref name="to"/>.</summary>
    private sealed class Renaming(string from, string to) : PassThroughNative
    {
        public override string NameAt(SafeFileHandle parent, string name, string path) => path == from ? to : base.NameAt(parent, name, path);

        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => path.Text == from ? to : base.FinalPathOf(handle, path);
    }
}
