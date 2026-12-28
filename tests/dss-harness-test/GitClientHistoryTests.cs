using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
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
        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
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
            blamed = await BlameAsync(client, tree, head!, "a.txt", null, null);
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
    /// A process that launches nothing - <c>harness_read</c>'s child, composed as it is: its pins read from the records every
    /// process of the tool's shares, its gits running no filter - meets a tree another process's live launch pinned over the
    /// tree's mirror, over the real git: a pipe the work planted where git would read - the attributes, a tracked file made
    /// one - is never opened, and its status and its comparison with the work tree answer as the tree holds them.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AProcessThatLaunchesNothing_MeetsATreeAnotherProcessesLaunchPinned_OverItsMirror_NeverOpeningAPipe()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "An open of a pipe waits for ever on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var tree = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        File.WriteAllText(Path.Combine(tree, "a.txt"), "one\n");
        File.WriteAllText(Path.Combine(tree, "p.txt"), "piped\n");
        await harness.CommitAllAsync(tree, "first", Token);
        var head = await harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "two\n");
        File.Delete(Path.Combine(tree, "p.txt"));
        var attributes = TestLinks.Witnessed(Path.Combine(tree, ".gitattributes"));
        var piped = TestLinks.Witnessed(Path.Combine(tree, "p.txt"));
        var git = Path.Combine(tree, ".git");
        var file = Path.Combine(temp.Path, "isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        IReadOnlyList<string> written = [tree];
        new GitWorkRecords(harness.FileSystem, new GitMirrorTests.Launching(101, running), file).Record([], written, [new GitWorkPin(tree, git, git, WritesGit: true, [], written)]);
        var pins = new GitDirectoryPins(new GitWorkRecords(harness.FileSystem, new GitMirrorTests.Launching(202, running), file));
        var child = new GitClient(
            harness.ProcessRunner,
            Substitute.For<IHarnessOutput>(),
            WindowsDouble.Disks(),
            localVariables: harness.LocalVariables,
            pins: pins,
            mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()),
            filtersRun: false);
        IReadOnlyList<GitStatusEntry> status;
        List<string> worked;
        int opened;

        Assert.True(pins.Of(tree) is { GitMirrored: true });

        try
        {
            status = await child.ReadStatusAsync(tree, Token);
            worked = await DiffAsync(child, tree, head!, null, _ => true);
        }
        finally
        {
            opened = attributes.Release() + piped.Release();
        }

        Assert.Equal(0, opened);
        Assert.Contains(status, entry => (entry.WorkTree, entry.Path.Text) == ('M', "a.txt"));
        Assert.Equal(["-one", "+two"], Changed(worked));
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
        var blamed = await BlameAsync(harness.GitClient, temp.Path, head!, "a.txt", null, null);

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
        var blamed = Assert.Single(await BlameAsync(harness.GitClient, temp.Path, third!, "new.txt", 1, 1));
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
    /// A commit's date is told in one form, its offset in digits, by the log, by the commit read alone and by a blame:
    /// whatever form the git here gives a zone of naught, and for a zone no place on earth keeps, which git takes. Red where
    /// the log hands on git's own ISO 8601, a <c>Z</c> in one git and digits in another, or where a zone past .NET's own
    /// fourteen hours is no date.
    /// </summary>
    [Theory]
    [InlineData("1700000000 +0000", "2023-11-14T22:13:20+00:00")]
    [InlineData("1700000000 +0530", "2023-11-15T03:43:20+05:30")]
    [InlineData("1700000000 -0330", "2023-11-14T18:43:20-03:30")]
    [InlineData("1700000000 -7530", "2023-11-11T18:43:20-75:30")]
    [InlineData("1700000000 +51800", "2023-12-06T12:13:20+518:00")]
    public async Task ACommitsDate_IsToldInOneForm_ByTheLogTheCommitAndABlame(string authored, string expected)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "adds a", Token);

        var tree = await GitAsync(["rev-parse", "HEAD^{tree}"]);
        var commit = await GitAsync(
            ["hash-object", "-t", "commit", "-w", "--literally", "--stdin"],
            $"tree {tree}\nauthor A <a@test.invalid> {authored}\ncommitter A <a@test.invalid> 1700000000 +0000\n\nadds a\n");

        Assert.Equal(expected, Assert.Single(await LogAsync(harness.GitClient, temp.Path, null, commit, [])).Date);
        Assert.Equal(expected, (await harness.GitClient.ReadCommitAsync(temp.Path, commit, Token)).Date);
        Assert.Equal(expected, Assert.Single(await BlameAsync(harness.GitClient, temp.Path, commit, "a.txt", null, null)).Date);

        async Task<string> GitAsync(string[] arguments, string? input = null)
        {
            var ran = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = arguments, WorkingDirectory = temp.Path, StandardInput = input }, Token);
            Assert.True(ran.ExitCode == 0, ran.StandardError);
            return ran.StandardOutput.Trim();
        }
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

        var processes = new CountingProcesses(harness.ProcessRunner);
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
        var whole = await BlameAsync(git, temp.Path, second!, "a.txt", null, null);
        var ranged = await BlameAsync(git, temp.Path, second!, "a.txt", 2, 2);

        Assert.Equal(
            [(1L, first, "first", "one"), (2L, second, "second", "TWO"), (3L, second, "second", "three")],
            whole.Select(line => (line.Line, (string?)line.Commit, line.Summary, line.Text)));
        Assert.Equal("Harness Test", whole[0].Author);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}[+-]\d{2}:\d{2}$", whole[0].Date);
        Assert.Equal([(2L, "TWO")], ranged.Select(line => (line.Line, line.Text)));

        // Each blame written by git to a file of the question's own and read back from it, never kept whole as it is told.
        var blames = processes.Started.Where(request => request.Arguments.Contains("blame")).ToList();
        Assert.Equal(2, blames.Count);
        Assert.All(blames, request => Assert.NotNull(request.StandardOutputTo));
    }

    /// <summary>
    /// What the caller's own work raises as a question hands it git's answer - a file it could not write, as a copy of a
    /// commit's files fails on a full disk - reaches the caller as it was raised, by every question that hands its answer on
    /// as it is read: the files of a commit, the log, a diff and a blame. Red where it is worded as the question's scratch
    /// that could not be written (GitClient.HandingAsync, by GitClient.TheirsAsync).
    /// </summary>
    [Fact]
    public async Task WhatTheCallersWorkRaises_ReachesItAsItWasRaised_FromEveryQuestionThatHandsItsAnswerOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "first", Token);
        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        temp.WriteFile("a.txt", "two\n");
        await harness.CommitAllAsync(temp.Path, "second", Token);
        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var git = harness.GitClient;
        var full = new IOException("The disk is full.");
        Func<Task>[] questions =
        [
            () => git.ReadBlobsAtCommitAsync(temp.Path, head, ["a.txt"], (_, _, _) => throw full, Token),
            () => git.LogAsync(temp.Path, null, head, [], (_, _) => throw full, Token),
            () => git.DiffAsync(temp.Path, first, head, [], _ => true, (_, _) => throw full, Token),
            () => git.BlameAsync(temp.Path, head, "a.txt", null, null, (_, _) => throw full, Token),
        ];

        foreach (var question in questions)
        {
            Assert.Same(full, await Record.ExceptionAsync(question));
        }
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
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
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

        // A reader that reads a file only in part, or none of it, leaves the next file whole: what it left is skipped.
        var begun = new List<byte[]>();

        await git.ReadBlobsAtCommitAsync(temp.Path, head!, ["data.bin", "crlf.txt", "src/naïve name.txt"], async (path, stream, token) =>
        {
            var first = new byte[path == "crlf.txt" ? 0 : 2];
            begun.Add(first[..await stream.ReadAsync(first, token)]);
        }, Token);

        Assert.Equal(["00FF", "", Convert.ToHexString(Encoding.UTF8.GetBytes("日本語\n")[..2])], begun.Select(Convert.ToHexString));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => git.ReadBlobsAtCommitAsync(temp.Path, head!, ["absent.txt"], (_, _, _) => Task.CompletedTask, Token));
        Assert.Equal($"git lists 'absent.txt' at {head} but could not read it. Check the repository with 'git fsck'.", refused.Message);

        // A commit git cannot read is said to be one, never taken for files that are not there.
        var unknown = new string('1', head!.Length);
        var unread = await Assert.ThrowsAsync<HarnessException>(() => git.ReadBlobsAtCommitAsync(temp.Path, unknown, ["crlf.txt"], (_, _, _) => Task.CompletedTask, Token));
        Assert.Equal($"Could not read {DssHarness.Core.Output.ReportText.Counted(1, "file")} at {unknown}: git cannot read that commit.", unread.Message);
    }

    /// <summary>
    /// A client that runs no filter compares a work tree whose attributes - a file of the tree, planted - name the drivers
    /// the configuration holds, one cleaning and one serving every file, each required and each failing were it run - the
    /// serving one leaving a file where it starts, so one started and then let off is seen too: its status, its comparison
    /// with the work tree and its list of the tree's changes all answer, as no driver runs, where the same questions of a
    /// client that runs them fail on the driver that ran.
    /// </summary>
    [Fact]
    public async Task AClientThatRunsNoFilter_ComparesATreeWhoseAttributesNameDrivers_RunningNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "one\n");
        temp.WriteFile("b.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "one", Token);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        File.AppendAllText(
            Path.Combine(temp.Path, ".git", "config"),
            "[filter \"boom\"]\n\tclean = false\n\trequired = true\n[filter \"a.b=c\"]\n\tprocess = echo ran> .git/served\n\trequired = true\n");
        temp.WriteFile(".gitattributes", "a.txt filter=boom\nb.txt filter=a.b=c\n");

        // Changed to as many bytes, at another time: git reads each through its filter to tell whether it changed.
        foreach (var file in new[] { "a.txt", "b.txt" })
        {
            temp.WriteFile(file, "two\n");
            File.SetLastWriteTimeUtc(temp.Combine(file), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }

        var running = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReadStatusAsync(temp.Path, Token));
        Assert.Matches("clean filter '(boom|a.b=c)' failed", running.Message);
        File.Delete(Path.Combine(temp.Path, ".git", "served"));

        var none = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, filtersRun: false);
        var status = await none.ReadStatusAsync(temp.Path, Token);

        Assert.Equal(
            [(' ', 'M', "a.txt"), (' ', 'M', "b.txt"), ('?', '?', ".gitattributes")],
            status.Select(entry => (entry.Index, entry.WorkTree, entry.Path.Text)).OrderBy(entry => entry.Item1).ThenBy(entry => entry.Text, StringComparer.Ordinal));
        Assert.Equal(["-one", "+two", "-one", "+two"], Changed(await DiffAsync(none, temp.Path, head!, null, _ => true)));
        Assert.Equal([('M', "a.txt"), ('M', "b.txt")], (await none.ListChangesAsync(temp.Path, head!, null, [], Token)).Select(change => (change.Kind, change.Path.Text)));
        Assert.False(File.Exists(Path.Combine(temp.Path, ".git", "served")), "the serving driver was started");
    }

    /// <summary>
    /// An object git says holds more bytes than one text can is read as one - never taken for a name of nothing, which a
    /// caller reports as a damaged repository - and its bytes are handed on as they are read, synchronously or not, never
    /// more of the answer asked for at once than a block however much the reader asks, and none read ahead of what was
    /// handed on: a file costs a buffer, not its size.
    /// </summary>
    [Fact]
    public async Task AnObjectPastWhatOneTextHolds_IsReadAsOne_AndHandedOnABlockAtATime()
    {
        const long size = 3L * int.MaxValue;
        var header = $"{new string('0', 40)} blob {size}";
        var answer = new MadeAnswer(header, size);
        var answers = new GitBatchAnswers(answer);
        var stop = new InvalidOperationException("read enough");
        var handed = 0L;
        var reads = 0;

        Assert.Equal<(string, long)?>(("blob", size), await answers.NextAsync(Token));

        var stopped = await Assert.ThrowsAsync<InvalidOperationException>(() => answers.StreamAsync(size, async content =>
        {
            var buffer = new byte[4 * GitBatchAnswers.Block];

            for (; reads < 4; reads++)
            {
                var got = reads % 2 == 0 ? content.Read(buffer) : await content.ReadAsync(buffer, Token);

                Assert.Equal(GitBatchAnswers.Block, got);
                Assert.All(buffer[..got], value => Assert.Equal((byte)'a', value));
                handed += got;
            }

            throw stop;
        }, Token));

        Assert.Same(stop, stopped);
        Assert.Equal(4, reads);
        Assert.Equal(GitBatchAnswers.Block, answer.LargestAsked);
        Assert.Equal(header.Length + 1 + handed, answer.Given);
    }

    /// <summary>
    /// A batch answer's header names an object only where its id is whole as git names one - 40 lowercase hexadecimal
    /// digits or 64, as its one owner tells (GitObjectId.IsWhole) - and anything else heading an answer - an id in
    /// capitals, one digit short, none at all - names nothing, as git's own '&lt;name&gt; missing' does.
    /// </summary>
    [Theory]
    [InlineData(40, '0', true)]
    [InlineData(64, 'a', true)]
    [InlineData(40, 'A', false)]
    [InlineData(39, '0', false)]
    [InlineData(0, '0', false)]
    public async Task ABatchAnswersHeader_NamesAnObjectOnlyByItsWholeId(int digits, char digit, bool names)
    {
        var answers = new GitBatchAnswers(new StringReader($"{new string(digit, digits)} blob 3\nabc\n"));

        Assert.Equal<(string, long)?>(names ? ("blob", 3) : null, await answers.NextAsync(Token));
    }

    /// <summary>
    /// An answer of git's batch made as it is read, its bytes never held: a header line, then as many <c>a</c> as it says,
    /// then a line break - counting how many characters it gave and the most any one read asked for.
    /// </summary>
    private sealed class MadeAnswer(string header, long size) : TextReader
    {
        /// <summary>How many characters were given.</summary>
        public long Given { get; private set; }

        /// <summary>The most characters one read asked for, a character at a time aside.</summary>
        public int LargestAsked { get; private set; }

        public override int Peek() => At(Given);

        public override int Read()
        {
            var next = At(Given);
            Given += next < 0 ? 0 : 1;
            return next;
        }

        public override int Read(char[] buffer, int index, int count) => Read(buffer.AsSpan(index, count));

        public override int Read(Span<char> buffer)
        {
            var got = 0;

            LargestAsked = Math.Max(LargestAsked, buffer.Length);

            while (got < buffer.Length && At(Given) is var next and >= 0)
            {
                buffer[got++] = (char)next;
                Given++;
            }

            return got;
        }

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override Task<string?> ReadLineAsync() => Task.FromResult(ReadLine());

        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => ValueTask.FromResult(ReadLine());

        /// <summary>The character at <paramref name="at"/>, or -1 past the answer's end.</summary>
        private int At(long at)
            => at < header.Length ? header[(int)at]
                : at == header.Length ? '\n'
                : at <= header.Length + size ? 'a'
                : at == header.Length + size + 1 ? '\n'
                : -1;
    }

    /// <summary>
    /// A pack stopped as git writes it ends as the stop it is, though the file still held bytes back that a full disk refuses
    /// as it closes: the pack is abandoned, and what closing it met is no failure to say over the stop. Red where the
    /// file's closing raises over what ended the pack (GitClient.PackHistoryAsync).
    /// </summary>
    [Fact]
    public async Task APackStoppedAsItIsWritten_EndsAsTheStop_WhateverClosingItsFileMeets()
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var full = new ProcessRunnerTests.DiskFull();
        var files = new WritingTo(harness.FileSystem, new BufferedStream(full, 4096));
        var git = new GitClient(
            new PackingRunner(stream =>
            {
                stream.Write("PACK"u8);
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }),
            harness.Output,
            WindowsDouble.Disks(),
            localVariables: GitLocalVariables.Fixed(["GIT_DIR"]),
            fileSystem: files);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => git.PackHistoryAsync(
            temp.Path,
            new GitHistoryWanted(new string('c', 40), Whole: false, GitHistoryWanted.DefaultObjectFormat, []),
            null,
            temp.Combine("packs"),
            stop.Token));

        // What was held back was tried as the file closed, and refused there.
        Assert.Equal(1, full.Writes);
    }

    /// <summary>
    /// A pack whose file cannot be opened, or cannot be put at its name once written, is the harness's own file failure (16),
    /// naming the file it was written to, as one the disk cannot hold is; and one git ended short of the checksum every pack
    /// ends with is no pack, said so with how many bytes came - git's not answering (16), marked so. Red where either
    /// file's failure escaped as it was raised, or a pack cut short was taken (GitClient.PackHistoryAsync).
    /// </summary>
    /// <param name="refused">What is refused: the file's opening, its putting at the pack's name, or nothing of a pack cut short.</param>
    [Theory]
    [InlineData("open")]
    [InlineData("rename")]
    [InlineData("short")]
    public async Task APackThatCannotBeOpenedOrPutAtItsName_IsTheHarnesssOwnFileFailure_AndOneCutShortIsNone(string refused)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var git = new GitClient(
            new PackingRunner(stream => stream.Write(refused == "short" ? "PACK"u8 : "PACK, its header, and a checksum of its own"u8)),
            harness.Output,
            WindowsDouble.Disks(),
            localVariables: GitLocalVariables.Fixed(["GIT_DIR"]),
            fileSystem: new PackRefused(harness.FileSystem, refused));
        var commit = new string('c', 40);
        var packs = temp.Combine("packs");

        var failed = await Assert.ThrowsAsync<HarnessException>(() => git.PackHistoryAsync(
            temp.Path,
            new GitHistoryWanted(commit, Whole: false, GitHistoryWanted.DefaultObjectFormat, []),
            null,
            packs,
            Token));

        Assert.Equal(
            refused == "short"
                ? (HarnessExit.FileFailed, $"git packed {commit} for a copy of '{temp.Path}' and wrote no whole pack: 4 byte(s).")
                : (HarnessExit.FileFailed, $"{commit} could not be packed for a copy of '{temp.Path}': '{Path.Combine(packs, "history.pack.writing")}' could not be written: {PackRefused.Said}"),
            (failed.ExitCode, failed.Message));
        Assert.DoesNotContain(Directory.GetFiles(packs), file => file.EndsWith(".pack", StringComparison.Ordinal));
    }

    /// <summary>A file system that will not open a pack's file, or put it at the pack's name, as <paramref name="refused"/> says.</summary>
    private sealed class PackRefused(DssHarness.Core.FileSystem.IFileSystem inner, string refused) : PassThroughFileSystem(inner)
    {
        public const string Said = "The file is held by another process.";

        public override Stream OpenToWrite(string path) => refused == "open" ? throw new IOException(Said) : base.OpenToWrite(path);

        public override Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
            => refused == "rename" ? Task.FromException(new IOException(Said)) : base.ReplaceFileAsync(source, destination, cancellationToken);
    }

    /// <summary>
    /// A pack is named by the checksum it ends with, counted by its bytes and written whole, whatever the writes git's output
    /// arrives in are cut into: one large one, one whose last is a single byte, one parting the checksum, and many of one
    /// byte each. Red where the last bytes kept are not the pack's last (GitClient.PackWriting).
    /// </summary>
    /// <param name="last">How many bytes each write after the first holds, in order.</param>
    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 1 })]
    [InlineData(new[] { 13 })]
    [InlineData(new[] { 70_000, 7 })]
    [InlineData(new[] { 30, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 })]
    public async Task APack_IsNamedByTheChecksumItEndsWith_HoweverItsWritesAreCut(int[] last)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        // Each byte of the checksum its own, and none of it met before it: no other part of the pack reads as its name.
        byte[] checksum = [.. Enumerable.Range(1, 20).Select(value => (byte)(0xE0 + value - 1))];
        byte[] pack = [.. "PACK\0\0\0\u0002\0\0\0\u0001"u8, .. Enumerable.Range(0, 100_000).Select(value => (byte)(value % 200)), .. checksum];
        var git = new GitClient(
            new PackingRunner(stream =>
            {
                var at = pack.Length - last.Sum();

                stream.Write(pack, 0, at);

                foreach (var count in last)
                {
                    stream.Write(pack, at, count);
                    at += count;
                }
            }),
            harness.Output,
            WindowsDouble.Disks(),
            localVariables: GitLocalVariables.Fixed(["GIT_DIR"]),
            fileSystem: harness.FileSystem);
        var packs = temp.Combine("packs");
        var name = Convert.ToHexStringLower(checksum);
        var made = await git.PackHistoryAsync(
            temp.Path,
            new GitHistoryWanted(new string('c', 40), Whole: false, GitHistoryWanted.DefaultObjectFormat, []),
            null,
            packs,
            Token);

        Assert.Equal(new GitHistoryPack(Path.Combine(packs, $"history-{name}.pack"), name, pack.Length), made);
        Assert.Equal(pack, await File.ReadAllBytesAsync(made.File, Token));
        Assert.Equal([made.File], Directory.GetFiles(packs));
    }

    /// <summary>A git whose packing writes what it is given to the stream the packing names, and whose every other command answers nothing.</summary>
    /// <param name="pack">Writes the pack.</param>
    private sealed class PackingRunner(Action<Stream> pack) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (request.StandardOutputTo is { } stream)
            {
                try
                {
                    pack(stream);
                }
                catch (OperationCanceledException ex)
                {
                    return Task.FromException<ProcessResult>(ex);
                }
            }

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>The real file system, save that every file opened to be written is <paramref name="stream"/>.</summary>
    private sealed class WritingTo(DssHarness.Core.FileSystem.IFileSystem inner, Stream stream) : PassThroughFileSystem(inner)
    {
        public override Stream OpenToWrite(string path) => stream;
    }

    /// <summary>
    /// A side of a file whose lines are not all UTF-8 is given in the character set that is said of the file - each side for itself, a line that is UTF-8 by chance among them - the other files' as UTF-8, and a line that is
    /// no text of the set as it is given where none is said; whether the two sides are of commits or are held outside every tree.
    /// </summary>
    [Fact]
    public async Task ADiff_GivesTheLinesOfAnotherCharacterSet_InTheOneSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var git = harness.GitClient;
        byte[] before = [.. "// "u8, 0xC3, 0xA9, (byte)'\n', .. "// "u8, 0xE9, (byte)'\n'];
        byte[] after = Encoding.UTF8.GetBytes("// \u00e8\n");

        async Task<string> CommittedAsync(byte[] shop, byte[] other)
        {
            await File.WriteAllBytesAsync(Path.Combine(temp.Path, "shop.cpp"), shop, Token);
            await File.WriteAllBytesAsync(Path.Combine(temp.Path, "other.cpp"), other, Token);
            await harness.CommitAllAsync(temp.Path, "a change", Token);
            return (await git.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        }

        var first = await CommittedAsync(before, [0xE9, (byte)'\n']);
        var second = await CommittedAsync(after, Encoding.UTF8.GetBytes("\u00e9\n"));
        var asked = new List<string>();

        Func<CharacterSet?>? CharsetOf(string path)
        {
            asked.Add(path);
            return path == "shop.cpp" ? () => CharacterSet.Of("windows-1252") : null;
        }

        List<string> lines = [];
        await git.DiffAsync(temp.Path, first, second, [], _ => true, Taken, Token, CharsetOf);
        Assert.Equal(["-\uFFFD", "+\u00e9", "-// \u00c3\u00a9", "-// \u00e9", "+// \u00e8"], Changed(lines));
        Assert.Equal(["other.cpp", "shop.cpp"], asked);

        lines.Clear();
        var (was, stands) = (Path.Combine(temp.Path, ".git", "was"), Path.Combine(temp.Path, ".git", "stands"));
        await File.WriteAllBytesAsync(was, before, Token);
        await File.WriteAllBytesAsync(stands, after, Token);
        await git.DiffContentsAsync(temp.Path, [new GitContentPair("shop.cpp", new GitContentSide(was, false, false), new GitContentSide(stands, false, false))], Taken, Token, CharsetOf);
        Assert.Equal(["-// \u00c3\u00a9", "-// \u00e9", "+// \u00e8"], Changed(lines));

        lines.Clear();
        await git.DiffAsync(temp.Path, first, second, ["shop.cpp"], _ => true, Taken, Token, _ => () => CharacterSet.Of("shift_jis"));
        Assert.Equal("-// \uFFFD", Changed(lines).ElementAt(1));

        // A blame of it too, its lines in the set and who changed them as git tells it.
        var blamed = new List<(long, string, string)>();
        await git.BlameAsync(temp.Path, first, "shop.cpp", null, null, (line, _) =>
        {
            blamed.Add((line.Line, line.Author, line.Text));
            return Task.CompletedTask;
        }, Token, () => CharacterSet.Of("windows-1252"));
        Assert.Equal([(1L, "Harness Test", "// \u00c3\u00a9"), (2L, "Harness Test", "// \u00e9")], blamed);

        ValueTask Taken(string line, CancellationToken cancellationToken)
        {
            lines.Add(line);
            return ValueTask.CompletedTask;
        }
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

    private static async Task<List<GitBlameLine>> BlameAsync(IGitClient git, string directory, string commit, string path, long? start, long? end)
    {
        var lines = new List<GitBlameLine>();

        await git.BlameAsync(directory, commit, path, start, end, (line, _) =>
        {
            lines.Add(line);
            return Task.CompletedTask;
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
