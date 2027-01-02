using System.Globalization;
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

    private const string NotUtf8 = "a name that is no UTF-8, as the system gave it: taken nothing of it, as no name the system takes for it can be told";

    private const string HiddenPlace = "a hidden place, which the work is shown nothing of";

    private const string LinkWhole = "a link by a whole path, which git over the mirror would follow out of it";

    private const string LinkOut = "a link that leads above the tree's root or into the tree's own .git";

    private const string LinkThrough = "a link that leads through another link, which could lead git out of the mirror's work tree";

    private const string GitFileOut = "a .git file that leads git out of the mirror's work tree: by an absolute path, above the tree's root, into the tree's own .git, or through a link";

    private const string GitFileElsewhere = "a .git file that names a git directory not named .git, which the mirror holds by no git directory's rules: git would follow its commondir wherever it leads";

    private const string GitLinkOut = "a .git that is a link, which git would follow to whatever it leads to, judged by no git directory's rules";

    private const string OwnPlace = "the tree's git directory, or the mirror's own place, which no walk of the mirror enters";

    private const string CopiedWhy = "copied by its bytes, and again whenever it changes, for the system refused a hard link of it: linkat refused";

    private const string GitPointer = "a git directory's file that would lead git elsewhere or give it a configuration the tool did not make: config.worktree, commondir and gitdir are no file of a repository of its own";

    private const string OthersOut = "a submodule's or a linked worktree's, of a repository whose git directory the work writes: the mirror holds none of them - a submodule is asked over a mirror of its own, and no question in a linked worktree";

    private const string RemotesOut = "a git directory's remote recorded the old way (in remotes or branches), which names a place, and git over the mirror is given none";

    private const string GitLink = "a link in a git directory, which git writes none of: the tool follows no link there";

    /// <summary>
    /// The mirror holds the tree's entries as the very files, told by their identity, and the tree's own .git as a link to the
    /// mirror of the tree's git directory, beside the work tree in the mirror's place: so a program asked over it reads what
    /// the tree holds. Let go, the mirror is gone - its place kept,
    /// empty, as the isolation seals that directory by what it is - and the tree is as it was. The tree's own .git is not mirrored - the mirror is made inside it, so a mirror that walked into it
    /// would walk into its own place for ever, each level under the last: the test's way of acting counts the steps a walk
    /// takes and stops at a bound of its own, as the hang tests give themselves a time limit (<see cref="Bounded"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AMirror_HoldsTheTreesEntries_AsTheVeryFiles_AndItsGitAsALinkToTheMirrorOfTheTrees()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "top.txt", "top");
        Write(temp, "d/a.txt", "a");
        Write(temp, "d/e/b.txt", "b");

        using (var mirror = Hold(tree, place, native: new Bounded(64)))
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

            Assert.Equal(Path.Combine(place, "git"), new FileInfo(Path.Combine(place, "tree", GitFile.Name)).LinkTarget);
            Assert.Equal(Path.Combine(place, "git"), mirror.GitPath);
            Assert.Equal(mirror.GitPath, mirror.GitDirectoryPath);
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(place));
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "d", "a.txt")));
    }

    /// <summary>
    /// A .git directory at the tree's root that is not the git directory the mirror is made for - the work's, put where a
    /// linked worktree's .git file stood - is never mirrored, though nothing tells it from any directory but its name: the
    /// mirror's own .git, a link to the mirror of that git directory - the linked worktree's record in the mirror of its
    /// common one - stands in its place, so git over the mirror reads the pinned git directory and nothing of what the work
    /// wrote there. A walk that entered it would remove that link for a directory of the work's configuration.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADotGitDirectoryAtTheRoot_ThatIsNotTheGitDirectory_IsNeverMirrored_TheMirrorsOwnLinkStandsInItsPlace()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var common = temp.Combine("main", ".git");
        var gitDirectory = Path.Combine(common, "worktrees", "tree");
        var place = Path.Combine(gitDirectory, "dssharness-mirror");
        Directory.CreateDirectory(gitDirectory);
        Write(temp, "top.txt", "top");
        Write(temp, ".git/config", "[core]\n\tfsmonitor = run-me\n");

        using (var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, gitDirectory, place, commonDirectory: common))
        {
            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(place));
            Assert.Empty(mirror.LeftOut);
            Assert.Equal(Path.Combine(place, "git", "worktrees", "tree"), mirror.GitDirectoryPath);
            Assert.Equal(mirror.GitDirectoryPath, new FileInfo(Path.Combine(place, "tree", GitFile.Name)).LinkTarget);
        }

        Assert.Equal("[core]\n\tfsmonitor = run-me\n", File.ReadAllText(Path.Combine(tree, ".git", "config")));
    }

    /// <summary>
    /// A repository of its own below the root - a directory holding a .git directory, as an orchestrator's agent's below the
    /// main checkout - is held as any directory is, its files and its git directory both, so the tree's git lists its files
    /// and takes it for the repository it is. Its git directory is never held as the work wrote what would lead git elsewhere
    /// or run what the work configured: its configuration is made by the tool of the keys that run nothing and name no place -
    /// an include followed in its place; a file-system monitor, a filter and a remote dropped; its alternates kept only where
    /// they name a pinned repository's objects, as a copy the tool made; a worktree's own files, the git directories of its
    /// submodules and linked worktrees, and each remote recorded the old way left out and said - the directories that record
    /// those held, empty, as git's templates make them; and a mirror's place in it passed in silence, never walked.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ARepositoryOfItsOwnBelow_IsHeld_ItsConfigurationMadeByTheTool_AndWhatLeadsElsewhereLeftOut()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var elsewhere = Path.Combine(temp.Path, "elsewhere", "objects");
        Write(temp, "inner/file.txt", "f");
        Write(temp, "inner/.git/HEAD", "ref: refs/heads/main\n");
        Write(temp, "inner/.git/config", "[core]\n\tbare = false\n\tfsmonitor = run-me\n[include]\n\tpath = more.inc\n[filter \"x\"]\n\tclean = run-me\n[remote \"origin\"]\n\turl = /elsewhere\n");
        Write(temp, "inner/.git/more.inc", "[user]\n\tname = N\n");
        Write(temp, "inner/.git/commondir", ".");
        Write(temp, "inner/.git/config.worktree", "[core]\n\tworktree = /elsewhere\n");
        Write(temp, "inner/.git/gitdir", "/elsewhere/.git");
        Write(temp, "inner/.git/modules/sub/config", "[core]\n\tfsmonitor = run-me\n");
        Write(temp, "inner/.git/worktrees/w/gitdir", "/elsewhere/.git");
        Write(temp, "inner/.git/remotes/origin", "URL: /elsewhere\n");
        Directory.CreateDirectory(Path.Combine(tree, "inner", ".git", "branches"));
        Write(temp, "inner/.git/objects/info/alternates", elsewhere + "\n");
        Write(temp, "inner/.git/dssharness-mirror/tree/x.txt", "x");

        using (var mirror = Hold(tree, place))
        {
            mirror.Sync(Token);

            Assert.Equal(["inner/.git/HEAD", "inner/.git/config", "inner/.git/more.inc", "inner/file.txt"], Mirror(place));
            Assert.Equal("[core]\n\tbare = \"false\"\n[user]\n\tname = \"N\"\n", File.ReadAllText(Path.Combine(mirror.Path, "inner", ".git", "config")));
            Assert.Equal(Identity(Path.Combine(tree, "inner"), "file.txt"), Identity(Path.Combine(mirror.Path, "inner"), "file.txt"));
            Assert.True(Directory.Exists(Path.Combine(mirror.Path, "inner", ".git", "branches")));
            Assert.True(Directory.Exists(Path.Combine(mirror.Path, "inner", ".git", "remotes")));
            Assert.False(Directory.Exists(Path.Combine(mirror.Path, "inner", ".git", "dssharness-mirror")));
            Assert.Equal(
                [
                    ("inner/.git/commondir", GitPointer),
                    ("inner/.git/config.worktree", GitPointer),
                    ("inner/.git/gitdir", GitPointer),
                    ("inner/.git/modules", OthersOut),
                    ("inner/.git/objects/info/alternates", $"a git directory's alternates the tool keeps no copy of: it names '{elsewhere}', no pinned repository's object directory"),
                    ("inner/.git/remotes/origin", RemotesOut),
                    ("inner/.git/worktrees", OthersOut),
                ],
                Sorted(mirror.LeftOut));
        }

        // Alternates that name a pinned repository's objects alone: a copy the tool made, each named whole.
        using (var pinned = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, objects: () => [new GitObjectStore(elsewhere, temp.Combine("elsewhere"), Written: false)]))
        {
            pinned.Sync(Token);

            var alternates = Path.Combine(pinned.Path, "inner", ".git", "objects", "info", "alternates");
            Assert.Equal(elsewhere + "\n", File.ReadAllText(alternates));
            Assert.NotEqual(Identity(Path.Combine(tree, "inner", ".git", "objects", "info"), "alternates"), Identity(Path.Combine(pinned.Path, "inner", ".git", "objects", "info"), "alternates"));
            Assert.DoesNotContain(pinned.LeftOut, left => left.Path == "inner/.git/objects/info/alternates");
        }
    }

    /// <summary>
    /// A tree's own git directory the work writes - a repository of its own below a pinned tree - is mirrored beside the
    /// mirror's work tree, whose own .git leads to it (<see cref="TreeMirror.SyncGit"/>, <see cref="TreeMirror.Hold"/>'s
    /// gitMirrored): its files by their inodes, its configuration made by the tool; each .git file in its work tree, a
    /// submodule's or a linked worktree's, is left out and said, as the tool mirrors none of a repository whose git directory
    /// the work writes. A command that rewrites the made configuration has that said, and never carried to the tree, while
    /// what else it wrote in the git directory is, through its lock as git's own protocol has it; and an include that leads
    /// into a hidden place leaves the configuration out, said, nothing of the hidden file read.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ATreesOwnGitDirectoryTheWorkWrites_IsHeldAsADirectory_ItsMadeConfigurationNeverCarriedBack()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, _) = Scene(temp);
        var configuration = "[core]\n\tbare = false\n\thooksPath = /elsewhere\n";
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", configuration);
        Write(temp, "sub/.git", "gitdir: ../.git/modules/sub\n");
        Write(temp, "a.txt", "a");
        var outer = temp.Combine("outer");
        Directory.CreateDirectory(outer);
        var place = Path.Combine(outer, "dssharness-mirror");
        var files = new HarnessFactory().FileSystem;

        using (var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(files, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, gitMirrored: true))
        {
            mirror.SyncGit(Token);
            mirror.Sync(Token);

            var git = Path.Combine(place, "git");
            Assert.Equal(["a.txt"], Mirror(place));
            Assert.Equal(["HEAD", "config"], GitMirror(place));
            Assert.Equal(git, new FileInfo(Path.Combine(mirror.Path, ".git")).LinkTarget);
            Assert.Equal(Identity(Path.Combine(tree, ".git"), "HEAD"), Identity(git, "HEAD"));
            Assert.Equal("[core]\n\tbare = \"false\"\n", File.ReadAllText(Path.Combine(git, "config")));
            Assert.True(mirror.ConfigurationMade);
            Assert.Equal([("sub/.git", OthersOut)], Sorted(mirror.LeftOut));

            // As git config rewrites the configuration, and a command writes a file of git's own beside it.
            var baseline = mirror.Listed(Token);
            Replaced(Path.Combine(git, "config"), "[core]\n\tbare = true\n");
            File.WriteAllText(Path.Combine(git, "ORIG_HEAD"), "0000\n");

            Assert.Equal([new LeftOutOf(".git/config", "a file the tool made in the mirror, in place of the work's, which git rewrote or removed: the tree's is left as it is")], mirror.SyncBack(baseline));
            Assert.Equal(configuration, File.ReadAllText(Path.Combine(tree, ".git", "config")));
            Assert.Equal("0000\n", File.ReadAllText(Path.Combine(tree, ".git", "ORIG_HEAD")));
            Assert.Equal(Identity(git, "ORIG_HEAD"), Identity(Path.Combine(tree, ".git"), "ORIG_HEAD"));
            Assert.Equal(PathKind.None, Kind(Path.Combine(tree, ".git"), "ORIG_HEAD.lock"));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(place));

        // An include into a hidden place.
        var secret = temp.Combine("secret");
        Directory.CreateDirectory(secret);
        File.WriteAllText(Path.Combine(secret, "inc"), "[user]\n\tname = S\n");
        File.WriteAllText(Path.Combine(tree, ".git", "config"), $"[core]\n\tbare = false\n[include]\n\tpath = {Path.Combine(secret, "inc")}\n");

        using (var hiding = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(files, WindowsDouble.Disks(), [new IsolatedPath(secret, Directory: true)]), tree, Path.Combine(tree, ".git"), place, gitMirrored: true))
        {
            hiding.SyncGit(Token);
            hiding.Sync(Token);

            Assert.False(File.Exists(Path.Combine(place, "git", "config")));
            Assert.Equal(
                [
                    (".git/config", $"a git directory's configuration the tool could not read as git does: '{Path.Combine(secret, "inc")}' leads into a hidden place, which the tool reads nothing of"),
                    ("sub/.git", OthersOut),
                ],
                Sorted(hiding.LeftOut));
        }
    }

    /// <summary>
    /// For the <c>.git</c> file of a linked worktree of the tree's own repository, whose record stands and names it back, the
    /// mirror holds an empty git directory of the tool's own, made once and never carried back; for one whose record is gone, or
    /// names another place, none, judged again at each sync.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TheGitFileOfAWorktreeInsideTheTree_IsStoodInForByAnEmptyGitDirectory()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, _) = Scene(temp);
        var record = Path.Combine(tree, ".git", "worktrees", "wt");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", "[core]\n\tbare = false\n");
        Write(temp, ".git/worktrees/wt/HEAD", "ref: refs/heads/wt\n");
        Write(temp, ".git/worktrees/wt/gitdir", Path.Combine(tree, "wt", ".git") + "\n");
        Write(temp, "wt/.git", $"gitdir: {record}\n");
        Write(temp, "wt/a.txt", "a");
        var outer = temp.Combine("outer");
        Directory.CreateDirectory(outer);
        var place = Path.Combine(outer, "dssharness-mirror");

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, gitMirrored: true);
        var standIn = Path.Combine(mirror.Path, "wt", ".git");

        void Syncs(params string[] held)
        {
            mirror.SyncGit(Token);
            mirror.Sync(Token);
            mirror.StandIn(held.ToHashSet(StringComparer.Ordinal));
        }

        Syncs();
        Assert.Equal(["wt"], mirror.WorktreesInside);
        Assert.Equal(["HEAD", "objects", "refs"], Directory.EnumerateFileSystemEntries(standIn).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("ref: refs/heads/dssharness-none\n", File.ReadAllText(Path.Combine(standIn, "HEAD")));
        Assert.Contains(("wt/.git", OthersOut), Sorted(mirror.LeftOut));
        Assert.Contains(("wt", OthersOut), Sorted(mirror.LeftOutNamed));

        var made = Identity(standIn, "HEAD");
        var baseline = mirror.Listed(Token);
        Syncs();
        Assert.Equal(made, Identity(standIn, "HEAD"));
        File.WriteAllText(Path.Combine(standIn, "index"), "written");
        File.Delete(Path.Combine(standIn, "HEAD"));
        Assert.Empty(mirror.SyncBack(baseline));
        Directory.Delete(standIn, recursive: true);
        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal($"gitdir: {record}\n", File.ReadAllText(Path.Combine(tree, "wt", ".git")));

        Syncs();
        Assert.True(Directory.Exists(standIn));
        Syncs("wt");
        Assert.False(Path.Exists(standIn));

        File.WriteAllText(Path.Combine(record, "gitdir"), Path.Combine(tree, "elsewhere", ".git") + "\n");
        Syncs();
        Assert.False(Path.Exists(standIn));

        File.WriteAllText(Path.Combine(record, "gitdir"), Path.Combine(tree, "wt", ".git") + "\n");
        Syncs();
        Assert.True(Directory.Exists(standIn));

        Directory.Delete(record, recursive: true);
        Syncs();
        Assert.False(Path.Exists(standIn));
        Assert.True(File.Exists(Path.Combine(mirror.Path, "wt", "a.txt")));
    }

    /// <summary>
    /// The tree's git directory is mirrored beside the mirror's work tree by the walk the tree is (<see cref="TreeMirror.SyncGit"/>):
    /// each object and each regular file git writes only through its lock and a rename - <c>HEAD</c>, a ref, the configuration -
    /// by its inode, told regular once linked, the rest by its bytes; a pipe at a name git opens - a ref, the packed refs,
    /// <c>ORIG_HEAD</c>, the index, a reflog - left out and said, never in the mirror git is asked over; a link left out and
    /// said, as git writes none; the hooks and the mirror's own place passed in silence. Where the isolation seals the git
    /// directory, its configuration is the person's, kept whole - the very file - its submodules' git directories passed in
    /// silence, the records of its linked worktrees and its remotes recorded the old way held as data; and where a launch
    /// since wrote it, the next sync holds every entry to the rules of a git directory the work writes - its configuration
    /// made by the tool, the git directories of its submodules and linked worktrees and each remote recorded the old way left
    /// out and said - what the syncs knew forgotten, so a directory stood since, whose times the test's own way of acting
    /// fixes (<see cref="Timed"/>), is listed again.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TheGitDirectory_IsMirroredByItsInodes_WhatAnOpenWouldWaitOnLeftOut_EachRuleAsTheWorkWritesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", "[core]\n\tbare = false\n\tfsmonitor = run-me\n");
        Write(temp, ".git/refs/heads/x", "1111\n");
        Write(temp, ".git/objects/ab/cdef", "o");
        Write(temp, ".git/hooks/pre-commit", "run-me");
        Write(temp, ".git/modules/sub/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/worktrees/w/gitdir", "/elsewhere/.git\n");
        Write(temp, ".git/remotes/origin", "URL: /elsewhere\n");
        Directory.CreateDirectory(Path.Combine(real, "logs"));
        var native = new Timed();
        var stood = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        native.Times[Path.Combine(real, "remotes")] = (stood, stood);

        foreach (var piped in new[] { "refs/heads/main", "packed-refs", "ORIG_HEAD", "index", "logs/HEAD" })
        {
            TestLinks.Fifo(Path.Combine(real, piped));
        }

        File.CreateSymbolicLink(Path.Combine(real, "refs", "heads", "l"), "x");

        using var mirror = Hold(tree, place, native: native);
        mirror.SyncGit(Token);

        Assert.Equal(["HEAD", "config", "objects/ab/cdef", "refs/heads/x", "remotes/origin", "worktrees/w/gitdir"], GitMirror(place));
        Assert.Equal(Identity(real, "HEAD"), Identity(git, "HEAD"));
        Assert.Equal(Identity(Path.Combine(real, "objects", "ab"), "cdef"), Identity(Path.Combine(git, "objects", "ab"), "cdef"));
        Assert.Equal(Identity(real, "config"), Identity(git, "config"));
        Assert.False(mirror.ConfigurationMade);
        Assert.False(mirror.LeavesARecordOut());
        Assert.Equal(PathKind.None, Kind(git, "hooks"));
        Assert.Equal(PathKind.None, Kind(git, "modules"));
        Assert.Equal(PathKind.None, Kind(git, GitMirrors.PlaceName));
        Assert.Equal(PathKind.None, Kind(Path.Combine(git, "refs", "heads"), "main"));
        Assert.Equal(
            [
                (".git/ORIG_HEAD", NotRegular),
                (".git/index", NotRegular),
                (".git/logs/HEAD", NotRegular),
                (".git/packed-refs", NotRegular),
                (".git/refs/heads/l", GitLink),
                (".git/refs/heads/main", NotRegular),
            ],
            Sorted(mirror.LeftOut));

        // A launch since wrote it.
        mirror.SyncGit(Token, own: true);

        Assert.Equal(["HEAD", "config", "objects/ab/cdef", "refs/heads/x"], GitMirror(place));
        Assert.Equal("[core]\n\tbare = \"false\"\n", File.ReadAllText(Path.Combine(git, "config")));
        Assert.True(mirror.ConfigurationMade);
        Assert.True(mirror.LeavesARecordOut());
        Assert.Equal(
            [
                (".git/ORIG_HEAD", NotRegular),
                (".git/index", NotRegular),
                (".git/logs/HEAD", NotRegular),
                (".git/modules", OthersOut),
                (".git/packed-refs", NotRegular),
                (".git/refs/heads/l", GitLink),
                (".git/refs/heads/main", NotRegular),
                (".git/remotes/origin", RemotesOut),
                (".git/worktrees", OthersOut),
            ],
            Sorted(mirror.LeftOut));
    }

    /// <summary>
    /// The person's configuration of a git directory the isolation seals is kept whole, and where it includes a file, the
    /// tool makes it with each include naming the tool's copy of the file and nothing else changed
    /// (<see cref="GitMirrorSettings.Whole"/>), each copy in the mirror's own place, said as the file it is a copy of: a file
    /// from the configuration's own directory found from the real git directory, one by a whole path, one a condition on the
    /// git directory lets in - weighed as git weighs it against the git directory itself - each copied; one the condition
    /// keeps out, as the configuration's own directory with a slash after it is no git directory's start, left out, and one
    /// not there left out, as git passes it in silence; a file included that includes in turn made whole the same way, its
    /// conditions weighed from its own directory - an exact git directory lets one in, its own directory with a slash keeps
    /// one out - at every depth git follows: ten. The eleventh deep, where it is there, is left naming the file, so git over
    /// the mirror refuses the configuration as git does where it stands, the tool having read nothing of it; where it is not
    /// there, left out. Nothing said; the file in the git directory held as a copy of its bytes, never its inode, as every
    /// file of a git directory is but the object store's and those git writes only through its lock and a rename - a file
    /// of the person's own, which git names nowhere, among those a git may write in place; a copy a later sync does not
    /// make removed.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void APersonsConfiguration_ThatIncludes_IsMadeWithEachIncludeTheToolsCopy_AtEveryDepthGitFollows()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var elsewhere = temp.Combine("elsewhere");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", $"[core]\n\tbare = false\n[include]\n\tpath = more.inc\n[includeIf \"gitdir:./\"]\n\tpath = {elsewhere}/whole.inc\n"
            + $"[includeIf \"gitdir:{real}\"]\n\tpath = {elsewhere}/match.inc\n[include]\n\tpath = {elsewhere}/absent.inc\n\tpath = {elsewhere}/1.inc\n\tpath = ../up.inc\n");
        Write(temp, ".git/more.inc", "[user]\n\tname = N\n");

        // A file above the git directory: its own directory with a slash, the tree's, lets the git directory in.
        Write(temp, "up.inc", "[includeIf \"gitdir:./\"]\n\tpath = upmatch.inc\n[include]\n\tpath = ~other/x.inc\n\tpath = bytes.inc\n");
        Write(temp, "upmatch.inc", "[test]\n\tup = 1\n");
        File.WriteAllBytes(Path.Combine(tree, "bytes.inc"), [.. "[a]\n\tb = "u8, 0xFF, .. "\n[include]\n\tpath = more.inc\n"u8]);
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "whole.inc"), "[user]\n\temail = never\n");
        File.WriteAllText(Path.Combine(elsewhere, "match.inc"), $"[includeIf \"gitdir:{real}\"]\n\tpath = deep.inc\n[includeIf \"gitdir:./\"]\n\tpath = never.inc\n");
        File.WriteAllText(Path.Combine(elsewhere, "deep.inc"), "[test]\n\tdeep = 1\n");

        // A chain of eleven includes: the first ten copied, the eleventh left for git to refuse.
        for (var at = 1; at <= 10; at++)
        {
            File.WriteAllText(Path.Combine(elsewhere, $"{at}.inc"), $"[test]\n\tat{at} = 1\n[include]\n\tpath = {at + 1}.inc\n");
        }

        File.WriteAllText(Path.Combine(elsewhere, "11.inc"), "[test]\n\tat11 = 1\n");
        string named;

        using (var held = HeldDirectory.Hold(HeldDirectory.SystemNative, real, real, make: false))
        {
            named = held.FinalPath();
        }

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, real, place, workWrites: _ => WrittenAnswer.Unwritten);
        mirror.SyncGit(Token);

        // Each copy made once what it includes is: the chain's from its deepest, the k-th file's the (13 - k)-th.
        var copies = Path.Combine(place, "included");
        Assert.Equal(
            $"[core]\n\tbare = \"false\"\n[include]\n\tpath = \"{copies}/0\"\n[include]\n\tpath = \"{copies}/2\"\n[include]\n\tpath = \"{copies}/12\"\n"
                + $"[include]\n\tpath = \"{copies}/14\"\n",
            File.ReadAllText(Path.Combine(place, "git", "config")));
        Assert.Equal("[test]\n\tup = 1\n", File.ReadAllText(Path.Combine(copies, "13")));
        Assert.Equal($"[include]\n\tpath = \"{copies}/13\"\n", File.ReadAllText(Path.Combine(copies, "14")));
        Assert.Equal("[user]\n\tname = N\n", File.ReadAllText(Path.Combine(copies, "0")));
        Assert.Equal("[test]\n\tdeep = 1\n", File.ReadAllText(Path.Combine(copies, "1")));
        Assert.Equal($"[include]\n\tpath = \"{copies}/1\"\n", File.ReadAllText(Path.Combine(copies, "2")));

        for (var at = 1; at <= 9; at++)
        {
            Assert.Equal($"[test]\n\tat{at} = \"1\"\n[include]\n\tpath = \"{copies}/{12 - at}\"\n", File.ReadAllText(Path.Combine(copies, (13 - at).ToString(CultureInfo.InvariantCulture))));
        }

        Assert.Equal($"[test]\n\tat10 = \"1\"\n[include]\n\tpath = \"{elsewhere}/11.inc\"\n", File.ReadAllText(Path.Combine(copies, "3")));
        Assert.Equal(Numbered(15), Listed(copies));
        Assert.Equal(new KeyValuePair<string, string>($"{copies}/0", Path.Combine(named, "more.inc")), mirror.Included[0]);
        Assert.Equal(30, mirror.Included.Count);
        Assert.Equal("[user]\n\tname = N\n", File.ReadAllText(Path.Combine(place, "git", "more.inc")));
        Assert.NotEqual(Identity(real, "more.inc"), Identity(Path.Combine(place, "git"), "more.inc"));
        Assert.True(mirror.ConfigurationMade);
        Assert.Empty(mirror.LeftOut);

        // What the tool cannot follow or read as git does, left out and said, from the file that includes it: never handed to git
        // over the mirror as it stands, whose own includes the tool could not weigh.
        Assert.Equal(
            [
                new LeftOutOf(
                    ".git/config",
                    $"include '{Path.Combine(tree, "bytes.inc")}' (a file the tool cannot read as git does - it is not UTF-8: the byte at offset 9 (0xFF) does "
                        + "not form a UTF-8 character, and names a file to include, which the tool cannot name as git finds it - whose own includes it "
                        + "cannot weigh: left out, never handed to git over the mirror as it stands); in "
                        + $"'{Path.Combine(tree, "up.inc")}', include.path '~other/x.inc' (an include from another user's home or git's own prefix, which "
                        + "the tool cannot follow as git does, so cannot weigh what that file includes: left out, never handed to git over the mirror as "
                        + "it stands)"),
            ],
            mirror.Narrowed);

        // The eleventh gone: the tenth's include of it left out, as git passes it.
        File.Delete(Path.Combine(elsewhere, "11.inc"));
        mirror.SyncGit(Token);

        Assert.Equal("[test]\n\tat10 = \"1\"\n", File.ReadAllText(Path.Combine(copies, "3")));
        Assert.Equal(Numbered(15), Listed(copies));

        // The chain cut at its fifth: its copy the file's bytes, and the copies no sync makes now removed.
        File.WriteAllText(Path.Combine(elsewhere, "5.inc"), "[test]\n\tat5 = 1\n");
        mirror.SyncGit(Token);

        Assert.Equal("[test]\n\tat5 = 1\n", File.ReadAllText(Path.Combine(copies, "3")));
        Assert.Equal($"[test]\n\tat1 = \"1\"\n[include]\n\tpath = \"{copies}/6\"\n", File.ReadAllText(Path.Combine(copies, "7")));
        Assert.Equal(Numbered(10), Listed(copies));

        static string[] Numbered(int count) => [.. Enumerable.Range(0, count).Select(at => at.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal)];

        static string[] Listed(string directory) => [.. Directory.GetFileSystemEntries(directory).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A person's configuration that is no UTF-8 - which git reads all the same - is kept as it stands, its very bytes, where
    /// it names no file to include; where it names one, by bytes the tool cannot name a file by as git finds it, it is left
    /// out and said, never handed to git over the mirror as it stands, whose includes the tool could not weigh.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void APersonsConfigurationThatIsNoUtf8_IsKeptAsItStands_UnlessItIncludes_ThenLeftOutAndSaid()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        byte[] plain = [.. "[user]\n\tname = Jos"u8, 0xE9, (byte)'\n'];
        File.WriteAllBytes(Path.Combine(real, "config"), plain);
        string named;

        using (var held = HeldDirectory.Hold(HeldDirectory.SystemNative, real, real, make: false))
        {
            named = held.FinalPath();
        }

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, real, place, workWrites: _ => WrittenAnswer.Unwritten);
        mirror.SyncGit(Token);

        Assert.Equal(plain, File.ReadAllBytes(Path.Combine(place, "git", "config")));
        Assert.Empty(mirror.LeftOut);

        File.WriteAllBytes(Path.Combine(real, "config"), [.. plain, .. "[include]\n\tpath = more.inc\n"u8]);
        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "config")));
        Assert.Equal(
            [
                new LeftOutOf(
                    ".git/config",
                    $"a git directory's configuration the tool could not read: '{Path.Combine(named, "config")}' is none the tool reads as git does: it is not "
                        + "UTF-8: the byte at offset 18 (0xE9) does not form a UTF-8 character, and names a file to include, which the tool cannot name as git "
                        + "finds it"),
            ],
            mirror.LeftOut);
    }

    /// <summary>
    /// The configuration the tool makes of a git directory the work writes follows its includes as deep as git does, and no
    /// deeper: a chain of ten read whole, the eleventh not there passed in silence, as git passes it; the eleventh there
    /// refuses the configuration, as git refuses it - left out of the mirror and said, git over it reading none of the work's.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TheWorksConfiguration_IsMadeOfItsIncludesAsDeepAsGitFollowsThem()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", "[include]\n\tpath = 1.inc\n");

        for (var at = 1; at <= 10; at++)
        {
            Write(temp, $".git/{at}.inc", $"[user]\n\tname = N{at}\n[include]\n\tpath = {at + 1}.inc\n");
        }

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, gitMirrored: true);
        mirror.SyncGit(Token);

        Assert.Equal(
            string.Concat(Enumerable.Range(1, 10).Select(at => $"[user]\n\tname = \"N{at}\"\n")),
            File.ReadAllText(Path.Combine(place, "git", "config")));
        Assert.DoesNotContain(mirror.LeftOut, left => left.Path == ".git/config");

        Write(temp, ".git/11.inc", "[user]\n\tname = N11\n");
        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "config")));
        Assert.Equal(
            new LeftOutOf(".git/config", $"a git directory's configuration the tool could not read as git does: its includes go deeper than git follows (ten), at '{Path.Combine(tree, ".git", "11.inc")}'"),
            Assert.Single(mirror.LeftOut, left => left.Path == ".git/config"));
    }

    /// <summary>
    /// What a configuration the isolation seals includes from a place the work may write is the work's, never carried whole:
    /// left out of the configuration the tool makes, as git passes an include of nothing, and said - one in the sealed git
    /// directory itself among them where that stands below a place the work writes, as a sealed place below a written one
    /// is the work's to replace; one from elsewhere carried as ever, its copy named.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatASealedConfigurationIncludesFromAPlaceTheWorkWrites_IsLeftOutAndSaid()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var written = temp.Combine("written");
        var elsewhere = temp.Combine("elsewhere");
        var untold = temp.Combine("untold");
        Directory.CreateDirectory(written);
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(untold);
        File.WriteAllText(Path.Combine(written, "w.inc"), "[core]\n\tfsmonitor = run-me\n");
        File.WriteAllText(Path.Combine(elsewhere, "e.inc"), "[user]\n\tname = E\n");
        File.WriteAllText(Path.Combine(untold, "u.inc"), "[core]\n\thooksPath = run-me\n");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/inner.inc", "[user]\n\temail = i@test.invalid\n");
        Write(temp, ".git/config", $"[core]\n\tbare = false\n[include]\n\tpath = {Path.Combine(written, "w.inc")}\n\tpath = {Path.Combine(elsewhere, "e.inc")}\n\tpath = {Path.Combine(untold, "u.inc")}\n\tpath = inner.inc\n");
        string whole;
        string treeWhole;
        string untoldWhole;

        using (var held = HeldDirectory.Hold(HeldDirectory.SystemNative, written, written, make: false))
        using (var heldTree = HeldDirectory.Hold(HeldDirectory.SystemNative, tree, tree, make: false))
        using (var heldUntold = HeldDirectory.Hold(HeldDirectory.SystemNative, untold, untold, make: false))
        {
            whole = held.FinalPath();
            treeWhole = heldTree.FinalPath();
            untoldWhole = heldUntold.FinalPath();
        }

        using var mirror = TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            workWrites: directory => string.Equals(directory, untoldWhole, StringComparison.Ordinal)
                ? WrittenAnswer.CannotBeTold(directory, "it leads nowhere the tool can tell.")
                : WrittenAnswer.Of(string.Equals(directory, whole, StringComparison.Ordinal) || directory.StartsWith(treeWhole + "/", StringComparison.Ordinal)),
            configurations: () => [Path.Combine(treeWhole, ".git", "config")]);
        mirror.SyncGit(Token);

        var copies = Path.Combine(place, "included");
        Assert.Equal($"[core]\n\tbare = \"false\"\n[include]\n\tpath = \"{copies}/0\"\n", File.ReadAllText(Path.Combine(place, "git", "config")));
        Assert.Equal("[user]\n\tname = E\n", File.ReadAllText(Path.Combine(copies, "0")));
        Assert.Equal("0", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(copies))));
        Assert.Equal(
            [(".git/config", $"include '{Path.Combine(written, "w.inc")}' (a file in a place the work writes: what it says is the work's, which git over the mirror reads none of); "
                + $"include '{Path.Combine(untold, "u.inc")}' (whether an isolated agent's work writes '{untoldWhole}' cannot be told (it leads nowhere the tool can tell): "
                + "what it says may be the work's, which git over the mirror reads none of); "
                + $"include '{Path.Combine(tree, ".git", "inner.inc")}' (a file in a place the work writes: what it says is the work's, which git over the mirror reads none of)")],
            Sorted(mirror.Narrowed));
    }

    /// <summary>
    /// A configuration the isolation seals, carried whole by one the tool makes of the work's, is followed as deep as git
    /// follows it where it stands - the work's own includes before it counted - never as deep as git over the mirror would
    /// count from the copy: the eleventh include deep, met through a condition git lets in, refuses the configuration, left
    /// out and said, as the made configuration's own do.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASealedConfigurationCarriedByAMadeOne_IsFollowedAsDeepAsGitFollowsItWhereItStands()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var sealedOne = temp.Combine("sealed");
        Directory.CreateDirectory(sealedOne);
        var sealedConfiguration = Path.Combine(sealedOne, "config");
        File.WriteAllText(sealedConfiguration, "[includeIf \"gitdir:/\"]\n\tpath = 1.inc\n");

        for (var at = 1; at <= 4; at++)
        {
            File.WriteAllText(Path.Combine(sealedOne, $"{at}.inc"), $"[include]\n\tpath = {at + 1}.inc\n");
        }

        File.WriteAllText(Path.Combine(sealedOne, "5.inc"), "[user]\n\tname = Deep\n");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", "[include]\n\tpath = w1.inc\n");

        for (var at = 1; at <= 4; at++)
        {
            Write(temp, $".git/w{at}.inc", $"[include]\n\tpath = w{at + 1}.inc\n");
        }

        Write(temp, ".git/w5.inc", $"[include]\n\tpath = {sealedConfiguration}\n");

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, gitMirrored: true, workWrites: _ => WrittenAnswer.Unwritten, configurations: () => [sealedConfiguration]);
        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "config")));
        Assert.Equal(
            new LeftOutOf(".git/config", $"a git directory's configuration the tool could not read as git does: its includes go deeper than git follows (ten), at '{Path.Combine(sealedOne, "5.inc")}'"),
            Assert.Single(mirror.LeftOut, left => left.Path == ".git/config"));
    }

    /// <summary>
    /// A <c>~</c> in a condition of a sealed git directory's configuration is weighed as the home's real path, each link on
    /// the way followed, as git weighs it: a home reached through a link lets in the git directory below the directory it
    /// leads to; a home that names no directory weighs nothing, the condition kept for git over the mirror and said.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AHomeInACondition_IsWeighedAsTheHomesRealPath_WhereTheMirrorIsMade()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var home = temp.Combine("home");
        Directory.CreateSymbolicLink(home, tree);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/home.inc", "[user]\n\tname = Home\n");
        Write(temp, ".git/config", "[includeIf \"gitdir:~/\"]\n\tpath = home.inc\n");
        var copies = Path.Combine(place, "included");

        using (var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, workWrites: _ => WrittenAnswer.Unwritten, environment: name => name == "HOME" ? home : null))
        {
            mirror.SyncGit(Token);

            Assert.Equal($"[include]\n\tpath = \"{copies}/0\"\n", File.ReadAllText(Path.Combine(place, "git", "config")));
            Assert.Equal("[user]\n\tname = Home\n", File.ReadAllText(Path.Combine(copies, "0")));
            Assert.Empty(mirror.Narrowed);
        }

        using var gone = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, workWrites: _ => WrittenAnswer.Unwritten, environment: name => name == "HOME" ? temp.Combine("gone") : null);
        gone.SyncGit(Token);

        Assert.Equal($"[includeif \"gitdir:~/\"]\n\tpath = \"{copies}/0\"\n", File.ReadAllText(Path.Combine(place, "git", "config")));
        Assert.Equal(
            [(".git/config", "includeIf.gitdir:~/.path 'home.inc' (a conditional include on the git directory from another user's home, git's own prefix or a home whose real path the tool cannot tell, which the tool cannot weigh as git does, and git over the mirror weighs against the mirror of the git directory)")],
            Sorted(gone.Narrowed));
    }

    /// <summary>
    /// A condition on the remotes in a configuration the isolation seals, carried whole by one the tool makes of the work's,
    /// is weighed as git weighs it where it stands: against every address the repository's configuration sets, read first -
    /// one set after the include among them - not the made configuration's alone: one an address matches is an include with
    /// no condition in the copy; and the file it includes, once it sets a remote's address, refuses the configuration as git
    /// refuses it where it stands: left out and said, never read by git over the mirror as a plain include.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AConditionOnTheRemotes_InASealedConfigurationAMadeOneCarries_IsWeighedAgainstEveryAddressTheRepositorySets()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var sealedOne = temp.Combine("sealed");
        Directory.CreateDirectory(sealedOne);
        var sealedConfiguration = Path.Combine(sealedOne, "config");
        File.WriteAllText(sealedConfiguration, "[includeIf \"hasconfig:remote.*.url:file://**\"]\n\tpath = local.inc\n");
        File.WriteAllText(Path.Combine(sealedOne, "local.inc"), "[user]\n\tname = Local\n");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", $"[include]\n\tpath = {sealedConfiguration}\n[remote \"x\"]\n\turl = file:///srv/r\n");

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place, gitMirrored: true, workWrites: _ => WrittenAnswer.Unwritten, configurations: () => [sealedConfiguration]);
        mirror.SyncGit(Token);

        var copies = Path.Combine(place, "included");
        Assert.Equal("[user]\n\tname = Local\n", File.ReadAllText(Path.Combine(copies, "0")));
        Assert.Equal($"[include]\n\tpath = \"{copies}/0\"\n", File.ReadAllText(Path.Combine(copies, "1")));
        Assert.True(File.Exists(Path.Combine(place, "git", "config")));

        File.WriteAllText(Path.Combine(sealedOne, "local.inc"), "[user]\n\tname = Local\n[remote \"y\"]\n\turl = file:///else\n");
        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "config")));
        Assert.Equal(
            new LeftOutOf(
                ".git/config",
                $"a git directory's configuration the tool could not read as git does: 'remote.y.url' is set in '{Path.Combine(sealedOne, "local.inc")}', "
                    + "which includeIf.hasconfig:remote.*.url includes, directly or through other includes, which git refuses: no remote's address is set in a file included so"),
            Assert.Single(mirror.LeftOut, left => left.Path == ".git/config"));
    }

    /// <summary>
    /// Each entry of a git directory's alternates is read as git reads it, never trimmed, and made whole by the one reading
    /// of a directory, as git joining <c>pack</c> to it reads it: a whole one, one read from the object directory the file
    /// is in, and <c>c.</c> - <c>c</c> on Windows, as every program joining a name to it reads it, and a name of its own
    /// elsewhere. On Windows one whose last name ends in a space, which Windows reads as another place, is refused naming it
    /// and why, never trimmed into another place; and so is one rooted on no drive - <c>/x/objects</c>,
    /// <c>\x\objects</c> - which git reads on the reading process's current drive, and one on a drive from no root of it -
    /// <c>C:x\objects</c> - which git reads from that drive's current directory of the reading process: no whole path, never
    /// read from the object directory nor on its drive.
    /// </summary>
    [Fact]
    public void AnAlternatesEntry_IsMadeWholeByTheOneReading_AndOneNoReaderCanTellIsRefused()
    {
        using var temp = new TempDirectory();
        var forward = temp.Path.Replace('\\', '/');

        Assert.Equal(
            [Path.Combine(temp.Path, "a"), Path.Combine(temp.Path, "b"), OperatingSystem.IsWindows() ? Path.Combine(temp.Path, "c") : $"{temp.Path}/c."],
            GitAlternates.Named(Encoding.UTF8.GetBytes($"{forward}/a\nb\n{forward}/c.\n"), temp.Path));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(
                $"the alternates entry '{forward}/d ', which Windows reads as another place wherever it is read whole, so no place of it can be told",
                Assert.Throws<ArgumentException>(() => GitAlternates.Named(Encoding.UTF8.GetBytes($"{forward}/d \n"), temp.Path)).Message);

            foreach (var rooted in new[] { "/x/objects", @"\x\objects", @"C:x\objects" })
            {
                Assert.Equal(
                    $"the alternates entry '{rooted}', which is no whole path, read from wherever each program reading it starts, so no place of it can be told",
                    Assert.Throws<ArgumentException>(() => GitAlternates.Named(Encoding.UTF8.GetBytes(rooted + "\n"), temp.Path)).Message);
            }
        }
    }

    /// <summary>
    /// On Windows a tree whose alternates hold an entry no reader can tell - <c>/x/objects</c>, rooted on no drive - is
    /// mirrored with those alternates left out and said why, in the one reading's words: the mirror holds no alternates
    /// file, so no git over it reads one the tool could not make, and the sync goes on.
    /// </summary>
    [Fact]
    public void AnAlternatesEntryNoReaderCanTell_LeavesTheMirrorsAlternatesOut_SayingWhy_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads an alternates entry rooted on no drive as no whole path.");

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, ".git/objects/info/alternates", "/x/objects\n");

        using var mirror = TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () => [],
            workWrites: _ => WrittenAnswer.Unwritten);

        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "objects", "info", "alternates")));
        Assert.Equal(
            [
                (".git/objects/info/alternates",
                    "a git directory's alternates the tool keeps no copy of: the alternates entry '/x/objects', which is no whole path, read from wherever each program reading it starts, so no place of it can be told"),
            ],
            Sorted(mirror.LeftOut));
    }

    /// <summary>
    /// On every system a tree whose alternates hold an entry that is no UTF-8 - which names no place any reader can tell - is
    /// mirrored with those alternates left out and said why, in the decoder's words: the mirror holds no alternates file, so
    /// no git over it reads one the tool could not make, and the sync goes on.
    /// </summary>
    [Fact]
    public void AnAlternatesEntryThatIsNoUtf8_LeavesTheMirrorsAlternatesOut_SayingWhy_OnEverySystem()
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        byte[] entry = [(byte)'x', 0xFF];
        Write(temp, ".git/objects/info/alternates", string.Empty);
        File.WriteAllBytes(Path.Combine(tree, ".git", "objects", "info", "alternates"), [.. entry, (byte)'\n']);
        var why = Assert.Throws<DecoderFallbackException>(() => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(entry)).Message.TrimEnd('.');

        using var mirror = TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () => [],
            workWrites: _ => WrittenAnswer.Unwritten);

        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "objects", "info", "alternates")));
        Assert.Equal(
            [(".git/objects/info/alternates", $"a git directory's alternates the tool keeps no copy of: {why}")],
            Sorted(mirror.LeftOut));
    }

    /// <summary>
    /// The alternates of a git directory the isolation seals are kept - a copy the tool made, each named whole - where each
    /// object directory they name is a pinned repository's or one the work cannot write, as a clone made with
    /// <c>--reference</c> keeps its objects; and left out and said where one names a directory the work may write, whose
    /// objects git over the mirror would read as the work left them.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASealedGitDirectorysAlternates_AreKeptWhereTheWorkCannotWriteWhatTheyName()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var reference = temp.Combine("reference", "objects");
        var written = temp.Combine("written", "objects");
        var alternates = Path.Combine(place, "git", "objects", "info", "alternates");
        Write(temp, ".git/objects/info/alternates", reference + "\n");

        TreeMirror Sealed() => TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            workWrites: directory => WrittenAnswer.Of(directory.StartsWith(temp.Combine("written"), StringComparison.Ordinal)));

        using (var kept = Sealed())
        {
            kept.SyncGit(Token);

            Assert.Equal(reference + "\n", File.ReadAllText(alternates));
            Assert.Empty(kept.LeftOut);
        }

        File.WriteAllText(Path.Combine(tree, ".git", "objects", "info", "alternates"), $"{reference}\n{written}\n");

        using (var refused = Sealed())
        {
            refused.SyncGit(Token);

            Assert.False(File.Exists(alternates));
            Assert.Equal(
                [(".git/objects/info/alternates", $"a git directory's alternates the tool keeps no copy of: it names '{written}', no pinned repository's object directory, and one the work may write")],
                Sorted(refused.LeftOut));
        }
    }

    /// <summary>
    /// An alternate naming a pinned repository's objects that a live launch's work may write - a main checkout a side-task's
    /// work writes, which an agent's repository borrows its objects from - names the mirror of those objects the mirror keeps
    /// in its own place, never the real directory: every regular file there the very inode, linked by its handle, and a pipe
    /// the work put there left out and said, never opened - witnessed, so an open is counted and let through, never waited
    /// on; a line naming the tree's own objects names the mirror's own, and a comment is passed. Where no live launch's work
    /// writes it, the line names the directory itself, as before; and once no alternates name it, its mirror is removed.
    /// Its own alternates naming itself, its mirror is synced once a sync all the same: the lender's tree, from which it is
    /// held, is opened once, counted (<see cref="AnchoredOnce"/>) - a second open refused, so a sync that came back to it
    /// ends, said, and never goes round for ever.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AnAlternateNamingObjectsTheWorkMayWrite_NamesTheMirrorsOwnOfThem_APipeThereNeverOpened()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var main = temp.Combine("main");
        var objects = Path.Combine(main, ".git", "objects");
        Directory.CreateDirectory(Path.Combine(objects, "pack"));
        Directory.CreateDirectory(Path.Combine(objects, "ab"));
        File.WriteAllText(Path.Combine(objects, "ab", "cdef"), "object");

        // Its own alternates name itself: the work's to write, made by the same rule, the chain followed once.
        Directory.CreateDirectory(Path.Combine(objects, "info"));
        File.WriteAllText(Path.Combine(objects, "info", "alternates"), objects + "\n");
        var ownObjects = Path.Combine(tree, ".git", "objects");
        Write(temp, ".git/objects/info/alternates", $"{objects}\n# a comment\n{ownObjects}\n");
        var written = true;
        var native = new AnchoredOnce(main);

        using var mirror = TreeMirror.Hold(
            native,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () => [new GitObjectStore(objects, main, written)],
            workWrites: _ => WrittenAnswer.Unwritten);

        var witness = TestLinks.Witnessed(Path.Combine(objects, "pack", "pack-x.idx"));
        int opened;
        string named;

        try
        {
            mirror.SyncGit(Token);
            named = File.ReadAllText(Path.Combine(place, "git", "objects", "info", "alternates"));
        }
        finally
        {
            opened = witness.Release();
        }

        var borrowed = Path.Combine(place, "borrowed", HeldDirectory.ShortKeyOf(objects));
        Assert.Equal((0, 1), (opened, native.Opened));
        Assert.Equal($"{borrowed}\n{Path.Combine(place, "git", "objects")}\n", named);
        Assert.Equal(["ab/cdef", "info/alternates"], Files(borrowed));
        Assert.Equal(borrowed + "\n", File.ReadAllText(Path.Combine(borrowed, "info", "alternates")));
        Assert.Equal(Identity(Path.Combine(objects, "ab"), "cdef"), Identity(Path.Combine(borrowed, "ab"), "cdef"));
        Assert.Equal([(Path.Combine(objects, "pack", "pack-x.idx"), NotRegular)], Sorted(mirror.LeftOut));
        Assert.Contains(new KeyValuePair<string, string>(borrowed, objects), mirror.Borrowed);

        // No live launch's work writes it now: the line names the directory itself, and its mirror is gone.
        written = false;
        File.Delete(Path.Combine(objects, "pack", "pack-x.idx"));
        mirror.SyncGit(Token);

        Assert.Equal($"{objects}\n{Path.Combine(place, "git", "objects")}\n", File.ReadAllText(Path.Combine(place, "git", "objects", "info", "alternates")));
        Assert.False(Directory.Exists(borrowed));
        Assert.Empty(mirror.Borrowed);
        Assert.Empty(mirror.LeftOut);
    }

    /// <summary>
    /// One store spelt in two letter cases - by two pins, or by one pin as it is spelt at each sync - is one place where the
    /// system takes one case for another, so one mirror of it, named by the one rule of a name made of a place
    /// (<see cref="HeldDirectory.KeyOf"/>): the alternates the mirror makes name the same mirror at each sync, and no other
    /// is made beside it.
    /// </summary>
    [Fact]
    public void AStoreSpeltInTwoCases_IsOneMirror_WhereTheSystemTakesOneCaseForAnother()
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, WhyCases);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var main = temp.Combine("main");
        var objects = Path.Combine(main, ".git", "objects");
        Directory.CreateDirectory(Path.Combine(objects, "ab"));
        File.WriteAllText(Path.Combine(objects, "ab", "cdef"), "object");
        Write(temp, ".git/objects/info/alternates", objects + "\n");
        var spelt = objects;

        using var mirror = TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () => [new GitObjectStore(spelt, main, Written: true)],
            workWrites: _ => WrittenAnswer.Unwritten);

        var borrowed = Path.Combine(place, "borrowed", HeldDirectory.ShortKeyOf(objects));
        var named = new List<string>();

        foreach (var spelling in new[] { objects, Path.Combine(temp.Combine("MAIN"), ".git", "objects") })
        {
            spelt = spelling;
            mirror.SyncGit(Token);
            named.Add(File.ReadAllText(Path.Combine(place, "git", "objects", "info", "alternates")));
        }

        Assert.Equal([borrowed + "\n", borrowed + "\n"], named);
        Assert.Equal([borrowed], Directory.GetDirectories(Path.Combine(place, "borrowed")));
    }

    /// <summary>
    /// What git over the mirror reads along a chain of alternates is judged whole (<see cref="GitAlternatesWalk"/>), on
    /// every system: a pinned repository's objects no live launch's work writes, whose own alternates lead to a pinned one's
    /// the work may write - by a line made whole from where the lender's objects stand as the system names them, a link on
    /// the way to them followed, as git resolves one - are named by the mirror of them the mirror keeps, as those are - the
    /// lender's alternates there the person's, made by the rule of a sealed git directory's, so a line naming a place no pin
    /// holds and no work writes is kept. Where no pin holds the lender's objects, the line naming them, whose chain leads to
    /// objects the work may write, leaves the copy out, said, and no mirror of objects is kept.
    /// </summary>
    [Fact]
    public void AChainOfAlternates_LeadingToObjectsTheWorkMayWrite_IsMirroredAlongIt_OnEverySystem()
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);

        // The lender reached through a link: five up from its real objects is the test's directory, from the link its parent.
        TestLinks.DirectoryLink(temp.Combine("linked"), Directory.CreateDirectory(temp.Combine("real", "lenders")).FullName);
        var lender = temp.Combine("linked", "lender");
        var lent = Path.Combine(lender, ".git", "objects");
        var main = temp.Combine("main");
        var objects = Path.Combine(main, ".git", "objects");
        var reference = Directory.CreateDirectory(temp.Combine("reference", "objects")).FullName;
        Directory.CreateDirectory(Path.Combine(objects, "ab"));
        File.WriteAllText(Path.Combine(objects, "ab", "cdef"), "object");
        Directory.CreateDirectory(Path.Combine(lent, "info"));
        File.WriteAllText(Path.Combine(lent, "info", "alternates"), $"{Path.Combine("..", "..", "..", "..", "..", "main", ".git", "objects")}\n{reference}\n");
        Write(temp, ".git/objects/info/alternates", lent + "\n");
        GitObjectStore[] stores = [new GitObjectStore(lent, lender, Written: false), new GitObjectStore(objects, main, Written: true)];

        using var mirror = TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () => stores,
            workWrites: _ => WrittenAnswer.Unwritten);

        mirror.SyncGit(Token);

        var alternates = Path.Combine(place, "git", "objects", "info", "alternates");
        var borrowedLent = Path.Combine(place, "borrowed", HeldDirectory.ShortKeyOf(lent));
        var borrowed = Path.Combine(place, "borrowed", HeldDirectory.ShortKeyOf(objects));
        Assert.Equal(borrowedLent + "\n", File.ReadAllText(alternates));
        Assert.Equal($"{borrowed}\n{reference}\n", File.ReadAllText(Path.Combine(borrowedLent, "info", "alternates")));
        Assert.Equal(["ab/cdef"], Files(borrowed));
        Assert.Empty(mirror.LeftOut);

        // No pin holds the lender's objects now: the line naming them leaves the copy out, said.
        stores = [new GitObjectStore(objects, main, Written: true)];
        mirror.SyncGit(Token);

        Assert.False(File.Exists(alternates));
        Assert.Equal(
            [(".git/objects/info/alternates", $"a git directory's alternates the tool keeps no copy of: it names '{lent}', no pinned repository's object directory, whose alternates lead to '{objects}', one the work may write")],
            Sorted(mirror.LeftOut));
        Assert.Empty(mirror.Borrowed);
    }

    /// <summary>
    /// A sync judges the chains of alternates by one walk (<see cref="GitAlternatesWalk"/>), which every alternates it makes
    /// asks - the tree's and each borrowed store's - on every system: along a chain of pinned repositories' objects that leads
    /// to objects the work may write, each store's alternates are read once in the sync and its copy made from what the walk
    /// read, so the reads are the tree's and one for each store - never the rest of the chain walked again from each store
    /// the mirror borrows - and each copy names the mirror of the next store, the last the mirror of the written objects. A
    /// store first met after the chain was judged - one the written objects' own alternates name, which leads back into the
    /// chain - reaches what the chain it leads to reaches, and its line names the mirror of it too.
    /// </summary>
    [Fact]
    public void AChainOfPinnedStores_IsReadOnceASync_EachStoresAlternatesOnce_OnEverySystem()
    {
        const int Stores = 5;
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var written = Directory.CreateDirectory(temp.Combine("written", "objects")).FullName;
        string[] chain = [.. Enumerable.Range(1, Stores).Select(at => Directory.CreateDirectory(temp.Combine("stores", $"s{at}", "objects", "info")).Parent!.FullName)];
        var back = Directory.CreateDirectory(temp.Combine("stores", "x", "objects", "info")).Parent!.FullName;
        Write(temp, ".git/objects/info/alternates", chain[0] + "\n");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(written, "info")).FullName, "alternates"), back + "\n");
        File.WriteAllText(Path.Combine(back, "info", "alternates"), chain[0] + "\n");

        for (var at = 0; at < Stores; at++)
        {
            File.WriteAllText(Path.Combine(chain[at], "info", "alternates"), (at + 1 < Stores ? chain[at + 1] : written) + "\n");
        }

        GitObjectStore[] stores = [.. chain.Append(back).Select(store => new GitObjectStore(store, store, Written: false)), new GitObjectStore(written, written, Written: true)];
        var reading = new AlternatesRead();
        var asked = 0;

        using var mirror = TreeMirror.Hold(
            reading,
            new HiddenPlaces(new HeldBy(new HarnessFactory().FileSystem, reading), WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () =>
            {
                asked++;
                return stores;
            },
            workWrites: _ => WrittenAnswer.Unwritten);

        mirror.SyncGit(Token);

        // Each file read named by the directory its object directory is in: the tree's git directory, or the store's - the
        // written objects' own read as the copy of them is made, never by the walk.
        Assert.Equal(
            [".git", .. Enumerable.Range(1, Stores).Select(at => $"s{at}"), "written", "x"],
            reading.Opened.Select(path => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)))!)));

        string Mirrored(string objects) => Path.Combine(place, "borrowed", HeldDirectory.ShortKeyOf(objects));

        Assert.Equal(Mirrored(chain[0]) + "\n", File.ReadAllText(Path.Combine(place, "git", "objects", "info", "alternates")));
        Assert.Equal(
            [.. Enumerable.Range(1, Stores).Select(at => Mirrored(at < Stores ? chain[at] : written) + "\n")],
            chain.Select(store => File.ReadAllText(Path.Combine(Mirrored(store), "info", "alternates"))));
        Assert.Equal(
            (Mirrored(back) + "\n", Mirrored(chain[0]) + "\n"),
            (File.ReadAllText(Path.Combine(Mirrored(written), "info", "alternates")), File.ReadAllText(Path.Combine(Mirrored(back), "info", "alternates"))));
        Assert.Empty(mirror.LeftOut);

        // The pinned stores asked once in the sync, however many alternates it makes.
        Assert.Equal(1, asked);
    }

    /// <summary>
    /// A pinned repository's objects are held from the nearest place to them the work cannot replace
    /// (<see cref="GitObjectStore.Anchor"/>), whichever pins name them, on every system: themselves where no live launch's
    /// work writes any of their directories; the main checkout's tree where a side-task's work writes it, though the one pin
    /// that names them is a linked worktree's, whose tree holds none of them. So a link the work put in their place is met on
    /// the way, never followed: the copy of the alternates naming them is left out, said, and nothing of where the link leads
    /// is linked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStoreTheWorkMayWrite_IsHeldFromTheNearestPlaceTheWorkCannotReplace_WhicheverPinsNameIt(bool mainPinned)
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var main = Directory.CreateDirectory(temp.Combine("main")).FullName;
        var mainGit = Path.Combine(main, ".git");
        var objects = Path.Combine(mainGit, "objects");
        var record = Directory.CreateDirectory(Path.Combine(mainGit, "worktrees", "linked")).FullName;
        var linked = Directory.CreateDirectory(temp.Combine("linked")).FullName;
        var unrelated = temp.Combine("unrelated");
        var pins = new GitDirectoryPins();

        if (mainPinned)
        {
            pins.Pin(main, mainGit, mainGit, written: [unrelated]);
        }

        pins.Pin(linked, record, mainGit, written: [unrelated]);

        Assert.Equal([new GitObjectStore(objects, objects, Written: false)], pins.ObjectStores);

        // A side-task's work writes the main checkout, and has put a link in its objects' place.
        pins.Pin(linked, record, mainGit, written: [main]);
        var elsewhere = temp.Combine("elsewhere");
        Directory.CreateDirectory(Path.Combine(elsewhere, "ab"));
        File.WriteAllText(Path.Combine(elsewhere, "ab", "cdef"), "not the store's");
        TestLinks.DirectoryLink(objects, elsewhere);
        Write(temp, ".git/objects/info/alternates", objects + "\n");

        Assert.Equal([new GitObjectStore(objects, main, Written: true)], pins.ObjectStores);

        using var mirror = TreeMirror.Hold(
            HeldDirectory.SystemNative,
            new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []),
            tree,
            Path.Combine(tree, ".git"),
            place,
            objects: () => pins.ObjectStores,
            workWrites: pins.Writing);

        mirror.SyncGit(Token);

        Assert.False(File.Exists(Path.Combine(place, "git", "objects", "info", "alternates")));
        Assert.Equal(
            [(".git/objects/info/alternates", $"a git directory's alternates the tool keeps no copy of: '{objects}' is reached through the link '{objects}', which the tool never follows in a place an isolated process writes")],
            Sorted(mirror.LeftOut));
        Assert.Empty(Directory.Exists(Path.Combine(place, "borrowed")) ? Files(Path.Combine(place, "borrowed")) : []);
    }

    /// <summary>
    /// A linked worktree's mirror holds its common git directory whole, its own record in it where git looks for it - the
    /// mirror's own .git leading there, never the tree's own .git file, which the walk of the tree passes - and its index read
    /// from that record; the mirror's own place in the record, and every other mirror's place, passed in silence.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALinkedWorktreesMirror_HoldsItsCommonDirectory_AndItsRecordWhereGitLooksForIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var common = temp.Combine("main", ".git");
        var record = Path.Combine(common, "worktrees", "tree");
        var place = Path.Combine(record, GitMirrors.PlaceName);
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(Path.Combine(common, GitMirrors.PlaceName, "tree"));
        Directory.CreateDirectory(record);
        File.WriteAllText(Path.Combine(common, GitMirrors.PlaceName, "tree", "x"), "x");
        File.WriteAllText(Path.Combine(common, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(record, "HEAD"), "ref: refs/heads/w\n");
        File.WriteAllText(Path.Combine(record, "commondir"), "../..\n");
        File.WriteAllBytes(Path.Combine(record, "index"), [7]);

        // The tree's own .git, a file leading to its record: never the mirror's, whose own link stands for it.
        File.WriteAllText(Path.Combine(tree, GitFile.Name), $"gitdir: {record}\n");

        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, record, place, commonDirectory: common);
        mirror.SyncGit(Token);
        mirror.Sync(Token);

        Assert.Equal(["HEAD", "worktrees/tree/HEAD", "worktrees/tree/commondir", "worktrees/tree/index"], GitMirror(place));
        Assert.Equal(Path.Combine(place, "git", "worktrees", "tree"), mirror.GitDirectoryPath);
        Assert.Equal(mirror.GitDirectoryPath, new FileInfo(Path.Combine(mirror.Path, GitFile.Name)).LinkTarget);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: true), mirror.TakeIndex());
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(mirror.IndexPath));
        Assert.Empty(mirror.LeftOut);
    }

    /// <summary>
    /// What git wrote in the mirror of the git directory is carried to the git directory by git's own lock protocol
    /// (<see cref="TreeMirror.SyncBack"/>): a ref git rewrote is linked from the mirror as its lock and renamed over it - the
    /// very inode git wrote - where the git directory still holds what the mirror held before git was asked; one the work
    /// moved since is not carried, the tool's lock taken away, and said; one whose lock a git of the work's holds is not
    /// carried, that lock left as it is, and said; one git removed is removed through its lock; an object git wrote is
    /// linked in once, in the directory made for it; a lock git left and a link git made are carried never - the link said.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatGitWroteInTheMirrorOfTheGitDirectory_IsCarriedBackByGitsOwnLockProtocol()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var heads = Path.Combine(real, "refs", "heads");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");

        foreach (var (name, id) in new[] { ("main", "1111"), ("held", "2222"), ("moved", "3333"), ("gone", "4444") })
        {
            Write(temp, $".git/refs/heads/{name}", id + "\n");
        }

        Directory.CreateDirectory(Path.Combine(real, "objects"));

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As git writes: an object in a directory of its own, refs through their locks, one removed, a lock left, and a link.
        var git = Path.Combine(place, "git");
        var mirrored = Path.Combine(git, "refs", "heads");
        Directory.CreateDirectory(Path.Combine(git, "objects", "ab"));
        File.WriteAllText(Path.Combine(git, "objects", "ab", "cdef01"), "object");

        foreach (var (name, id) in new[] { ("main", "5555"), ("held", "6666"), ("moved", "7777") })
        {
            Replaced(Path.Combine(mirrored, name), id + "\n");
        }

        File.Delete(Path.Combine(mirrored, "gone"));
        File.WriteAllText(Path.Combine(mirrored, "left.lock"), "8888\n");
        File.CreateSymbolicLink(Path.Combine(mirrored, "linked"), "main");

        // Meanwhile a git of the work's holds one ref's lock, and the work moves another.
        File.WriteAllText(Path.Combine(heads, "held.lock"), "work\n");
        Replaced(Path.Combine(heads, "moved"), "9999\n");

        Assert.Equal(
            [
                new LeftOutOf(".git/refs/heads/linked", "a link git made in the mirror of the git directory, which the tool carries none of: the git directory's is left as it is"),
                new LeftOutOf(".git/refs/heads/held", "'held.lock' is there: a git of the work's holds the lock, or the work put something in its place, and git's own protocol carries nothing over it"),
                new LeftOutOf(".git/refs/heads/moved", ChangedMeanwhile),
            ],
            mirror.SyncBack(baseline));

        Assert.Equal("5555\n", File.ReadAllText(Path.Combine(heads, "main")));
        Assert.Equal(Identity(mirrored, "main"), Identity(heads, "main"));
        Assert.Equal("2222\n", File.ReadAllText(Path.Combine(heads, "held")));
        Assert.Equal("work\n", File.ReadAllText(Path.Combine(heads, "held.lock")));
        Assert.Equal("9999\n", File.ReadAllText(Path.Combine(heads, "moved")));
        Assert.Equal(Identity(Path.Combine(git, "objects", "ab"), "cdef01"), Identity(Path.Combine(real, "objects", "ab"), "cdef01"));
        Assert.Equal(["held", "held.lock", "main", "moved"], Files(heads));
        Assert.False(File.Exists(Path.Combine(place, "sync-back")));
    }

    /// <summary>
    /// A ref git removed in the mirror whose removal from the git directory fails once the tool holds its lock lets that
    /// lock go, as a ref whose write fails does: the ref left as it was and said, nothing of the tool's left beside it for
    /// every later git there to fail on; and where the ref was removed and its lock alone could not be, the step said
    /// removed, naming the lock it left. Red where a removal's failure under its lock leaves the lock unnamed
    /// (TreeMirror.Unlinked).
    /// </summary>
    /// <param name="unremovable">What the git directory refuses to remove: the ref, or the tool's lock on it.</param>
    [Theory]
    [UnsupportedOSPlatform("windows")]
    [InlineData("gone")]
    [InlineData("gone.lock")]
    public void ARefGitRemovedWhoseRemovalFailsUnderItsLock_LetsTheLockGoOrSaysItLeftIt(string unremovable)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var heads = Path.Combine(tree, ".git", "refs", "heads");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/refs/heads/gone", "4444\n");

        using var mirror = Hold(tree, place, native: new RefusingRemoval(unremovable));
        mirror.SyncGit(Token);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As git removes a ref.
        File.Delete(Path.Combine(place, "git", "refs", "heads", "gone"));

        var lockLeft = string.Equals(unremovable, "gone.lock", StringComparison.Ordinal);
        Assert.Equal(
            [
                new LeftOutOf(
                    ".git/refs/heads/gone",
                    lockLeft
                        ? "it was removed; and its lock 'gone.lock', the tool's, could not be taken away (the lock is held): git there waits on it until it is removed"
                        : "it could not be removed: the lock is held"),
            ],
            mirror.SyncBack(baseline));
        string[] standing = lockLeft ? ["gone.lock", "main"] : ["gone", "main"];
        Assert.Equal(standing, Files(heads));
        Assert.Equal("4444\n", File.ReadAllText(Path.Combine(heads, lockLeft ? "gone.lock" : "gone")));
    }

    /// <summary>
    /// A ref git removed in the mirror that the work moved in the git directory meanwhile is left as the work has it, and
    /// said; the lock the tool took on it - a link of the ref as it stands, never the file the baseline weighed - is let go,
    /// so nothing of the tool's is left beside it for every later git there to fail on, nor read as a git of the work's lock
    /// by the next sync back - on every system, the git directory alone mirrored, as on Windows it is. Red where the tool's
    /// own lock is let go only where it weighs as the baseline's file (TreeMirror.Unlinked).
    /// </summary>
    /// <param name="renamed">Whether the work renames a new ref over it, as git does, or writes it in place.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefGitRemovedThatTheWorkMovedMeanwhile_IsLeftAsTheWorkHasIt_TheToolsLockLetGo(bool renamed)
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var heads = Path.Combine(tree, ".git", "refs", "heads");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/refs/heads/gone", "4444\n");

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);

        // As git removes a ref in the mirror while a git of the work's moves it in the git directory.
        File.Delete(Path.Combine(place, "git", "refs", "heads", "gone"));

        if (renamed)
        {
            Replaced(Path.Combine(heads, "gone"), "9999\n");
        }
        else
        {
            File.AppendAllText(Path.Combine(heads, "gone"), "9999\n");
        }

        Assert.Equal([new LeftOutOf(".git/refs/heads/gone", ChangedMeanwhile)], mirror.SyncBack(baseline));
        Assert.Equal(["gone", "main"], Files(heads));
        Assert.Equal(renamed ? "9999\n" : "4444\n9999\n", File.ReadAllText(Path.Combine(heads, "gone")));
    }

    /// <summary>
    /// The way back says a path of the git directory one way: from the tree, its names parted by <c>/</c> on every system -
    /// as it says a path of the tree, and as git does - where the common directory is the tree's own <c>.git</c>; below the
    /// common directory, whole and as the system spells a path, where it is another's, a linked worktree's. Red on Windows
    /// where the two parts are joined by the system's separator and the names below kept as they are
    /// (BackRoots.SaidInGit).
    /// </summary>
    [Fact]
    public void APathOfTheGitDirectory_IsSaidFromTheTreeAsGitNamesIt_OrWholeAsTheSystemDoes()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var elsewhere = temp.Combine("main", ".git");

        Assert.Equal(
            (".git/refs/heads/gone", ".git/refs/heads/gone", Path.Combine(elsewhere, "refs", "heads", "gone")),
            (Said(Path.Combine(tree, ".git")), Said(null), Said(elsewhere)));

        string Said(string? common) => new BackRoots(tree, temp.Combine("work"), common, temp.Combine("git")).SaidInGit("refs/heads/gone");
    }

    /// <summary>
    /// A ref git removed in the mirror that the git directory still holds as the baseline did is removed from it through its
    /// lock - the ref linked as <c>&lt;name&gt;.lock</c>, weighed, removed, the lock let go - nothing said and nothing of the
    /// tool's left, on every system, Windows among them, where the mirror holds the git directory alone.
    /// </summary>
    [Fact]
    public void ARefGitRemovedInTheMirror_IsRemovedFromTheGitDirectoryThroughItsLock_OnEverySystem()
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var heads = Path.Combine(tree, ".git", "refs", "heads");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/refs/heads/gone", "4444\n");

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);

        // As git removes a ref in the mirror.
        File.Delete(Path.Combine(place, "git", "refs", "heads", "gone"));

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal(["main"], Files(heads));
    }

    /// <summary>
    /// The same ref, the work's move of it meanwhile, and a crash right after the tool linked it as its lock: the next hold
    /// finishes the step, the lock told the tool's by the inode it is a link of - the ref's very own, changed since or not,
    /// as no git makes its lock a link of the file it locks - and let go, the ref left as the work has it, said; never the
    /// lock taken for a git of the work's and left for every later git there to fail on; on every system. Red where a
    /// crash's lock of a ref still there is told the tool's only where it weighs as the baseline's file (TreeMirror.Unlinked).
    /// </summary>
    /// <param name="renamed">Whether the work renames a new ref over it, as git does, or writes it in place.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefGitRemovedThatTheWorkMovedMeanwhile_ACrashRightAfterItsLock_IsFinished_TheLockLetGo(bool renamed)
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var heads = Path.Combine(tree, ".git", "refs", "heads");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/refs/heads/gone", "4444\n");
        var crashing = new LinkedThenCrashing("gone.lock");

        using var mirror = Hold(tree, place, native: crashing);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);

        // As git removes a ref in the mirror while a git of the work's moves it in the git directory.
        File.Delete(Path.Combine(place, "git", "refs", "heads", "gone"));

        if (renamed)
        {
            Replaced(Path.Combine(heads, "gone"), "9999\n");
        }
        else
        {
            File.AppendAllText(Path.Combine(heads, "gone"), "9999\n");
        }

        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        Assert.Equal(["gone", "gone.lock", "main"], Files(heads));

        using var again = Hold(tree, place);

        Assert.Equal([new LeftOutOf(".git/refs/heads/gone", ChangedMeanwhile)], again.Finished);
        Assert.Equal(["gone", "main"], Files(heads));
        Assert.Equal(renamed ? "9999\n" : "4444\n9999\n", File.ReadAllText(Path.Combine(heads, "gone")));
    }

    /// <summary>
    /// A file of the git directory git writes in place - a reflog it appends to, <c>FETCH_HEAD</c> - is held in the mirror as
    /// a copy, never the git directory's inode, while what git writes only through its lock and a rename, a ref and an object,
    /// is the very inode; and what git appended to the copy in place is carried back by the lock protocol as every other
    /// write is, with the ref it records.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFileGitWritesInPlace_IsACopyInTheMirror_AndWhatGitAppendedToIt_IsCarriedBackByTheLockProtocol()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/logs/HEAD", "a\n");
        Write(temp, ".git/logs/refs/heads/main", "a\n");
        Write(temp, ".git/FETCH_HEAD", "f\n");
        Write(temp, ".git/objects/ab/cdef", "o");

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);

        Assert.NotEqual(Identity(Path.Combine(real, "logs"), "HEAD"), Identity(Path.Combine(git, "logs"), "HEAD"));
        Assert.NotEqual(Identity(real, "FETCH_HEAD"), Identity(git, "FETCH_HEAD"));
        Assert.Equal("a\n", File.ReadAllText(Path.Combine(git, "logs", "HEAD")));
        Assert.Equal(Identity(Path.Combine(real, "refs", "heads"), "main"), Identity(Path.Combine(git, "refs", "heads"), "main"));
        Assert.Equal(Identity(Path.Combine(real, "objects", "ab"), "cdef"), Identity(Path.Combine(git, "objects", "ab"), "cdef"));
        Assert.Empty(mirror.Copies);

        // As git moves a ref: the ref through its lock, each reflog appended to in place.
        var baseline = mirror.Listed(Token);
        Replaced(Path.Combine(git, "refs", "heads", "main"), "5555\n");
        File.AppendAllText(Path.Combine(git, "logs", "HEAD"), "b\n");
        File.AppendAllText(Path.Combine(git, "logs", "refs", "heads", "main"), "b\n");

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal("5555\n", File.ReadAllText(Path.Combine(real, "refs", "heads", "main")));
        Assert.Equal("a\nb\n", File.ReadAllText(Path.Combine(real, "logs", "HEAD")));
        Assert.Equal("a\nb\n", File.ReadAllText(Path.Combine(real, "logs", "refs", "heads", "main")));
        Assert.Equal("f\n", File.ReadAllText(Path.Combine(real, "FETCH_HEAD")));
        Assert.Equal(["HEAD", "refs/heads/main"], Files(Path.Combine(real, "logs")));

        // Held as a copy again at the next sync, whatever inode the way back put in the git directory.
        mirror.SyncGit(Token);

        Assert.NotEqual(Identity(Path.Combine(real, "logs"), "HEAD"), Identity(Path.Combine(git, "logs"), "HEAD"));
    }

    /// <summary>
    /// What git appended in place to the mirror's copy of a reflog is weighed against the git directory's file as it stood
    /// when copied, by its length and time too, never by its inode alone: one the work appended to meanwhile - the very inode -
    /// is left as the work wrote it, and said; and no reflog is carried where a ref's step was not, so none records a move the
    /// git directory never made.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AReflogTheWorkAppendedToMeanwhile_IsLeftAsItIs_AndNoReflogIsCarriedBesideARefThatWasNot()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/logs/HEAD", "a\n");

        using (var mirror = Hold(tree, place))
        {
            mirror.SyncGit(Token);
            var baseline = mirror.Listed(Token);
            File.AppendAllText(Path.Combine(git, "logs", "HEAD"), "b\n");

            // Meanwhile the work's git appends to the git directory's own, in place.
            File.AppendAllText(Path.Combine(real, "logs", "HEAD"), "w\n");

            Assert.Equal([new LeftOutOf(".git/logs/HEAD", ChangedMeanwhile)], mirror.SyncBack(baseline));
            Assert.Equal("a\nw\n", File.ReadAllText(Path.Combine(real, "logs", "HEAD")));
            Assert.Equal(PathKind.None, Kind(Path.Combine(real, "logs"), "HEAD.lock"));
        }

        Write(temp, ".git/logs/refs/heads/main", "a\n");

        using (var mirror = Hold(tree, place))
        {
            mirror.SyncGit(Token);
            var baseline = mirror.Listed(Token);
            Replaced(Path.Combine(git, "refs", "heads", "main"), "5555\n");
            File.AppendAllText(Path.Combine(git, "logs", "HEAD"), "b\n");
            File.AppendAllText(Path.Combine(git, "logs", "refs", "heads", "main"), "b\n");

            // Meanwhile a git of the work's holds the ref's lock.
            File.WriteAllText(Path.Combine(real, "refs", "heads", "main.lock"), "work\n");

            Assert.Equal(
                [
                    new LeftOutOf(".git/refs/heads/main", "'main.lock' is there: a git of the work's holds the lock, or the work put something in its place, and git's own protocol carries nothing over it"),
                    new LeftOutOf(".git/logs/HEAD", ReflogNotCarried),
                    new LeftOutOf(".git/logs/refs/heads/main", ReflogNotCarried),
                ],
                mirror.SyncBack(baseline));
            Assert.Equal("1111\n", File.ReadAllText(Path.Combine(real, "refs", "heads", "main")));
            Assert.Equal("a\nw\n", File.ReadAllText(Path.Combine(real, "logs", "HEAD")));
            Assert.Equal("a\n", File.ReadAllText(Path.Combine(real, "logs", "refs", "heads", "main")));
        }
    }

    /// <summary>
    /// A ref whose step was not carried withholds its own reflog alone: the reflog of every other ref git moved is carried
    /// with it, and <c>HEAD</c>'s where <c>HEAD</c> names another branch - a linked worktree's <c>HEAD</c>'s withheld where
    /// that one names the ref left - so none records a move the git directory never made, and none it made is lost. What git
    /// wrote in the copy of a reflog withheld is the git directory's again at the next sync.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ARefLeftBehind_WithholdsItsOwnReflogAlone()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        Write(temp, ".git/refs/heads/other", "1111\n");
        Write(temp, ".git/logs/HEAD", "a\n");
        Write(temp, ".git/logs/refs/heads/main", "a\n");
        Write(temp, ".git/logs/refs/heads/other", "a\n");
        Write(temp, ".git/worktrees/w/HEAD", "ref: refs/heads/other\n");
        Write(temp, ".git/worktrees/w/logs/HEAD", "a\n");

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);
        Replaced(Path.Combine(git, "refs", "heads", "main"), "5555\n");
        Replaced(Path.Combine(git, "refs", "heads", "other"), "6666\n");
        File.AppendAllText(Path.Combine(git, "logs", "HEAD"), "b\n");
        File.AppendAllText(Path.Combine(git, "logs", "refs", "heads", "main"), "b\n");
        File.AppendAllText(Path.Combine(git, "logs", "refs", "heads", "other"), "b\n");
        File.AppendAllText(Path.Combine(git, "worktrees", "w", "logs", "HEAD"), "b\n");

        // Meanwhile a git of the work's holds the lock of the branch the main HEAD does not name, and the worktree's does.
        File.WriteAllText(Path.Combine(real, "refs", "heads", "other.lock"), "work\n");

        Assert.Equal(
            [
                new LeftOutOf(".git/refs/heads/other", "'other.lock' is there: a git of the work's holds the lock, or the work put something in its place, and git's own protocol carries nothing over it"),
                new LeftOutOf(".git/logs/refs/heads/other", ReflogNotCarried),
                new LeftOutOf(".git/worktrees/w/logs/HEAD", ReflogNotCarried),
            ],
            mirror.SyncBack(baseline));
        Assert.Equal("5555\n", File.ReadAllText(Path.Combine(real, "refs", "heads", "main")));
        Assert.Equal("a\nb\n", File.ReadAllText(Path.Combine(real, "logs", "HEAD")));
        Assert.Equal("a\nb\n", File.ReadAllText(Path.Combine(real, "logs", "refs", "heads", "main")));
        Assert.Equal("1111\n", File.ReadAllText(Path.Combine(real, "refs", "heads", "other")));
        Assert.Equal("a\n", File.ReadAllText(Path.Combine(real, "logs", "refs", "heads", "other")));
        Assert.Equal("a\n", File.ReadAllText(Path.Combine(real, "worktrees", "w", "logs", "HEAD")));

        mirror.SyncGit(Token);

        Assert.Equal("a\n", File.ReadAllText(Path.Combine(git, "logs", "refs", "heads", "other")));
        Assert.Equal("1111\n", File.ReadAllText(Path.Combine(git, "refs", "heads", "other")));
    }

    /// <summary>
    /// A file of the git directory the mirror holds a copy of is weighed at the way back by what it held when copied too, not
    /// by its inode, length and time alone: one the work rewrote in place meanwhile to the same length, within one tick of the
    /// clock - its time as it was - is told changed, left as the work wrote it, and said; no lock of the tool's left.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ACopiedFileTheWorkRewroteInPlace_ToTheSameLengthAndTime_IsToldChanged_AndLeftAsItIs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/FETCH_HEAD", "f1\n");
        File.SetLastWriteTimeUtc(Path.Combine(real, "FETCH_HEAD"), old);

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);
        var identity = Identity(real, "FETCH_HEAD");

        // As a fetch over the mirror rewrites FETCH_HEAD in place.
        File.WriteAllText(Path.Combine(git, "FETCH_HEAD"), "g1\n");

        // Meanwhile the work's fetch rewrites the git directory's own in place to as many bytes, within the same tick.
        File.WriteAllText(Path.Combine(real, "FETCH_HEAD"), "w1\n");
        File.SetLastWriteTimeUtc(Path.Combine(real, "FETCH_HEAD"), old);

        Assert.Equal(identity, Identity(real, "FETCH_HEAD"));
        Assert.Equal([new LeftOutOf(".git/FETCH_HEAD", ChangedMeanwhile)], mirror.SyncBack(baseline));
        Assert.Equal("w1\n", File.ReadAllText(Path.Combine(real, "FETCH_HEAD")));
        Assert.Equal(PathKind.None, Kind(real, "FETCH_HEAD.lock"));
    }

    /// <summary>
    /// A large-file store's object (<c>lfs/objects/</c>), written once and named by what it holds, is the git directory's own
    /// inode in the mirror, never a copy, and one git-lfs writes over the mirror is linked back where nothing is there - done
    /// where the work's fetched the same meanwhile, nothing said; what it writes through, <c>lfs/tmp/</c>, is carried never.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALargeFileStoresObject_IsLinkedNeverCopied_AndCarriedOnce_ItsTemporariesNever()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        var large = new string('a', 64);
        var other = new string('b', 64);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, $".git/lfs/objects/aa/bb/{large}", "large");

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);

        Assert.Equal(Identity(Path.Combine(real, "lfs", "objects", "aa", "bb"), large), Identity(Path.Combine(git, "lfs", "objects", "aa", "bb"), large));

        // As git-lfs writes an object over the mirror: through a temporary of its own, then into the store.
        var baseline = mirror.Listed(Token, tree: false);
        Directory.CreateDirectory(Path.Combine(git, "lfs", "tmp"));
        File.WriteAllText(Path.Combine(git, "lfs", "tmp", "partial"), "half");
        Directory.CreateDirectory(Path.Combine(git, "lfs", "objects", "bb", "cc"));
        File.WriteAllText(Path.Combine(git, "lfs", "objects", "bb", "cc", other), "other");

        // Meanwhile the work's git-lfs fetched the same object.
        Write(temp, $".git/lfs/objects/bb/cc/{other}", "other");

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal("other", File.ReadAllText(Path.Combine(real, "lfs", "objects", "bb", "cc", other)));
        Assert.False(File.Exists(Path.Combine(real, "lfs", "tmp", "partial")));
    }

    /// <summary>
    /// A fold of writers of the git directory alone - each a command that opens no name of the work tree, as a
    /// <c>hash-object -w</c> is - reads and copies what git writes in place once, at the first sync, each file read once as it
    /// is copied: no writer after reads those bytes again - but a copy made too lately for its times to tell a write since,
    /// read once more by the first, then known settled - none lists a directory of the mirror nothing changed in, and what
    /// the syncs knew of the work tree stands. Counted, never timed: the files opened and the directories listed.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFoldOfWritersOfTheGitDirectory_ReadsWhatGitWritesInPlaceOnce_AndListsNoDirectoryNothingChangedIn()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write(temp, "d/a.txt", "a");
        Write(temp, ".git/HEAD", "ref: refs/heads/b0\n");
        Write(temp, ".git/FETCH_HEAD", "f\n");
        Write(temp, ".git/ORIG_HEAD", "1111\n");
        Write(temp, ".git/objects/ab/cdef", "o");
        File.SetLastWriteTimeUtc(Path.Combine(real, "FETCH_HEAD"), old);

        for (var at = 0; at < 8; at++)
        {
            Write(temp, $".git/refs/heads/b{at}", "1111\n");
            Write(temp, $".git/logs/refs/heads/b{at}", "a\n");
            File.SetLastWriteTimeUtc(Path.Combine(real, "logs", "refs", "heads", $"b{at}"), old);
        }

        var native = new Timed();
        native.Times[Path.Combine(tree, "d")] = (old, old);
        using var mirror = Hold(tree, place, native: native);
        var heads = Path.Combine(mirror.GitPath, "logs", "refs", "heads");
        native.Times[heads] = (old, old);
        mirror.Sync(Token);
        mirror.SyncGit(Token);

        Assert.Equal(10, native.Opened.Count(InPlace));

        // The copy of ORIG_HEAD, the git directory's written as it was copied, stands at times a write since could be given
        // again: read at the next sync back, and found settled there - as it is once those times are old enough.
        native.Times[Path.Combine(mirror.GitPath, "ORIG_HEAD")] = (old, old);
        native.Opened.Clear();
        var listings = 0;

        for (var at = 0; at < 5; at++)
        {
            native.Listed.Clear();
            var baseline = mirror.Listed(Token, tree: false);

            // As a hash-object -w over the mirror writes an object.
            Directory.CreateDirectory(Path.Combine(mirror.GitPath, "objects", $"a{at}"));
            File.WriteAllText(Path.Combine(mirror.GitPath, "objects", $"a{at}", "cdef"), $"{at}");

            Assert.Empty(mirror.SyncBack(baseline));

            listings += native.Listed.Count(path => path == heads);
            mirror.SyncGit(Token);
        }

        Assert.Equal(1, listings);
        Assert.Equal([Path.Combine(mirror.GitPath, "ORIG_HEAD")], native.Opened.Where(InPlace));
        Assert.Equal("4", File.ReadAllText(Path.Combine(real, "objects", "a4", "cdef")));

        // What the syncs knew of the work tree stands: the root alone is listed.
        native.Listed.Clear();
        mirror.Sync(Token);

        Assert.Equal([tree], Sorted(Listings(native, tree, place)));

        static bool InPlace(string path)
            => path.Contains($"{Path.DirectorySeparatorChar}logs{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || path.EndsWith($"{Path.DirectorySeparatorChar}FETCH_HEAD", StringComparison.Ordinal)
                || path.EndsWith($"{Path.DirectorySeparatorChar}ORIG_HEAD", StringComparison.Ordinal);
    }

    /// <summary>
    /// A file git locks to write that the mirror links - a ref, the git directory's own inode - written in place by the work
    /// between two commands moves no time of its directory, yet the second command's baseline weighs it as it stands then,
    /// never as an earlier listing found it: what git over the mirror writes to it after is carried, not refused as changed.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ARefTheWorkWroteInPlaceBetweenCommands_IsWeighedAsItStoodBeforeTheSecond_AndCarried()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        var native = new Timed();
        using var mirror = Hold(tree, place, native: native);
        var heads = Path.Combine(mirror.GitPath, "refs", "heads");
        native.Times[heads] = (old, old);
        mirror.SyncGit(Token);

        // A listing an earlier command made, which the next takes again where nothing of a directory moved.
        mirror.Listed(Token, tree: false);

        // The work writes the ref in place: the very inode the mirror links, its directory's times standing.
        File.WriteAllText(Path.Combine(real, "refs", "heads", "main"), "22222\n");

        Assert.Equal(Identity(Path.Combine(real, "refs", "heads"), "main"), Identity(heads, "main"));

        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);

        // As git moves the ref over the mirror, which moves the times of its directory.
        native.Times.Remove(heads);
        Replaced(Path.Combine(git, "refs", "heads", "main"), "5555\n");

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal("5555\n", File.ReadAllText(Path.Combine(real, "refs", "heads", "main")));
    }

    /// <summary>
    /// A lock git left in the mirror of the git directory, in a directory where it changed nothing else, is a change of that
    /// directory all the same: carried never, and taken away by the next sync, as that directory is listed again whatever
    /// the times of the git directory's say - so no git over the mirror after it finds the ref locked.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALockGitLeftInTheMirror_IsTakenAwayByTheNextSync_ThoughNothingElseChanged()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var real = Path.Combine(tree, ".git");
        var git = Path.Combine(place, "git");
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/refs/heads/main", "1111\n");
        var native = new Timed();
        native.Times[Path.Combine(real, "refs", "heads")] = (old, old);
        using var mirror = Hold(tree, place, native: native);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token, tree: false);

        // As a git over the mirror stopped while it held the ref's lock.
        File.WriteAllText(Path.Combine(git, "refs", "heads", "main.lock"), "5555\n");

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal(PathKind.None, Kind(Path.Combine(real, "refs", "heads"), "main.lock"));

        mirror.SyncGit(Token);

        Assert.Equal(["main"], Files(Path.Combine(git, "refs", "heads")));
    }

    /// <summary>
    /// A sync back a crash stopped between taking a ref's lock and renaming it over the ref is finished when the mirror is
    /// next held: the lock told the tool's by the inode it is a link of, and renamed over the ref - nothing said, no lock
    /// left - where the git directory's ref still is what the mirror held before git was asked.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALockOfTheToolsACrashLeft_IsFinished_WhenTheMirrorIsNextHeld()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var heads = Path.Combine(tree, ".git", "refs", "heads");
        Write(temp, ".git/refs/heads/main", "1111\n");
        var crashing = new RenameCrashing();
        using var mirror = Hold(tree, place, native: crashing);
        mirror.SyncGit(Token);
        var baseline = mirror.Listed(Token);
        Replaced(Path.Combine(place, "git", "refs", "heads", "main"), "5555\n");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        Assert.Equal("1111\n", File.ReadAllText(Path.Combine(heads, "main")));
        Assert.Equal("5555\n", File.ReadAllText(Path.Combine(heads, "main.lock")));
        Assert.True(File.Exists(Path.Combine(place, "sync-back")));

        using var again = Hold(tree, place);

        Assert.Empty(again.Finished);
        Assert.Equal("5555\n", File.ReadAllText(Path.Combine(heads, "main")));
        Assert.Equal(["main"], Files(heads));
        Assert.False(File.Exists(Path.Combine(place, "sync-back")));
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
    /// A link of the tree is held in the mirror as itself, saying the same, where what it says, followed from where it stands,
    /// leads no further than the mirror's work tree: so a link the tree tracks is what its index holds, never a change of its
    /// kind. A link to a file, a directory, nothing, a pipe the mirror leaves out, a hidden place and a directory above it - each
    /// held, and each followed in the mirror to the mirror's own entries alone: the very file, the mirror's directory, or
    /// nothing. One by a whole path, one that climbs above the tree's root, one into the tree's own .git or to it - where
    /// that .git is its last name, no link is met on the way, and the letters alone judge it - and one through another link
    /// - whose .. would go where that link leads from - left out and said. A hidden place is left out, as the
    /// work is shown nothing of it, and a link into it leads to nothing in the mirror.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALink_IsHeldAsItself_WhereItLeadsNoFurtherThanTheMirror_AndLeftOutOtherwise()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var outside = temp.Combine("outside");
        Write(temp, "plain.txt", "plain");
        Write(temp, "dir/inside.txt", "in");
        Write(temp, "dir/deeper/x.txt", "x");
        Write(temp, "hidden/secret.txt", "key");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "file.txt"), "out");
        TestLinks.Fifo(Path.Combine(tree, "pipe"));
        File.CreateSymbolicLink(Path.Combine(tree, "to-file"), "plain.txt");
        File.CreateSymbolicLink(Path.Combine(tree, "to-dir"), "dir");
        File.CreateSymbolicLink(Path.Combine(tree, "to-nothing"), "absent");
        File.CreateSymbolicLink(Path.Combine(tree, "to-pipe"), "pipe");
        File.CreateSymbolicLink(Path.Combine(tree, "to-hidden"), Path.Combine("hidden", "secret.txt"));
        File.CreateSymbolicLink(Path.Combine(tree, "dir", "up"), "..");
        File.CreateSymbolicLink(Path.Combine(tree, "to-outside"), Path.GetRelativePath(tree, outside));
        File.CreateSymbolicLink(Path.Combine(tree, "to-outside-file"), Path.Combine(outside, "file.txt"));
        File.CreateSymbolicLink(Path.Combine(tree, "into-git"), Path.Combine(".git", "config"));
        File.CreateSymbolicLink(Path.Combine(tree, "to-git"), ".git");
        File.CreateSymbolicLink(Path.Combine(tree, "through"), "dir/up/../outside/file.txt");

        using var mirror = Hold(tree, place, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(Path.Combine(tree, "hidden"), Directory: true)]));
        mirror.Sync(Token);

        Assert.Equal(["dir/deeper/x.txt", "dir/inside.txt", "plain.txt"], Mirror(place));
        Assert.Equal(
            [
                ("hidden", HiddenPlace),
                ("into-git", LinkOut),
                ("pipe", NotRegular),
                ("through", LinkThrough),
                ("to-git", LinkOut),
                ("to-outside", LinkOut),
                ("to-outside-file", LinkWhole),
            ],
            Sorted(mirror.LeftOut));

        // Each held as itself, saying the same; nothing else in the mirror's work tree a link but its own .git.
        Assert.Equal(
            [("dir/up", ".."), ("to-dir", "dir"), ("to-file", "plain.txt"), ("to-hidden", "hidden/secret.txt"), ("to-nothing", "absent"), ("to-pipe", "pipe")],
            Links(mirror.Path));

        // Followed in the mirror, to the mirror's own entries alone: the very file, the mirror's directory, or nothing.
        Assert.Equal(Identity(tree, "plain.txt"), Identity(mirror.Path, "plain.txt"));
        Assert.Equal("plain", File.ReadAllText(Path.Combine(mirror.Path, "to-file")));
        Assert.Equal("in", File.ReadAllText(Path.Combine(mirror.Path, "to-dir", "inside.txt")));
        Assert.Equal("plain", File.ReadAllText(Path.Combine(mirror.Path, "dir", "up", "plain.txt")));
        Assert.Equal(PathKind.None, Kind(mirror.Path, "pipe"));
        Assert.Equal(PathKind.None, Kind(mirror.Path, "hidden"));
        Assert.Throws<FileNotFoundException>(() => File.ReadAllBytes(Path.Combine(mirror.Path, "to-pipe")));
        Assert.Throws<FileNotFoundException>(() => File.ReadAllBytes(Path.Combine(mirror.Path, "to-hidden")));
    }

    /// <summary>Each link in the mirror's work tree but its own .git, by its path from there, and what it says, in order.</summary>
    private static (string Path, string Says)[] Links(string work)
    {
        var links = new List<(string, string)>();

        using (var root = HeldDirectory.Hold(HeldDirectory.SystemNative, work, work, make: false))
        {
            foreach (var step in HeldDirectory.Walk(root, (_, _) => true, Token))
            {
                if (step.Kind == HeldWalkKind.Met && step.Entry.Kind == PathKind.Link && !(step.Relative.Length == 0 && step.Entry.Name == GitFile.Name))
                {
                    var path = Path.Combine(step.Directory.Path, step.Entry.Name);
                    links.Add((Path.GetRelativePath(work, path), new FileInfo(path).LinkTarget!));
                }
            }
        }

        return [.. links.OrderBy(one => one.Item1, StringComparer.Ordinal)];
    }

    /// <summary>
    /// A .git file below the tree is kept only where what git follows of it leads git into the mirror's work tree alone - a
    /// relative path that never goes above the tree's root - to a directory named .git, which the mirror holds by a git
    /// directory's rules. Git follows that path over the mirror, and an absolute one - the tree's own among it - leads it into
    /// the real tree, where the work may have left a pipe for it; a relative one through a link - the mirror holds the link as
    /// itself - is left out at the sync's end, as a .. after it would go where the link leads from; and one that names a
    /// directory of any other name is left out, as git would follow that directory's commondir wherever it leads. A .git that
    /// is a link is left out, never held as one. The file kept is a copy of the bytes judged, never the work's own inode.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AGitFileBelow_IsKeptWhereItLeadsGitToADotGitInTheMirrorsWorkTree_AndALinkNever()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "git-of-sub/HEAD", "ref: refs/heads/main\n");
        Write(temp, "repo/.git/HEAD", "ref: refs/heads/main\n");
        Write(temp, "sub/.git", "gitdir: ../git-of-sub\n");
        Write(temp, "kept/.git", "gitdir: ../repo/.git\n");
        Write(temp, "out/.git", $"gitdir: {temp.Combine(".git")}\n");
        Write(temp, "absolute/.git", $"gitdir: {Path.Combine(tree, "git-of-sub")}\n");
        Directory.CreateDirectory(Path.Combine(tree, "through"));
        File.CreateSymbolicLink(Path.Combine(tree, "door"), ".");
        Write(temp, "through/.git", "gitdir: ../door/repo/.git\n");
        Directory.CreateDirectory(Path.Combine(tree, "linked"));
        File.CreateSymbolicLink(Path.Combine(tree, "linked", ".git"), "../git-of-sub");

        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        Assert.Contains("kept/.git", Mirror(place));
        Assert.DoesNotContain("sub/.git", Mirror(place));
        Assert.DoesNotContain("through/.git", Mirror(place));
        Assert.Equal(
            [
                ("absolute/.git", GitFileOut),
                ("linked/.git", GitLinkOut),
                ("out/.git", GitFileOut),
                ("sub/.git", GitFileElsewhere),
                ("through/.git", GitFileOut),
            ],
            Sorted(mirror.LeftOut));
        Assert.Equal("gitdir: ../repo/.git\n", File.ReadAllText(Path.Combine(place, "tree", "kept", ".git")));
        Assert.NotEqual(Identity(Path.Combine(tree, "kept"), ".git"), Identity(Path.Combine(mirror.Path, "kept"), ".git"));
        Assert.Equal([("door", ".")], Links(mirror.Path));
        Assert.Equal(Identity(Path.Combine(tree, "git-of-sub"), "HEAD"), Identity(Path.Combine(mirror.Path, "git-of-sub"), "HEAD"));
        Assert.Equal(PathKind.None, Kind(Path.Combine(mirror.Path, "linked"), ".git"));
    }

    /// <summary>
    /// Where the system refuses a hard link of a regular file - under protected_hardlinks, for a file of another user's; on a
    /// file system that keeps none - the mirror holds a copy of its bytes, its mode kept, and its record says so once: copied
    /// again only where the tree's file changed, so a sync that finds it as it stood asks for no link and copies nothing; where
    /// even the copy fails, the entry is left out and said with both reasons; where the link is granted again, the mirror holds
    /// the very file again and the record forgets it - as it does once the tree no longer holds the file, or the directory it
    /// was in. A refusal is never an exception past the sync.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ARefusedHardLink_IsCopiedByItsBytes_ItsModeKept_AndSaidOnce_NeverAnException()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var others = Path.Combine(tree, "others.txt");
        Write(temp, "kept.txt", "kept");
        Write(temp, "others.txt", "not mine");
        File.SetUnixFileMode(others, UnixFileMode.UserExecute | UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        var refusing = new Refusing("others.txt");

        using (var mirror = Hold(tree, place, native: refusing))
        {
            mirror.Sync(Token);
            mirror.Sync(Token);

            Assert.Equal(["kept.txt", "others.txt"], Mirror(place));
            Assert.Empty(mirror.LeftOut);
            Assert.Equal(Identity(tree, "kept.txt"), Identity(mirror.Path, "kept.txt"));
            Assert.NotEqual(Identity(tree, "others.txt"), Identity(mirror.Path, "others.txt"));
            Assert.Equal("not mine", File.ReadAllText(Path.Combine(mirror.Path, "others.txt")));
            Assert.Equal(File.GetUnixFileMode(others), File.GetUnixFileMode(Path.Combine(mirror.Path, "others.txt")));
            Assert.Equal([("others.txt", CopiedWhy)], Sorted(mirror.Copies));

            // The second sync found the tree's file as it stood when it was copied: it asked for no link of it again.
            Assert.Equal(1, refusing.Refused);

            // Changed in place: copied again, with what it holds now, and said as it was first.
            File.WriteAllText(others, "changed by the work");
            mirror.Sync(Token);

            Assert.Equal(2, refusing.Refused);
            Assert.Equal("changed by the work", File.ReadAllText(Path.Combine(mirror.Path, "others.txt")));
            Assert.Equal([("others.txt", CopiedWhy)], Sorted(mirror.Copies));

            // Granted again, and changed: the very file, and the record forgets it.
            refusing.Granted = true;
            File.WriteAllText(others, "granted");
            mirror.Sync(Token);

            Assert.Equal(Identity(tree, "others.txt"), Identity(mirror.Path, "others.txt"));
            Assert.Empty(mirror.Copies);
        }

        // Where even the copy fails: left out, said with both reasons, and nothing of it in the mirror.
        using (var mirror = Hold(tree, place, native: new Unopenable("others.txt")))
        {
            mirror.Sync(Token);

            Assert.Equal(["kept.txt"], Mirror(place));
            Assert.Equal([("others.txt", "a regular file the system would let be neither linked (linkat refused) nor copied (no file of it to read)")], Sorted(mirror.LeftOut));
            Assert.Empty(mirror.Copies);
        }

        // The record goes with the entry: once the tree no longer holds the file, or the directory it was in, nothing of it is
        // said - a statement of what the mirror holds, never of what it held.
        Write(temp, "d/inner.txt", "inner");

        using (var mirror = Hold(tree, place, native: new Refusing("others.txt", "inner.txt")))
        {
            mirror.Sync(Token);

            Assert.Equal([("d/inner.txt", CopiedWhy), ("others.txt", CopiedWhy)], Sorted(mirror.Copies));

            File.Delete(others);
            Directory.Delete(Path.Combine(tree, "d"), recursive: true);
            mirror.Sync(Token);

            Assert.Empty(mirror.Copies);
            Assert.Equal(["kept.txt"], Mirror(place));
        }
    }

    /// <summary>
    /// git asked over the mirror never opens a name of the real tree. Asked of the real git, with a time limit that the test
    /// alone gives - the product never times out - so that a regression fails here instead of hanging the suite. Two ways a
    /// mirror could once have led git into the tree, each with a pipe the work left where git would open it: a .git file
    /// naming the tree's own path absolutely, and a .git that is a link to a directory of the tree.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AGitAskedOverTheMirror_NeverOpensTheRealTree_ThroughADotGitFileOrALink()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var harness = new HarnessFactory();
        Directory.CreateDirectory(tree);
        await harness.InitializeGitRepositoryAsync(tree, Token);
        Write(temp, "tracked.txt", "tracked\n");
        await harness.CommitAllAsync(tree, "base", Token);

        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        // A git directory of the tree with a pipe for its HEAD - witnessed, so a git that opens it is let through and counted,
        // never held, and no wait of the test is on a time; a .git file naming it by the tree's own absolute path; a .git
        // that is a link to it.
        Write(temp, "hidden/.git/objects/keep", "");
        Write(temp, "hidden/.git/refs/keep", "");
        var witness = TestLinks.Witnessed(Path.Combine(tree, "hidden", ".git", "HEAD"));
        Write(temp, "absolute/.git", $"gitdir: {Path.Combine(tree, "hidden", ".git")}\n");
        Directory.CreateDirectory(Path.Combine(tree, "linked"));
        File.CreateSymbolicLink(Path.Combine(tree, "linked", ".git"), Path.Combine(tree, "hidden", ".git"));
        GitCommandResult asked;
        int opened;

        try
        {
            asked = await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: Token);
        }
        finally
        {
            opened = witness.Release();
        }

        Assert.Equal(0, opened);
        Assert.Equal(0, asked.ExitCode);
    }

    /// <summary>
    /// The work can re-aim a link after the mirror judged it: it watches a file's link count to know the sync is past, and
    /// puts a pipe where the link leads before git reads. git, since 2.38, opens no .gitattributes or .gitmodules that is
    /// itself a link - it warns and goes on (measured on 2.43.0) - but a link to a directory is followed to the names in it:
    /// a tracked directory of the tree replaced by a link to another, whose .gitattributes becomes a pipe after the sync. The
    /// mirror holds the link as itself, leading to the mirror's own directory, whose files are the inodes they were at the
    /// sync, so nothing leads where the work writes. What reads d/.gitattributes is the check-attr the tool asks for a file's attributes;
    /// status, the refresh and diff report by stat alone, and add does not descend into a link (measured). Asked of the mirror
    /// directly, the sync done and the pipe made - a witness of it (<see cref="TestLinks.Witness"/>), which lets a reader
    /// through and counts it, so nothing is bounded by a time and nothing can wait for ever.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ATargetSwappedForAPipeAfterTheSync_HoldsTheInodeTheMirrorLinked_SoGitOverTheMirrorNeverWaits()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var harness = new HarnessFactory();
        Directory.CreateDirectory(tree);
        await harness.InitializeGitRepositoryAsync(tree, Token);
        Write(temp, "tracked.txt", "tracked\n");
        Write(temp, "d/x.txt", "x\n");
        Write(temp, "d/.gitattributes", "*.txt text=auto\n");
        await harness.CommitAllAsync(tree, "base", Token);

        // The work replaces the tracked directory by a link to another of the tree that holds the same names.
        Write(temp, "other/x.txt", "x\n");
        Write(temp, "other/.gitattributes", "*.txt text=auto\n");
        Directory.Delete(Path.Combine(tree, "d"), recursive: true);
        File.CreateSymbolicLink(Path.Combine(tree, "d"), "other");

        var git = Path.Combine(tree, ".git");

        using (var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, git, Path.Combine(git, GitMirrors.PlaceName)))
        {
            // The mirror judges the link while what it leads to holds a regular .gitattributes.
            mirror.Sync(Token);

            // The work puts a pipe there now, after the sync - witnessed, so a git that opens it is let through and counted,
            // never held: a mirror that held the link as spelt would have git read it.
            File.Delete(Path.Combine(tree, "other", ".gitattributes"));
            var witness = TestLinks.Witnessed(Path.Combine(tree, "other", ".gitattributes"));
            var over = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
            GitCommandResult attributes, asked;
            int opened;

            try
            {
                // What reads the attributes of the directory a path is in, through a link to it: the check-attr the tool asks
                // for a file's attributes. Status, the refresh and diff report the entries under d by their stat alone, and add
                // does not descend into a link (measured on 2.43.0); this one reads d/.gitattributes, where the pipe is.
                attributes = await over.RunAsync(mirror.Path, ["--git-dir=" + git, "--work-tree=" + mirror.Path, "check-attr", "text", "--", "d/x.txt"], cancellationToken: Token);
                asked = await over.RunAsync(mirror.Path, ["--no-optional-locks", "--git-dir=" + git, "--work-tree=" + mirror.Path, "status", "--porcelain"], cancellationToken: Token);
            }
            finally
            {
                opened = witness.Release();
            }

            Assert.Equal(0, opened);
            Assert.Equal(0, attributes.ExitCode);
            Assert.Equal("d/x.txt: text: auto\n", attributes.StandardOutput.TrimEnd('\n') + "\n");
            Assert.Equal(0, asked.ExitCode);

            // What the mirror holds, judged by handles before anything of it is read: a link to the pipe would have whoever
            // reads it wait - the test itself.
            Assert.Equal(PathKind.Link, Kind(mirror.Path, "d"));
            Assert.Equal(PathKind.File, Kind(Path.Combine(mirror.Path, "other"), ".gitattributes"));
            Assert.Equal("*.txt text=auto\n", File.ReadAllText(Path.Combine(mirror.Path, "d", ".gitattributes")));
        }
    }

    /// <summary>
    /// A directory another process removes while a sync's walk is below it - as a run drops an agent's graph records while a
    /// git is asked over the main checkout - never fails the sync: the walk goes on from the nearest directory that stands,
    /// every other directory listed once, and the mirror holds the tree as it then stands - the directory gone, or gone with
    /// the one it was in, a file or another directory in its place. One that goes at every turn is left out and said, so the
    /// sync ends, and the next one takes it. Red where the walk ends at a directory gone (HeldDirectory.Walked):
    /// HeldAboveGoneException, and a review's agent was not created.
    /// </summary>
    [Theory]
    [InlineData("gone", 1)]
    [InlineData("gone with its parent", 1)]
    [InlineData("a file", 1)]
    [InlineData("a directory", 1)]
    [InlineData("a directory", 50)]
    public void ADirectoryThatGoesWhileASyncIsBelowIt_NeverFailsTheSync_AndTheMirrorIsTheTreeAsItStands(string becomes, int times)
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a/keep.txt", "k");
        Write(temp, "a/b/y.txt", "y");
        Write(temp, "a/b/c/x.txt", "x");
        Write(temp, "a/z/w.txt", "w");
        Write(temp, "z/v.txt", "v");
        var going = Path.Combine(tree, "a", "b");
        var made = 0;

        var native = new GoneWhileBelowNative(
            going,
            () =>
            {
                Directory.Delete(becomes == "gone with its parent" ? Path.Combine(tree, "a") : going, recursive: true);

                if (becomes == "a file")
                {
                    File.WriteAllText(going, "a file now");
                }
                else if (becomes == "a directory")
                {
                    Write(temp, $"a/b/c/new{++made}.txt", "n");
                }
            },
            times);

        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);

        // Entered again once, whatever goes then.
        Assert.Equal(Math.Min(times, 2), native.Done);
        Assert.Equal(
            times == 1 ? [] : [("a/b", $"a directory that could not be entered: '{going}', which a walk below it was to come back to, is gone")],
            Sorted(mirror.LeftOut));
        Assert.Equal([.. Tree().Where(file => times == 1 || !file.StartsWith("a/b/", StringComparison.Ordinal))], Mirror(place));

        // No directory that stands is walked twice for one that went.
        foreach (var stands in new[] { tree, Path.Combine(tree, "z") })
        {
            Assert.Single(native.Listed, path => path == stands);
        }

        Assert.True(native.Listed.Count(path => path == Path.Combine(tree, "a")) == 1);
        Assert.True(native.Listed.Count(path => path == Path.Combine(tree, "a", "z")) <= 1);

        // As the tree stands, whole, where nothing goes: what was left out is taken by the next sync.
        using var still = Hold(tree, place);
        still.Sync(Token);

        Assert.Empty(still.LeftOut);
        Assert.Equal(Tree(), Mirror(place));

        string[] Tree() => [.. Files(tree).Where(file => !file.StartsWith(".git/", StringComparison.Ordinal))];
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
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; Windows keeps names of UTF-16.");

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
    /// instead of the tree's own: read from the mirror of the git directory as the last sync of it left it - the tree's own
    /// index by its inode, never by a name the work wrote - taken where the tree's index is new or changed and then said
    /// fresh, for the owner to refresh once; not taken again while the tree's index stands as it did, nor where git rewrote
    /// it with the same bytes; and none where the tree has none, or where what stands at its name is no file.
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
        mirror.SyncGit(Token);

        // No index of the tree's: none of the mirror's, and nothing fresh.
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Assert.False(File.Exists(mirror.IndexPath));

        // Made: fresh, the tree's bytes, beside the work tree and not in it, and of the index's own time, to what the tool reads of one: a tenth of a microsecond, the rest cut off.
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567);
        File.WriteAllBytes(index, [1, 2, 3]);
        File.SetLastWriteTimeUtc(index, written);
        mirror.SyncGit(Token);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: true), mirror.TakeIndex());
        Assert.Equal(File.GetLastWriteTimeUtc(index), File.GetLastWriteTimeUtc(mirror.IndexPath));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(mirror.IndexPath));
        Assert.Equal(Path.Combine(place, "index"), mirror.IndexPath);
        Assert.Equal(["a.txt"], Mirror(place));

        // Stands as it did: not taken again.
        mirror.SyncGit(Token);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());

        // Rewritten under another inode with the same bytes: not taken again; with other bytes: taken again, fresh.
        Replaced(index, [1, 2, 3]);
        mirror.SyncGit(Token);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Replaced(index, [1, 2, 3, 4]);
        mirror.SyncGit(Token);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: true), mirror.TakeIndex());
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(mirror.IndexPath));

        // Gone from the tree: gone from the mirror.
        File.Delete(index);
        mirror.SyncGit(Token);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Assert.False(File.Exists(mirror.IndexPath));

        // A pipe the work put at its name: left out of the mirror of the git directory, said, and never read - none copied.
        TestLinks.Fifo(index);
        mirror.SyncGit(Token);
        Assert.Equal(new IndexCopy(mirror.IndexPath, Fresh: false), mirror.TakeIndex());
        Assert.False(File.Exists(mirror.IndexPath));
        Assert.Equal([(".git/index", NotRegular)], Sorted(mirror.LeftOut));
    }

    /// <summary>
    /// What a crash left is removed whole before a mirror is made anew: the mirror is the tree's as the tree is now, never
    /// what an earlier one held. So the place is new to its last name - what stood beside the work tree is gone, and the
    /// work tree's .git, which a crash left leading wherever it led, is the link the harness makes to the mirror of this
    /// tree's git directory and no other: a mirror made over what was there would have git read a git directory nothing
    /// verified.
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
        Directory.CreateDirectory(Path.Combine(place, "tree"));
        Directory.CreateSymbolicLink(Path.Combine(place, "tree", GitFile.Name), temp.Combine("another", ".git"));

        using (var mirror = Hold(tree, place))
        {
            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(place));
            Assert.False(Directory.Exists(Path.Combine(place, "stale")));
            Assert.Equal(Path.Combine(place, "git"), new FileInfo(Path.Combine(place, "tree", GitFile.Name)).LinkTarget);
        }
    }

    /// <summary>
    /// A directory the walk cannot enter is held by the mirror no longer: one the work made unreadable between two syncs -
    /// open to pass through on Linux, not to be listed - is removed from the mirror with what it held, so the program asked
    /// over the mirror is told nothing of what the work keeps from it, and the tree's own word of why is said
    /// (<see cref="TreeMirror.LeftOut"/>). Readable again, it is taken as the tree has it - though the directory it is in
    /// stood by its times all along, as a change of a directory's mode moves no time of the one it is in: that one is listed
    /// again at the next sync, which tries it again.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatCannotBeEntered_IsHeldNoLonger_AndSaidSo()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "p/d/a.txt", "a");
        Write(temp, "top.txt", "top");
        var p = Path.Combine(tree, "p");
        var d = Path.Combine(p, "d");
        var native = new Timed();
        native.Times[p] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        using var mirror = Hold(tree, place, native: native);

        mirror.Sync(Token);
        Assert.Equal(["p/d/a.txt", "top.txt"], Mirror(place));

        File.SetUnixFileMode(d, UnixFileMode.UserExecute);

        try
        {
            Assert.SkipWhen(Listable(d), "This process lists what it may not, as root does.");

            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(place));
            var said = Assert.Single(mirror.LeftOut);
            Assert.Equal("p/d", said.Path);
            Assert.StartsWith("a directory that could not be entered: ", said.Why, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        mirror.Sync(Token);

        Assert.Equal(["p/d/a.txt", "top.txt"], Mirror(place));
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
    /// No walk of the mirror enters the tree's git directory or the mirror's own place in it, whatever leads there: the mirror
    /// is made inside the git directory, and a walk inside it would walk into the very mirror it is making, each level under
    /// the last, until the disk or the memory ran out. No walk follows a link: one out of the tree - to the tree's own parent,
    /// to the root of the file system - is left out as one, as is one into the tree's own .git; and a git directory that stands in the
    /// tree as a plain directory, which no link leads to, is left out by what tells it from every other directory. Held through
    /// the test's own count of a walk's steps (<see cref="Bounded"/>), so a break that removes either rule ends in an
    /// exception, never in a machine out of memory.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALinkOutOfTheTreeOrIntoItsGit_AndAGitDirectoryInTheTree_AreLeftOut_SoNoWalkEntersTheMirrorsOwnPlace()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "top.txt", "top");
        File.CreateSymbolicLink(Path.Combine(tree, "door"), ".git");
        File.CreateSymbolicLink(Path.Combine(tree, "up"), "..");
        File.CreateSymbolicLink(Path.Combine(tree, "root"), "/");

        using (var mirror = Hold(tree, place, native: new Bounded(64)))
        {
            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(place));
            Assert.Equal([("door", LinkOut), ("root", LinkWhole), ("up", LinkOut)], Sorted(mirror.LeftOut));
        }

        // A git directory the tree holds under another name than .git, below a directory of it, the mirror's place inside it:
        // met by the walk as a plain directory of the tree, and told by its identity alone.
        var gitDirectory = Path.Combine(tree, "inner", "repository");
        var inside = Path.Combine(gitDirectory, GitMirrors.PlaceName);
        Directory.CreateDirectory(gitDirectory);
        File.Delete(Path.Combine(tree, "door"));
        File.Delete(Path.Combine(tree, "up"));
        File.Delete(Path.Combine(tree, "root"));

        using (var mirror = TreeMirror.Hold(new Bounded(64), new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, gitDirectory, inside))
        {
            mirror.Sync(Token);

            Assert.Equal(["top.txt"], Mirror(inside));
            Assert.Equal([("inner/repository", OwnPlace)], Sorted(mirror.LeftOut));
        }
    }

    /// <summary>
    /// A .git file is judged by what git follows of it, as git reads one (<see cref="GitFile.Followed"/>), and as git follows
    /// it over the mirror: an absolute path is left out whatever names stand below the file's directory that spell it again
    /// there; a path into the tree's own .git, which in the mirror is the link to the real git directory - from which a ..
    /// leads into the real tree - is left out, a submodule's git directory there among it, and that .git itself, where no
    /// link is met on the way and the letters alone judge it; a path that climbs above the tree's root is left out; and a path
    /// that a second line goes on with, which git reads whole, is judged whole. A relative path that stays in the tree is kept.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AGitFile_IsJudgedByWhatGitFollowsOfIt_OverTheMirror_ThePathWholeAndAsTheMirrorHoldsTheNames()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "hidden/.git/HEAD", "ref: refs/heads/main\n");
        Write(temp, "hidden/.git/objects/keep", "");
        Write(temp, "hidden/.git/refs/keep", "");

        // The absolute path, and below the file's directory the same names made again: walked as if relative, they would be found.
        Write(temp, "absolute/.git", $"gitdir: {Path.Combine(tree, "hidden", ".git")}\n");
        Write(temp, Path.Combine("absolute", tree.TrimStart('/'), "hidden", ".git", "HEAD"), "ref: refs/heads/main\n");

        Write(temp, "through/.git", "gitdir: ../.git/../hidden/.git\n");
        Write(temp, "submodule/.git", "gitdir: ../.git/modules/submodule\n");
        Write(temp, "lines/.git", "gitdir: ../hidden/.git\n/../../../outside/.git\n");
        Write(temp, "whole/.git", "gitdir: ../.git\n");
        Write(temp, "above/.git", "gitdir: ../../outside/repository\n");
        Write(temp, "kept/.git", "gitdir: ../hidden/.git\n");

        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        Assert.Equal(
            [
                ("above/.git", GitFileOut),
                ("absolute/.git", GitFileOut),
                ("lines/.git", GitFileOut),
                ("submodule/.git", GitFileOut),
                ("through/.git", GitFileOut),
                ("whole/.git", GitFileOut),
            ],
            Sorted(mirror.LeftOut));
        Assert.Equal("gitdir: ../hidden/.git\n", File.ReadAllText(Path.Combine(mirror.Path, "kept", ".git")));
        Assert.Equal(PathKind.None, Kind(Path.Combine(mirror.Path, "absolute"), ".git"));
    }

    /// <summary>
    /// A .git file the mirror keeps is a copy of the bytes it judged, never the work's own inode: the work can rewrite the
    /// tree's file in place once it was judged, and git over the mirror reads what was judged, not what the work wrote after.
    /// It is copied and judged again at each sync, its directory listed whatever its times say - a rewrite in place moves no
    /// time of the directory's - so a line rewritten to lead out of the mirror is left out at the next sync.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AGitFile_IsACopyOfTheBytesJudged_AndJudgedAgainAtEachSync_WhateverItsDirectorysTimesSay()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "repository/.git/HEAD", "ref: refs/heads/main\n");
        Write(temp, "sub/.git", "gitdir: ../repository/.git\n");
        var sub = Path.Combine(tree, "sub");
        var native = new Timed();
        native.Times[sub] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);

        Assert.Contains("sub/.git", Mirror(place));
        Assert.NotEqual(Identity(sub, ".git"), Identity(Path.Combine(mirror.Path, "sub"), ".git"));

        // Rewritten in place, the same inode: the mirror holds what it judged.
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: /elsewhere/.git\n");
        Assert.Equal("gitdir: ../repository/.git\n", File.ReadAllText(Path.Combine(mirror.Path, "sub", ".git")));

        // The directory's times as they were: listed all the same, and the rewritten file judged again.
        native.Listed.Clear();
        mirror.Sync(Token);

        Assert.Contains(sub, Listings(native, tree, place));
        Assert.Equal([("sub/.git", GitFileOut)], Sorted(mirror.LeftOut));
        Assert.Equal(PathKind.None, Kind(Path.Combine(mirror.Path, "sub"), ".git"));
    }

    /// <summary>
    /// Links that lead through each other cost a sync one entry each, as no walk follows a link: twelve directories, each with
    /// two links to the next, which a walk through them would take 2^11 times over by ways, are held as the 22 links they are,
    /// within the test's own count of a walk's steps (<see cref="Bounded"/>); and a link that ends at another link is held, as
    /// that one is weighed on its own.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void LinksThatLeadThroughEachOther_AreHeldOnceEach_SoASyncCostsAsTheTree_NotAsTheWaysThroughIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        const int Count = 12;

        for (var at = 0; at < Count; at++)
        {
            Directory.CreateDirectory(Path.Combine(tree, $"d{at}"));

            if (at < Count - 1)
            {
                File.CreateSymbolicLink(Path.Combine(tree, $"d{at}", "l1"), $"../d{at + 1}");
                File.CreateSymbolicLink(Path.Combine(tree, $"d{at}", "l2"), $"../d{at + 1}");
            }
        }

        Write(temp, $"d{Count - 1}/f.txt", "f");

        using var mirror = Hold(tree, place, native: new Bounded(200));
        mirror.Sync(Token);

        Assert.Equal([$"d{Count - 1}/f.txt"], Mirror(place));
        Assert.Empty(mirror.LeftOut);
        Assert.Equal(2 * (Count - 1), Links(mirror.Path).Length);
        Assert.Equal("f", File.ReadAllText(Path.Combine(mirror.Path, "d0", "l1", "l2", "l1", "l2", "l1", "l2", "l1", "l2", "l1", "l2", "l1", "f.txt")));
    }

    /// <summary>
    /// A directory that stood since the last sync is opened and not listed, and the directories it holds are each looked at
    /// by their own times: a change made two directories down, which moves no time of the directory between, is taken, and
    /// only the directory it was made in is listed. A directory's times move with what is made, removed or renamed in it
    /// alone, never with what changes below.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASync_TakesAChangeBelowADirectoryThatStood_ListingOnlyTheDirectoryItWasMadeIn()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a/b/x.txt", "x");
        var native = new Timed();
        var a = Path.Combine(tree, "a");
        var b = Path.Combine(tree, "a", "b");
        native.Times[a] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Times[b] = (new DateTime(2000, 2, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 2, 1, 0, 0, 0, DateTimeKind.Utc));

        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);

        Assert.Equal(["a/b/x.txt"], Mirror(place));

        // A file made in b: b's times move, a's do not.
        Write(temp, "a/b/new.txt", "new");
        native.Times[b] = (new DateTime(2001, 2, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2001, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Listed.Clear();
        mirror.Sync(Token);

        Assert.Equal(["a/b/new.txt", "a/b/x.txt"], Mirror(place));
        Assert.Equal([tree, b], Sorted(Listings(native, tree, place)));
    }

    /// <summary>
    /// A sync back that fails before it carries anything - its journal refused, as on a full disk - forgets what the syncs
    /// knew all the same: git wrote the mirror's directories, and a directory stood by the tree's times would else keep git's
    /// writes as the tree's at every later sync. The next sync lists it, and the mirror holds the tree's entries again.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASyncBackThatFails_ForgetsWhatTheSyncsKnew_SoTheNextSyncTakesTheTreeAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "d/x.txt", "x");
        var native = new JournalRefused();
        var stood = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Times[tree] = stood;
        native.Times[Path.Combine(tree, "d")] = stood;

        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As a writer over the mirror: a file made in d, which the sync back is to carry - and cannot.
        File.WriteAllText(Path.Combine(mirror.Path, "d", "new.txt"), "n");
        native.RefusesJournal = true;

        Assert.Throws<IOException>(() => mirror.SyncBack(baseline));

        native.RefusesJournal = false;
        mirror.Sync(Token);

        Assert.Equal(["d/x.txt"], Mirror(place));
        Assert.False(File.Exists(Path.Combine(tree, "d", "new.txt")));
    }

    /// <summary>
    /// A sync back whose journal's writing meets a full disk raises what the writing met, as it came: the journal's writer's
    /// close after it, flushing to the same full disk, is no end of its own (TemporaryBeside.Written). The journal is more
    /// than twice the 4096 bytes its file's stream holds before it writes (HeldDirectory.Write), so the writing itself meets
    /// the disk before any close. Red where the journal's writer is closed around its writing, its flush's failure raised in
    /// the writing's place (TreeMirror.Journaled).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASyncBackWhoseJournalsWritingMeetsAFullDisk_RaisesWhatTheWritingMet_NeverItsWritersClose()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var native = new JournalUnwritable();
        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        var name = new string('n', 200);

        // Files made over the mirror, each a line of the journal holding its name in base 64, longer than the name: more
        // lines than 2 * 4096 bytes of names fill.
        foreach (var at in Enumerable.Range(0, (2 * 4096 / name.Length) + 1))
        {
            File.WriteAllText(Path.Combine(mirror.Path, $"{name}{at:D3}"), "n");
        }

        native.Unwritable = true;
        var thread = Environment.CurrentManagedThreadId;
        var thrown = new List<Exception>();
        Exception? raised;

        // Each file failure thrown on this thread once the journal's file was made, in the order thrown: the writing's first.
        void Seen(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs thrownOne)
        {
            if (native.Made && Environment.CurrentManagedThreadId == thread && DssHarness.Core.Results.KnownCauses.FileFailure(thrownOne.Exception) && !thrown.Contains(thrownOne.Exception))
            {
                thrown.Add(thrownOne.Exception);
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += Seen;

        try
        {
            raised = Record.Exception(() => mirror.SyncBack(baseline));
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Seen;
        }

        Assert.NotEmpty(thrown);
        Assert.Same(thrown[0], raised);
        Assert.False(File.Exists(Path.Combine(tree, $"{name}000")));
    }

    /// <summary>
    /// A link is judged again at each sync, the directory it is in listed whatever its times say: what it leads to can change
    /// with nothing of that directory - the file replaced under another inode, here, which the mirror takes at its own name -
    /// and a link the work re-aims out of the tree, with that directory's times put back, is left out at the next sync.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALink_IsJudgedAgainAtEachSync_WhateverTheTimesOfItsDirectorySay()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var d = Path.Combine(tree, "d");
        Directory.CreateDirectory(d);
        File.CreateSymbolicLink(Path.Combine(d, "to-a"), "../a.txt");
        var native = new Timed();
        native.Times[d] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);

        Assert.Equal([("d/to-a", "../a.txt")], Links(mirror.Path));
        Assert.Equal("a", File.ReadAllText(Path.Combine(mirror.Path, "d", "to-a")));

        // a.txt replaced under another inode: the root's times move, d's do not.
        Replaced(Path.Combine(tree, "a.txt"), "new a");
        mirror.Sync(Token);

        Assert.Equal(Identity(tree, "a.txt"), Identity(mirror.Path, "a.txt"));
        Assert.Equal("new a", File.ReadAllText(Path.Combine(mirror.Path, "d", "to-a")));

        // Re-aimed out of the tree, d's times as they were: left out all the same.
        File.Delete(Path.Combine(d, "to-a"));
        File.CreateSymbolicLink(Path.Combine(d, "to-a"), "../../elsewhere");
        mirror.Sync(Token);

        Assert.Equal([("d/to-a", LinkOut)], Sorted(mirror.LeftOut));
        Assert.Empty(Links(mirror.Path));
    }

    /// <summary>
    /// What a command did to the mirror's work tree is carried to the tree (<see cref="TreeMirror.SyncBack"/>): a file git
    /// wrote anew is put in the tree as the very inode git wrote, a file git removed is removed, a directory git removed is
    /// removed and one it made is made with what git put in it - and the journal of the sync back is gone once it is done.
    /// A sync after it holds the tree as it now is.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatACommandWroteInTheMirror_IsCarriedToTheTree_AsTheVeryInodes()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        Write(temp, "old.txt", "o");
        Write(temp, "d/b.txt", "b");
        using var mirror = Hold(tree, place);
        mirror.Sync(Token);
        var work = mirror.Path;
        var baseline = mirror.Listed(Token);

        // As a checkout writes: a file anew, one removed, a directory removed and one made.
        Replaced(Path.Combine(work, "a.txt"), "A");
        File.Delete(Path.Combine(work, "old.txt"));
        File.WriteAllText(Path.Combine(work, "new.txt"), "n");
        Directory.Delete(Path.Combine(work, "d"), recursive: true);
        Directory.CreateDirectory(Path.Combine(work, "e"));
        File.WriteAllText(Path.Combine(work, "e", "c.txt"), "c");

        Assert.Empty(mirror.SyncBack(baseline));

        Assert.Equal("A", File.ReadAllText(Path.Combine(tree, "a.txt")));
        Assert.Equal(Identity(work, "a.txt"), Identity(tree, "a.txt"));
        Assert.Equal("n", File.ReadAllText(Path.Combine(tree, "new.txt")));
        Assert.Equal(Identity(work, "new.txt"), Identity(tree, "new.txt"));
        Assert.Equal("c", File.ReadAllText(Path.Combine(tree, "e", "c.txt")));
        Assert.False(File.Exists(Path.Combine(tree, "old.txt")));
        Assert.False(Directory.Exists(Path.Combine(tree, "d")));
        Assert.False(File.Exists(Path.Combine(place, "sync-back")));

        mirror.Sync(Token);

        Assert.Equal(["a.txt", "e/c.txt", "new.txt"], Mirror(place));
        Assert.Empty(mirror.LeftOut);
    }

    /// <summary>
    /// A file git wrote whose rename over the tree's entry is refused, and whose file made beside the entry then cannot be
    /// removed either, is left out of the tree as it was and said in the rename's own words, the file left beside it named
    /// after them by the one rule every whole write keeps (TemporaryBeside.TakeBack) - never the removal's failure said in
    /// the rename's place, nor the file left unsaid. Red where what the step made is removed as before, its removal's
    /// failure raised in place of the rename's (TreeMirror.Placed).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFileWhoseRenameIntoTheTreeIsRefused_AndWhoseFileMadeCannotBeRemoved_IsSaidInTheRenamesWords()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        using var mirror = Hold(tree, place, native: new RenameAndRemovalRefused(name => name.StartsWith("a.txt.tmp-", StringComparison.Ordinal)));
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As git writes a file: a new inode under the name.
        File.Delete(Path.Combine(mirror.Path, "a.txt"));
        File.WriteAllText(Path.Combine(mirror.Path, "a.txt"), "A");

        var said = mirror.SyncBack(baseline);
        var made = Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(tree, "a.txt.tmp-*")));

        Assert.Equal(
            [new LeftOutOf("a.txt", $"it could not be written: the system refused the rename. Then, met beside it: '{made}', the temporary copy made for 'a.txt', could not be removed: the file made is held")],
            said);
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "a.txt")));
    }

    /// <summary>
    /// A file git wrote whose rename over the tree's entry ends by what is no file failure - a defect - has what the step
    /// made beside the entry taken back all the same, by the one rule every whole write keeps (TemporaryBeside.TakeBack):
    /// the defect raised as it came, nothing left beside the entry, the entry as it was. Red where only a file failure of
    /// the rename takes it back, a fault of another kind leaving it (TreeMirror.Placed).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFileWhoseRenameIntoTheTreeEndsByADefect_HasWhatTheStepMadeTakenBack_TheDefectRaised()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var defect = new InvalidOperationException("a defect of the rename");
        using var mirror = Hold(tree, place, native: new RenameFaulting(name => name.StartsWith("a.txt.tmp-", StringComparison.Ordinal), defect));
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As git writes a file: a new inode under the name.
        File.Delete(Path.Combine(mirror.Path, "a.txt"));
        File.WriteAllText(Path.Combine(mirror.Path, "a.txt"), "A");

        Assert.Same(defect, Record.Exception(() => mirror.SyncBack(baseline)));
        Assert.Empty(Directory.GetFileSystemEntries(tree, "a.txt.tmp-*"));
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "a.txt")));
    }

    /// <summary>
    /// The finish of a sync back a crash stopped between a step's link and its rename, where the step no longer applies -
    /// the work changed the entry since - and what the step made under its own name cannot be removed, says it, its path
    /// from the tree, in the one sentence of a temporary left (TemporaryBeside.Unremoved), after the step not applied:
    /// never passed over as a directory gone. Red where the sweep's failed removal is dropped (TreeMirror.TemporariesSwept).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFinishWhoseLeftoverOfACrashCannotBeRemoved_SaysIt_AfterTheStepNotApplied()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var crashing = new RenameCrashing { Crashes = name => name.StartsWith("a.txt.tmp-", StringComparison.Ordinal) };
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.Delete(Path.Combine(mirror.Path, "a.txt"));
        File.WriteAllText(Path.Combine(mirror.Path, "a.txt"), "A");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        var made = Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(tree, "a.txt.tmp-*")));

        // The work changes the entry before the mirror is next held.
        File.Delete(Path.Combine(tree, "a.txt"));
        File.WriteAllText(Path.Combine(tree, "a.txt"), "work");

        using var again = Hold(tree, place, native: new RefusingRemoval(name => string.Equals(name, made, StringComparison.Ordinal), "the file made is held"));

        Assert.Equal(
            [
                new LeftOutOf("a.txt", "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out"),
                new LeftOutOf(made, $"'{made}', the temporary copy made for 'a.txt', could not be removed: the file made is held"),
            ],
            again.Finished);
        Assert.Equal("work", File.ReadAllText(Path.Combine(tree, "a.txt")));
    }

    /// <summary>
    /// The finish of a sync back a crash stopped between a step's link and its rename, where the directory the step made
    /// its file in cannot be entered - no file failure that says it is gone - says what it could not look for there, its
    /// path from the tree, after the step it could not write: never passed over as a directory gone. Red where a directory
    /// not entered is taken for one gone (TreeMirror.TemporariesSwept).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFinishThatCannotEnterTheDirectoryOfALeftoverOfACrash_SaysIt_AfterTheStepNotApplied()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "e/c.txt", "c");
        var crashing = new RenameCrashing { Crashes = name => name.StartsWith("c.txt.tmp-", StringComparison.Ordinal) };
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.Delete(Path.Combine(mirror.Path, "e", "c.txt"));
        File.WriteAllText(Path.Combine(mirror.Path, "e", "c.txt"), "C");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        var made = Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Path.Combine(tree, "e"), "c.txt.tmp-*")));

        using var again = Hold(tree, place, native: new Unentered(Path.Combine(tree, "e"), new UnauthorizedAccessException("the directory is not to be entered")));

        Assert.Equal(
            [
                new LeftOutOf("e/c.txt", "it could not be written: the directory is not to be entered"),
                new LeftOutOf($"e/{made}", $"'{made}', the temporary copy made for 'c.txt', could not be removed: the directory is not to be entered"),
            ],
            again.Finished);
        Assert.Equal("c", File.ReadAllText(Path.Combine(tree, "e", "c.txt")));
    }

    /// <summary>
    /// A crash as a step whose hard link the system refused copies the file's bytes - its file made, before a byte of it is
    /// written - leaves nothing in the tree once the mirror is next held: the copy is made under the step's own name, which
    /// the finish finds, makes again and renames over the entry. The crash is met in the tree alone: a copy the mirror holds
    /// for a link refused that git wrote over is made a file of its own in the mirror first, before the journal is written.
    /// Red where the copy is written through a whole write of its
    /// own, whose file beside the step's name a crash leaves where the finish never looks (HeldDirectory.CopyAs).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ACrashAsAStepCopiesAFileTheSystemWouldNotLink_LeavesNothingInTheTree_OnceTheMirrorIsNextHeld()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var crashing = new CopyCrashing(tree, "a.txt");
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.Delete(Path.Combine(mirror.Path, "a.txt"));
        File.WriteAllText(Path.Combine(mirror.Path, "a.txt"), "A");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "a.txt")));

        using var again = Hold(tree, place);

        Assert.Empty(again.Finished);
        Assert.Equal("A", File.ReadAllText(Path.Combine(tree, "a.txt")));
        Assert.Equal([".git", "a.txt"], Directory.GetFileSystemEntries(tree).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// The finish of a sync back a crash stopped between a step's link and its rename, where the work has since taken away
    /// the directory the step made its file in - removed it, or moved it and put a link in its place - says the step it
    /// could not write, and nothing of a leftover: none is left where the step made it, and a link on the way is never
    /// followed, so what the moved directory holds stays as it is. Red where a directory gone, or a link on the way, is taken
    /// for a leftover that could not be removed (TreeMirror.TemporariesSwept).
    /// </summary>
    /// <param name="moved">Whether the work moved the directory and put a link in its place, rather than removing it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public void AFinishWhoseLeftoverOfACrashsDirectoryTheWorkTookAway_SaysTheStepAlone(bool moved)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "e/c.txt", "c");
        var crashing = new RenameCrashing { Crashes = name => name.StartsWith("c.txt.tmp-", StringComparison.Ordinal) };
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.Delete(Path.Combine(mirror.Path, "e", "c.txt"));
        File.WriteAllText(Path.Combine(mirror.Path, "e", "c.txt"), "C");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        var made = Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Path.Combine(tree, "e"), "c.txt.tmp-*")));
        var directory = Path.Combine(tree, "e");
        var elsewhere = Path.Combine(temp.Path, "elsewhere");

        // The work takes the directory away before the mirror is next held.
        if (moved)
        {
            Directory.Move(directory, elsewhere);
            Directory.CreateSymbolicLink(directory, elsewhere);
        }
        else
        {
            Directory.Delete(directory, recursive: true);
        }

        using var again = Hold(tree, place);

        Assert.Equal(
            [
                new LeftOutOf("e/c.txt", moved
                    ? $"it could not be written: '{directory}' is reached through the link '{directory}', which the tool never follows in a place an isolated process writes"
                    : $"it could not be written: Could not find a part of the path '{directory}': '{directory}' is not there"),
            ],
            again.Finished);
        Assert.Equal(moved, File.Exists(Path.Combine(elsewhere, made)));
    }

    /// <summary>
    /// What git makes in the mirror under a name that is no UTF-8 - as a checkout of a commit that holds one writes it - is
    /// carried to the tree by its bytes (<see cref="HeldName.Bytes"/>): a directory made, a file in it put there as the very
    /// inode git wrote, a link made again saying what git's says, and a file git removed whose name is told, below a
    /// directory whose name is not, removed. Linux alone keeps such a name.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ANameThatIsNoUtf8_GitMadeInTheMirror_IsCarriedToTheTree_ByItsBytes()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux alone keeps a name that is no UTF-8.");

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        using var mirror = Hold(tree, place);
        mirror.Sync(Token);
        var work = Encoding.UTF8.GetBytes(mirror.Path);
        byte[] directory = [.. "d"u8, 0xFE];
        byte[] file = [.. "f"u8, 0xFF];
        byte[] link = [.. "l"u8, 0xFD];
        var baseline = mirror.Listed(Token);

        // As git writes them, by their bytes, in the mirror.
        Assert.True(TestLinks.DirectoryByBytes([.. work, (byte)'/', .. directory]));
        Assert.True(TestLinks.FileByBytes([.. work, (byte)'/', .. directory, (byte)'/', .. file], "git"u8.ToArray()));
        Assert.True(TestLinks.FileByBytes([.. work, (byte)'/', .. directory, (byte)'/', .. "gone.txt"u8], "g"u8.ToArray()));

        // Carried once as made; then git removes the told file below the untold directory and makes a link.
        Assert.Empty(mirror.SyncBack(baseline));
        baseline = mirror.Listed(Token);
        TestLinks.RemoveByBytes([.. work, (byte)'/', .. directory, (byte)'/', .. "gone.txt"u8]);
        Assert.True(TestLinks.ByBytes("target"u8.ToArray(), [.. work, (byte)'/', .. link]));

        Assert.Empty(mirror.SyncBack(baseline));

        var real = Encoding.UTF8.GetBytes(tree);
        Assert.True(TestLinks.ThereByBytes([.. real, (byte)'/', .. directory, (byte)'/', .. file]));
        Assert.False(TestLinks.ThereByBytes([.. real, (byte)'/', .. directory, (byte)'/', .. "gone.txt"u8]));

        using (var held = HeldDirectory.Hold(HeldDirectory.SystemNative, tree, tree, make: false))
        using (var below = held.Below(HeldName.Of(directory, PathKind.Directory), make: false))
        using (var mirrored = HeldDirectory.Hold(HeldDirectory.SystemNative, mirror.Path, mirror.Path, make: false))
        using (var mirroredBelow = mirrored.Below(HeldName.Of(directory, PathKind.Directory), make: false))
        {
            var named = HeldName.Of(file, PathKind.File);
            Assert.Equal(mirroredBelow.IdentityOf(named), below.IdentityOf(named));
            Assert.Equal("target"u8.ToArray(), held.LinkSays(HeldName.Of(link, PathKind.Link)));
        }

        Assert.False(File.Exists(Path.Combine(place, "sync-back")));
    }

    /// <summary>
    /// An entry the work changed in the tree since the baseline was listed - a file it wrote anew, one git removed that it
    /// wrote anew too - is left as the work left it, nothing else changed for it, and said; and an entry the mirror leaves out,
    /// which the tree holds as what git never saw, is never written into the tree, though git wrote one at its name.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AnEntryTheWorkChangedSince_OrTheMirrorLeavesOut_IsLeftAsTheTreeHoldsIt_AndSaid()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        Write(temp, "b.txt", "b");
        TestLinks.Fifo(Path.Combine(tree, "p"));
        var pipe = Identity(tree, "p");
        using var mirror = Hold(tree, place);
        mirror.Sync(Token);
        var work = mirror.Path;
        var baseline = mirror.Listed(Token);

        Replaced(Path.Combine(work, "a.txt"), "git");
        File.Delete(Path.Combine(work, "b.txt"));
        File.WriteAllText(Path.Combine(work, "p"), "git");
        Replaced(Path.Combine(tree, "a.txt"), "work");
        Replaced(Path.Combine(tree, "b.txt"), "work b");

        Assert.Equal(
            [new LeftOutOf("b.txt", ChangedMeanwhile), new LeftOutOf("a.txt", ChangedMeanwhile), new LeftOutOf("p", ChangedMeanwhile)],
            mirror.SyncBack(baseline));

        Assert.Equal("work", File.ReadAllText(Path.Combine(tree, "a.txt")));
        Assert.Equal("work b", File.ReadAllText(Path.Combine(tree, "b.txt")));
        Assert.Equal(pipe, Identity(tree, "p"));
    }

    /// <summary>
    /// After a sync back the next sync lists every directory git changed, whatever its times say: git wrote the mirror's work
    /// tree there, and a directory whose entry the sync back left as the work left it - its times standing, as here - would
    /// keep what git wrote, where the tree holds what the work wrote. A directory git did not change stands as the syncs knew
    /// it, unlisted.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AfterASyncBack_TheNextSync_ListsEveryDirectoryGitChanged_WhateverItsTimesSay()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "s/x.txt", "x");
        Write(temp, "t/y.txt", "y");
        var s = Path.Combine(tree, "s");
        var native = new Timed();
        native.Times[s] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        native.Times[Path.Combine(tree, "t")] = (new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        using var mirror = Hold(tree, place, native: native);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // git removes s/x.txt in the mirror; the work writes it anew in the tree meanwhile, the times of s standing.
        File.Delete(Path.Combine(mirror.Path, "s", "x.txt"));
        Replaced(Path.Combine(s, "x.txt"), "work");

        Assert.Equal([new LeftOutOf("s/x.txt", ChangedMeanwhile)], mirror.SyncBack(baseline));

        native.Listed.Clear();
        mirror.Sync(Token);

        Assert.Equal(["s/x.txt", "t/y.txt"], Mirror(place));
        Assert.Equal("work", File.ReadAllText(Path.Combine(mirror.Path, "s", "x.txt")));
        Assert.Equal([tree, s], Sorted(Listings(native, tree, place)));
    }

    /// <summary>
    /// A sync back a crash stopped after its journal was written and before its steps were applied is finished from the
    /// journal when the mirror is next held, from the mirror the crash left, before that is removed - nothing said where it
    /// all was carried - and where the mirror's file it was to carry is gone, that step is said, never dropped.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASyncBackACrashStoppedPartWay_IsFinishedFromItsJournal_WhenTheMirrorIsNextHeld()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var crashing = new Crashing();
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.WriteAllText(Path.Combine(mirror.Path, "new.txt"), "n");
        File.WriteAllText(Path.Combine(mirror.Path, "gone.txt"), "g");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        Assert.True(File.Exists(Path.Combine(place, "sync-back")));
        Assert.False(File.Exists(Path.Combine(tree, "gone.txt")));
        Assert.False(File.Exists(Path.Combine(tree, "new.txt")));

        // The input of one step taken away before the next hold.
        File.Delete(Path.Combine(mirror.Path, "gone.txt"));

        using var again = Hold(tree, place);

        Assert.Equal([new LeftOutOf("gone.txt", "what git wrote in the mirror is no longer there as it was")], again.Finished);
        Assert.Equal("n", File.ReadAllText(Path.Combine(tree, "new.txt")));
        Assert.False(File.Exists(Path.Combine(tree, "gone.txt")));
        Assert.False(File.Exists(Path.Combine(place, "sync-back")));
    }

    /// <summary>
    /// A sync back a crash stopped part way in the mirror of a repository nested in the launch's tree, kept in the launch's
    /// mirror's place, is finished when the launch's mirror is next held, by the tree that nested mirror names: what was
    /// carried is in the nested tree, and what was not is said by its path from the launch's tree, never dropped.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ANestedMirrorsSyncBack_ACrashStoppedPartWay_IsFinishedWhenTheLaunchsMirrorIsNextHeld()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var own = Path.Combine(tree, "own");
        Directory.CreateDirectory(Path.Combine(own, ".git"));
        File.WriteAllText(Path.Combine(own, "a.txt"), "a");
        Hold(tree, place).Dispose();
        Directory.CreateDirectory(Path.Combine(place, TreeMirror.Below));
        var nested = Path.Combine(place, TreeMirror.Below, "n");
        var crashing = new Crashing();

        // Never let go: the crash ends the process that held it, and its place is the launch's to finish and remove.
        var mirror = TreeMirror.Hold(crashing, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), own, Path.Combine(own, ".git"), nested);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.WriteAllText(Path.Combine(mirror.Path, "new.txt"), "n");
        File.WriteAllText(Path.Combine(mirror.Path, "gone.txt"), "g");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        Assert.True(File.Exists(Path.Combine(nested, "sync-back")));
        Assert.False(File.Exists(Path.Combine(own, "new.txt")));

        // The input of one step taken away before the next hold.
        File.Delete(Path.Combine(mirror.Path, "gone.txt"));

        using var launch = Hold(tree, place);

        Assert.Equal([new LeftOutOf("own/gone.txt", "what git wrote in the mirror is no longer there as it was")], launch.Finished);
        Assert.Equal("n", File.ReadAllText(Path.Combine(own, "new.txt")));
        Assert.False(File.Exists(Path.Combine(own, "gone.txt")));
        Assert.False(Directory.Exists(nested));
    }

    /// <summary>
    /// The mirror of a tree met below the launch's - a repository of its own's - holds that tree from the launch's tree, name
    /// by name, never through a link: where the work replaced the nested tree by a link after the sync, while git ran, the
    /// sync back carries nothing through it - the directory it leads to is left as it was, each step said - and the next
    /// sync refuses it, never mirroring what the link leads to.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ANestedTreeReplacedByALinkWhileGitRan_IsNeverFollowed_ByTheSyncBackOrTheSync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var own = Path.Combine(tree, "own");
        var sealedPlace = temp.Combine("sealed");
        Directory.CreateDirectory(Path.Combine(own, ".git"));
        Directory.CreateDirectory(sealedPlace);
        File.WriteAllText(Path.Combine(own, "a.txt"), "a");
        Directory.CreateDirectory(place);
        using var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), own, Path.Combine(own, ".git"), Path.Combine(place, "n"), anchor: tree);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.WriteAllText(Path.Combine(mirror.Path, "new.txt"), "n");

        // The work's swap, between git's run and the sync back.
        Directory.Move(own, Path.Combine(tree, "moved"));
        File.CreateSymbolicLink(own, sealedPlace);

        var left = mirror.SyncBack(baseline);

        Assert.Equal(["new.txt"], left.Select(one => one.Path).ToArray());
        Assert.Empty(Directory.EnumerateFileSystemEntries(sealedPlace));
        Assert.False(File.Exists(Path.Combine(tree, "moved", "new.txt")));
        Assert.ThrowsAny<IOException>(() => mirror.Sync(Token));
        Assert.Empty(Directory.EnumerateFileSystemEntries(sealedPlace));
    }

    /// <summary>
    /// Every file of the tree is linked first in the mirror's staging directory, beside its work tree, never under its own
    /// name in the mirror, and judged there: a regular file renamed into the mirror, the very inode; a pipe removed there and
    /// said - so no git over the mirror, whenever it runs, meets one in the mirror's work tree, even while a sync goes on.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void EveryFile_IsLinkedFirstInTheStagingDirectory_AndOnlyARegularOneReachesTheMirror()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        TestLinks.Fifo(Path.Combine(tree, "p"));
        var staging = new Staged();
        using var mirror = Hold(tree, place, native: staging);

        mirror.Sync(Token);

        Assert.Equal(["a.txt", "p"], staging.Linked.Select(one => one.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.All(staging.Linked, one => Assert.Matches("^[0-9a-f]{32}$", one.As));
        Assert.Equal(Identity(tree, "a.txt"), Identity(mirror.Path, "a.txt"));
        Assert.Equal(PathKind.None, Kind(mirror.Path, "p"));
        Assert.Equal([("p", "a pipe, a socket or a device, which an open would wait on or that would act as it is opened")], Sorted(mirror.LeftOut));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(place, "staging")));
    }

    /// <summary>
    /// A crash between a step's link into the tree and its rename over the entry leaves nothing in the tree for ever: the
    /// file the step made under its own name beside the entry is found by that name when the mirror is next held - removed
    /// and made again, the very inode git wrote, and renamed over the entry where the step applies, removed where it does
    /// not, the work having changed the entry since - and the steps after it finished.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ACrashBetweenAStepsLinkAndItsRename_LeavesNothingInTheTree_OnceTheMirrorIsNextHeld()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        Write(temp, "b.txt", "b");
        var crashing = new RenameCrashing { Crashes = name => name.StartsWith("a.txt.tmp-", StringComparison.Ordinal) };
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As git writes a file: a new inode under the name.
        foreach (var (name, text) in new[] { ("a.txt", "A"), ("b.txt", "B") })
        {
            File.Delete(Path.Combine(mirror.Path, name));
            File.WriteAllText(Path.Combine(mirror.Path, name), text);
        }

        crashing.Armed = true;
        var gits = Identity(mirror.Path, "a.txt");

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "a.txt")));
        Assert.Equal("A", File.ReadAllText(Assert.Single(Directory.GetFileSystemEntries(tree, "a.txt.tmp-*"))));

        // Made again - the very inode git wrote, never a copy of it - and renamed over the entry where the step applies.
        using (var again = Hold(tree, place))
        {
            Assert.Empty(again.Finished);
            Assert.Equal(gits, Identity(tree, "a.txt"));
            Assert.Equal(("A", "B"), (File.ReadAllText(Path.Combine(tree, "a.txt")), File.ReadAllText(Path.Combine(tree, "b.txt"))));
            Assert.Equal([".git", "a.txt", "b.txt"], Directory.GetFileSystemEntries(tree).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal).ToArray());
        }

        // Removed where it does not: the work changed the entry since.
        using var third = Hold(tree, place, native: crashing);
        third.Sync(Token);
        var listed = third.Listed(Token);
        File.Delete(Path.Combine(third.Path, "a.txt"));
        File.WriteAllText(Path.Combine(third.Path, "a.txt"), "git");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => third.SyncBack(listed));

        File.Delete(Path.Combine(tree, "a.txt"));
        File.WriteAllText(Path.Combine(tree, "a.txt"), "work");

        using var fourth = Hold(tree, place);

        Assert.Equal([new LeftOutOf("a.txt", "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out")], fourth.Finished);
        Assert.Equal("work", File.ReadAllText(Path.Combine(tree, "a.txt")));
        Assert.Equal([".git", "a.txt", "b.txt"], Directory.GetFileSystemEntries(tree).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// What the mirror holds under a name that is no UTF-8 - what git made there, carried to the tree by its bytes - is
    /// removed at the next sync, by its bytes, as the tree's own under such a name is left out and said: a directory whole,
    /// and a file under another such name that reads as the tree's does, which a name read as text would take for it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WhatTheMirrorHoldsUnderANameThatIsNoUtf8_IsRemoved_AsTheTreesIsLeftOut()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A name that is no UTF-8 is Linux's: the file systems of macOS refuse one.");

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        // The tree's, as a sync back carried them by their bytes; the mirror's, as git made them there.
        foreach (var (root, last) in new[] { (tree, (byte)0xFF), (mirror.Path, (byte)0xFE) })
        {
            Assert.True(TestLinks.DirectoryByBytes([.. Encoding.UTF8.GetBytes(root + "/d"), 0xFE]));
            Assert.True(TestLinks.FileByBytes([.. Encoding.UTF8.GetBytes(root + "/d"), 0xFE, .. "/f.txt"u8], "f"u8.ToArray()));
            Assert.True(TestLinks.FileByBytes([.. Encoding.UTF8.GetBytes(root + "/a"), last], "a"u8.ToArray()));
        }

        mirror.Sync(Token);

        Assert.Equal([".git"], Directory.GetFileSystemEntries(mirror.Path).Select(entry => Path.GetFileName(entry)).ToArray());
        Assert.Equal(
            ["a name that is no UTF-8, as the system gave it: taken nothing of it, as no name the system takes for it can be told", "a name that is no UTF-8, as the system gave it: taken nothing of it, as no name the system takes for it can be told"],
            mirror.LeftOut.Select(left => left.Why).ToArray());
    }

    /// <summary>
    /// A sync back weighs a link and a directory of the tree as it weighs a file, by the very inode the sync held: a link
    /// the work re-aimed meanwhile is left as the work made it, never replaced by git's, and a directory the work removed and
    /// made again meanwhile is left, never removed - each said; and one the work did not touch is carried as git left it.
    /// Each made anew is told from the one the sync held though the system gave it that one's inode again, as ext4 gives the
    /// next file made the lowest inode free: by the handle the file system names it by, which holds the inode's generation.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALinkOrADirectoryTheWorkMadeAnewMeanwhile_IsLeftAsTheWorkMadeIt_AndSaid()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a", "a");
        Write(temp, "b", "b");
        File.CreateSymbolicLink(Path.Combine(tree, "l"), "a");
        File.CreateSymbolicLink(Path.Combine(tree, "m"), "a");
        Directory.CreateDirectory(Path.Combine(tree, "e"));
        Directory.CreateDirectory(Path.Combine(tree, "f"));
        using var mirror = Hold(tree, place);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);

        // As git leaves the mirror: both links re-aimed, both empty directories removed.
        foreach (var name in new[] { "l", "m" })
        {
            File.Delete(Path.Combine(mirror.Path, name));
            File.CreateSymbolicLink(Path.Combine(mirror.Path, name), "b");
        }

        Directory.Delete(Path.Combine(mirror.Path, "e"));
        Directory.Delete(Path.Combine(mirror.Path, "f"));

        // Meanwhile the work re-aims one link and makes one directory anew: each removed and made again, which the system may
        // give the inode it freed.
        var held = (Identity(tree, "l"), Identity(tree, "e"));
        File.Delete(Path.Combine(tree, "l"));
        File.CreateSymbolicLink(Path.Combine(tree, "l"), "c");
        Directory.Delete(Path.Combine(tree, "e"));
        Directory.CreateDirectory(Path.Combine(tree, "e"));

        Assert.NotEqual(held.Item1, Identity(tree, "l"));
        Assert.NotEqual(held.Item2, Identity(tree, "e"));

        var left = mirror.SyncBack(baseline);

        Assert.Equal(
            [
                new LeftOutOf("e", "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out"),
                new LeftOutOf("l", "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out"),
            ],
            left.OrderBy(one => one.Path, StringComparer.Ordinal));
        Assert.Equal(("c", "b"), (new FileInfo(Path.Combine(tree, "l")).LinkTarget, new FileInfo(Path.Combine(tree, "m")).LinkTarget));
        Assert.True(Directory.Exists(Path.Combine(tree, "e")));
        Assert.False(Directory.Exists(Path.Combine(tree, "f")));
    }

    /// <summary>
    /// A sync back's journal is durable before its first step: its bytes made durable before it is put in place, the place's
    /// entries after - so a machine that stops part way, not only a process, leaves the journal of what was begun - and only
    /// then is anything linked into the tree.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ASyncBacksJournal_IsDurable_BeforeItsFirstStep()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var ordered = new Ordered();
        using var mirror = Hold(tree, place, native: ordered);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.WriteAllText(Path.Combine(mirror.Path, "new.txt"), "n");
        ordered.Events.Clear();

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal(["synced journal", "replace sync-back", "synced dssharness-mirror", "link new.txt"], ordered.Events.Take(4).ToArray());
        Assert.Equal("n", File.ReadAllText(Path.Combine(tree, "new.txt")));
    }

    /// <summary>
    /// What the finish of a sync back a crash left did not carry is never dropped when the hold fails after it: the
    /// journal is gone once finished, so the failure says it - why the hold failed, and each step not carried - and the next
    /// hold, which finds no journal, has nothing to finish.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AHoldThatFailsAfterFinishingACrashsSyncBack_SaysWhatTheFinishDidNotCarry()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "a.txt", "a");
        var crashing = new Crashing();
        using var mirror = Hold(tree, place, native: crashing);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.WriteAllText(Path.Combine(mirror.Path, "new.txt"), "n");
        File.WriteAllText(Path.Combine(mirror.Path, "gone.txt"), "g");
        crashing.Armed = true;

        Assert.Throws<CrashedException>(() => mirror.SyncBack(baseline));

        File.Delete(Path.Combine(mirror.Path, "gone.txt"));
        var failing = new RemoveFailing { Armed = true };

        var failed = Assert.Throws<IOException>(() => Hold(tree, place, native: failing));

        Assert.Equal("no room; and the sync back a crash stopped part way, finished first, did not carry 'gone.txt' (what git wrote in the mirror is no longer there as it was)", failed.Message);
        Assert.Equal("n", File.ReadAllText(Path.Combine(tree, "new.txt")));
        Assert.False(File.Exists(Path.Combine(place, "sync-back")));

        using var again = Hold(tree, place);

        Assert.Empty(again.Finished);
    }

    /// <summary>
    /// The file of pathspecs a command over the mirror is given names every path of the tree from its root, and leaves out
    /// each entry the mirror leaves out, by its path as a name, never a pattern - a name that reads as a glob among them -
    /// each ended by a NUL, as git reads such a file; but none the mirror leaves out of a git directory it holds, which is no
    /// path git names: git refuses every path through a .git.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TheFileOfPathspecs_GivesEveryPath_ButEachTheMirrorLeavesOut_AsAName()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "axb", "x");
        Directory.CreateDirectory(Path.Combine(tree, "d"));
        TestLinks.Fifo(Path.Combine(tree, "a?b"));
        TestLinks.Fifo(Path.Combine(tree, "d", "x*"));
        Write(temp, "inner/.git/commondir", ".");
        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        Assert.Equal([("a?b", NotRegular), ("d/x*", NotRegular), ("inner/.git/commondir", GitPointer)], Sorted(mirror.LeftOut));

        var file = mirror.Pathspecs();

        Assert.Equal(Path.Combine(place, "pathspecs"), file);
        Assert.Equal(Encoding.UTF8.GetBytes(":(top)\0:(top,literal,exclude)a?b\0:(top,literal,exclude)d/x*\0"), File.ReadAllBytes(file));
    }

    /// <summary>
    /// An entry renamed to another letter case is held under its new spelling, as the very file: on a file system that takes
    /// one letter case for another, as macOS's does, the mirror finds the file it holds under the new name and keeps it,
    /// renamed to the tree's spelling - never removed for a name the tree no longer spells, which would have git see it gone.
    /// On Linux the two names are two entries, and the rename one like any. So on every system: Windows takes one case for
    /// another too.
    /// </summary>
    [Fact]
    public void AnEntryRenamedToAnotherLetterCase_IsHeldUnderItsNewSpelling_AsTheVeryFile()
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, "Readme.md", "read me");

        using var mirror = Hold(tree, place);
        mirror.Sync(Token);

        Assert.Equal(["Readme.md"], Mirror(place));

        File.Move(Path.Combine(tree, "Readme.md"), Path.Combine(tree, "readme.md"));
        mirror.Sync(Token);

        Assert.Equal(["readme.md"], Mirror(place));
        Assert.Equal(Identity(tree, "readme.md"), Identity(mirror.Path, "readme.md"));
        Assert.Empty(mirror.LeftOut);
    }

    /// <summary>
    /// An entry git renamed to another letter case in the mirror is carried back under its new spelling, as the very file: on
    /// a file system that takes one case for another, as Windows' and macOS's do, the two spellings are one entry, and a
    /// listing that took them for one would carry nothing - the tree keeping the old spelling git no longer has. On Linux the
    /// two names are two entries, and the rename one like any.
    /// </summary>
    [Fact]
    public void AnEntryGitRenamedToAnotherLetterCase_IsCarriedBackUnderItsNewSpelling_AsTheVeryFile()
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, Path.Combine("d", "Readme.md"), "read me");

        using var mirror = Hold(tree, place);
        mirror.Sync(Token);
        var baseline = mirror.Listed(Token);
        File.Move(Path.Combine(mirror.Path, "d", "Readme.md"), Path.Combine(mirror.Path, "d", "readme.md"));

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal(["readme.md"], Directory.GetFileSystemEntries(Path.Combine(tree, "d")).Select(Path.GetFileName).ToArray());
        Assert.Equal("read me", File.ReadAllText(Path.Combine(tree, "d", "readme.md")));
        Assert.Equal(Identity(Path.Combine(mirror.Path, "d"), "readme.md"), Identity(Path.Combine(tree, "d"), "readme.md"));
    }

    /// <summary>
    /// On Windows no file an open waits on is kept among a directory's entries, and the mirror holds the git directories alone:
    /// its work tree holds nothing - no <c>.git</c> link, as no git is given it there but an init - and the mirror of the git
    /// directory holds each regular file git writes only through its lock and a rename as the very file, linked by its handle,
    /// and every other - a reflog git appends to, a file git names nowhere - as a copy of its bytes, never the git directory's
    /// own; what git writes there, the reflog it appended to in place among it, is carried back to the git directory by git's
    /// own lock protocol, as on every system.
    /// </summary>
    [Fact]
    public void OnWindows_TheGitDirectoryAloneIsMirrored_ItsFilesTheVeryFiles_WhatGitWroteCarriedBack()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps no file an open waits on; see the tests of the mirror, which skip here.");

        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        var git = Path.Combine(tree, ".git");
        Write(temp, "a.txt", "the work's");
        Write(temp, Path.Combine(".git", "HEAD"), "ref: refs/heads/main\n");
        Write(temp, Path.Combine(".git", "refs", "heads", "main"), "1111111111111111111111111111111111111111\n");
        Write(temp, Path.Combine(".git", "logs", "HEAD"), "a\n");
        Write(temp, Path.Combine(".git", "more.inc"), "[user]\n\tname = N\n");

        using var mirror = Hold(tree, place);
        mirror.SyncGit(Token);

        Assert.False(HeldDirectory.SystemNative.WaitsOnOpens);
        Assert.Empty(Directory.EnumerateFileSystemEntries(mirror.Path));
        Assert.NotNull(Identity(git, "HEAD"));
        Assert.Equal(Identity(git, "HEAD"), Identity(mirror.GitPath, "HEAD"));
        Assert.Equal(Identity(Path.Combine(git, "refs", "heads"), "main"), Identity(Path.Combine(mirror.GitPath, "refs", "heads"), "main"));
        Assert.Equal("a\n", File.ReadAllText(Path.Combine(mirror.GitPath, "logs", "HEAD")));
        Assert.NotEqual(Identity(Path.Combine(git, "logs"), "HEAD"), Identity(Path.Combine(mirror.GitPath, "logs"), "HEAD"));
        Assert.Equal("[user]\n\tname = N\n", File.ReadAllText(Path.Combine(mirror.GitPath, "more.inc")));
        Assert.NotEqual(Identity(git, "more.inc"), Identity(mirror.GitPath, "more.inc"));
        Assert.Empty(mirror.LeftOut);
        Assert.Empty(mirror.Copies);

        // What git wrote in the mirror: a ref made, carried into the git directory through its lock, and the reflog it appended
        // to in place with it, carried by the same protocol.
        var baseline = mirror.Listed(Token, tree: false);
        File.WriteAllText(Path.Combine(mirror.GitPath, "refs", "heads", "other"), "2222222222222222222222222222222222222222\n");
        File.AppendAllText(Path.Combine(mirror.GitPath, "logs", "HEAD"), "b\n");

        Assert.Empty(mirror.SyncBack(baseline));
        Assert.Equal("2222222222222222222222222222222222222222\n", File.ReadAllText(Path.Combine(git, "refs", "heads", "other")));
        Assert.False(File.Exists(Path.Combine(git, "refs", "heads", "other.lock")));
        Assert.Equal("a\nb\n", File.ReadAllText(Path.Combine(git, "logs", "HEAD")));
        Assert.Equal("[user]\n\tname = N\n", File.ReadAllText(Path.Combine(git, "more.inc")));
        Assert.Equal(["HEAD", "logs/HEAD", "more.inc", "refs/heads/main", "refs/heads/other"], Files(git).Where(name => !name.StartsWith("dssharness-mirror/", StringComparison.Ordinal)).ToArray());
    }

    /// <summary>
    /// The way an init is asked on is made in the mirror a directory at a time, each weighed against the hidden places below
    /// the name the system gives the tree's root, asked once, a name a step from the one above: what the system is asked grows
    /// as the way does, however deep - no directory named anew from the root. A hidden place on the way ends it there, by the
    /// name the way asks it by, and by the name the directory above keeps for it - here a double's, as a short name stands for
    /// a long one.
    /// </summary>
    [Fact]
    public void AnInitsWay_IsMadeAskingTheSystemLinearlyInItsDepth_EndingAtAHiddenPlace()
    {
        LinearWork.Grows(
            depth =>
            {
                using var each = new TempDirectory();
                var (tree, place) = Scene(each);
                var way = Path.Combine([.. Enumerable.Range(0, depth).Select(at => "d" + at)]);
                var asking = new Asking();

                Directory.CreateDirectory(Path.Combine(tree, way));

                using var mirror = Hold(tree, place, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(each.Combine("secrets"), Directory: true)]), asking);
                var before = Asked(asking);

                Assert.Equal([depth], mirror.Way([way]));
                Assert.True(Directory.Exists(Path.Combine(mirror.Path, way)));

                return Asked(asking) - before;
            },
            8,
            "what the system is asked of an init's way");

        foreach (var (asked, keeping) in new[] { ("secret", (IHeldNative?)null), ("alias", new KeepingAs("alias", "secret")) })
        {
            using var temp = new TempDirectory();
            var (tree, place) = Scene(temp);
            var secret = Directory.CreateDirectory(Path.Combine(tree, "d0", "secret")).FullName;

            Directory.CreateDirectory(Path.Combine(tree, "d0", asked, "x"));

            using var mirror = Hold(tree, place, new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), [new IsolatedPath(secret, Directory: true)]), keeping);

            Assert.Equal([1], mirror.Way([Path.Combine("d0", asked, "x")]));
            Assert.True(Directory.Exists(Path.Combine(mirror.Path, "d0")));
            Assert.False(Directory.Exists(Path.Combine(mirror.Path, "d0", asked)));
        }

        static long Asked(Asking asking) => asking.ByName.Count + asking.ByBytes.Count + asking.Anchors.Count + asking.Listed.Count;
    }

    /// <summary>
    /// This system's way of acting on held directories, but that each directory keeps the name <paramref name="kept"/> for
    /// its entry <paramref name="asked"/> (<see cref="IHeldNative.KeptNameAt"/>): a name that stands for another, as a short
    /// name does for a long one.
    /// </summary>
    /// <param name="asked">The name asked.</param>
    /// <param name="kept">The name kept for it.</param>
    private sealed class KeepingAs(string asked, string kept) : PassThroughNative
    {
        public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path)
            => string.Equals(name, asked, StringComparison.Ordinal) ? kept : base.KeptNameAt(parent, name, path);
    }

    private const string Why = "An open of a pipe waits for ever on Linux and macOS alone; on Windows see OnWindows_TheGitDirectoryAloneIsMirrored_*.";

    private const string WhyCases = "Only a system that takes one letter case for another holds one place spelt in two cases.";

    private const string WhyLinux = "The one inotify instance is Linux's alone; InotifyHubTests run everywhere over calls a test answers.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a sync back says of an entry the tree no longer holds as it did at the baseline.</summary>
    private const string ChangedMeanwhile = "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out";

    /// <summary>What a sync back says of a reflog it does not carry beside a ref it did not carry.</summary>
    private const string ReflogNotCarried = "a reflog git wrote beside a ref the way back did not carry, which would record a move the git directory never made: the git directory's is left as it is";

    /// <summary>
    /// A file whose identity the system cannot tell - a volume that gives no file identity, as some network shares do on
    /// Windows - is taken nothing of and said, never left out in silence: here a file of the git directory, its identity
    /// untold by the way of acting the test stands in (<see cref="Untelling"/>); the rest mirrored as ever. What is left out
    /// is named by the system's own separators, as every path the mirror says is.
    /// </summary>
    [Fact]
    public void AFileWhoseIdentityTheSystemCannotTell_IsTakenNothingOf_AndSaid()
    {
        using var temp = new TempDirectory();
        var (tree, place) = Scene(temp);
        Write(temp, ".git/HEAD", "ref: refs/heads/main\n");
        Write(temp, ".git/config", "[core]\n\tbare = false\n");
        Write(temp, ".git/description", "untold");

        using var mirror = Hold(tree, place, native: new Untelling("description"));
        mirror.SyncGit(Token);

        Assert.Equal(["HEAD", "config"], GitMirror(place));
        Assert.Equal([(".git/description", "a file this system cannot tell from another, on a volume that gives no file identity: taken nothing of")], Sorted(mirror.LeftOut));
    }

    /// <summary>A tree of its own with an empty git directory, and the place its mirror is made at.</summary>
    private static (string Tree, string Place) Scene(TempDirectory temp)
    {
        var tree = temp.Combine("tree");

        Directory.CreateDirectory(Path.Combine(tree, ".git"));
        return (tree, Path.Combine(tree, ".git", "dssharness-mirror"));
    }

    private static TreeMirror Hold(string tree, string place, HiddenPlaces? hidden = null, IHeldNative? native = null)
        => TreeMirror.Hold(native ?? HeldDirectory.SystemNative, hidden ?? new HiddenPlaces(new HarnessFactory().FileSystem, WindowsDouble.Disks(), []), tree, Path.Combine(tree, ".git"), place);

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
        new HarnessFactory().FileSystem.ReplaceFileAsync(path + ".new", path, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    /// <summary><see cref="Replaced(string, string)"/>, with bytes.</summary>
    private static void Replaced(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".new", bytes);
        new HarnessFactory().FileSystem.ReplaceFileAsync(path + ".new", path, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>The mirror's files by their paths from its work tree, directories and links left out, in ordinal order.</summary>
    private static string[] Mirror(string place) => Files(Path.Combine(place, "tree"));

    /// <summary>The files of the mirror of the git directory in <paramref name="place"/>, by their paths from it, in order.</summary>
    private static string[] GitMirror(string place) => Files(Path.Combine(place, "git"));

    /// <summary>The files below <paramref name="root"/>, by their paths from it, its names parted by <c>/</c>, in order; nothing through a link.</summary>
    private static string[] Files(string root)
        => [.. Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(entry => Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)];

    private static (string Path, string Why)[] Sorted(IReadOnlyList<LeftOutOf> left)
        => [.. left.Select(one => (one.Path, one.Why)).OrderBy(one => one.Path, StringComparer.Ordinal)];

    private static string[] Sorted(IEnumerable<string> paths) => [.. paths.Order(StringComparer.Ordinal)];

    /// <summary>The directories of the tree the double was asked to list: the mirror's, which it lists to remove what the tree no longer holds, left out.</summary>
    private static IEnumerable<string> Listings(Timed native, string tree, string place)
        => native.Listed.Where(path => (path == tree || path.StartsWith(tree + Path.DirectorySeparatorChar, StringComparison.Ordinal)) && !path.StartsWith(place, StringComparison.Ordinal));

    /// <summary>
    /// This system's way of acting on held directories, telling the times of the directories the test names as the test says,
    /// and refusing to make the file a sync back's journal is written through while <see cref="RefusesJournal"/>, as a full
    /// disk would.
    /// </summary>
    private sealed class JournalRefused : PassThroughNative
    {
        public Dictionary<string, (DateTime Written, DateTime Changed)> Times { get; } = new(StringComparer.Ordinal);

        public bool RefusesJournal { get; set; }

        public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
            => RefusesJournal && name.StartsWith("sync-back", StringComparison.Ordinal)
                ? throw new IOException("No space left on device")
                : base.CreateFile(parent, name, path, ownersAlone);

        public override HeldStanding StandingOf(SafeFileHandle handle, string path) => Told(base.StandingOf(handle, path), path);

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
            => base.StandingAt(parent, name, path) is { } standing ? Told(standing, path) : null;

        private HeldStanding Told(HeldStanding standing, string path)
            => Times.TryGetValue(path, out var times) ? standing with { Written = times.Written, Changed = times.Changed } : standing;
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the file a sync back's journal is written through takes no
    /// byte once <see cref="Unwritable"/> is set - made, then handed open for reading only, so every write of it and every
    /// flush fails, as on a full disk - saying once it was made (<see cref="Made"/>).
    /// </summary>
    private sealed class JournalUnwritable : PassThroughNative
    {
        public bool Unwritable { get; set; }

        public bool Made { get; private set; }

        public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
        {
            if (!Unwritable || !name.StartsWith("sync-back", StringComparison.Ordinal))
            {
                return base.CreateFile(parent, name, path, ownersAlone);
            }

            base.CreateFile(parent, name, path, ownersAlone).Dispose();
            Made = true;

            return File.OpenHandle(path, FileMode.Open, FileAccess.Read);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, counting each time <paramref name="anchor"/> is opened as an anchor
    /// and refusing every open of it after the first: a walk that comes back to it ends, said, and never goes round for ever.
    /// </summary>
    private sealed class AnchoredOnce(string anchor) : PassThroughNative
    {
        public int Opened { get; private set; }

        public override SafeFileHandle OpenAnchor(string path)
        {
            if (string.Equals(path, anchor, StringComparison.Ordinal) && ++Opened > 1)
            {
                throw new IOException($"'{path}' was opened as an anchor again");
            }

            return base.OpenAnchor(path);
        }
    }

    /// <summary>This system's way of acting, but the identity of the file named <paramref name="untold"/> never told, as a volume that gives none.</summary>
    private sealed class Untelling(string untold) : PassThroughNative
    {
        public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path)
            => string.Equals(name, untold, StringComparison.Ordinal) ? null : base.EntryIdentityOf(parent, name, path);
    }

    /// <summary>A way of acting on held directories that keeps the path of each <c>alternates</c> file it opens.</summary>
    private sealed class AlternatesRead : PassThroughNative
    {
        /// <summary>The path of each file named <c>alternates</c> opened, in order.</summary>
        public List<string> Opened { get; } = [];

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        {
            Kept(path);
            return base.OpenFile(parent, name, path);
        }

        public override SafeFileHandle OpenFile(SafeFileHandle parent, byte[] name, string path)
        {
            Kept(path);
            return base.OpenFile(parent, name, path);
        }

        private void Kept(string path)
        {
            if (string.Equals(Path.GetFileName(path), GitAlternates.FileName, StringComparison.Ordinal))
            {
                Opened.Add(path);
            }
        }
    }

    /// <summary>A file system whose held directories act through <paramref name="native"/>: the way a walk of hidden places opens what it reads, counted.</summary>
    internal sealed class HeldBy(IFileSystem inner, IHeldNative native) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => HeldDirectory.Hold(native, anchor, directory, make, asked);
    }

    /// <summary>
    /// This system's way of acting on held directories, counting each hard link it is asked to make, each directory it is
    /// asked to list and each file it is asked to open to read, and telling the times of the directories the test names as
    /// the test says: so a sync finds a directory changed, or stood, whatever the clock says.
    /// </summary>
    private sealed class Timed : PassThroughNative
    {
        public List<string> Links { get; } = [];

        public List<string> Listed { get; } = [];

        public List<string> Opened { get; } = [];

        public Dictionary<string, (DateTime Written, DateTime Changed)> Times { get; } = new(StringComparer.Ordinal);

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            Links.Add(path);
            base.Link(parent, name, into, newName, path);
        }

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        {
            Opened.Add(path);
            return base.OpenFile(parent, name, path);
        }

        public override SafeFileHandle OpenFile(SafeFileHandle parent, byte[] name, string path)
        {
            Opened.Add(path);
            return base.OpenFile(parent, name, path);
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
    /// <summary>What tells the entry <paramref name="name"/> of the directory <paramref name="directory"/> from every other file, as a mirror compares entries.</summary>
    private static byte[]? Identity(string directory, string name)
    {
        var full = Path.Combine(directory, name);
        var parent = Path.GetDirectoryName(full)!;
        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, parent, parent, make: false);

        return held.IdentityOf(Path.GetFileName(full));
    }

    /// <summary>What the entry <paramref name="name"/> of the directory <paramref name="directory"/> is, itself.</summary>
    private static PathKind Kind(string directory, string name)
    {
        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, directory, directory, make: false);

        return held.KindOf(name);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it refuses a hard link of the files the test names, as a
    /// system does under protected_hardlinks or on a file system without hard links - until granted again.
    /// </summary>
    private sealed class Refusing(params string[] refused) : PassThroughNative
    {
        /// <summary>How many hard links were refused.</summary>
        public int Refused { get; private set; }

        /// <summary>Whether the links are granted now.</summary>
        public bool Granted { get; set; }

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            if (!Granted && refused.Contains(name, StringComparer.Ordinal))
            {
                Refused++;
                throw new UnauthorizedAccessException("linkat refused");
            }

            base.Link(parent, name, into, newName, path);
        }
    }

    /// <summary>This system's way of acting on held directories, but that the first hard link asked once armed ends the process's work as a crash would: by an exception no step catches.</summary>
    private sealed class Crashing : PassThroughNative
    {
        /// <summary>Whether the next hard link crashes.</summary>
        public bool Armed { get; set; }

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            if (Armed)
            {
                Armed = false;
                throw new CrashedException();
            }

            base.Link(parent, name, into, newName, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the next hard link made as <paramref name="at"/> once armed
    /// is made, then ends the process's work as a crash would: by an exception no step catches, right after the link.
    /// </summary>
    private sealed class LinkedThenCrashing(string at) : PassThroughNative
    {
        /// <summary>Whether the next link made as the name crashes after it.</summary>
        public bool Armed { get; set; }

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            base.Link(parent, name, into, newName, path);

            if (Armed && string.Equals(newName, at, StringComparison.Ordinal))
            {
                Armed = false;
                throw new CrashedException();
            }
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it refuses a hard link of <paramref name="refused"/>, and
    /// that once armed the next file made in <paramref name="directory"/> under a temporary name of it (<c>name.tmp-</c>) is made, then ends the process's
    /// work as a crash would; a removal of what the crash made removes nothing, as a process that crashed runs nothing after:
    /// what takes back what a write made runs here all the same, and reaches no disk - never a second crash beside the first.
    /// </summary>
    private sealed class CopyCrashing(string directory, string refused) : PassThroughNative
    {
        private string? _crashed;

        /// <summary>Whether the next file made under a temporary name of the file refused crashes.</summary>
        public bool Armed { get; set; }

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            if (string.Equals(name, refused, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("linkat refused");
            }

            base.Link(parent, name, into, newName, path);
        }

        public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
        {
            var made = base.CreateFile(parent, name, path, ownersAlone);

            if (Armed && string.Equals(Path.GetDirectoryName(path), directory, StringComparison.Ordinal) && name.StartsWith(refused + ".tmp-", StringComparison.Ordinal))
            {
                Armed = false;
                _crashed = name;
                made.Dispose();
                throw new CrashedException();
            }

            return made;
        }

        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            if (!string.Equals(name, _crashed, StringComparison.Ordinal))
            {
                base.Remove(parent, name, directory, path);
            }
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the next rename of a lock crashes once armed: as a crash
    /// between a lock the sync back took and its rename over what it locks.
    /// </summary>
    private sealed class RenameCrashing : PassThroughNative
    {
        private bool _crashed;

        /// <summary>Whether the next rename of a lock crashes.</summary>
        public bool Armed { get; set; }

        /// <summary>Which renames crash, by the name renamed: a lock's where not given.</summary>
        public Func<string, bool> Crashes { get; init; } = name => name.EndsWith(".lock", StringComparison.Ordinal);

        public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        {
            if (Armed && Crashes(fromName))
            {
                Armed = false;
                _crashed = true;
                throw new CrashedException();
            }

            base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
        }

        /// <summary>
        /// A removal of what a crash left - a name <see cref="Crashes"/> answers for, once one crashed - removes nothing: a
        /// process that crashed runs nothing after, so what takes back what it made, which runs here all the same, reaches no
        /// disk - never a second crash beside the first.
        /// </summary>
        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            if (!_crashed || !Crashes(name))
            {
                base.Remove(parent, name, directory, path);
            }
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, the rename of each entry <paramref name="faults"/> answers for
    /// meeting <paramref name="fault"/>: no file failure, as a defect is none.
    /// </summary>
    private sealed class RenameFaulting(Func<string, bool> faults, Exception fault) : PassThroughNative
    {
        public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        {
            if (faults(fromName))
            {
                throw fault;
            }

            base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
        }
    }

    /// <summary>This system's way of acting on held directories, the directory at <paramref name="unentered"/> refused to be entered with <paramref name="refusal"/>.</summary>
    private sealed class Unentered(string unentered, Exception refusal) : PassThroughNative
    {
        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path)
            => string.Equals(path, unentered, StringComparison.Ordinal) ? throw refusal : base.OpenDirectory(parent, name, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, the rename and the removal of each entry <paramref name="refused"/>
    /// answers for refused, as a file another program holds is on a system that will not let it go.
    /// </summary>
    private sealed class RenameAndRemovalRefused(Func<string, bool> refused) : RefusingRemoval(refused, "the file made is held")
    {
        private readonly Func<string, bool> _refused = refused;

        public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        {
            if (_refused(fromName))
            {
                throw new IOException("the system refused the rename");
            }

            base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
        }
    }

    /// <summary>This system's way of acting on held directories, each hard link kept: the name linked and the name it is linked as.</summary>
    private sealed class Staged : PassThroughNative
    {
        public List<(string Name, string As)> Linked { get; } = [];

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            Linked.Add((name, newName));
            base.Link(parent, name, into, newName, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, keeping in order what was made durable - a journal's file begun, by
    /// that name, and a directory by its name - each file put in place by its name, and each hard link by the name linked.
    /// </summary>
    private sealed class Ordered : PassThroughNative
    {
        /// <summary>What was asked, in order.</summary>
        public List<string> Events { get; } = [];

        public override void Synced(SafeFileHandle handle, string path)
        {
            var name = Path.GetFileName(path);
            Events.Add("synced " + (name.StartsWith("sync-back.tmp-", StringComparison.Ordinal) ? "journal" : name));
            base.Synced(handle, path);
        }

        public override void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
        {
            Events.Add("replace " + name);
            base.Replace(parent, temporary, written, name, path);
        }

        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            Events.Add("link " + name);
            base.Link(parent, name, into, newName, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that the first removal of anything but a sync back's journal
    /// fails once armed, as a full disk or a busy entry fails it: what emptying the mirror's place meets.
    /// </summary>
    private sealed class RemoveFailing : PassThroughNative
    {
        /// <summary>Whether the next removal of anything but the journal fails.</summary>
        public bool Armed { get; set; }

        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            if (Armed && name != "sync-back")
            {
                Armed = false;
                throw new IOException("no room.");
            }

            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>What <see cref="Crashing"/> and <see cref="RenameCrashing"/> raise: no exception a step of a sync back catches.</summary>
    private sealed class CrashedException : Exception
    {
        public CrashedException()
            : base("crashed")
        {
        }
    }

    /// <summary>This system's way of acting on held directories, but that it refuses a hard link of the files the test names, and that none of them can be opened to read.</summary>
    private sealed class Unopenable(params string[] unread) : PassThroughNative
    {
        public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path)
        {
            if (unread.Contains(name, StringComparer.Ordinal))
            {
                throw new UnauthorizedAccessException("linkat refused");
            }

            base.Link(parent, name, into, newName, path);
        }

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
            => unread.Contains(name, StringComparer.Ordinal) ? throw new IOException("no file of it to read") : base.OpenFile(parent, name, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it takes no more steps of a walk - a directory entered
    /// (opened, or opened to pass through) or listed - than the test says. A mirror that walked into its own place, or
    /// round a cycle of links, would take them for ever, each level's names longer than the last's, and take the machine's
    /// memory or the stack before any limit of time: the break of the first grew to 15 GB in 40 s and was ended by the
    /// kernel, and the breaks of the second by an OutOfMemoryException and by an abort, not by a test. The product is never
    /// bounded; this is the test's own instrument. What it throws is no <see cref="IOException"/>: for one of those a walk
    /// leaves the directory out, said, and goes on; this is to end the sync at once.
    /// </summary>
    /// <param name="steps">The most steps of a walk the test allows: 64 where the scene is plain files (about fourteen), 128 where it is links to directories too (about fifty).</param>
    private sealed class Bounded(int steps) : PassThroughNative
    {
        /// <summary>How many steps of a walk were taken.</summary>
        public int Taken { get; private set; }

        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path)
        {
            Count();
            return base.OpenDirectory(parent, name, path);
        }

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
        {
            Count();
            return base.OpenToPass(parent, name, path);
        }

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
        {
            Count();
            return base.Entries(directory, path);
        }

        private void Count()
        {
            if (++Taken > steps)
            {
                throw new InvalidOperationException($"a walk took {Taken} steps, more than the {steps} the test allows");
            }
        }
    }
}
