using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>The history a reader is told by the git client - a commit's files, the log, a comparison, a blame - against real git.</summary>
public sealed class GitClientHistoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Over a pinned tree every history question is asked over the tree's mirror, over the real git: a pipe the work
    /// planted where git would read - the attributes git reads for a diff, a blame and a status, a tracked file made one -
    /// is never opened, and each question answers as the tree's history holds it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task OverAPinnedTree_TheHistoryQuestions_AreAskedOverItsMirror_NeverOpeningAPipe_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "An open of a pipe waits for ever on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var tree = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        File.WriteAllText(Path.Combine(tree, "a.txt"), "one\n");
        File.WriteAllText(Path.Combine(tree, "p.txt"), "piped\n");
        await harness.CommitAllAsync(tree, "first", Token);
        var first = await harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "two\n");
        await harness.CommitAllAsync(tree, "second", Token);
        var head = await harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "three\n");
        File.Delete(Path.Combine(tree, "p.txt"));
        var attributes = TestLinks.Witnessed(Path.Combine(tree, ".gitattributes"));
        var piped = TestLinks.Witnessed(Path.Combine(tree, "p.txt"));
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem));
        List<string> between, worked;
        List<GitCommitEntry> logged;
        IReadOnlyList<GitBlameLine> blamed;
        IReadOnlyList<GitChange> changed;
        var read = new List<string>();
        int opened;

        try
        {
            between = await DiffAsync(client, tree, first!, head, _ => true);
            worked = await DiffAsync(client, tree, head!, null, _ => true);
            logged = await LogAsync(client, tree, null, head!, ["a.txt"]);
            blamed = await client.BlameAsync(tree, head!, "a.txt", null, null, Token);
            changed = await client.ListChangesAsync(tree, head!, null, [], Token);
            await client.ReadBlobsAtCommitAsync(tree, head!, ["a.txt"], async (path, stream, token) => read.Add(await new StreamReader(stream).ReadToEndAsync(token)), Token);
            _ = await client.ReadStatusAsync(tree, Token);
        }
        finally
        {
            opened = attributes.Release() + piped.Release();
        }

        Assert.Equal(0, opened);
        Assert.Equal(["-one", "+two"], Changed(between));
        Assert.Equal(["-two", "+three"], Changed(worked));
        Assert.Equal([head!, first!], logged.Select(commit => commit.Hash));
        Assert.Equal("two", Assert.Single(blamed).Text);
        Assert.Contains(changed, change => change.Path.Text == "a.txt");
        Assert.Equal(["two\n"], read);
    }

    /// <summary>
    /// Every command of the tool's that would run a program the configuration names to show a change - an external diff, a
    /// text conversion - is told not to, right after its subcommand, an option it holds already not given twice; one that
    /// runs no such program is run as it was asked.
    /// </summary>
    [Fact]
    public void EveryCommandOfTheToolsThatShowsAChange_IsToldToRunNoProgramTheConfigurationNames()
    {
        Assert.Equal(["--no-optional-locks", "log", "--no-ext-diff", "--no-textconv", "-z", "HEAD"], GitOwnSettings.Arguments(["--no-optional-locks", "log", "-z", "HEAD"]));
        Assert.Equal(["show", "--no-ext-diff", "--no-textconv", "HEAD"], GitOwnSettings.Arguments(["show", "HEAD"]));
        Assert.Equal(["blame", "--no-textconv", "--", "a.txt"], GitOwnSettings.Arguments(["blame", "--", "a.txt"]));
        Assert.Equal(["annotate", "--no-textconv", "a.txt"], GitOwnSettings.Arguments(["annotate", "a.txt"]));
        Assert.Equal(["log", "--no-ext-diff", "--no-textconv"], GitOwnSettings.Arguments(["log", "--no-textconv"]));
        Assert.Equal(["log", "--no-ext-diff", "--no-textconv", "--", "--no-textconv"], GitOwnSettings.Arguments(["log", "--", "--no-textconv"]));

        string[] asked = ["cat-file", "--batch"];
        Assert.Same(asked, GitOwnSettings.Arguments(asked));
    }

    /// <summary>
    /// A diff, a work tree's diff and a blame of a repository whose configuration names an external diff and a text
    /// conversion for its files - each a program that fails, so git would fail where it ran one - run neither, and tell
    /// the change as the files hold it.
    /// </summary>
    [Fact]
    public async Task TheHistoryQuestions_RunNoProgramTheConfigurationNames_ToShowAChange()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        File.AppendAllText(Path.Combine(temp.Path, ".git", "config"), "[diff]\n\texternal = false\n[diff \"conv\"]\n\ttextconv = false\n");
        temp.WriteFile(".gitattributes", "*.txt diff=conv\n");
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "one", Token);
        var first = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("a.txt", "two\n");
        await harness.CommitAllAsync(temp.Path, "two", Token);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("a.txt", "three\n");

        var between = await DiffAsync(harness.GitClient, temp.Path, first!, head, _ => true);
        var worked = await DiffAsync(harness.GitClient, temp.Path, head!, null, _ => true);
        var blamed = await harness.GitClient.BlameAsync(temp.Path, head!, "a.txt", null, null, Token);

        Assert.Equal(["-one", "+two"], Changed(between));
        Assert.Equal(["-two", "+three"], Changed(worked));
        Assert.Equal(("two", head!), (Assert.Single(blamed).Text, Assert.Single(blamed).Commit));
    }

    /// <summary>
    /// The answers are what was asked whatever the configuration says of how git shows them: a log of a renamed path
    /// follows no rename (log.follow), every message reads as the UTF-8 it was written in (i18n.logOutputEncoding), a
    /// diff heads each part with its usual prefixes (diff.noprefix, diff.mnemonicPrefix), and a blame passes over no
    /// commit (blame.ignoreRevsFile) and says each subject as it was written.
    /// </summary>
    [Fact]
    public async Task TheAnswers_AreWhatWasAsked_WhateverTheConfigurationSaysOfHowGitShowsThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        File.AppendAllText(
            Path.Combine(temp.Path, ".git", "config"),
            "[log]\n\tfollow = true\n[diff]\n\tnoprefix = true\n\tmnemonicPrefix = true\n[i18n]\n\tlogOutputEncoding = ISO-8859-1\n[blame]\n\tignoreRevsFile = ignored-revs\n");
        temp.WriteFile("old.txt", "one\ntwo\nthree\nfour\n");
        await harness.CommitAllAsync(temp.Path, "adds é", Token);
        var first = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        File.Move(temp.Combine("old.txt"), temp.Combine("new.txt"));
        await harness.CommitAllAsync(temp.Path, "moves it", Token);
        var second = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("new.txt", "one!\ntwo\nthree\nfour\n");
        await harness.CommitAllAsync(temp.Path, "changes é", Token);
        var third = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("ignored-revs", third + "\n");
        var asked = new List<string>();

        var lines = await DiffAsync(harness.GitClient, temp.Path, first!, second, name =>
        {
            asked.Add(name.Text);
            return true;
        });

        Assert.Equal([third!, second!], (await LogAsync(harness.GitClient, temp.Path, null, third!, ["new.txt"])).Select(commit => commit.Hash));
        Assert.Equal("adds é", (await harness.GitClient.ReadCommitAsync(temp.Path, first!, Token)).Subject);
        Assert.Equal(["new.txt", "old.txt"], asked);
        Assert.Equal(["diff --git a/new.txt b/new.txt", "diff --git a/old.txt b/old.txt"], lines.Where(line => line.StartsWith("diff ", StringComparison.Ordinal)));
        var blamed = Assert.Single(await harness.GitClient.BlameAsync(temp.Path, third!, "new.txt", 1, 1, Token));
        Assert.Equal((third!, "changes é"), (blamed.Commit, blamed.Summary));
    }

    /// <summary>
    /// A submodule's change is a part of its own, headed by its name as every part is, whatever the configuration says of
    /// how a submodule's change is told (diff.submodule): a part not taken leaves nothing of it.
    /// </summary>
    [Fact]
    public async Task ASubmodulesChange_IsAPartOfItsOwn_HeadedByItsName()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var submodule = await GitClientTests.AddSubmoduleAsync(harness, temp, Token);
        var super = Path.GetDirectoryName(submodule)!;
        await harness.CommitAllAsync(super, "adds sub", Token);
        var before = await harness.GitClient.ResolveCommitAsync(super, "HEAD", Token);
        File.AppendAllText(Path.Combine(super, ".git", "config"), "[diff]\n\tsubmodule = log\n");
        await harness.RunGitAsync(submodule, ["config", "user.name", "Harness Test"], Token);
        await harness.RunGitAsync(submodule, ["config", "user.email", "harness@test.invalid"], Token);
        File.WriteAllText(Path.Combine(submodule, "inner.txt"), "moved on\n");
        await harness.CommitAllAsync(submodule, "inner moves on", Token);
        await harness.CommitAllAsync(super, "sub moves on", Token);
        var after = await harness.GitClient.ResolveCommitAsync(super, "HEAD", Token);
        var asked = new List<string>();

        var lines = await DiffAsync(harness.GitClient, super, before!, after, name =>
        {
            asked.Add(name.Text);
            return false;
        });

        Assert.Equal(["sub"], asked);
        Assert.Empty(lines);
    }

    /// <summary>
    /// A diff's parts are handed on by the name each is of, as git holds it - one holding a space, one git quotes for a
    /// letter outside ASCII - and only the parts of the files taken: a line a file holds is never read as a part's
    /// header, a carriage return in it among them, for a diff's lines end at line feeds alone.
    /// </summary>
    [Fact]
    public async Task ADiff_HandsOnEachFilesPart_ByTheNameItIsOf_AndNoneOfAFileNotTaken()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var start = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("a b.txt", "spaced\n");
        temp.WriteFile("naïve.txt", "accented\n");
        temp.WriteFile("secret.txt", "kept back\n");
        temp.WriteFile("x.txt", "one\rdiff --git a/secret.txt b/secret.txt\n");
        await harness.CommitAllAsync(temp.Path, "files", Token);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var asked = new List<GitName>();

        var lines = await DiffAsync(harness.GitClient, temp.Path, start!, head, name =>
        {
            asked.Add(name);
            return name.Text != "secret.txt";
        });

        Assert.Equal([("a b.txt", true), ("naïve.txt", true), ("secret.txt", true), ("x.txt", true)], asked.Select(name => (name.Text, name.IsUtf8)));
        Assert.Contains("+spaced", lines);
        Assert.Contains("+accented", lines);
        Assert.Contains("+one\rdiff --git a/secret.txt b/secret.txt", lines);
        Assert.DoesNotContain(lines, line => line.Contains("kept back", StringComparison.Ordinal));
    }

    /// <summary>
    /// The log tells each commit of a range newest first - its id, its parents, its author, its date, its subject and its
    /// whole message, a unit separator in it kept - and, of paths named, only the commits that change them.
    /// </summary>
    [Fact]
    public async Task TheLog_TellsEachCommitOfTheRange_NewestFirst_WithItsWholeMessage()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var root = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("src/a.txt", "a\n");
        await harness.CommitAllAsync(temp.Path, "adds a\n\nwhy \u001f it is\nsecond line", Token);
        var second = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("b.txt", "b\n");
        await harness.CommitAllAsync(temp.Path, "adds b", Token);
        var third = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);

        var all = await LogAsync(harness.GitClient, temp.Path, null, third!, []);
        var since = await LogAsync(harness.GitClient, temp.Path, root, third!, []);
        var ofA = await LogAsync(harness.GitClient, temp.Path, null, third!, ["src/a.txt"]);

        Assert.Equal([third!, second!, root!], all.Select(commit => commit.Hash));
        Assert.Equal([third!, second!], since.Select(commit => commit.Hash));
        Assert.Equal([second!], ofA.Select(commit => commit.Hash));
        Assert.Equal([root!], all[1].Parents);
        Assert.Equal(
            ("Harness Test", "harness@test.invalid", "adds a", "adds a\n\nwhy \u001f it is\nsecond line"),
            (all[1].Author, all[1].Email, all[1].Subject, all[1].Message));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}[+-]\d{2}:\d{2}$", all[1].Date);
        Assert.Empty(all[2].Parents);

        var read = await harness.GitClient.ReadCommitAsync(temp.Path, second!, Token);
        Assert.Equal((all[1].Hash, all[1].Message, all[1].Date), (read.Hash, read.Message, read.Date));
    }

    /// <summary>
    /// What changed is told path by path with how - between two commits, from the empty tree, or against the work tree as
    /// it stands - a rename as the two paths it is.
    /// </summary>
    [Fact]
    public async Task TheChanges_AreToldPathByPath_WithHow()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "a\n");
        temp.WriteFile("b.txt", "b\n");
        await harness.CommitAllAsync(temp.Path, "two", Token);
        var before = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        File.Move(temp.Combine("a.txt"), temp.Combine("moved.txt"));
        temp.WriteFile("b.txt", "b changed\n");
        await harness.CommitAllAsync(temp.Path, "moves and changes", Token);
        var after = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("b.txt", "b again\n");

        static IEnumerable<(char, string)> Said(IReadOnlyList<GitChange> changes) => changes.Select(change => (change.Kind, change.Path.Text));

        Assert.Equal([('D', "a.txt"), ('M', "b.txt"), ('A', "moved.txt")], Said(await harness.GitClient.ListChangesAsync(temp.Path, before!, after, [], Token)));
        Assert.Equal([('M', "b.txt")], Said(await harness.GitClient.ListChangesAsync(temp.Path, after!, null, [], Token)));
        Assert.Equal([('M', "b.txt")], Said(await harness.GitClient.ListChangesAsync(temp.Path, before!, after, ["b.txt"], Token)));
        Assert.Equal(
            [('A', "README.md"), ('A', "b.txt"), ('A', "moved.txt")],
            Said(await harness.GitClient.ListChangesAsync(temp.Path, await harness.GitClient.EmptyTreeAsync(temp.Path, Token), after, [], Token)));
    }

    /// <summary>A blame tells each line of the range asked with the commit that last changed it, its author and its subject.</summary>
    [Fact]
    public async Task ABlame_TellsEachLine_TheCommitThatLastChangedIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "one\ntwo\n");
        await harness.CommitAllAsync(temp.Path, "first", Token);
        var first = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("a.txt", "one\nTWO\nthree\n");
        await harness.CommitAllAsync(temp.Path, "second", Token);
        var second = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);

        var whole = await harness.GitClient.BlameAsync(temp.Path, second!, "a.txt", null, null, Token);
        var ranged = await harness.GitClient.BlameAsync(temp.Path, second!, "a.txt", 2, 2, Token);

        Assert.Equal(
            [(1L, first, "first", "one"), (2L, second, "second", "TWO"), (3L, second, "second", "three")],
            whole.Select(line => (line.Line, (string?)line.Commit, line.Summary, line.Text)));
        Assert.Equal("Harness Test", whole[0].Author);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}[+-]\d{2}:\d{2}$", whole[0].Date);
        Assert.Equal([(2L, "TWO")], ranged.Select(line => (line.Line, line.Text)));
    }

    /// <summary>
    /// A commit's files are handed on one at a time, in the order asked, each as the bytes the commit holds - a binary
    /// one and one named outside ASCII among them - all read by one git process; a path the commit lists no file at is
    /// refused, never handed on as empty.
    /// </summary>
    [Fact]
    public async Task ACommitsFiles_AreHandedOnOneAtATime_AsTheirBytes_FromOneProcess()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile(Path.Combine("src", "naïve name.txt"), "日本語\n");
        await File.WriteAllBytesAsync(temp.Combine("data.bin"), [0x00, 0xFF, 0x0A, 0x41, 0xC3], Token);
        temp.WriteFile("crlf.txt", "a\r\nb\r\n");
        await harness.CommitAllAsync(temp.Path, "files", Token);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var processes = new CountingProcesses(harness.ProcessRunner);
        var git = new GitClient(processes, harness.Output, localVariables: harness.LocalVariables);
        var handed = new List<(string, byte[])>();

        await git.ReadBlobsAtCommitAsync(temp.Path, head!, ["data.bin", "src/naïve name.txt", "crlf.txt"], async (path, stream, token) =>
        {
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes, token);
            handed.Add((path, bytes.ToArray()));
        }, Token);

        Assert.Equal(["data.bin", "src/naïve name.txt", "crlf.txt"], handed.Select(file => file.Item1));
        Assert.Equal(new byte[] { 0x00, 0xFF, 0x0A, 0x41, 0xC3 }, handed[0].Item2);
        Assert.Equal(Encoding.UTF8.GetBytes("日本語\n"), handed[1].Item2);
        Assert.Equal(Encoding.UTF8.GetBytes("a\r\nb\r\n"), handed[2].Item2);
        Assert.Equal(["cat-file"], processes.Started.Select(request => request.Arguments[0]));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => git.ReadBlobsAtCommitAsync(temp.Path, head!, ["absent.txt"], (_, _, _) => Task.CompletedTask, Token));
        Assert.Equal($"git lists 'absent.txt' at {head} but could not read it. Check the repository with 'git fsck'.", refused.Message);

        // A commit git cannot read is said to be one, never taken for files that are not there.
        var unknown = new string('1', head!.Length);
        var unread = await Assert.ThrowsAsync<HarnessException>(() => git.ReadBlobsAtCommitAsync(temp.Path, unknown, ["crlf.txt"], (_, _, _) => Task.CompletedTask, Token));
        Assert.Equal($"Could not read {DssHarness.Core.Output.ReportText.Counted(1, "file")} at {unknown}: git cannot read that commit.", unread.Message);
    }

    /// <summary>The lines of a diff that remove or add a line: not its parts' headers.</summary>
    private static IEnumerable<string> Changed(IEnumerable<string> lines)
        => lines.Where(line => line.Length > 1 && line[0] is '-' or '+' && line[1] is not ('-' or '+'));

    private static async Task<List<string>> DiffAsync(IGitClient git, string directory, string from, string? to, Func<GitName, bool> shows)
    {
        var lines = new List<string>();

        await git.DiffAsync(directory, from, to, [], shows, (line, _) =>
        {
            lines.Add(line);
            return ValueTask.CompletedTask;
        }, Token);

        return lines;
    }

    private static async Task<List<GitCommitEntry>> LogAsync(IGitClient git, string directory, string? from, string to, IReadOnlyList<string> paths)
    {
        var commits = new List<GitCommitEntry>();

        await git.LogAsync(directory, from, to, paths, (commit, _) =>
        {
            commits.Add(commit);
            return Task.CompletedTask;
        }, Token);

        return commits;
    }
}
