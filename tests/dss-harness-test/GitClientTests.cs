using System.Security.Cryptography;
using System.Text;
using NSubstitute;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The git client against real git and real repositories.</summary>
public sealed class GitClientTests
{
    /// <summary>
    /// What a stop of git could not reach or end is said under git, by the command line asked for - none of the settings
    /// the tool adds of its own - once (<see cref="UnreachedSaying"/>): git's own, and the question of which variables
    /// git reads, which the client hands its sayer.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfGitCouldNotReachOrEnd_IsSaidUnderGit_ByTheCommandLineAskedFor(bool stopped)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) =>
            {
                var runner = UnreachingRunner.For(stop, request => HostResults.Ok(request.Arguments.Contains("--local-env-vars") ? "GIT_DIR\n" : "true\n"));

                return new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: new GitLocalVariables(runner)).IsRepositoryAsync(temp.Path, token);
            });

        Assert.Equal(
            [
                UnreachedSaid.Warned("git", "'git rev-parse --local-env-vars'"),
                .. stopped ? Array.Empty<string>() : [UnreachedSaid.Warned("git", "'git rev-parse --is-inside-work-tree'")],
            ],
            said);
    }

    [Fact]
    public void IsInstalled_FindsGit()
    {
        Assert.True(new HarnessFactory().GitClient.IsInstalled());
    }

    /// <summary>
    /// git whose place a look made before it starts cannot establish - the PATH listing an entry that is no whole path,
    /// which git's own start reads where it starts - is never said missing; only git known missing is. Red where the look's
    /// answer is read as found or missing alone (GitClient.IsInstalled).
    /// </summary>
    [Theory]
    [InlineData(DssHarness.Core.Hosts.ProgramFound.Unreadable, true)]
    [InlineData(DssHarness.Core.Hosts.ProgramFound.Nowhere, false)]
    public void AGitALookCannotPlace_IsNeverSaidMissing(DssHarness.Core.Hosts.ProgramFound found, bool installed)
    {
        var harness = new HarnessFactory();
        var git = new GitClient(new LocatingRunner(found), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);

        Assert.Equal(installed, git.IsInstalled());
    }

    /// <summary>A runner that answers where a program is as a test says, and starts nothing.</summary>
    private sealed class LocatingRunner(DssHarness.Core.Hosts.ProgramFound found) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("A look starts nothing.");

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, found, Reason: "a test's");

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    [Fact]
    public async Task RepositoryQueries_AnswerNotARepository_OutsideOne()
    {
        using var temp = new TempDirectory();
        var git = new HarnessFactory().GitClient;
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.False(await git.IsRepositoryAsync(temp.Path, cancellationToken));
        Assert.Null(await git.GetRepositoryRootAsync(temp.Path, cancellationToken));
        Assert.Null(await git.GetMainWorktreeAsync(temp.Path, cancellationToken));
    }

    /// <summary>
    /// A listing of a repository's worktrees that names none at all is no answer: git always names the main worktree
    /// first, so a git that printed nothing and left with success - as one was seen to on a shared runner - is refused
    /// as the failure it is, never read as an empty list a caller would take for a repository that "names no checkout".
    /// </summary>
    [Fact]
    public async Task GetMainWorktreeAsync_RefusesAnAnswerThatNamesNoWorktrees()
    {
        using var temp = new TempDirectory();
        var processes = Substitute.For<DssHarness.Core.Processes.IProcessRunner>();

        _ = processes.RunAsync(Arg.Any<DssHarness.Core.Processes.ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new DssHarness.Core.Processes.ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));

        var git = new GitClient(processes, new HarnessFactory().Output, WindowsDouble.Disks(), localVariables: GitLocalVariables.Fixed(["GIT_DIR"]));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => git.GetMainWorktreeAsync(temp.Path, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, raised.ExitCode);
        Assert.Contains("listed no worktrees", raised.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// git's list of worktrees is read as git prints it, never trimmed, through the one parser: each worktree's place made
    /// whole by the one reading of a directory - <c>kept.</c> is <c>kept</c>, as every program joining a name to it reads
    /// it - and one that reading makes none of handed out apart, as git printed it, with why, never trimmed into another
    /// place: a relative one on every system, and on Windows one whose last name ends in a space, which Windows reads as
    /// another place - off Windows a place of its own; a main one so apart from the linked ones. The list says each linked
    /// one by name and the remedy that fits why, one sentence each, and refuses where it is read as a whole.
    /// </summary>
    [Fact]
    public async Task ListWorktreesAsync_CarriesEachAsGitPrintedIt_ItsPlaceMadeWhole_AndOneNoReaderCanTellUnplaced()
    {
        using var temp = new TempDirectory();
        var forward = temp.Path.Replace('\\', '/');
        var head = new string('a', 40);
        var git = Answering((_, arguments) => (0, arguments is ["worktree", "list", "--porcelain"]
            ? $"worktree {forward}\nHEAD {head}\nbranch refs/heads/main\n\n"
                + $"worktree {forward}/kept.\nHEAD {head}\ndetached\n\n"
                + $"worktree {forward}/feat \nHEAD {head}\ndetached\n\n"
                + $"worktree feat\nHEAD {head}\ndetached\n\n"
            : string.Empty));

        var listed = await git.ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken);
        var main = new GitWorktree(temp.Path, head, "main", IsMain: true, IsBare: false) { Spelled = forward };
        const string NoWhole = "which is no whole path, read from wherever each program reading it starts";
        const string Another = "which Windows reads as another place wherever it is read whole";
        string Said(string spelled, string why, string remedy) => $"git lists the worktree '{spelled}' of '{temp.Path}', {why}, so no place of it can be told; {remedy}.";
        var relative = Said("feat", NoWhole, "run a git that answers it as a whole path");

        Assert.Equal(temp.Path, listed.Tree);
        Assert.Null(listed.UnplacedMain);

        if (OperatingSystem.IsWindows())
        {
            var spaced = Said($"{forward}/feat ", Another, "move that worktree, by git worktree move, to a directory on a drive or a share whose names Windows keeps as they are spelt");

            Assert.Equal([main, new GitWorktree(Path.Combine(temp.Path, "kept"), head, null, IsMain: false, IsBare: false) { Spelled = $"{forward}/kept." }], listed.Placed);
            Assert.Equal([new UnplacedWorktree($"{forward}/feat ", Another), new UnplacedWorktree("feat", NoWhole)], listed.Unplaced);
            Assert.Equal($"{spaced} {relative}", listed.Said);
            Assert.Equal(spaced, Assert.Throws<HarnessException>(() => listed.EachPlaced()).Message);
        }
        else
        {
            Assert.Equal(
                [
                    main,
                    new GitWorktree($"{forward}/kept.", head, null, IsMain: false, IsBare: false),
                    new GitWorktree($"{forward}/feat ", head, null, IsMain: false, IsBare: false),
                ],
                listed.Placed);
            Assert.Equal([new UnplacedWorktree("feat", NoWhole)], listed.Unplaced);
            Assert.Equal(relative, listed.Said);
            Assert.Equal(relative, Assert.Throws<HarnessException>(() => listed.EachPlaced()).Message);
        }

        var unplacedMain = await Answering((_, _) => (0, $"worktree elsewhere\nHEAD {head}\nbranch refs/heads/main\n\n")).ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.Equal(
            (new UnplacedWorktree("elsewhere", NoWhole), 0, 0, (string?)null),
            (unplacedMain.UnplacedMain, unplacedMain.Placed.Count, unplacedMain.Unplaced.Count, unplacedMain.Said));
        Assert.Empty(unplacedMain.EachPlaced());
    }

    /// <summary>
    /// A place git prints whose name ends with a carriage return is read with it, for git ends the line after it with a line
    /// feed alone: each worktree git lists, and the git directory and the prefix a location names - on Linux and macOS,
    /// where a name may end with one.
    /// </summary>
    [Fact]
    public async Task APlaceGitPrintsEndingWithACarriageReturn_IsReadWithIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "No name Windows keeps holds a carriage return.");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var head = new string('a', 40);
        var main = temp.Path + "/main\r";
        var linked = temp.Path + "/feat\r";
        var git = Answering((_, arguments) => (0, arguments switch
        {
            ["worktree", "list", "--porcelain"] => $"worktree {main}\nHEAD {head}\nbranch refs/heads/main\n\nworktree {linked}\nHEAD {head}\ndetached\n\n",
            ["rev-parse", "--show-prefix", "--absolute-git-dir"] => $"sub\r/\n{main}/.git\r\n",
            _ => string.Empty,
        }));

        Assert.Equal([main, linked], (await git.ListWorktreesAsync(temp.Path, token)).Placed.Select(worktree => worktree.Path));
        Assert.Equal(new GitLocation("sub\r/", main + "/.git\r"), await git.GetLocationAsync(temp.Path, token));
    }

    /// <summary>
    /// A place git answers ending it with a NUL (<c>-z</c>) is what is before its first NUL, a line break and a space at its
    /// end kept; one set to nothing is empty; an answer with no NUL is no place, refused naming what git was asked, never
    /// read as an empty one. The remedy for a setting's value no reader can tell sets that setting to one in a directory
    /// every reader can tell, whatever why - never a git of another age.
    /// </summary>
    [Fact]
    public void APlaceGitEndsWithANul_IsWhatIsBeforeIt_AndASettingsValueIsRemediedBySettingIt()
    {
        Assert.Equal("a\nb ", GitClient.PlaceAnswered(new GitCommandResult(0, "a\nb \0", string.Empty), "for x", nul: true));
        Assert.Equal(string.Empty, GitClient.PlaceAnswered(new GitCommandResult(0, "\0", string.Empty), "for x", nul: true));

        var refused = Assert.Throws<HarnessException>(() => GitClient.PlaceAnswered(new GitCommandResult(0, "a\n", string.Empty), "for x", nul: true));

        Assert.Equal((HarnessExit.FileFailed, "git answered nothing for x, so no place of it can be told."), (refused.ExitCode, refused.Message));
        Assert.Equal(
            $"set core.excludesFile to one in {PlatformPaths.WholePlace(OperatingSystem.IsWindows(), directory: true)}",
            GitPlaceRemedy.Setting(GitClient.ExcludesFileSetting).For("rules"));
    }

    /// <summary>
    /// What a refusal of a place git printed asks is one of two, as what git printed is, never both: where something is is
    /// moved to a directory every reader can tell where git answered a whole path, and a git that answers one asked for where
    /// it answered none; a setting's value is set, whatever was read - a whole value as a relative one.
    /// </summary>
    [Fact]
    public void APlaceGitPrinted_IsRemediedByMovingItOrBySettingItsSetting_OneOrTheOther()
    {
        var whole = Path.GetFullPath("rules");
        var directory = PlatformPaths.WholePlace(OperatingSystem.IsWindows(), directory: true);
        var moving = GitPlaceRemedy.Moving("that work tree");
        var setting = GitPlaceRemedy.Setting(GitClient.ExcludesFileSetting);

        Assert.Equal(
            ($"move that work tree to {directory}", "run a git that answers it as a whole path", $"set core.excludesFile to one in {directory}", $"set core.excludesFile to one in {directory}"),
            (moving.For(whole), moving.For("rules"), setting.For(whole), setting.For("rules")));
    }

    /// <summary>
    /// A place git answers is read as git prints it, never trimmed, and made whole by the one reading of a place, every
    /// answer alike: the top of a work tree and the git directory a location and a resolution name - each a directory, as
    /// every program joining a name to it reads it - and where git keeps the index, a file, read from the directory git
    /// answered in. One that reading makes none of - no whole path, and on Windows a directory whose last name ends in a
    /// space, which Windows reads as another place - is refused naming what git answered, for what and why, never trimmed
    /// into another place, with the remedy that fits why; off Windows that name is a place of its own. An answer of nothing
    /// is no place, refused - never the directory git answered in.
    /// </summary>
    [Fact]
    public async Task GitsAnswerOfAPlace_IsReadAsGitPrintsIt_MadeWholeByTheOneReading_AndOneNoReaderCanTellIsRefused()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var forward = temp.Path.Replace('\\', '/');
        var whole = Path.Combine(temp.Path, "top");

        // As git printed it; the directory it names made whole - null where none - why, and what the remedy moves, or the
        // remedy where none is moved; the file it names made whole from where git answered.
        List<(string Printed, string? Directory, string? Why, string? Moved, string File)> rows =
        [
            ($"{forward}/top", whole, null, null, whole),
            ("top", null, "which is no whole path, read from wherever each program reading it starts", null, whole),
            OperatingSystem.IsWindows()
                ? ($"{forward}/top ", null, "which Windows reads as another place wherever it is read whole", "to a directory on a drive or a share whose names Windows keeps as they are spelt", whole)
                : ($"{forward}/top ", whole + " ", null, null, whole + " "),
        ];

        foreach (var (printed, directory, why, moved, file) in rows)
        {
            string Remedy(string what) => moved is null ? "run a git that answers it as a whole path" : $"move {what} {moved}";

            var git = Answering((_, arguments) => (0, arguments is ["rev-parse", "--show-prefix", "--absolute-git-dir"] ? $"\n{printed}\n" : $"{printed}\n"));

            Assert.Equal(file, await git.GetIndexFileAsync(temp.Path, token));

            if (directory is not null)
            {
                Assert.Equal(directory, await git.GetRepositoryRootAsync(temp.Path, token));
                Assert.Equal(new GitLocation(string.Empty, directory), await git.GetLocationAsync(temp.Path, token));
                Assert.Equal(directory, await git.ResolveGitDirectoryAsync(temp.Path, temp.Path, token));
                continue;
            }

            Assert.Equal(
                $"git answered '{printed}' for the top of the work tree of '{temp.Path}', {why}, so no place of it can be told; {Remedy("that work tree")}.",
                (await Assert.ThrowsAsync<HarnessException>(() => git.GetRepositoryRootAsync(temp.Path, token))).Message);
            Assert.Equal(
                $"git answered '{printed}' for the git directory of '{temp.Path}', {why}, so no place of it can be told; {Remedy("that git directory")}.",
                (await Assert.ThrowsAsync<HarnessException>(() => git.GetLocationAsync(temp.Path, token))).Message);
            Assert.Equal(
                $"git answered '{printed}' for the git directory '{temp.Path}' names, {why}, so no place of it can be told; {Remedy("that git directory")}.",
                (await Assert.ThrowsAsync<HarnessException>(() => git.ResolveGitDirectoryAsync(temp.Path, temp.Path, token))).Message);
        }

        // A git that answers with success and prints nothing names no place - never the directory it ran in.
        var silent = Answering((_, _) => (0, string.Empty));

        Assert.Equal(
            $"git answered nothing for where it keeps index in '{temp.Path}', so no place of it can be told.",
            (await Assert.ThrowsAsync<HarnessException>(() => silent.GetIndexFileAsync(temp.Path, token))).Message);
        Assert.Equal(
            $"git answered nothing for the git directory '{temp.Path}' names, so no place of it can be told.",
            (await Assert.ThrowsAsync<HarnessException>(() => silent.ResolveGitDirectoryAsync(temp.Path, temp.Path, token))).Message);
    }

    /// <summary>
    /// The top of a work tree, asked where git may tell of none: a bare repository is no work tree - none, where
    /// <see cref="GitClient.GetRepositoryRootAsync"/> refuses it in git's words - and so is a directory inside no
    /// repository; a place no reader can tell is refused, never read as no work tree.
    /// </summary>
    [Fact]
    public async Task GetWorkTreeTopAsync_IsNoneWhereGitTellsOfNoWorkTree_AndRefusesAPlaceNoReaderCanTell()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var bare = Directory.CreateDirectory(Path.Combine(temp.Path, "bare.git")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(temp.Path, "outside")).FullName;
        await harness.RunGitAsync(bare, ["init", "--bare", "--quiet"], token);

        // git's own answer, whichever it is: some versions refuse it outright in a bare repository.
        var answered = await harness.GitClient.RunAsync(bare, ["rev-parse", "--show-toplevel"], cancellationToken: token);

        Assert.Null(await harness.GitClient.GetWorkTreeTopAsync(bare, token));
        Assert.Equal(
            answered.Succeeded
                ? $"git found a repository at '{bare}' but reported no working tree for it."
                : $"git could not inspect '{bare}': {answered.FailureSentence}",
            (await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.GetRepositoryRootAsync(bare, token))).Message);
        Assert.Null(await harness.GitClient.GetWorkTreeTopAsync(outside, token));
        Assert.Equal(
            $"git answered 'top' for the top of the work tree of '{temp.Path}', which is no whole path, read from wherever each program reading it starts, so no place of it can be told; run a git that answers it as a whole path.",
            (await Assert.ThrowsAsync<HarnessException>(() => Answering((_, _) => (0, "top\n")).GetWorkTreeTopAsync(temp.Path, token))).Message);
    }

    /// <summary>
    /// The main worktree is read as git prints it, made whole by the one reading of a directory, and so is each answer that
    /// finds the checkout of a main worktree that is a git directory: one no reader can tell - no whole path, and on Windows
    /// a directory whose last name ends in a space - is refused naming it and why, never trimmed into another place: the
    /// main worktree git lists, the git directory git answers for it, the checkout it records; and where it records none, a
    /// linked worktree git lists, which may be the tree asked from.
    /// </summary>
    [Fact]
    public async Task GetMainWorktreeAsync_ReadsEachPlaceAsGitPrintsIt_AndRefusesOneNoReaderCanTell()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var forward = temp.Path.Replace('\\', '/');
        var head = new string('a', 40);
        var top = Directory.CreateDirectory(Path.Combine(temp.Path, "top")).FullName;
        var work = Directory.CreateDirectory(Path.Combine(temp.Path, "work")).FullName;
        // As git printed it, why, and what the remedy moves it to - the remedy itself where none is moved.
        List<(string Printed, string Why, string? To)> rows = [("elsewhere", "which is no whole path, read from wherever each program reading it starts", null)];

        if (OperatingSystem.IsWindows())
        {
            rows.Add(($"{forward}/top ", "which Windows reads as another place wherever it is read whole", "to a directory on a drive or a share whose names Windows keeps as they are spelt"));
        }

        string Listed(string main, string linked = "") => $"worktree {main}\nHEAD {head}\nbranch refs/heads/main\n\n{linked}";

        // git asked where the main worktree is listed, what its git directory is, its checkout there - an exit code and
        // what it printed - each of those two asked of the listed main worktree named as the git directory, and the top of
        // the tree asked from.
        GitClient Asked(string listed, string gitDirectory, (int Exit, string Output) checkout) => Answering((at, arguments) => arguments switch
        {
            ["worktree", "list", "--porcelain"] => (0, listed),
            [var named, "rev-parse", "--absolute-git-dir"] when named == $"--git-dir={at}" => (0, $"{gitDirectory}\n"),
            [var named, "rev-parse", "--show-toplevel"] when at == top && named == $"--git-dir={top}" => checkout,
            ["rev-parse", "--show-toplevel"] => (0, $"{forward}/work\n"),
            _ => (0, string.Empty),
        });

        async Task<string> Refused(GitClient git) => (await Assert.ThrowsAsync<HarnessException>(() => git.GetMainWorktreeAsync(temp.Path, token))).Message;

        Assert.Equal(
            new GitWorktree(work, head, "main", IsMain: true, IsBare: false) { Spelled = $"{forward}/work" },
            await Asked(Listed($"{forward}/top"), $"{forward}/top", (0, $"{forward}/work\n")).GetMainWorktreeAsync(temp.Path, token));
        Assert.Equal(
            new GitWorktree(work, head, "main", IsMain: true, IsBare: false),
            await Asked(Listed($"{forward}/top", $"worktree {forward}/feat\nHEAD {head}\ndetached\n\n"), $"{forward}/top", (128, string.Empty)).GetMainWorktreeAsync(temp.Path, token));

        foreach (var (printed, why, to) in rows)
        {
            string Remedy(string what) => to is null ? "run a git that answers it as a whole path" : $"move {what} {to}";

            Assert.Equal(
                $"git lists '{printed}' as the main worktree of '{temp.Path}', {why}, so no place of it can be told; {Remedy("that checkout")}.",
                await Refused(Asked(Listed(printed), printed, (0, $"{printed}\n"))));
            Assert.Equal(
                $"git answered '{printed}' for the git directory of '{top}', {why}, so no place of it can be told; {Remedy("that git directory")}.",
                await Refused(Asked(Listed($"{forward}/top"), printed, (0, $"{forward}/work\n"))));
            Assert.Equal(
                $"git answered '{printed}' for the work tree of '{top}', {why}, so no place of it can be told; {Remedy("that work tree")}.",
                await Refused(Asked(Listed($"{forward}/top"), $"{forward}/top", (0, $"{printed}\n"))));
            Assert.Equal(
                $"git lists the worktree '{printed}' of '{temp.Path}', {why}, so no place of it can be told; {Remedy("that worktree, by git worktree move,")}.",
                await Refused(Asked(Listed($"{forward}/top", $"worktree {printed}\nHEAD {head}\ndetached\n\n"), $"{forward}/top", (128, string.Empty))));
        }
    }

    /// <summary>
    /// A git client whose every git answers as <paramref name="answer"/> says, given the directory it is asked in and its
    /// arguments: an exit code and what git printed.
    /// </summary>
    private static GitClient Answering(Func<string?, IReadOnlyList<string>, (int Exit, string Output)> answer)
    {
        var processes = Substitute.For<IProcessRunner>();

        _ = processes.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var request = call.Arg<ProcessRequest>();
                var (exit, output) = answer(request.WorkingDirectory, request.Arguments);

                return new ProcessResult(exit, output, string.Empty, TimeSpan.Zero, TimedOut: false);
            });

        return new GitClient(processes, new HarnessFactory().Output, WindowsDouble.Disks(), localVariables: GitLocalVariables.Fixed(["GIT_DIR"]));
    }

    /// <summary>
    /// Whether a repository ignores case in the names of its paths is its core.ignorecase: as set where it is set, false
    /// where it is not - git's own default - and a configuration git cannot read is refused, never answered as either.
    /// </summary>
    [Fact]
    public async Task IgnoresCaseAsync_ReadsCoreIgnoreCase_FalseWhereItIsNotSet()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        await harness.RunGitAsync(temp.Path, ["config", "core.ignorecase", "true"], cancellationToken);
        Assert.True(await harness.GitClient.IgnoresCaseAsync(temp.Path, cancellationToken));

        await harness.RunGitAsync(temp.Path, ["config", "core.ignorecase", "false"], cancellationToken);
        Assert.False(await harness.GitClient.IgnoresCaseAsync(temp.Path, cancellationToken));

        await harness.RunGitAsync(temp.Path, ["config", "--unset", "core.ignorecase"], cancellationToken);
        Assert.False(await harness.GitClient.IgnoresCaseAsync(temp.Path, cancellationToken));

        File.AppendAllText(temp.Combine(".git", "config"), "[core\n");
        await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.IgnoresCaseAsync(temp.Path, cancellationToken));
    }

    /// <summary>
    /// A file spelled on disk otherwise than its index is one file where the file system finds a name in any case, whatever
    /// core.ignorecase says: status names it once, under the index's name, and a tree whose file is otherwise untouched is
    /// clean - never the file changed under one name and untracked under the other.
    /// </summary>
    /// <param name="ignoresCase">Whether the repository says it ignores case.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Status_NamesAFileSpelledOnDiskOtherwiseThanItsIndexOnce_WhereTheFileSystemFindsANameInAnyCase(bool ignoresCase)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        Assert.SkipUnless(PathCase.In(harness.FileSystem, temp.Path).Equals("a", "A"), "Only a file system that finds a name in any case holds one file under two spellings.");
        File.WriteAllText(temp.Combine("a.txt"), "one\n");
        await harness.CommitAllAsync(temp.Path, "a file", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "core.ignorecase", ignoresCase ? "true" : "false"], cancellationToken);
        File.Move(temp.Combine("a.txt"), temp.Combine("respelling"));
        File.Move(temp.Combine("respelling"), temp.Combine("A.txt"));

        Assert.Empty(await harness.GitClient.ReadStatusAsync(temp.Path, cancellationToken));
        Assert.False(await harness.GitClient.IsDirtyAsync(temp.Path, cancellationToken));

        File.WriteAllText(temp.Combine("A.txt"), "two\n");

        Assert.Equal(["a.txt"], (await harness.GitClient.ReadStatusAsync(temp.Path, cancellationToken)).SelectMany(entry => entry.Paths).Select(name => name.Text));
        Assert.Equal(["a.txt"], (await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken)).SelectMany(entry => entry.Paths).Select(name => name.Text));
    }

    /// <summary>
    /// The repository's ignore rules are read as it has them, whatever its file system finds: where core.ignorecase says
    /// it heeds case, a rule spelled in one case leaves a new file under a directory spelled in another untracked and
    /// listed, as git status and git add list it - never hidden, and so never left out of what a tree changes.
    /// </summary>
    [Fact]
    public async Task Status_ReadsTheIgnoreRulesAsTheRepositorySpellsThem_WhereTheFileSystemFindsANameInAnyCase()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        Assert.SkipUnless(PathCase.In(harness.FileSystem, temp.Path).Equals("a", "A"), "Only a file system that finds a name in any case could match a rule to a name in another case.");
        File.WriteAllText(temp.Combine(".gitignore"), "build/\n");
        Directory.CreateDirectory(temp.Combine("src", "Build"));
        File.WriteAllText(temp.Combine("src", "Build", "Old.cs"), "old\n");
        await harness.RunGitAsync(temp.Path, ["config", "core.ignorecase", "false"], cancellationToken);
        await harness.CommitAllAsync(temp.Path, "a directory a rule in another case would cover", cancellationToken);
        File.WriteAllText(temp.Combine("src", "Build", "New.cs"), "new\n");

        Assert.Equal(["src/Build/New.cs"], (await harness.GitClient.ReadStatusAsync(temp.Path, cancellationToken)).SelectMany(entry => entry.Paths).Select(name => name.Text));
        Assert.True(await harness.GitClient.IsDirtyAsync(temp.Path, cancellationToken));
    }

    /// <summary>
    /// Where the file system tells names apart by case, a new file beside a tracked one in another case is a file of its
    /// own, whatever core.ignorecase says: listed untracked, the tree dirty - and, with the tracked one deleted, both the
    /// deletion and the new file listed.
    /// </summary>
    [Fact]
    public async Task Status_ListsANewFileBesideATrackedOneInAnotherCase_WhereTheFileSystemTellsThemApart()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        Assert.SkipWhen(PathCase.In(harness.FileSystem, temp.Path).Equals("a", "A"), "Only a file system that tells names apart by case holds two files whose names differ in case alone.");
        File.WriteAllText(temp.Combine("a.txt"), "one\n");
        await harness.CommitAllAsync(temp.Path, "a file", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "core.ignorecase", "false"], cancellationToken);
        File.WriteAllText(temp.Combine("A.txt"), "two\n");

        Assert.Equal(["A.txt"], (await harness.GitClient.ReadStatusAsync(temp.Path, cancellationToken)).SelectMany(entry => entry.Paths).Select(name => name.Text));
        Assert.Equal(["A.txt"], (await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken)).SelectMany(entry => entry.Paths).Select(name => name.Text));
        Assert.True(await harness.GitClient.IsDirtyAsync(temp.Path, cancellationToken));

        File.Delete(temp.Combine("a.txt"));

        Assert.Equal(
            ["A.txt", "a.txt"],
            (await harness.GitClient.ReadStatusAsync(temp.Path, cancellationToken)).SelectMany(entry => entry.Paths).Select(name => name.Text).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An untracked name and the index's spelling of it are one file only where each directory along them that the two
    /// spell differently does not tell names apart and holds the untracked spelling alone: the file the disk spells
    /// otherwise. A directory that tells names apart, holding the two as two files or reaching nothing by the index's
    /// spelling (a tracked file deleted), is not; nor is one that lists the index's spelling itself, one an index entry
    /// reaches beside a new file in another case, nor one that cannot be listed.
    /// </summary>
    [Fact]
    public void SameFileInAnotherCase_IsAskedOfEachDirectoryTheTwoSpellDifferently()
    {
        var top = Path.Combine(Path.GetTempPath(), "tree");
        var src = Path.Combine(top, "src");

        IFileSystem Disk(string[] held, bool folds)
        {
            var disk = Substitute.For<IFileSystem>();
            disk.EnumerateDirectories(top).Returns([src]);
            disk.EnumerateFiles(top, false).Returns([]);
            disk.KindOf(Path.Combine(top, "SRC")).Returns(PathKind.Directory);
            disk.KindOf(Path.Combine(top, "Src")).Returns(PathKind.Directory);
            disk.EnumerateDirectories(src).Returns([]);
            disk.EnumerateFiles(src, false).Returns([.. held.Select(name => Path.Combine(src, name))]);

            foreach (var name in new[] { "M.txt", "M.TXT", "FOO.CS", "Foo.cs" })
            {
                disk.KindOf(Path.Combine(src, name)).Returns(folds || held.Contains(name) ? PathKind.File : PathKind.None);
            }

            return disk;
        }

        var unlistable = Disk(["m.txt"], folds: true);
        unlistable.EnumerateFiles(src, false).Returns(_ => throw new IOException("denied"));

        // The file the disk spells otherwise, in a directory that does not tell names apart.
        Assert.True(GitClient.SameFileInAnotherCase(Disk(["m.txt"], folds: true), top, "src/m.txt", "src/M.txt"));

        // A directory that tells names apart: the tracked file deleted, or the two files side by side.
        Assert.False(GitClient.SameFileInAnotherCase(Disk(["m.txt"], folds: false), top, "src/m.txt", "src/M.txt"));
        Assert.False(GitClient.SameFileInAnotherCase(Disk(["m.txt", "M.txt"], folds: false), top, "src/m.txt", "src/M.txt"));

        // One index entry, Src/Foo.cs, reaching the tracked file through a directory spelled otherwise, beside a new file in
        // another case in a directory that tells names apart: the tracked file's other spelling is it, the new file is not.
        Assert.True(GitClient.SameFileInAnotherCase(Disk(["Foo.cs", "foo.cs"], folds: false), top, "src/Foo.cs", "Src/Foo.cs"));
        Assert.False(GitClient.SameFileInAnotherCase(Disk(["Foo.cs", "foo.cs"], folds: false), top, "src/foo.cs", "Src/Foo.cs"));

        Assert.False(GitClient.SameFileInAnotherCase(unlistable, top, "src/m.txt", "src/M.txt"));

        // What the directory lists says it tells names apart: the untracked spelling missing, the index's spelling listed
        // itself, or another spelling of the untracked name listed beside it - whatever a look by name would answer.
        Assert.False(GitClient.SameFileInAnotherCase(Disk(["other.txt"], folds: true), top, "src/m.txt", "src/M.txt"));
        Assert.False(GitClient.SameFileInAnotherCase(Disk(["m.txt", "M.txt"], folds: true), top, "src/m.txt", "src/M.txt"));
        Assert.False(GitClient.SameFileInAnotherCase(Disk(["m.txt", "M.TXT"], folds: true), top, "src/m.txt", "src/M.txt"));

        // A directory that tells names apart by case reaching the index's spelling another way - a name composed otherwise
        // in Unicode, which macOS finds either way - and one that folds case reaching nothing by the index's spelling.
        var composedOtherwise = Disk(["m.txt"], folds: false);
        composedOtherwise.KindOf(Path.Combine(src, "M.txt")).Returns(PathKind.File);
        var reachingNothing = Disk(["m.txt"], folds: true);
        reachingNothing.KindOf(Path.Combine(src, "M.txt")).Returns(PathKind.None);

        Assert.False(GitClient.SameFileInAnotherCase(composedOtherwise, top, "src/m.txt", "src/M.txt"));
        Assert.False(GitClient.SameFileInAnotherCase(reachingNothing, top, "src/m.txt", "src/M.txt"));

        // A part the two spell differently holding a character outside ASCII, which may be composed otherwise in Unicode
        // on disk than git gives it, is kept, however the directory answers.
        var accented = Substitute.For<IFileSystem>();
        accented.EnumerateDirectories(top).Returns([src]);
        accented.EnumerateFiles(top, false).Returns([]);
        accented.EnumerateDirectories(src).Returns([]);
        accented.EnumerateFiles(src, false).Returns([Path.Combine(src, "\u00e9.txt")]);
        accented.KindOf(Arg.Any<string>()).Returns(PathKind.File);

        Assert.False(GitClient.SameFileInAnotherCase(accented, top, "src/\u00e9.txt", "src/\u00c9.txt"));
    }

    [Fact]
    public async Task GetRepositoryRootAsync_FindsTheRoot_FromASubdirectory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        var nested = Directory.CreateDirectory(temp.Combine("a", "b")).FullName;

        var root = await harness.GitClient.GetRepositoryRootAsync(nested, cancellationToken);

        Assert.NotNull(root);
        PathAssert.Same(temp.Path, root);
        Assert.True(await harness.GitClient.IsRepositoryAsync(nested, cancellationToken));
    }

    /// <summary>
    /// A home's touches follow renames to the path they moved to: the commit that renamed a file into the home - a rename
    /// git names with both paths - touched the home, and so did each commit after it that changed it, newest first; a
    /// commit that touched only another file is no touch, and the path the home was renamed from is touched by none of
    /// them.
    /// </summary>
    [Fact]
    public async Task CountTouchesAsync_FollowsARenameIntoAPath_ToThePathItMovedTo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("src/Old.cs", "class Rate\n{\n    int Decide() => 1;\n}\n");
        await harness.CommitAllAsync(temp.Path, "the old home", cancellationToken);
        var start = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        await harness.RunGitAsync(temp.Path, ["mv", "src/Old.cs", "src/Home.cs"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "the home moves"], cancellationToken);
        var renamed = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("src/Other.cs", "class Other { }\n");
        await harness.CommitAllAsync(temp.Path, "another file", cancellationToken);
        temp.WriteFile("src/Home.cs", "class Rate\n{\n    int Decide() => 2;\n}\n");
        await harness.CommitAllAsync(temp.Path, "the home changes", cancellationToken);
        var changed = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        var touches = await harness.GitClient.CountTouchesAsync(temp.Path, start, "HEAD", ["src/Home.cs", "src/Old.cs"], StringComparison.Ordinal, cancellationToken);

        Assert.Equal([new GitTouch(changed, "src/Home.cs"), new GitTouch(renamed, "src/Home.cs")], touches);
    }

    /// <summary>
    /// A path asked is matched to the paths git names as the comparison given compares them: on a machine that does not
    /// tell case apart, a home asked in another case than git's is touched by the same commits, each named as git names
    /// the file; compared by its every character, it is touched by none.
    /// </summary>
    [Fact]
    public async Task CountTouchesAsync_MatchesThePathsAsked_AsTheComparisonGivenComparesThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("src/Home.cs", "one\n");
        await harness.CommitAllAsync(temp.Path, "the home", cancellationToken);
        var start = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("src/Home.cs", "two\n");
        await harness.CommitAllAsync(temp.Path, "the home changes", cancellationToken);
        var changed = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        Assert.Equal(
            [new GitTouch(changed, "src/Home.cs")],
            await harness.GitClient.CountTouchesAsync(temp.Path, start, "HEAD", ["SRC/home.cs"], StringComparison.OrdinalIgnoreCase, cancellationToken));
        Assert.Empty(await harness.GitClient.CountTouchesAsync(temp.Path, start, "HEAD", ["SRC/home.cs"], StringComparison.Ordinal, cancellationToken));
    }

    [Fact]
    public async Task GetMainWorktreeAsync_FindsTheMainCheckout_FromInsideALinkedWorktree()
    {
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(repository.Path, cancellationToken);

        var linked = elsewhere.Combine("linked");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", linked], cancellationToken);

        var main = await harness.GitClient.GetMainWorktreeAsync(linked, cancellationToken);
        var linkedRoot = await harness.GitClient.GetRepositoryRootAsync(linked, cancellationToken);

        Assert.NotNull(main);
        Assert.True(main.IsMain);
        Assert.False(main.IsBare);
        PathAssert.Same(repository.Path, main.Path);

        Assert.NotNull(linkedRoot);
        PathAssert.Same(linked, linkedRoot);
    }

    /// <summary>
    /// A submodule's main checkout is its own - never the git directory its superproject keeps it in under
    /// .git/modules, which git names as the main worktree - from the submodule and from a linked worktree
    /// of it alike, as that directory's configuration records it.
    /// </summary>
    [Fact]
    public async Task GetMainWorktreeAsync_FindsASubmodulesOwnCheckout_NotTheGitDirectoryGitNames()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var submodule = await AddSubmoduleAsync(harness, temp, cancellationToken);
        var linked = temp.Combine("linked");

        await harness.RunGitAsync(submodule, ["worktree", "add", "--detach", linked], cancellationToken);

        foreach (var from in new[] { submodule, linked })
        {
            var main = await harness.GitClient.GetMainWorktreeAsync(from, cancellationToken);

            Assert.NotNull(main);
            Assert.True(main.IsMain);
            PathAssert.Same(submodule, main.Path);
        }
    }

    /// <summary>
    /// A checkout whose git directory was made apart from it, with --separate-git-dir, is its own main
    /// checkout, though git names that directory as the main worktree and records no checkout for it. From
    /// a linked worktree of it, nothing says which checkout is the main one, and none is named.
    /// </summary>
    [Fact]
    public async Task GetMainWorktreeAsync_FindsACheckoutWhoseGitDirectoryIsApart_AsItsOwnMain()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var checkout = Directory.CreateDirectory(temp.Combine("checkout")).FullName;
        var linked = temp.Combine("linked");

        await harness.RunGitAsync(checkout, ["init", "--quiet", $"--separate-git-dir={temp.Combine("git")}", "."], cancellationToken);
        await harness.RunGitAsync(
            checkout,
            ["-c", "user.name=Harness Test", "-c", "user.email=harness@test.invalid", "commit", "--quiet", "--allow-empty", "-m", "initial"],
            cancellationToken);

        var main = await harness.GitClient.GetMainWorktreeAsync(checkout, cancellationToken);

        Assert.NotNull(main);
        PathAssert.Same(checkout, main.Path);

        await harness.RunGitAsync(checkout, ["worktree", "add", "--detach", linked], cancellationToken);

        Assert.Null(await harness.GitClient.GetMainWorktreeAsync(linked, cancellationToken));
    }

    /// <summary>
    /// Asked with the top of the work tree git told already, the main worktree is the one asked without it: of a main
    /// checkout, a directory in one, a worktree git keeps of one, a submodule and a worktree of it, a checkout whose git
    /// directory is apart and a worktree of that, a worktree of a bare repository, and a git directory whose own
    /// configuration records itself as its work tree. No question is
    /// asked with a variable git reads a repository from, as <c>GIT_DIR</c>. git is asked one question of a main checkout, and
    /// as many as before of every other.
    /// </summary>
    [Fact]
    public async Task GetMainWorktreeAsync_ToldTheTop_IsTheAnswerWithoutIt_AndAsksOneQuestionOfAMainCheckout()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        CountingProcesses? counted = null;
        var harness = new HarnessFactory(processes: inner => counted = new CountingProcesses(inner));
        string[] committing = ["-c", "user.name=Harness Test", "-c", "user.email=harness@test.invalid", "commit", "--quiet", "--allow-empty", "-m", "initial"];

        var main = temp.Combine("main");
        Directory.CreateDirectory(main);
        await harness.InitializeGitRepositoryAsync(main, token);
        var inside = Directory.CreateDirectory(Path.Combine(main, "docs")).FullName;
        await harness.RunGitAsync(main, ["worktree", "add", "--quiet", "--detach", temp.Combine("linked")], token);

        var submodule = await AddSubmoduleAsync(harness, temp, token);
        await harness.RunGitAsync(submodule, ["worktree", "add", "--quiet", "--detach", temp.Combine("sub-linked")], token);

        var apart = Directory.CreateDirectory(temp.Combine("apart")).FullName;
        await harness.RunGitAsync(apart, ["init", "--quiet", $"--separate-git-dir={temp.Combine("git")}", "."], token);
        await harness.RunGitAsync(apart, committing, token);
        await harness.RunGitAsync(apart, ["worktree", "add", "--quiet", "--detach", temp.Combine("apart-linked")], token);

        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--bare", main, temp.Combine("bare.git")], token);
        await harness.RunGitAsync(temp.Path, [$"--git-dir={temp.Combine("bare.git")}", "worktree", "add", "--quiet", "--detach", temp.Combine("bare-linked")], token);

        var itself = Directory.CreateDirectory(temp.Combine("itself")).FullName;
        await harness.RunGitAsync(itself, ["init", "--quiet", "."], token);
        await harness.RunGitAsync(itself, committing, token);
        await harness.RunGitAsync(itself, ["config", "core.worktree", itself], token);

        // Each with how many questions its main worktree takes where the top is told.
        (string From, int Asked)[] places =
        [
            (main, 1), (inside, 1), (temp.Combine("linked"), 2),
            (submodule, 3), (temp.Combine("sub-linked"), 3),
            (apart, 4), (temp.Combine("apart-linked"), 4),
            (temp.Combine("bare-linked"), 1), (itself, 1),
        ];

        foreach (var (from, asked) in places)
        {
            var top = await harness.GitClient.GetRepositoryRootAsync(from, token);

            Assert.True(top is not null, from);

            var untold = await harness.GitClient.GetMainWorktreeAsync(from, token);
            var before = counted!.Started.Count;
            var told = (await harness.GitClient.GetMainWorktreeAsync(from, top, token))?.Main;

            Assert.True(untold == told, $"{from}: {untold} without its top, {told} with it");
            Assert.True(asked == counted.Started.Count - before, $"{from}: asked {counted.Started.Count - before} questions, not {asked}");
            Assert.All(counted.Started.Skip(before), question => Assert.True(question.Environment.TryGetValue("GIT_DIR", out var set) && set is null, from));
        }
    }

    /// <summary>
    /// Adds a repository as the submodule <c>sub</c> of another, both under <paramref name="temp"/>, and
    /// returns the submodule's checkout.
    /// </summary>
    internal static async Task<string> AddSubmoduleAsync(HarnessFactory harness, TempDirectory temp, CancellationToken cancellationToken)
    {
        var inner = Directory.CreateDirectory(temp.Combine("inner")).FullName;
        var super = Directory.CreateDirectory(temp.Combine("super")).FullName;

        await harness.InitializeGitRepositoryAsync(inner, cancellationToken);
        await harness.InitializeGitRepositoryAsync(super, cancellationToken);

        // git refuses a submodule from a local path unless told to allow the file protocol.
        await harness.RunGitAsync(super, ["-c", "protocol.file.allow=always", "submodule", "add", "--quiet", inner, "sub"], cancellationToken);

        return Path.Combine(super, "sub");
    }

    [Fact]
    public async Task Roots_AreReportedInOneForm_WhenTheRepositoryIsReachedThroughASymbolicLink()
    {
        // The tree root and the main checkout root are compared with each other. Were one
        // spelled through the link and the other resolved, the main checkout would look
        // like a worktree of itself; macOS's temporary directory, under /var, is such a link.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var real = Directory.CreateDirectory(temp.Combine("real")).FullName;
        await harness.InitializeGitRepositoryAsync(real, cancellationToken);

        var link = temp.Combine("link");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, real));

        var root = await harness.GitClient.GetRepositoryRootAsync(link, cancellationToken);
        var main = await harness.GitClient.GetMainWorktreeAsync(link, cancellationToken);

        Assert.NotNull(root);
        Assert.NotNull(main);
        PathAssert.Same(root, main.Path);
    }

    [Fact]
    public async Task Roots_AreReportedExactly_ForAPathOutsideAscii()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var repository = Directory.CreateDirectory(temp.Combine("ação-日本")).FullName;
        await harness.InitializeGitRepositoryAsync(repository, cancellationToken);

        var root = await harness.GitClient.GetRepositoryRootAsync(repository, cancellationToken);
        var main = await harness.GitClient.GetMainWorktreeAsync(repository, cancellationToken);

        Assert.NotNull(root);
        Assert.NotNull(main);
        PathAssert.Same(repository, root);
        PathAssert.Same(repository, main.Path);
    }

    [Fact]
    public async Task GetStatusAsync_ReportsNothing_ForACleanTree()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        Assert.Empty(await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken));
        Assert.False(await harness.GitClient.IsDirtyAsync(temp.Path, cancellationToken));
    }

    [Fact]
    public async Task GetStatusAsync_ReportsARename_AsOneChange()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await harness.RunGitAsync(temp.Path, ["mv", "README.md", "RENAMED.md"], cancellationToken);

        var entry = Assert.Single(await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken));

        Assert.StartsWith("R", entry.Line, StringComparison.Ordinal);
        Assert.EndsWith("RENAMED.md", entry.Line, StringComparison.Ordinal);
        Assert.True(await harness.GitClient.IsDirtyAsync(temp.Path, cancellationToken));
    }

    [Fact]
    public async Task GetStatusAsync_KeepsAnUnusualPathIntact()
    {
        // Without -z git quotes such a path and escapes every byte outside ASCII.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("ação 'quoted' file.txt", "x");

        var entry = Assert.Single(await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken));

        Assert.Equal("?? ação 'quoted' file.txt", entry.Line);
    }

    [Fact]
    public async Task GetStatusAsync_ListsAnUntrackedFile_WhenConfigurationHidesThem()
    {
        // Under status.showUntrackedFiles=no a plain status lists nothing for a new file, and a
        // caller about to discard the tree would read it as clean.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "status.showUntrackedFiles", "no"], cancellationToken);
        temp.WriteFile("notes.txt", "never committed");

        var entry = Assert.Single(await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken));

        Assert.Equal("?? notes.txt", entry.Line);
        Assert.True(await harness.GitClient.IsDirtyAsync(temp.Path, cancellationToken));
    }

    [Fact]
    public async Task GetStatusAsync_ReportsARenameInTheWorkTree_AsOneChange()
    {
        // git marks a rename it finds in the work tree, here of an intent-to-add file, in the
        // second status column rather than the first, and still follows it with the old path.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        File.Move(temp.Combine("README.md"), temp.Combine("RENAMED.md"));
        await harness.RunGitAsync(temp.Path, ["add", "--intent-to-add", "RENAMED.md"], cancellationToken);

        var entry = Assert.Single(await harness.GitClient.GetStatusAsync(temp.Path, cancellationToken));

        Assert.Equal(" R RENAMED.md", entry.Line);
    }

    [Fact]
    public async Task GetStatusAsync_Throws_WhenGitCannotAnswer()
    {
        // An empty answer here would read as a clean tree, and a caller would proceed
        // over work it never saw.
        using var temp = new TempDirectory();

        var exception = await Assert.ThrowsAsync<HarnessException>(() =>
            new HarnessFactory().GitClient.GetStatusAsync(temp.Path, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, exception.ExitCode);
    }

    /// <summary>
    /// What the work tree changes since a commit is asked as git status compares: an edit, a deletion and a staged change
    /// are named; an untracked file is not; and a file committed with carriage returns, left alone in a repository that
    /// converts line endings, is no change.
    /// </summary>
    [Fact]
    public async Task ListChangedSinceAsync_ComparesAsGitStatusDoes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("edited.txt", "one\n");
        temp.WriteFile("deleted.txt", "one\n");
        temp.WriteFile("crlf.txt", "one\r\n");
        await harness.RunGitAsync(temp.Path, ["-c", "core.autocrlf=false", "add", "."], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["-c", "core.autocrlf=false", "commit", "-q", "-m", "files"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "core.autocrlf", "true"], cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("edited.txt", "one\ntwo\n");
        File.Delete(temp.Combine("deleted.txt"));
        temp.WriteFile("untracked.txt", "new\n");

        var changed = await harness.GitClient.ListChangedSinceAsync(temp.Path, head, cancellationToken);

        Assert.Equal(["deleted.txt", "edited.txt"], changed.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What two commits hold differently is every path whose entry differs - an edit, an addition, a deletion, and a rename
    /// as its two names though configuration pairs renames - and nothing of the work tree; a commit the repository does not
    /// hold fails it.
    /// </summary>
    [Fact]
    public async Task ListNamesChangedBetweenAsync_NamesEveryPathTheTwoCommitsHoldDifferently()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("edited.txt", "one\n");
        temp.WriteFile("deleted.txt", "one\n");
        temp.WriteFile("kept.txt", "one\n");
        temp.WriteFile("moved.txt", "a file long enough to be found again once it is renamed\n");
        await harness.CommitAllAsync(temp.Path, "files", cancellationToken);
        var from = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["config", "diff.renames", "true"], cancellationToken);
        temp.WriteFile("edited.txt", "one\ntwo\n");
        File.Delete(temp.Combine("deleted.txt"));
        temp.WriteFile("added.txt", "new\n");
        await harness.RunGitAsync(temp.Path, ["mv", "moved.txt", "renamed.txt"], cancellationToken);
        await harness.CommitAllAsync(temp.Path, "changes", cancellationToken);
        var to = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("kept.txt", "uncommitted\n");

        var changed = await harness.GitClient.ListNamesChangedBetweenAsync(temp.Path, from, to, cancellationToken);

        Assert.Equal(["added.txt", "deleted.txt", "edited.txt", "moved.txt", "renamed.txt"], changed.Select(name => name.Text).Order(StringComparer.Ordinal));
        await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ListNamesChangedBetweenAsync(temp.Path, new string('0', from.Length), to, cancellationToken));
    }

    /// <summary>
    /// Checking paths out at a commit writes each as the commit holds it and removes each it does not hold, reads every path
    /// literally - a name that reads as a wildcard matches only itself - and leaves every other path, and HEAD, alone.
    /// </summary>
    [Fact]
    public async Task CheckOutAtAsync_WritesExactlyThePathsNamed_AsTheCommitHoldsThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("a[x]b.txt", "one\n");
        temp.WriteFile("axb.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "files", cancellationToken);
        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("a[x]b.txt", "two\n");
        temp.WriteFile("axb.txt", "two\n");
        temp.WriteFile("new.txt", "new\n");
        await harness.CommitAllAsync(temp.Path, "second", cancellationToken);
        var second = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        await harness.GitClient.CheckOutAtAsync(temp.Path, first, ["a[x]b.txt", "new.txt"], cancellationToken);

        Assert.Equal("one\n", File.ReadAllText(temp.Combine("a[x]b.txt")));
        Assert.Equal("two\n", File.ReadAllText(temp.Combine("axb.txt")));
        Assert.False(File.Exists(temp.Combine("new.txt")));
        Assert.Equal(second, await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken));
    }

    /// <summary>
    /// Which files a work tree holds as a commit holds them is asked of git as its status would compare them were the
    /// commit's entries the index's: a file never added that holds the commit's bytes is one, and so is one checked out
    /// with other line endings where the repository converts them; a file a byte off, a path the work tree does not hold,
    /// and a path the commit holds no file at are not. The work tree's own index is neither read nor written, and nothing
    /// is left behind.
    /// </summary>
    [Fact]
    public async Task ListHeldAsAtAsync_ComparesAsStatusWould_WhateverTheIndexHolds_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(".gitattributes", "*.txt text eol=lf\n");
        temp.WriteFile("keep.txt", "kept\n");
        await harness.CommitAllAsync(temp.Path, "first", cancellationToken);
        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("same.txt", "one\ntwo\n");
        temp.WriteFile("endings.txt", "one\ntwo\n");
        temp.WriteFile("near.txt", "one\ntwo\n");
        temp.WriteFile("gone.txt", "one\n");
        temp.WriteFile(Path.Combine("docs", "x.txt"), "x\n");
        await harness.CommitAllAsync(temp.Path, "second", cancellationToken);
        var second = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        // Back on the first commit, with the second's files left in the work tree, untracked.
        await harness.GitClient.ResetToAsync(temp.Path, first, cancellationToken);
        temp.WriteFile("endings.txt", "one\r\ntwo\r\n");
        temp.WriteFile("near.txt", "one\ntwo\n.");
        File.Delete(temp.Combine("gone.txt"));
        var index = await harness.GitClient.GetIndexFileAsync(temp.Path, cancellationToken);
        var before = File.ReadAllBytes(index);
        var listed = Directory.GetFiles(Path.GetDirectoryName(index)!);
        using var scratches = new TempDirectory();
        var removed = new RecordsScratch(new ScratchUnder(harness.FileSystem, scratches.Path), scratches.Path);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: removed, localVariables: harness.LocalVariables);

        var held = await git.ListHeldAsAtAsync(temp.Path, second, ["same.txt", "endings.txt", "near.txt", "gone.txt", "docs", "never.txt", "docs/x.txt"], cancellationToken);

        Assert.Equal(["docs/x.txt", "endings.txt", "same.txt"], held.Order(StringComparer.Ordinal));
        Assert.Equal(before, File.ReadAllBytes(index));
        Assert.Equal(listed, Directory.GetFiles(Path.GetDirectoryName(index)!));

        // The comparison's own index, and its lock, removed through the file system, and gone (GitClient.Discard of a
        // removal through it).
        Assert.Superset(new HashSet<(string, string)> { ("DeleteFile", "dssharness-index-*"), ("DeleteFile", "dssharness-index-*.lock") }, removed.Done);
        Assert.Empty(Directory.EnumerateFileSystemEntries(scratches.Path));
        Assert.Empty(await harness.GitClient.ListHeldAsAtAsync(temp.Path, second, [], cancellationToken));
    }

    /// <summary>
    /// A path holding letters outside ASCII, or a space, is compared like any other: it is written into the question's
    /// index and read back from git's answer byte for byte, so a file held as the commit holds it is listed, and one a
    /// byte off is not, whatever its name.
    /// </summary>
    [Fact]
    public async Task ListHeldAsAtAsync_ComparesAPathHoldingLettersOutsideAscii_AsAnyOther()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        const string Same = "relat\u00f3rios/medi\u00e7\u00e3o final.txt";
        const string Changed = "relat\u00f3rios/\u65e5\u672c\u8a9e.txt";

        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("keep.txt", "kept\n");
        await harness.CommitAllAsync(temp.Path, "first", cancellationToken);
        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile(Same, "one\n");
        temp.WriteFile(Changed, "one\n");
        await harness.CommitAllAsync(temp.Path, "second", cancellationToken);
        var second = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        await harness.GitClient.ResetToAsync(temp.Path, first, cancellationToken);
        temp.WriteFile(Changed, "one\n.");

        var held = await harness.GitClient.ListHeldAsAtAsync(temp.Path, second, [Same, Changed], cancellationToken);

        Assert.Equal([Same], held);
    }

    /// <summary>
    /// The index a comparison writes for itself is removed where it can be, and where it cannot nothing is raised for
    /// it - raised as the comparison ended, it took the place of whatever the comparison had failed with, and failed one
    /// that had been made - and why it could not be is answered, in the words of the refusal, for a caller that says it;
    /// one removed, or not there, answers nothing (GitClient.Discard, the git client's one removal that never raises).
    /// </summary>
    [Fact]
    public void AQuestionsOwnTemporaryFile_ThatCannotBeRemoved_RaisesNothing_AndAnswersWhy()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var file = temp.Combine("held", "dssharness-index-test");
        temp.WriteFile(Path.Combine("held", "dssharness-index-test"), "index");

        if (OperatingSystem.IsWindows())
        {
            // Open with no sharing: Windows deletes no file another handle holds so.
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var refusal = Assert.ThrowsAny<Exception>(() => files.DeleteFile(file));

                Assert.True(KnownCauses.FileFailure(refusal));
                Assert.Equal(refusal.Message.TrimEnd('.'), GitClient.Discard(() => files.DeleteFile(file)));
                Assert.True(File.Exists(file));
            }
        }
        else
        {
            Assert.SkipWhen(Environment.UserName == "root", "No directory refuses root.");

            // A directory that may not be written loses no entry.
            File.SetUnixFileMode(temp.Combine("held"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

            try
            {
                var refusal = Assert.ThrowsAny<Exception>(() => files.DeleteFile(file));

                Assert.True(KnownCauses.FileFailure(refusal));
                Assert.Equal(refusal.Message.TrimEnd('.'), GitClient.Discard(() => files.DeleteFile(file)));
                Assert.True(File.Exists(file));
            }
            finally
            {
                File.SetUnixFileMode(temp.Combine("held"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Assert.Null(GitClient.Discard(() => files.DeleteFile(file)));
        Assert.Null(GitClient.Discard(() => files.DeleteFile(file)));

        Assert.False(File.Exists(file));
    }

    /// <summary>Resetting to a commit moves HEAD and the index there, and leaves every file in the work tree as it was.</summary>
    [Fact]
    public async Task ResetToAsync_MovesHeadAndTheIndex_AndNoFile()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "first", cancellationToken);
        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("a.txt", "two\n");
        await harness.CommitAllAsync(temp.Path, "second", cancellationToken);

        await harness.GitClient.ResetToAsync(temp.Path, first, cancellationToken);

        Assert.Equal(first, await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken));
        Assert.Equal("two\n", File.ReadAllText(temp.Combine("a.txt")));
        Assert.Equal(["a.txt"], await harness.GitClient.ListChangedSinceAsync(temp.Path, first, cancellationToken));
        Assert.Empty((await harness.RunGitAsync(temp.Path, ["diff", "--cached", "--name-only"], cancellationToken)).StandardOutput.Trim());
    }

    /// <summary>
    /// What a commit holds at a path is told apart - a file with its blob, a directory, a submodule's entry whether this
    /// repository holds the commit it names or not, and nothing - and so it is for a name holding a line break, which git
    /// cannot be asked about line by line: a directory or a submodule answered as nothing is how a directory a commit held
    /// was taken for one an agent made. A submodule's entry naming a commit this repository does not hold is one git 2.43
    /// answers as missing, and later versions as a submodule: told apart on each.
    /// </summary>
    [Fact]
    public async Task HeldAtAsync_TellsAFileADirectoryASubmoduleAndNothingApart()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("docs", "x.md"), "x\n");
        await harness.CommitAllAsync(temp.Path, "files", cancellationToken);
        var held = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        var blob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:docs/x.md"], cancellationToken)).StandardOutput.Trim();
        var elsewhere = new string('1', held.Length);

        foreach (var entry in new[] { $"160000,{held},lib/held", $"160000,{elsewhere},lib/elsewhere", $"160000,{elsewhere},lib/unasked", $"100644,{blob},odd\nfile.md", $"100644,{blob},odd\ndir/inner.md", $"160000,{held},odd\nsub" })
        {
            // Git for Windows protects the names NTFS cannot hold by refusing them, a line break among them.
            await harness.RunGitAsync(temp.Path, ["-c", "core.protectNTFS=false", "update-index", "--add", "--cacheinfo", entry], cancellationToken);
        }

        await harness.RunGitAsync(temp.Path, ["commit", "-q", "-m", "entries"], cancellationToken);

        string[] asked = ["docs/x.md", "docs", "lib/held", "lib/elsewhere", "none.txt", "odd\nfile.md", "odd\ndir", "odd\nsub", "odd\nnone"];
        var answered = await harness.GitClient.HeldAtAsync(temp.Path, "HEAD", asked, cancellationToken);

        // Each path asked about is answered, and nothing else: the submodule the commit holds at a path nobody asked about
        // among them.
        Assert.Equal(asked.Order(StringComparer.Ordinal), answered.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(GitHeld.File(blob), answered["docs/x.md"]);
        Assert.Equal(GitHeld.Directory, answered["docs"]);
        Assert.Equal(GitHeld.Submodule(held), answered["lib/held"]);
        Assert.Equal(GitHeld.Submodule(elsewhere), answered["lib/elsewhere"]);
        Assert.Equal(GitHeld.Nothing, answered["none.txt"]);
        Assert.Equal(GitHeld.File(blob), answered["odd\nfile.md"]);
        Assert.Equal(GitHeld.Directory, answered["odd\ndir"]);
        Assert.Equal(GitHeld.Submodule(held), answered["odd\nsub"]);
        Assert.Equal(GitHeld.Nothing, answered["odd\nnone"]);
    }

    /// <summary>A file the commit lists that git cannot read is never answered as no file there: that would take it for one the agent added.</summary>
    [Fact]
    public async Task HeldAtAsync_RefusesAFileTheCommitListsButGitCannotRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("lost.txt", "a file whose object goes missing\n");
        await harness.RunGitAsync(temp.Path, ["add", "lost.txt"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["commit", "-q", "-m", "a file"], cancellationToken);
        var blob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:lost.txt"], cancellationToken)).StandardOutput.Trim();
        var loose = temp.Combine(".git", "objects", blob[..2], blob[2..]);
        File.SetAttributes(loose, FileAttributes.Normal);
        File.Delete(loose);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.HeldAtAsync(temp.Path, "HEAD", ["lost.txt"], cancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Contains("git lists 'lost.txt' at HEAD but could not read it", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A commit git cannot read is refused, never answered as holding nothing: git answers a path of a commit it cannot
    /// read exactly as it answers one the commit does not hold, and every file would be taken for one never there.
    /// </summary>
    [Fact]
    public async Task HeldAtAsync_RefusesACommitGitCannotRead_RatherThanAnsweringNothingThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        const string Unknown = "0123456789abcdef0123456789abcdef01234567";

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.HeldAtAsync(temp.Path, Unknown, ["README.md"], cancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.StartsWith($"git cannot read commit {Unknown}, so which files it holds cannot be told: ", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListWorktreesAsync_ListsTheMainWorktreeFirst_AndNamesEachBranch()
    {
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(repository.Path, cancellationToken);

        var detached = elsewhere.Combine("detached");
        var onBranch = elsewhere.Combine("on-branch");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", detached], cancellationToken);
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "-b", "feature", onBranch], cancellationToken);

        var worktrees = (await harness.GitClient.ListWorktreesAsync(repository.Path, cancellationToken)).Placed;

        Assert.Equal(3, worktrees.Count);
        Assert.Equal([true, false, false], worktrees.Select(worktree => worktree.IsMain));
        Assert.All(worktrees, worktree => Assert.False(worktree.IsBare));
        Assert.All(worktrees, worktree => Assert.Matches("^[0-9a-f]{40,64}$", worktree.Commit ?? string.Empty));
        PathAssert.Same(repository.Path, worktrees[0].Path);

        var detachedEntry = Assert.Single(worktrees, worktree => PathAssert.AreSame(detached, worktree.Path));
        var branchEntry = Assert.Single(worktrees, worktree => PathAssert.AreSame(onBranch, worktree.Path));
        Assert.Null(detachedEntry.Branch);
        Assert.Equal("feature", branchEntry.Branch);
    }

    [Fact]
    public async Task ListWorktreesAsync_Throws_OutsideARepository()
    {
        // An empty list would read as "no worktrees", a different answer from "unknown".
        using var temp = new TempDirectory();

        await Assert.ThrowsAsync<HarnessException>(() =>
            new HarnessFactory().GitClient.ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task IsIgnoredAsync_AnswersBothWays()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(".gitignore", "*.log\n");

        Assert.True(await harness.GitClient.IsIgnoredAsync(temp.Path, "build.log", cancellationToken));
        Assert.False(await harness.GitClient.IsIgnoredAsync(temp.Path, "main.c", cancellationToken));
    }

    /// <summary>
    /// Where two histories part: an ancestor itself, the commit two branches last share, and nothing for two commits that
    /// share no history; a name that names no commit is no answer at all.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_NamesWhereTwoHistoriesPart_AndNullWhereTheyShareNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var git = harness.GitClient;
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        var forked = (await git.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["branch", "other"], cancellationToken);
        temp.WriteFile("ahead.txt", "ahead");
        await harness.CommitAllAsync(temp.Path, "ahead", cancellationToken);
        var ahead = (await git.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["checkout", "-q", "other"], cancellationToken);
        temp.WriteFile("aside.txt", "aside");
        await harness.CommitAllAsync(temp.Path, "aside", cancellationToken);

        var unrelated = (await harness.RunGitAsync(temp.Path, ["commit-tree", "HEAD^{tree}", "-m", "unrelated"], cancellationToken))
            .StandardOutput.Trim();

        Assert.Equal(forked, await git.MergeBaseAsync(temp.Path, forked, ["HEAD"], cancellationToken));
        Assert.Equal(forked, await git.MergeBaseAsync(temp.Path, ahead, ["HEAD"], cancellationToken));
        Assert.Null(await git.MergeBaseAsync(temp.Path, unrelated, ["HEAD"], cancellationToken));
        await Assert.ThrowsAsync<HarnessException>(() => git.MergeBaseAsync(temp.Path, "no-such-branch", ["HEAD"], cancellationToken));

        // A name that starts with a dash is a name to look up, never an option to obey.
        await Assert.ThrowsAsync<HarnessException>(() => git.MergeBaseAsync(temp.Path, "--octopus", ["HEAD"], cancellationToken));
    }

    /// <summary>
    /// A short id is read as the commit it names, as ResolveCommitAsync reads one, though a blob's id opens the same
    /// way: asked as written, git refused it as ambiguous.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_ReadsAShortIdAsTheCommitItNames_ThoughABlobSharesIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var git = harness.GitClient;
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        var head = (await git.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        var prefix = head[..4];
        var format = (await harness.RunGitAsync(temp.Path, ["rev-parse", "--show-object-format"], cancellationToken)).StandardOutput.Trim();
        Func<byte[], byte[]> hash = format == "sha256" ? SHA256.HashData : SHA1.HashData;

        // Hashed as git names a blob, until one opens as the commit does.
        var content = Enumerable.Range(0, int.MaxValue)
            .Select(index => $"collision {index}\n")
            .First(text => Convert.ToHexStringLower(hash(Encoding.UTF8.GetBytes($"blob {text.Length}\0{text}")))
                .StartsWith(prefix, StringComparison.Ordinal));
        temp.WriteFile("collision.txt", content);
        await harness.RunGitAsync(temp.Path, ["hash-object", "-w", "--no-filters", "collision.txt"], cancellationToken);
        Assert.False((await git.RunAsync(temp.Path, ["merge-base", prefix, "HEAD"], cancellationToken: cancellationToken)).Succeeded);

        Assert.Equal(head, await git.MergeBaseAsync(temp.Path, prefix, ["HEAD"], cancellationToken));
    }

    /// <summary>
    /// In a shallow clone the history can stop before two branches part, which is never read as two histories that
    /// share nothing: the answer asks for the rest of the history.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_InAShallowClone_AsksForTheRestOfTheHistory()
    {
        using var origin = new TempDirectory();
        using var clone = new TempDirectory();
        var harness = new HarnessFactory();
        var git = harness.GitClient;
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(origin.Path, cancellationToken);
        await harness.RunGitAsync(origin.Path, ["checkout", "-q", "-b", "ahead"], cancellationToken);
        origin.WriteFile("ahead.txt", "ahead");
        await harness.CommitAllAsync(origin.Path, "ahead", cancellationToken);
        await harness.RunGitAsync(origin.Path, ["checkout", "-q", "-b", "aside", "HEAD~1"], cancellationToken);
        origin.WriteFile("aside.txt", "aside");
        await harness.CommitAllAsync(origin.Path, "aside", cancellationToken);

        // --depth needs a URL: a clone from a plain path copies the whole history and ignores it.
        await harness.RunGitAsync(
            clone.Path,
            ["clone", "-q", "--depth", "1", "--no-single-branch", new Uri(origin.Path).AbsoluteUri, "."],
            cancellationToken);
        Assert.Equal("true", (await harness.RunGitAsync(clone.Path, ["rev-parse", "--is-shallow-repository"], cancellationToken)).StandardOutput.Trim());
        Assert.Equal("aside", (await harness.RunGitAsync(clone.Path, ["branch", "--show-current"], cancellationToken)).StandardOutput.Trim());
        Assert.False((await git.RunAsync(clone.Path, ["merge-base", "origin/ahead", "HEAD"], cancellationToken: cancellationToken)).Succeeded);
        Assert.True(await git.IsShallowAsync(clone.Path, cancellationToken));
        Assert.False(await git.IsShallowAsync(origin.Path, cancellationToken));

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => git.MergeBaseAsync(clone.Path, "origin/ahead", ["HEAD"], cancellationToken));

        // git answered: what lacks is history to fetch, the same however often it is asked.
        Assert.Equal((HarnessExit.CommandFailed, false), (refusal.ExitCode, refusal.GitFailed));
        Assert.Contains("shallow", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("git fetch --unshallow", refusal.Message, StringComparison.Ordinal);

        // Where the shallow history still holds the point the two part, it is named as anywhere else.
        var tip = await git.ResolveCommitAsync(clone.Path, "HEAD", cancellationToken);
        Assert.Equal(tip, await git.MergeBaseAsync(clone.Path, "HEAD", ["HEAD"], cancellationToken));
    }

    /// <summary>
    /// A pull request's merge commit checked out alone, as CI checks one out, with the branch it merges into fetched
    /// alone too: the history stops at both, yet the merge commit's own object names that branch's tip as a parent,
    /// so that tip is where the two part - whichever is asked first.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_InAShallowClone_NamesAParentTheOthersOwnCommitNames()
    {
        using var origin = new TempDirectory();
        using var clone = new TempDirectory();
        var harness = new HarnessFactory();
        var git = harness.GitClient;
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(origin.Path, cancellationToken);
        await harness.RunGitAsync(origin.Path, ["branch", "-M", "main"], cancellationToken);
        await harness.RunGitAsync(origin.Path, ["checkout", "-q", "-b", "change"], cancellationToken);
        origin.WriteFile("change.txt", "change");
        await harness.CommitAllAsync(origin.Path, "the change", cancellationToken);
        await harness.RunGitAsync(origin.Path, ["checkout", "-q", "main"], cancellationToken);
        origin.WriteFile("later.txt", "later");
        await harness.CommitAllAsync(origin.Path, "main moves on", cancellationToken);
        var into = (await git.ResolveCommitAsync(origin.Path, "main", cancellationToken))!;
        await harness.RunGitAsync(origin.Path, ["checkout", "-q", "-b", "merged"], cancellationToken);
        await harness.RunGitAsync(origin.Path, ["merge", "-q", "--no-ff", "-m", "merge the change", "change"], cancellationToken);

        var url = new Uri(origin.Path).AbsoluteUri;
        await harness.RunGitAsync(clone.Path, ["clone", "-q", "--depth", "1", "--branch", "merged", url, "."], cancellationToken);
        await harness.RunGitAsync(clone.Path, ["fetch", "-q", "--depth", "1", "origin", "main:refs/remotes/origin/main"], cancellationToken);
        Assert.False((await git.RunAsync(clone.Path, ["merge-base", "origin/main", "HEAD"], cancellationToken: cancellationToken)).Succeeded);

        Assert.Equal(into, await git.MergeBaseAsync(clone.Path, "origin/main", ["HEAD"], cancellationToken));
        Assert.Equal(into, await git.MergeBaseAsync(clone.Path, "HEAD", ["origin/main"], cancellationToken));
    }

    /// <summary>
    /// Measured against several commits, the merge base is where the first parts from the commit merging them all would:
    /// with a branch merged in, that branch's tip. During an unfinished merge MERGE_HEAD names what it brings in, and
    /// nothing is named before it starts or once it is given up.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_AgainstSeveralCommits_IsWhereTheirMergeWouldPart_AsAnUnfinishedMergeNamesThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var git = harness.GitClient;
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        var forked = (await git.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["branch", "upstream"], cancellationToken);
        temp.WriteFile("work.txt", "work");
        await harness.CommitAllAsync(temp.Path, "work", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["checkout", "-q", "upstream"], cancellationToken);
        temp.WriteFile("upstream.txt", "upstream");
        await harness.CommitAllAsync(temp.Path, "upstream moves on", cancellationToken);
        var upstream = (await git.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["checkout", "-q", "-"], cancellationToken);

        Assert.Empty(await git.ListMergeHeadsAsync(temp.Path, cancellationToken));
        Assert.Equal(forked, await git.MergeBaseAsync(temp.Path, "upstream", ["HEAD"], cancellationToken));

        await harness.RunGitAsync(temp.Path, ["merge", "-q", "--no-commit", "--no-ff", "upstream"], cancellationToken);

        Assert.Equal([upstream], await git.ListMergeHeadsAsync(temp.Path, cancellationToken));
        Assert.Equal(upstream, await git.MergeBaseAsync(temp.Path, "upstream", ["HEAD", upstream], cancellationToken));

        await harness.RunGitAsync(temp.Path, ["merge", "--abort"], cancellationToken);

        Assert.Empty(await git.ListMergeHeadsAsync(temp.Path, cancellationToken));
    }

    [Fact]
    public async Task ResolveCommitAsync_ResolvesACommit_AndAnswersNullForANameThatIsNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        Assert.Matches("^[0-9a-f]{40,64}$", await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken) ?? string.Empty);
        Assert.Null(await harness.GitClient.ResolveCommitAsync(temp.Path, "no-such-branch", cancellationToken));

        // A name that starts with a dash is a name to look up, never an option to obey.
        Assert.Null(await harness.GitClient.ResolveCommitAsync(temp.Path, "--output=elsewhere", cancellationToken));
    }

    [Fact]
    public async Task ReadFileAtCommitAsync_ReadsTheCommittedContent_AndNullForAFileThatWasNotThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("docs", "notes.md"), "committed ✅\r\nline two\n");
        await harness.CommitAllAsync(temp.Path, "notes", cancellationToken);
        temp.WriteFile(Path.Combine("docs", "notes.md"), "changed since");

        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken);

        Assert.Equal("committed ✅\r\nline two\n", await harness.GitClient.ReadFileAtCommitAsync(temp.Path, head!, "docs/notes.md", cancellationToken));
        Assert.Null(await harness.GitClient.ReadFileAtCommitAsync(temp.Path, head!, "docs/absent.md", cancellationToken));
    }

    /// <summary>
    /// An index made to hold exactly a set of files holds them - each staged as it stands on disk, a name
    /// no command line would carry among them - and no other: an entry the set does not name is removed,
    /// and a named file that is not there is not held.
    /// </summary>
    [Fact]
    public async Task IndexExactlyAsync_LeavesTheIndexHoldingExactlyTheFilesNamed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);

        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");
        temp.WriteFile(Path.Combine("src", "-b.c"), "b\n");
        temp.WriteFile("stale.txt", "old\n");

        async Task<IReadOnlyList<string>> IndexedAsync()
            => [.. (await harness.GitClient.ListIndexAsync(temp.Path, cancellationToken)).Select(entry => entry.Path).Order(StringComparer.Ordinal)];

        await harness.GitClient.IndexExactlyAsync(temp.Path, ["src/a.c", "src/-b.c", "stale.txt"], cancellationToken);
        Assert.Equal(["src/-b.c", "src/a.c", "stale.txt"], await IndexedAsync());

        // A second set replaces the first: what it drops leaves, and a file named but gone is not held - looked for through
        // the file system, never around it.
        var looked = new RecordsScratch(harness.FileSystem, temp.Path);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: looked, localVariables: harness.LocalVariables);
        await git.IndexExactlyAsync(temp.Path, ["src/a.c", "src/-b.c", "missing.c"], cancellationToken);
        Assert.Equal(["src/-b.c", "src/a.c"], await IndexedAsync());
        Assert.Superset(new HashSet<(string, string)> { ("FileExists", "src/a.c"), ("FileExists", "missing.c") }, looked.Done);

        // Staged as it stands: a file changed on disk is staged again, so the index is not stale about it.
        temp.WriteFile(Path.Combine("src", "a.c"), "changed\n");
        await harness.GitClient.IndexExactlyAsync(temp.Path, ["src/a.c", "src/-b.c"], cancellationToken);

        var status = await harness.GitClient.RunAsync(temp.Path, ["status", "--porcelain", "--untracked-files=no"], cancellationToken: cancellationToken);
        Assert.DoesNotContain(" M src/a.c", status.StandardOutput, StringComparison.Ordinal);

        // And an empty set empties it.
        await harness.GitClient.IndexExactlyAsync(temp.Path, [], cancellationToken);
        Assert.Empty(await IndexedAsync());
    }

    /// <summary>
    /// A directory inside another repository's work tree is part of that repository, so nothing is
    /// staged there: its files would go into that repository's index, and what it tracks below the
    /// directory would come out.
    /// </summary>
    [Fact]
    public async Task IndexExactlyAsync_RefusesADirectoryInsideAnotherRepositorysWorkTree()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);
        temp.WriteFile(Path.Combine("copy", "src", "a.c"), "a\n");

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => harness.GitClient.IndexExactlyAsync(temp.Combine("copy"), ["src/a.c"], cancellationToken));

        Assert.Contains("not the top of a git repository of its own", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await harness.GitClient.ListIndexAsync(temp.Path, cancellationToken));
    }

    /// <summary>
    /// Each file's bytes are read as they stand, through none of the filters and conversions the
    /// repository's attributes name: a required filter the machine cannot run, and a line ending
    /// conversion the configuration refuses, each failed staging - and with it every sync to that host.
    /// </summary>
    [Fact]
    public async Task IndexExactlyAsync_ReadsBytesAsTheyStand_WhateverTheRepositoryWouldFilterThemThrough()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);

        foreach (var (key, value) in new[]
        {
            ("filter.unreachable.clean", "false"),
            ("filter.unreachable.required", "true"),
            ("core.autocrlf", "false"),
            ("core.safecrlf", "true"),
            ("core.eol", "lf"),
        })
        {
            var set = await harness.GitClient.RunAsync(temp.Path, ["config", key, value], cancellationToken: cancellationToken);
            Assert.True(set.Succeeded, set.FailureMessage);
        }

        temp.WriteFile(".gitattributes", "*.bin filter=unreachable\n*.txt text=auto\n");
        temp.WriteFile("asset.bin", "large object\n");
        temp.WriteFile("windows.txt", "one\r\ntwo\r\n");

        await harness.GitClient.IndexExactlyAsync(temp.Path, [".gitattributes", "asset.bin", "windows.txt"], cancellationToken);

        Assert.Equal(
            [".gitattributes", "asset.bin", "windows.txt"],
            (await harness.GitClient.ListIndexAsync(temp.Path, cancellationToken)).Select(entry => entry.Path).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a sync of this tool's own left when it was stopped part way stops nothing: its staging, the lock git took on
    /// that, and - stopped between renaming its staging to the index's lock and the lock over the index - that lock, proved
    /// its own by the record it wrote first, are let go by the next sync, which puts its index in place; a sync dropped
    /// while it staged left them behind, and every sync after it that changed a file failed until somebody removed them by
    /// hand.
    /// </summary>
    [Fact]
    public async Task IndexExactlyAsync_IsNotStoppedByWhatAStoppedSyncOfItsOwnLeftBehind()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var index = await StoppedBetweenItsRenamesAsync(harness, temp, cancellationToken);

        Assert.True(File.Exists(index + ".lock"));
        await File.WriteAllTextAsync(index + ".harness-sync", "not an index", cancellationToken);
        await File.WriteAllTextAsync(index + ".harness-sync.lock", string.Empty, cancellationToken);

        await harness.GitClient.IndexExactlyAsync(temp.Path, ["a.c"], cancellationToken);

        Assert.Equal(["a.c"], (await harness.GitClient.ListIndexAsync(temp.Path, cancellationToken)).Select(entry => entry.Path));
        Assert.Equal(
            [Path.GetFileName(index)],
            Directory.EnumerateFiles(Path.GetDirectoryName(index)!, Path.GetFileName(index) + "*").Select(Path.GetFileName));
    }

    /// <summary>
    /// A lock on the index that is not provably one a sync of this tool's own left - another git's, which may still be
    /// writing the index - is never written past, by git's own protocol: the staging is refused, naming the lock and how to
    /// remove it, the index and the lock as they were and nothing of the staging's left. A lock is this tool's own only
    /// where it is the very file its record names holding the very bytes: one rewritten in place, or another file holding
    /// those bytes - git makes its lock a new file - is another git's.
    /// </summary>
    /// <param name="inPlace">Whether the lock the stopped sync left is rewritten in place, or another file put in its place holding its bytes.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IndexExactlyAsync_ALockNotProvablyItsOwn_IsRefusedNamingIt_TheIndexAndTheLockAsTheyWere(bool inPlace)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var index = await StoppedBetweenItsRenamesAsync(harness, temp, cancellationToken);
        var locked = index + ".lock";
        var left = await File.ReadAllBytesAsync(locked, cancellationToken);
        var held = inPlace ? "held"u8.ToArray() : left;

        if (inPlace)
        {
            await File.WriteAllBytesAsync(locked, held, cancellationToken);
        }
        else
        {
            await File.WriteAllBytesAsync(locked + ".new", held, cancellationToken);
            File.Move(locked + ".new", locked, overwrite: true);
        }

        var before = await File.ReadAllBytesAsync(index, cancellationToken);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.IndexExactlyAsync(temp.Path, ["a.c"], cancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            $"The index built for '{temp.Path}' could not replace '{index}': '{locked}' is there - a git that may still run there holds the "
            + $"index's lock - and git's own protocol writes nothing past it. Once no git runs in '{temp.Path}', remove '{locked}' and run again.",
            refused.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(index, cancellationToken));
        Assert.Equal(held, await File.ReadAllBytesAsync(locked, cancellationToken));
        Assert.Equal(
            [Path.GetFileName(index), Path.GetFileName(locked)],
            Directory.EnumerateFiles(Path.GetDirectoryName(index)!, Path.GetFileName(index) + "*").Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A repository at <paramref name="temp"/> holding <c>a.c</c>, its index staged once to hold nothing, whose next staging
    /// of <c>a.c</c> stopped where it stood between renaming its staging to the index's lock and the lock over the index -
    /// as a dropped connection stops a sync - leaving that lock and the record of it; the index's path.
    /// </summary>
    private static async Task<string> StoppedBetweenItsRenamesAsync(HarnessFactory harness, TempDirectory temp, CancellationToken cancellationToken)
    {
        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);
        temp.WriteFile("a.c", "a\n");
        await harness.GitClient.IndexExactlyAsync(temp.Path, [], cancellationToken);

        var index = await harness.GitClient.GetIndexFileAsync(temp.Path, cancellationToken);
        await Assert.ThrowsAsync<StoppedException>(() => FailingAtTheLock(harness, index, () => new StoppedException()).IndexExactlyAsync(temp.Path, ["a.c"], cancellationToken));

        return index;
    }

    /// <summary>
    /// A rename of the index's lock over the index the system refuses fails the staging, saying why, and lets go the lock it
    /// took and the record of it: no git meets a lock nothing holds, and the index is as it was.
    /// </summary>
    [Fact]
    public async Task IndexExactlyAsync_ARenameOverTheIndexRefused_LetsGoTheLockItTook()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);
        temp.WriteFile("a.c", "a\n");
        await harness.GitClient.IndexExactlyAsync(temp.Path, [], cancellationToken);
        var index = await harness.GitClient.GetIndexFileAsync(temp.Path, cancellationToken);
        var before = await File.ReadAllBytesAsync(index, cancellationToken);

        var failed = await Assert.ThrowsAsync<HarnessException>(
            () => FailingAtTheLock(harness, index, () => new IOException("the system refused the rename")).IndexExactlyAsync(temp.Path, ["a.c"], cancellationToken));

        Assert.Equal($"The index built for '{temp.Path}' could not replace '{index}': the system refused the rename.", failed.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(index, cancellationToken));
        Assert.Equal(
            [Path.GetFileName(index)],
            Directory.EnumerateFiles(Path.GetDirectoryName(index)!, Path.GetFileName(index) + "*").Select(Path.GetFileName));
    }

    /// <summary>A git client whose rename of the lock on <paramref name="index"/> over it meets what <paramref name="failure"/> makes, before it renames.</summary>
    private static GitClient FailingAtTheLock(HarnessFactory harness, string index, Func<Exception> failure)
        => new(harness.ProcessRunner, harness.Output, harness.Windows, localVariables: harness.LocalVariables, fileSystem: new HeldThrough(harness.FileSystem, new FailingRename(Path.GetFileName(index) + ".lock", failure)));

    /// <summary>
    /// Each file's mode is the one git itself would record: executable as its execute bit says where the
    /// repository trusts file modes, as git sets it wherever the file system keeps them, and never where
    /// it does not - there every file has an execute bit to ask about, and none is one git would mark.
    /// </summary>
    [Fact]
    public async Task IndexExactlyAsync_RecordsEachFilesModeAsGitWould()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);
        temp.WriteFile("run.sh", "#!/bin/sh\n");
        temp.WriteFile("plain.txt", "text\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp.Combine("run.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var trusted = await harness.GitClient.RunAsync(temp.Path, ["config", "--bool", "--get", "core.filemode"], cancellationToken: cancellationToken);
        var trustsModes = !trusted.Succeeded || trusted.StandardOutput.Trim() != "false";

        await harness.GitClient.IndexExactlyAsync(temp.Path, ["plain.txt", "run.sh"], cancellationToken);

        var modes = (await harness.GitClient.ListIndexAsync(temp.Path, cancellationToken)).ToDictionary(entry => entry.Path, entry => entry.Mode);
        Assert.Equal("100644", modes["plain.txt"]);
        Assert.Equal(trustsModes ? "100755" : "100644", modes["run.sh"]);
    }

    /// <summary>
    /// Every file of a commit is read by one git process, as it was committed: its line breaks, its
    /// characters beyond ASCII, a byte order mark dropped as reading the file on its own drops it, and
    /// bytes that are not text as the replacement they decode to.
    /// </summary>
    [Fact]
    public async Task ReadFilesAtCommitAsync_ReadsEveryFile_ThroughOneProcess()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("docs", "notes.md"), "committed ✅\r\nline two\n");
        temp.WriteFile(Path.Combine("src", "naïve name.txt"), "日本語\n");
        await File.WriteAllBytesAsync(temp.Combine("bom.txt"), [0xEF, 0xBB, 0xBF, (byte)'b', (byte)'o', (byte)'m'], cancellationToken);
        await File.WriteAllBytesAsync(temp.Combine("data.bin"), [0x00, 0xFF, 0x0A, 0x41], cancellationToken);
        await File.WriteAllBytesAsync(temp.Combine("wide.txt"), [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("wide ✅\n")], cancellationToken);
        await harness.CommitAllAsync(temp.Path, "files", cancellationToken);

        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken);
        var processes = new CountingProcesses(harness.ProcessRunner);

        var read = await new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables).ReadFilesAtCommitAsync(
            temp.Path,
            head!,
            ["docs/notes.md", "src/naïve name.txt", "bom.txt", "data.bin", "wide.txt"],
            cancellationToken);

        Assert.Equal("committed ✅\r\nline two\n", read["docs/notes.md"]);
        Assert.Equal("日本語\n", read["src/naïve name.txt"]);
        Assert.Equal("bom", read["bom.txt"]);
        Assert.Equal("\0\uFFFD\nA", read["data.bin"]);
        Assert.Equal("wide ✅\n", read["wide.txt"]);
        Assert.Equal(["cat-file"], processes.Started.Select(request => request.Arguments[0]));
    }

    /// <summary>
    /// A path that names no file at the commit is answered null: one never there, a directory, a
    /// submodule's entry. Only the commit's listing tells such a path from a file git cannot read, so
    /// it costs that one listing more - and a read of files that are all there costs nothing more.
    /// </summary>
    [Fact]
    public async Task ReadFilesAtCommitAsync_AnswersNull_ForAPathThatNamesNoFileThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("docs", "notes.md"), "notes\n");
        await harness.CommitAllAsync(temp.Path, "notes", cancellationToken);

        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"160000,{first},sub"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "submodule"], cancellationToken);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        var processes = new CountingProcesses(harness.ProcessRunner);

        var read = await new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables).ReadFilesAtCommitAsync(
            temp.Path,
            head,
            ["docs/notes.md", "docs/absent.md", "docs", "sub"],
            cancellationToken);

        Assert.Equal("notes\n", read["docs/notes.md"]);
        Assert.Null(read["docs/absent.md"]);
        Assert.Null(read["docs"]);
        Assert.Null(read["sub"]);
        Assert.Equal(["cat-file", "ls-tree"], processes.Started.Select(request => request.Arguments[0]));
    }

    /// <summary>
    /// A file the commit lists that git cannot read throws, naming it, read among others or alone. git
    /// answers "missing" for it as for a path that names nothing, and passed off as absent, a registry
    /// nobody could read was reported missing at the base.
    /// </summary>
    [Fact]
    public async Task ReadFilesAtCommitAsync_Throws_ForAFileTheCommitListsButGitCannotRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("docs", "lost.md"), "lost\n");
        await harness.CommitAllAsync(temp.Path, "lost", cancellationToken);
        await harness.LoseObjectAsync(temp.Path, "HEAD:docs/lost.md", cancellationToken);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        var among = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReadFilesAtCommitAsync(
            temp.Path, head, ["README.md", "docs/lost.md"], cancellationToken));
        var alone = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReadFileAtCommitAsync(
            temp.Path, head, "docs/lost.md", cancellationToken));

        foreach (var refusal in new[] { among, alone })
        {
            Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
            Assert.Contains("'docs/lost.md'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("git fsck", refusal.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A path holding a line break - which git allows, and no line of the batch can carry - is read by
    /// the object the commit's listing gives it, and is null where the commit lists no such file.
    /// </summary>
    [Fact]
    public async Task ReadFilesAtCommitAsync_ReadsAPathHoldingALineBreak()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "git for Windows refuses a name holding a line break.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await harness.StageAsync(temp.Path, "\"docs/line\\nbreak.md\"", "wrapped\n", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "line break"], cancellationToken);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        var read = await harness.GitClient.ReadFilesAtCommitAsync(
            temp.Path,
            head,
            ["docs/line\nbreak.md", "docs/other\nbreak.md", "README.md"],
            cancellationToken);

        Assert.Equal("wrapped\n", read["docs/line\nbreak.md"]);
        Assert.Null(read["docs/other\nbreak.md"]);
        Assert.Equal("test repository", read["README.md"]);
    }

    /// <summary>
    /// A commit's files are listed from the repository's root whichever directory git is asked from,
    /// a submodule's entry left out. A name that is not UTF-8 is said to be one, and quoted as git
    /// quotes it.
    /// </summary>
    [Fact]
    public async Task ListFilesAtCommitAsync_ListsTheCommitsFiles_EachNameAsGitHoldsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("src", "naïve name.txt"), "text\n");
        await harness.CommitAllAsync(temp.Path, "files", cancellationToken);

        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.StageAsync(temp.Path, "\"src/caf\\351.md\"", "bytes\n", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"160000,{first},sub"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "names"], cancellationToken);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        var listed = await harness.GitClient.ListFilesAtCommitAsync(temp.Combine("src"), head, cancellationToken);

        Assert.Equal(
            [
                new GitName("README.md", true),
                new GitName("src/caf�.md", false) { Quoted = @"src/caf\351.md" },
                new GitName("src/naïve name.txt", true),
            ],
            listed.OrderBy(name => name.Text, StringComparer.Ordinal));
    }

    /// <summary>
    /// A listing's names are read as git holds them: one beyond ASCII as its text, and one that is not
    /// UTF-8 said to be one, and quoted as git quotes it. Read as UTF-8 text alone, that name became
    /// another, which named no file, and nothing said so.
    /// </summary>
    [Fact]
    public async Task ListNamesAsync_ReadsEachNameAsGitHoldsIt_AndThrowsWhenGitFails()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("naïve.md", "text\n");
        await harness.StageAsync(temp.Path, "\"caf\\351.md\"", "bytes\n", cancellationToken);

        var listed = await harness.GitClient.ListNamesAsync(
            temp.Path,
            ["ls-files", "-z", "--cached", "--others"],
            cancellationToken);

        Assert.Equal(
            [
                new GitName("README.md", true),
                new GitName("caf�.md", false) { Quoted = @"caf\351.md" },
                new GitName("naïve.md", true),
            ],
            listed.OrderBy(name => name.Text, StringComparer.Ordinal));

        await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ListNamesAsync(
            temp.Path,
            ["ls-files", "-z", "--no-such-option"],
            cancellationToken));
    }

    /// <summary>
    /// A name may begin with the character a byte order mark is, and git's answer then begins with its bytes: they are
    /// the name's, and are kept, rather than taken to say how the answer is written and dropped.
    /// </summary>
    [Fact]
    public async Task ANameThatBeginsAsAByteOrderMarkDoes_IsListedWithIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        var head = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        const string Name = "\uFEFFmarked.md";
        temp.WriteFile(Name, "text\n");
        await harness.RunGitAsync(temp.Path, ["add", "--", Name], cancellationToken);

        Assert.Equal([Name], await harness.GitClient.ListChangedSinceAsync(temp.Path, head, cancellationToken));
    }

    /// <summary>
    /// One path this machine spelled has this machine's separator turned into git's: on Windows,
    /// 'docs\notes.md' is the file git calls 'docs/notes.md'.
    /// </summary>
    [Fact]
    public async Task ReadFileAtCommitAsync_ReadsAPathThisMachineSpelled()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows separates a path with a backslash.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile(Path.Combine("docs", "notes.md"), "notes\n");
        await harness.CommitAllAsync(temp.Path, "notes", cancellationToken);

        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken);

        Assert.Equal("notes\n", await harness.GitClient.ReadFileAtCommitAsync(temp.Path, head!, @"docs\notes.md", cancellationToken));
    }

    /// <summary>
    /// A path is read as git spells it. A backslash is an ordinary character in a name on Linux and
    /// macOS; rewritten as a separator, the name read another file, and its answer was filed under a
    /// key nobody had asked for.
    /// </summary>
    [Fact]
    public async Task ReadFilesAtCommitAsync_ReadsAPathAsGitSpellsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows cannot hold a backslash in a file name.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, @"odd\name.txt"), "odd\n", cancellationToken);
        await harness.CommitAllAsync(temp.Path, "odd", cancellationToken);

        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken);
        var read = await harness.GitClient.ReadFilesAtCommitAsync(temp.Path, head!, [@"odd\name.txt"], cancellationToken);

        Assert.Equal("odd\n", read[@"odd\name.txt"]);
    }

    /// <summary>
    /// A commit git cannot read is refused when many files are read from it as when one is: git
    /// answers 'missing' for it as it does for an absent file, and read that way it passed off a
    /// commit nobody could read as files that were not there.
    /// </summary>
    [Fact]
    public async Task ReadFilesAtCommitAsync_Throws_ForACommitGitCannotRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReadFilesAtCommitAsync(
            temp.Path, new string('0', 40), ["README.md", "docs/notes.md"], cancellationToken));
    }

    [Fact]
    public async Task ReadFileAtCommitAsync_Throws_ForACommitGitCannotRead()
    {
        // Answering null here would pass off an unreadable commit as a file that did not exist yet.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReadFileAtCommitAsync(
            temp.Path, new string('0', 40), "README.md", cancellationToken));
    }

    [Fact]
    public async Task IsIgnoredAsync_Throws_WhenGitCannotAnswer()
    {
        // check-ignore exits 128 outside a repository. Read as "not ignored", a secret
        // would be reported as safe to copy because the question itself failed.
        using var temp = new TempDirectory();

        await Assert.ThrowsAsync<HarnessException>(() =>
            new HarnessFactory().GitClient.IsIgnoredAsync(temp.Path, ".secret", TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// git names the rule deciding each path, in the order asked, whether or not the path exists: one
    /// that ignores, a re-include, a directory above the path - which no re-include below it reaches -
    /// and none at all.
    /// </summary>
    [Fact]
    public async Task ExplainIgnoredAsync_NamesTheRuleDecidingEachPath_InTheOrderAsked()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", "*.log\n!keep.log\nout/\n!out/kept.txt\n");

        var decisions = await harness.GitClient.ExplainIgnoredAsync(
            temp.Path,
            ["a.log", "keep.log", "out/kept.txt", "src/main.c"],
            token);

        Assert.Equal(
            [
                new IgnoreDecision("a.log", ".gitignore", 1, "*.log"),
                new IgnoreDecision("keep.log", ".gitignore", 2, "!keep.log"),
                new IgnoreDecision("out/kept.txt", ".gitignore", 3, "out/"),
                new IgnoreDecision("src/main.c", null, 0, null),
            ],
            decisions);
        Assert.Equal([true, false, true, false], decisions.Select(decision => decision.Ignored));
    }

    /// <summary>
    /// A question git could not answer is refused, never read as "no rule": every managed path would
    /// then read as ruled by nothing.
    /// </summary>
    [Fact]
    public async Task ExplainIgnoredAsync_Throws_WhenGitCannotAnswer()
    {
        using var temp = new TempDirectory();

        var refusal = await Assert.ThrowsAsync<HarnessException>(() =>
            new HarnessFactory().GitClient.ExplainIgnoredAsync(temp.Path, [".secret"], TestContext.Current.CancellationToken));

        // Refused for git's own failure, naming it - never for an answer read in a form it was not.
        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.StartsWith("Could not ask git which rules decide 1 path(s)", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A path beyond a symbolic link makes git refuse the whole question. Asked again one at a time,
    /// every other path is answered, and that one says why it was not, in git's words.
    /// </summary>
    [Fact]
    public async Task ExplainIgnoredAsync_AnswersEveryOtherPath_WhereOneIsBeyondALink()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", "*.log\n");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("linked"), elsewhere.Path));

        var decisions = await harness.GitClient.ExplainIgnoredAsync(temp.Path, ["linked/a.log", "a.log", "src/main.c"], token);

        Assert.Null(decisions[0].Source);
        Assert.Contains("symbolic link", decisions[0].Unanswered, StringComparison.Ordinal);
        Assert.Equal(new IgnoreDecision("a.log", ".gitignore", 1, "*.log"), decisions[1]);
        Assert.Equal(new IgnoreDecision("src/main.c", null, 0, null), decisions[2]);
    }

    /// <summary>
    /// A path beyond a symbolic link, asked about alone, says why git did not answer, where git answers about the work
    /// tree's root: git can answer there, and refused that path only.
    /// </summary>
    [Fact]
    public async Task ExplainIgnoredAsync_SaysWhyALonePathBeyondALinkIsUnanswered_WhereGitAnswersAboutTheTree()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("linked"), elsewhere.Path));

        var decision = Assert.Single(await harness.GitClient.ExplainIgnoredAsync(temp.Path, ["linked/a.log"], token));

        Assert.Null(decision.Source);
        Assert.Contains("symbolic link", decision.Unanswered, StringComparison.Ordinal);
    }

    /// <summary>Where git answers about none of the paths, one at a time either, the question is refused as before.</summary>
    [Fact]
    public async Task ExplainIgnoredAsync_Throws_WhenGitAnswersAboutNoneOfThePaths()
    {
        using var temp = new TempDirectory();

        var refusal = await Assert.ThrowsAsync<HarnessException>(() =>
            new HarnessFactory().GitClient.ExplainIgnoredAsync(temp.Path, [".secret", ".key"], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.StartsWith("Could not ask git which rules decide 2 path(s)", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A path git refuses to answer for - one below a submodule, which git add refuses too - is not one it ignores, asked
    /// with others or alone, and every other path is still answered; a work tree git cannot answer about at all is refused.
    /// </summary>
    [Fact]
    public async Task FindIgnoredAsync_AnswersAPathGitRefuses_AsNotIgnored_AndRefusesOnlyWhereGitCannotAnswer()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", "*.log\n");
        var nested = temp.Combine("vendor/lib");
        Directory.CreateDirectory(nested);
        await harness.InitializeGitRepositoryAsync(nested, token);
        await harness.RunGitAsync(temp.Path, ["add", "vendor/lib"], token);

        var together = await harness.GitClient.FindIgnoredAsync(temp.Path, ["vendor/lib/README.md", "a.log", "b.txt"], token);
        var alone = await harness.GitClient.FindIgnoredAsync(temp.Path, ["vendor/lib/README.md"], token);
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.FindIgnoredAsync(outside.Path, ["a.log"], token));

        Assert.Equal(["a.log"], together);
        Assert.Empty(alone);
        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.StartsWith("Could not ask git which of 1 path(s) it ignores", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// One path git will not answer about, among hundreds, costs a few git processes, not one a path: the question is
    /// halved until each half is answered or is that one path. A work tree git cannot answer about at all is refused
    /// once git says so of its root, with no path asked again.
    /// </summary>
    [Fact]
    public async Task FindIgnoredAsync_AsksAFewProcesses_WhereOnePathOfHundredsIsRefused_AndNoneWhereGitCannotAnswer()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", "*.log\n");
        var nested = temp.Combine("vendor/lib");
        Directory.CreateDirectory(nested);
        await harness.InitializeGitRepositoryAsync(nested, token);
        await harness.RunGitAsync(temp.Path, ["add", "vendor/lib"], token);
        var counting = new CountingProcessRunner(harness.ProcessRunner, "check-ignore");
        var git = new GitClient(counting, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
        IReadOnlyList<string> paths = [.. Enumerable.Range(0, 300).Select(index => index == 150 ? "vendor/lib/README.md" : $"f{index:D3}.{(index % 2 == 0 ? "log" : "txt")}")];

        var ignored = await git.FindIgnoredAsync(temp.Path, paths, token);
        var asked = counting.Count;
        counting.Count = 0;
        await Assert.ThrowsAsync<HarnessException>(() => git.FindIgnoredAsync(outside.Path, paths, token));

        Assert.Equal(paths.Where(path => path.EndsWith(".log", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal), ignored);
        Assert.InRange(asked, 3, 2 + (2 * 9));
        Assert.Equal(2, counting.Count);
    }

    /// <summary>
    /// A path named as pathspec magic - beginning with a colon - is read by check-ignore literally, as any other path: a
    /// rule matching it ignores it, and git answers about every path asked with it.
    /// </summary>
    [Fact]
    public async Task IgnoreQuestions_ReadAPathNamedAsPathspecMagic_Literally()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", "*.log\n");

        var ignored = await harness.GitClient.FindIgnoredAsync(temp.Path, [":!x", ":(glob)y.log", "a.log"], token);
        var decisions = await harness.GitClient.ExplainIgnoredAsync(temp.Path, [":!x", ":(glob)y.log"], token);
        var alone = await harness.GitClient.IsIgnoredAsync(temp.Path, ":(glob)y.log", token);

        Assert.Equal([":(glob)y.log", "a.log"], ignored.Order(StringComparer.Ordinal));
        Assert.Equal([new IgnoreDecision(":!x", null, 0, null), new IgnoreDecision(":(glob)y.log", ".gitignore", 1, "*.log")], decisions);
        Assert.True(alone);
    }

    /// <summary>
    /// An answer whose line is not a number is refused as one this build cannot read, naming the path,
    /// rather than escaping as a defect in this tool.
    /// </summary>
    [Fact]
    public void ReadDecisions_RefusesALineThatIsNotANumber()
    {
        var refusal = Assert.Throws<HarnessException>(() => GitClient.ReadDecisions(".gitignore\0one\0*.log\0./a.log\0", ["a.log"]));

        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.Equal("git answered which rule decides 'a.log' in a form this build cannot read: 'one' is not a line number.", refusal.Message);
    }

    /// <summary>
    /// A whole write's temporary git listed as the write was under way, and gone as its answer is read, is no change of the
    /// tree: no reader of what the tree holds uncommitted tells it, in a tree whose block has no rule of its name. One that
    /// still stands is told as any other file is, and so is a gone file of another name, a person's that went. Red without
    /// the look, each reader by itself.
    /// </summary>
    [Fact]
    public async Task AWholeWritesTemporaryGoneSinceGitListedIt_IsNoChange_AndOneThatStandsIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile("src/kept.txt", "kept\n");
        await harness.CommitAllAsync(temp.Path, "files", token);
        var stands = "src/" + TemporaryBeside.For("stands.txt");
        temp.WriteFile(stands, "a killed process's");
        string[] going = [TemporaryBeside.For(".gitignore"), "src/" + TemporaryBeside.For("kept.txt"), "src/other.tmp"];
        IGitClient git = new GitClient(new GoneOnceListed(harness.ProcessRunner, temp, going), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);

        var status = await git.GetStatusAsync(temp.Path, token);
        var (atHead, _) = await git.GetStatusAtHeadAsync(temp.Path, [], token);
        var working = await git.ListWorkingFilesAsync(temp.Path, token);
        var (workingAtHead, _) = await git.ListWorkingFilesAtHeadAsync(temp.Path, token);

        string[] told = ["src/other.tmp", stands];
        Assert.Equal(told, status.Select(entry => entry.Path.Text));
        Assert.Equal(told, atHead.Select(entry => entry.Path.Text));
        Assert.Equal(told, working.Select(file => file.Name.Text));
        Assert.Equal(told, workingAtHead.Select(file => file.Name.Text));
    }

    /// <summary>Runs every program through <paramref name="inner"/>, <paramref name="going"/> standing in <paramref name="tree"/> while git lists its status, and gone once it did.</summary>
    private sealed class GoneOnceListed(IProcessRunner inner, TempDirectory tree, IReadOnlyList<string> going) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (!request.Arguments.Contains("status"))
            {
                return await inner.RunAsync(request, cancellationToken);
            }

            foreach (var path in going)
            {
                tree.WriteFile(path, "part");
            }

            var listed = await inner.RunAsync(request, cancellationToken);

            foreach (var path in going)
            {
                File.Delete(tree.Combine(path));
            }

            return listed;
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>Runs every program as it is, counting the git processes whose arguments name <paramref name="counted"/>.</summary>
    private sealed class CountingProcessRunner(IProcessRunner inner, string counted) : IProcessRunner
    {
        public int Count { get; set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Arguments.Contains(counted))
            {
                Count++;
            }

            return inner.RunAsync(request, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    private static readonly GitMergeNames MergeNames = new("the main tree", "what both held", "the agent");

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[]? bytes) => Encoding.UTF8.GetString(bytes ?? []);

    /// <summary>
    /// Three versions merged as git merges them, each in hand as git stores it - in a repository of the test's own whose
    /// attributes convert nothing - with the merged text read back from the blob the merge wrote, where it is clean.
    /// </summary>
    private static async Task<(GitTextMerge Merge, byte[]? Merged)> MergedAsync(byte[] ancestor, byte[] ours, byte[] theirs, CancellationToken cancellationToken)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        File.WriteAllText(temp.Combine(".gitattributes"), "* -text\n");

        var merge = await harness.GitClient.MergeAsync(
            temp.Path,
            "a.txt",
            [new GitContent.Bytes(ancestor), new GitContent.Bytes(ours), new GitContent.Bytes(theirs)],
            MergeNames,
            cancellationToken);

        return (merge, merge.Blob is { } blob ? (await harness.GitClient.ReadBlobsAsync(temp.Path, [blob], cancellationToken))[0] : null);
    }

    /// <summary>
    /// Every loose object file in the repository's object directory: what a stored object would add to. Git's own
    /// book-keeping under <c>objects/info</c> and <c>objects/pack</c> is left out - a maintenance git runs in the
    /// background after a commit (git 2.55's) rewrites those while a test reads, never a loose object.
    /// </summary>
    private static string[] ObjectFiles(string repository)
    {
        var objects = Path.Combine(repository, ".git", "objects");

        return [.. Directory.EnumerateDirectories(objects)
            .Select(directory => (Directory: directory, Name: Path.GetFileName(directory)))
            .Where(entry => entry.Name.Length == 2 && entry.Name.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
            .SelectMany(entry => Directory.EnumerateFiles(entry.Directory))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A repository whose text files are checked out with CRLF and stored with LF, holding <c>a.txt</c> so, and the blob
    /// its commit holds it as.
    /// </summary>
    private static async Task<string> CommitCheckedOutWithCrlfAsync(HarnessFactory harness, string repository, CancellationToken cancellationToken)
    {
        await harness.InitializeGitRepositoryAsync(repository, cancellationToken);
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.txt text eol=crlf\n*.bin -text\n");
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\r\ntwo\r\n");
        await harness.CommitAllAsync(repository, "a file checked out with other line endings than it is stored with", cancellationToken);

        return (await harness.RunGitAsync(repository, ["rev-parse", "HEAD:a.txt"], cancellationToken)).StandardOutput.Trim();
    }

    /// <summary>
    /// The three versions of a merge are brought to the form git stores before they are merged, and the result to the
    /// form a checkout writes: a file one tree holds with other line endings then merges as git itself would merge it.
    /// </summary>
    [Fact]
    public async Task AFile_IsReadAsGitWouldStoreIt_AndAFileCheckedOutWithOtherLineEndings_IsReadAsTheCommitsOwn()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var committed = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        var kept = outside.WriteFile("kept", "one\r\nthree\r\n");

        var staged = await harness.GitClient.ReadStagedAsync(
            temp.Path,
            "a.txt",
            [new GitContent.Blob(committed), new GitContent.File(temp.Combine("a.txt")), new GitContent.File(kept), new GitContent.Bytes(Utf8("one\r\nfour\r\n"))],
            cancellationToken);

        Assert.Equal(["one\ntwo\n", "one\ntwo\n", "one\nthree\n", "one\nfour\n"], staged.Select(Text));

        // A path whose bytes are the file is stored as it stands, and checked out so.
        var asItStands = await harness.GitClient.ReadStagedAsync(temp.Path, "a.bin", [new GitContent.File(kept)], cancellationToken);

        Assert.Equal("one\r\nthree\r\n", Text(Assert.Single(asItStands)));
        Assert.Equal("one\r\nmerged\r\n", Text(await harness.GitClient.ReadCheckedOutAsync(temp.Path, "a.txt", Utf8("one\nmerged\n"), cancellationToken)));
        Assert.Equal("one\nmerged\n", Text(await harness.GitClient.ReadCheckedOutAsync(temp.Path, "a.bin", Utf8("one\nmerged\n"), cancellationToken)));
    }

    /// <summary>
    /// A file that begins with a byte order mark is bytes like any other: its merge, and its checkout, are read back
    /// byte for byte - the mark kept, and the text after it not decoded as the mark would say it is written.
    /// </summary>
    [Fact]
    public async Task AFileThatBeginsWithAByteOrderMark_IsMergedAndCheckedOut_ByteForByte()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        byte[] mark = [0xEF, 0xBB, 0xBF];

        byte[] Version(string first, string last) => [.. mark, .. Utf8($"{first}\ncafé\nthree\nfour\nfive\n{last}\n")];

        var (merge, merged) = await MergedAsync(Version("one", "six"), Version("ONÉ", "six"), Version("one", "SÍX"), cancellationToken);

        Assert.True(merge.IsClean);
        Assert.Equal(Version("ONÉ", "SÍX"), merged);

        byte[] checkedOut = [.. mark, .. Utf8("café\r\nmerged\r\n")];

        Assert.Equal(checkedOut, await harness.GitClient.ReadCheckedOutAsync(temp.Path, "a.txt", [.. mark, .. Utf8("café\nmerged\n")], cancellationToken));

        // Nor does a mark of another encoding say how what follows it is read: these bytes are no UTF-16.
        byte[] other = [0xFF, 0xFE, .. Utf8("café\n")];

        Assert.Equal(other, await harness.GitClient.ReadCheckedOutAsync(temp.Path, "a.bin", other, cancellationToken));
    }

    /// <summary>
    /// git reads a file as it would store it by storing it, and what it stores for a question goes to a directory of the
    /// question's own: a merge that was only measured leaves the repository as it found it.
    /// </summary>
    [Fact]
    public async Task ReadingAFileAsGitWouldStoreIt_LeavesNoObjectInTheRepository_AndNoChangeToItsIndex()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        var edited = temp.WriteFile("a.txt", "one\r\nnever stored\r\n");
        var index = Path.Combine(temp.Path, ".git", "index");
        var objects = ObjectFiles(temp.Path);
        var indexed = File.ReadAllBytes(index);
        var processes = new CountingProcesses(harness.ProcessRunner);
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);

        var staged = await git.ReadStagedAsync(temp.Path, "a.txt", [new GitContent.File(edited), new GitContent.Bytes(Utf8("nor this\r\n"))], cancellationToken);
        var checkedOut = await git.ReadCheckedOutAsync(temp.Path, "a.txt", Utf8("nor this either\n"), cancellationToken);
        var ids = await git.ListStagedIdsAsync(temp.Path, ["a.txt"], cancellationToken);

        Assert.Equal(["one\nnever stored\n", "nor this\n"], staged.Select(Text));
        Assert.Equal("nor this either\r\n", Text(checkedOut));
        Assert.Equal(objects, ObjectFiles(temp.Path));
        Assert.Equal(indexed, File.ReadAllBytes(index));

        // And git does not hold what was read: the id is the one git would give it, of an object it was never given.
        var unknown = await harness.GitClient.RunAsync(temp.Path, ["cat-file", "-e", Assert.Single(ids)], cancellationToken: cancellationToken);
        Assert.False(unknown.Succeeded, "The repository holds an object for a file that was only read.");

        // Nothing is staged to read a file as git would store it, so no index is written, and no index is named to git.
        Assert.DoesNotContain(processes.Started, request => request.Arguments.Contains("update-index") || request.Environment.GetValueOrDefault("GIT_INDEX_FILE") is not null);

        // Every object git was told to write went to a directory outside the repository, set once the inherited one was
        // cleared, with the repository's own beside it, as one entry of a list.
        var written = processes.Started.Where(request => request.Arguments.Contains("-w")).ToList();
        Assert.NotEmpty(written);
        Assert.All(written, request =>
        {
            Assert.Null(request.Environment["GIT_COMMON_DIR"]);
            Assert.False(
                Path.GetFullPath(request.Environment["GIT_OBJECT_DIRECTORY"]!).StartsWith(Path.GetFullPath(temp.Path), StringComparison.OrdinalIgnoreCase),
                "git was told to write into the repository.");
            Assert.StartsWith("\"", request.Environment["GIT_ALTERNATE_OBJECT_DIRECTORIES"], StringComparison.Ordinal);
        });
        Assert.All(written, request => Assert.False(Directory.Exists(request.Environment["GIT_OBJECT_DIRECTORY"]), "The directory of a question's own was left behind."));

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "the agent's copy as `git add` would record it in its worktree (`ListStagedIdsAsync`, read as the merge's versions are, "
                + "below), so a copy that differs from a commit's file only by a line-ending conversion is that commit's file, one committed "
                + "with carriage returns keeps them as git keeps them, and an edit is its own bytes wherever git leaves files unexamined "
                + "(`core.ignoreStat`),",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The path's clean filters run from the root, as git add runs them, and its attributes and line-ending rules apply: a file one "
                + "tree checked out with other line endings merges as `git merge` would merge it, and one committed with carriage returns, "
                + "under `core.autocrlf` or a `text=auto` attribute, keeps them on every side, as git keeps them, so a merge git makes clean "
                + "is clean.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "What git would record for a file is asked in one place (`GitClient.StoredIdsAsync`), of `hash-object` at the work tree's "
                + "root, told the two things `git add` reads in the index and hash-object does not (`GitClient.StoringAsync`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "(`--attr-source`, git 2.41's). A path below an attribute file the work tree lacks, which git reads from the index, has its "
                + "attributes declared so too. An older git, which refuses that option as unknown and has no other way to be told, is "
                + "refused before it is asked anything for the file, naming git 2.41 and the version installed, which is asked of git once "
                + "(`GitClient.InstalledVersionAsync`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "info/attributes outranks that tree: where it says otherwise of the path, the question is refused, said, never guessed. "
                + "Nothing is staged, so no index is written and no mark on an entry stands for a file's bytes; every index the tool does "
                + "write of its own is written with `core.ignoreStat` off, in one place (`GitClient.RunCoreAsync`), so no comparison made "
                + "with it reads an edited file as its entry's blob.",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Files checked out together are each as the work tree would hold it - the attributes read for each path, and a name
    /// git could take for an option or a pattern checked out as any other - in two git processes however many they are,
    /// with nothing of the repository's written and the directory they were handed over in gone. One whose blob is not
    /// there is said not to have been written, in git's own words, and costs no other its file.
    /// </summary>
    [Fact]
    public async Task FilesCheckedOutTogether_AreEachAsTheWorkTreeWouldHoldThem_InTwoProcesses_AndOneThatCannotBeCostsNoOtherItsOwn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        var index = Path.Combine(temp.Path, ".git", "index");
        var objects = ObjectFiles(temp.Path);
        var indexed = File.ReadAllBytes(index);
        var processes = new CountingProcesses(harness.ProcessRunner);
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
        string? handed = null;
        string[] paths = ["-a[1].txt", "a.txt", "deep/as it is.bin", .. Enumerable.Range(0, 50).Select(at => FormattableString.Invariant($"many/{at}.txt"))];

        var read = await git.CheckedOutTogetherAsync(
            temp.Path,
            [.. paths.Select(path => (path, blob))],
            (written, unwritten) =>
            {
                handed = written;
                Assert.Empty(unwritten);
                return Task.FromResult(paths.Select(path => Text(File.ReadAllBytes(Path.Combine(written, path)))).ToList());
            },
            cancellationToken);

        Assert.Equal(paths.Select(path => path.EndsWith(".bin", StringComparison.Ordinal) ? "one\ntwo\n" : "one\r\ntwo\r\n"), read);
        Assert.Equal(2, processes.Started.Count);
        Assert.False(Directory.Exists(handed), "The directory of a question's own was left behind.");

        var missing = new string('1', blob.Length);
        var (held, why) = await CheckedOutTogetherAsync(git, temp.Path, [("a.txt", blob), ("b.txt", missing), ("c.txt", blob)], cancellationToken);

        Assert.Equal(["a.txt: one\r\ntwo\r\n", "c.txt: one\r\ntwo\r\n"], held);
        Assert.StartsWith("b.txt: git wrote no 'b.txt': ", Assert.Single(why), StringComparison.Ordinal);
        Assert.Contains(missing, why[0], StringComparison.Ordinal);
        Assert.Equal(objects, ObjectFiles(temp.Path));
        Assert.Equal(indexed, File.ReadAllBytes(index));
    }

    /// <summary>
    /// Nothing of the repository's is written where it splits its indexes either, which would keep a shared one of the
    /// question's own beside its index; and a file git ends well without writing, as an older git does, is said by name not
    /// to have been written, and costs no other its own.
    /// </summary>
    [Fact]
    public async Task FilesCheckedOutTogether_LeaveNoSharedIndex_AndOneGitDidNotWriteIsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        (string, string)[] files = [("a.txt", blob), ("deep/b.txt", blob)];
        _ = await harness.RunGitAsync(temp.Path, ["config", "core.splitIndex", "true"], cancellationToken);

        var written = await harness.GitClient.CheckedOutTogetherAsync(
            temp.Path,
            files,
            (directory, _) => Task.FromResult(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Count()),
            cancellationToken);
        var notWriting = new GitClient(new NotWriting(harness.ProcessRunner, "b.txt"), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
        var (held, why) = await CheckedOutTogetherAsync(notWriting, temp.Path, files, cancellationToken);

        Assert.Equal(2, written);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(temp.Path, ".git"), "sharedindex.*"));
        Assert.Equal(["a.txt: one\r\ntwo\r\n"], held);
        Assert.Equal(["deep/b.txt: git wrote no 'deep/b.txt'"], why);
    }

    /// <summary>
    /// A file a filter git requires fails on - or that has none to check it out, or that is not there to run - is said not to
    /// have been checked out, and why, and every other is checked out as the work tree would hold it: through the same
    /// filter, whatever its name, its command and the file's name hold; through one that is not required, where that fails
    /// too; and through none. However many the files, and however many fail, git is started the same few times.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    public async Task FilesCheckedOutTogetherThatARequiredFilterFailsOn_AreEachSaid_AndEveryOtherIsCheckedOutThroughIt(int failing)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        File.AppendAllText(
            temp.Combine(".gitattributes"),
            "*.upper filter=a.b=c's\n*.loose filter=loose\n*.none filter=none\n*.gone filter=gone\n*.same filter=same\n");

        // Run for each file: in capitals, but for one named bad. It ends in a comment, and its name holds what a setting's
        // name and a shell read as their own.
        await SetFilterAsync("a.b=c's", "smudge", "case %f in *bad*) exit 1 ;; esac; tr a-z A-Z # in capitals");
        await SetFilterAsync("a.b=c's", "required", "yes");
        await SetFilterAsync("loose", "smudge", "exit 1");
        await SetFilterAsync("none", "required", "true");
        await SetFilterAsync("gone", "smudge", "dss-harness-no-such-filter");
        await SetFilterAsync("gone", "required", "true");
        await SetFilterAsync("same", "smudge", "cat");
        await SetFilterAsync("same", "required", "true");

        var processes = new CountingProcesses(harness.ProcessRunner);
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
        string[] bad = [.. Enumerable.Range(0, failing).Select(at => FormattableString.Invariant($"deep/{at} bad.upper"))];
        string[] good = [.. Enumerable.Range(0, 40).Select(at => FormattableString.Invariant($"it's {at} 100% café.upper"))];

        // The first fails, where git stops; the rest are after it.
        string[] paths = [.. bad, "a.txt", "a.loose", "a.none", "a.gone", "a.same", .. good];
        var (held, why) = await CheckedOutTogetherAsync(git, temp.Path, [.. paths.Select(path => (path, blob))], cancellationToken);

        Assert.Equal(
            ["a.txt: one\r\ntwo\r\n", "a.loose: one\ntwo\n", "a.same: one\ntwo\n", .. good.Select(path => $"{path}: ONE\nTWO\n")],
            held);
        Assert.Equal(
            [.. bad.Select(path => $"{path}: its filter 'a.b=c's' failed on it"), "a.none: its filter 'none' failed on it", "a.gone: its filter 'gone' failed on it"],
            why);
        Assert.Equal(
            ["update-index", "checkout-index", "check-attr", "config", "config", "checkout-index"],
            processes.Started.Select(started => CountingProcesses.Named(started)["git ".Length..]));

        Task SetFilterAsync(string name, string setting, string value) => harness.RunGitAsync(temp.Path, ["config", $"filter.{name}.{setting}", value], cancellationToken);
    }

    /// <summary>
    /// The name of the log a filter writes each file it ended well on is written into the filter's command with a percent
    /// sign and a quote as themselves: under a directory whose name holds the one sequence git expands, or a quote - which
    /// a shell reads as its own - each file a required filter fails on is still said, and every other is checked out
    /// through it. The scratch is gone once the question is answered.
    /// </summary>
    /// <param name="held">What the directory's name holds.</param>
    [Theory]
    [InlineData("100%f here")]
    [InlineData("it's here")]
    public async Task FilesCheckedOutTogetherThatARequiredFilterFailsOn_AreToldApart_UnderAScratchNamedWithWhatGitAndAShellReadAsTheirOwn(string held)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        File.AppendAllText(temp.Combine(".gitattributes"), "*.upper filter=cap\n");
        await harness.RunGitAsync(temp.Path, ["config", "filter.cap.smudge", "case %f in *bad*) exit 1 ;; esac; tr a-z A-Z # in capitals"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "filter.cap.required", "yes"], cancellationToken);
        var under = Directory.CreateDirectory(temp.Combine(held)).FullName;
        var done = new RecordsScratch(new ScratchUnder(harness.FileSystem, under));
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: done, localVariables: harness.LocalVariables);
        (string, string)[] files = [("deep/0 bad.upper", blob), ("a.txt", blob), ("a.upper", blob)];

        var (handed, why) = await CheckedOutTogetherAsync(git, temp.Path, files, cancellationToken);

        Assert.Equal(["a.txt: one\r\ntwo\r\n", "a.upper: ONE\nTWO\n"], handed);
        Assert.Equal(["deep/0 bad.upper: its filter 'cap' failed on it"], why);
        Assert.Empty(Directory.EnumerateDirectories(under));

        // The record of the files the filter passed looked for and read through the file system (GitClient.CheckOutEachAsync).
        Assert.Superset(new HashSet<(string, string)> { ("FileExists", "passing"), ("OpenRead", "passing") }, done.Done);
    }

    /// <summary>
    /// The repository of the question's own a blob is unpacked through is made beside its place in the scratch and moved
    /// into it whole by the file system's one move of a directory, which waits out another program's hold on an entry in
    /// it. Red where it is moved around that move (GitClient.UnpackingAsync).
    /// </summary>
    [Fact]
    public async Task ABlobUnpacked_IsReadThroughARepositoryMovedIntoPlaceByTheFileSystemsOneMoveOfADirectory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "one", cancellationToken);
        var blob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:a.txt"], cancellationToken)).StandardOutput.Trim();
        var files = new MovesDirectories(harness.FileSystem);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: files, localVariables: harness.LocalVariables);

        var read = await git.UnpackedAsync(temp.Path, blob, file => Task.FromResult(File.ReadAllText(file)), cancellationToken);

        Assert.Equal("one\n", read);
        var moved = Assert.Single(files.Moved);
        Assert.Equal(
            ("unpacking.git.new", "unpacking.git", Path.GetDirectoryName(moved.Source)),
            (Path.GetFileName(moved.Source), Path.GetFileName(moved.Destination), Path.GetDirectoryName(moved.Destination)));
    }

    /// <summary>
    /// A blob unpacked whose repository's move into place, or whose unpacked file's put in place, waits on a holder when its
    /// caller asks it to stop ends as asked: the file system's wait is handed the caller's stop, which ends it, and nothing
    /// is read. Red where GitClient.UnpackingAsync or GitClient.UnpackAsync hands the file system a wait no stop of its
    /// caller's ends.
    /// </summary>
    /// <param name="held">The file system's member whose wait the caller stops.</param>
    /// <param name="named">The name of what that member was to put in place.</param>
    [Theory]
    [InlineData(nameof(DssHarness.Core.FileSystem.IFileSystem.MoveDirectoryAsync), "unpacking.git")]
    [InlineData(nameof(DssHarness.Core.FileSystem.IFileSystem.ReplaceFileAsync), "unpacked")]
    public async Task ABlobUnpackedWhoseMoveIntoPlaceWaitsOnAHolder_EndsWhenItsCallerAsksItToStop(string held, string named)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "one", cancellationToken);
        var blob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:a.txt"], cancellationToken)).StandardOutput.Trim();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var files = new StoppedWhileHeld(harness.FileSystem, held, stop);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: files, localVariables: harness.LocalVariables);
        var read = 0;

        var ended = await Record.ExceptionAsync(() => git.UnpackedAsync(temp.Path, blob, _ => Task.FromResult(++read), stop.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(ended);
        Assert.Equal((named, true, 0), (Path.GetFileName(files.Held), files.Stopped, read));
    }

    /// <summary>The real file system, each directory it moves recorded.</summary>
    private sealed class MovesDirectories(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each directory moved, where from and where to, in the order moved.</summary>
        public List<(string Source, string Destination)> Moved { get; } = [];

        public override Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Moved.Add((source, destination));
            return base.MoveDirectoryAsync(source, destination, cancellationToken);
        }
    }

    /// <summary>
    /// What a question hands git in a scratch of its own is made, written, copied, put in place and read through the file
    /// system, never around it: the scratch and its store made; each version written, or copied from the file it is, and
    /// each unpacked into place; the merge's copy of ours; the three scanned for the markers' length; a conflicting merge
    /// read back for its conflicts; each side's hunks looked for and read; what a checkout would write read from the bytes
    /// written; a blob checked out into a directory made for it, and looked for there; and the attributes declared to git
    /// written. Red where any of them goes around it (GitClient.MergeAsync, GitClient.ReadCheckedOutAsync,
    /// GitClient.CheckedOutAsync and GitClient.ListStagedIdsAsync, by what they ask of the scratch).
    /// </summary>
    [Fact]
    public async Task WhatAQuestionHandsGitInItsScratch_IsMadeWrittenAndReadThroughTheFileSystem()
    {
        using var temp = new TempDirectory();
        using var declared = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        File.WriteAllText(temp.Combine(".gitattributes"), "* -text\n");
        temp.WriteFile("theirs.txt", "one\ntwo\nthree\n");
        await CommitBeforeConvertingAsync(harness, declared.Path, "text=auto", cancellationToken);
        File.AppendAllText(declared.Combine(".gitattributes"), "*.txt ident\n");
        declared.WriteFile("crlf.txt", "one\r\n$Id: anything $\r\nthree\r\n");
        var files = new RecordsScratch(harness.FileSystem);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: files, localVariables: harness.LocalVariables);

        var clean = await git.MergeAsync(
            temp.Path,
            "a.txt",
            [new GitContent.Bytes(Utf8("one\ntwo\nthree\n")), new GitContent.Bytes(Utf8("ONE\ntwo\nthree\n")), new GitContent.File(temp.Combine("theirs.txt"))],
            MergeNames,
            cancellationToken);
        var conflicting = await git.MergeAsync(
            temp.Path,
            "a.txt",
            [new GitContent.Bytes(Utf8("one\n")), new GitContent.Bytes(Utf8("ours\n")), new GitContent.Bytes(Utf8("theirs\n"))],
            MergeNames,
            cancellationToken);
        await git.ReadCheckedOutAsync(temp.Path, "a.txt", Utf8("one\n"), cancellationToken);
        await git.ListStagedIdsAsync(declared.Path, ["crlf.txt"], cancellationToken);
        var blob = (await harness.RunGitAsync(temp.Path, ["hash-object", "-w", "theirs.txt"], cancellationToken)).StandardOutput.Trim();
        var checkedOut = await git.CheckedOutAsync(temp.Path, "theirs.txt", blob, executable: false, file => Task.FromResult(File.ReadAllText(file)), cancellationToken);

        Assert.Equal("one\ntwo\nthree\n", checkedOut);
        Assert.Equal((true, 1), (clean.Blob is not null, conflicting.Conflicts));
        Assert.Superset(
            new HashSet<(string, string)>
            {
                ("CreateDirectory", "."),
                ("CreateDirectory", "objects"),
                ("WriteAllBytesAtomicAsync", "content-0"),
                ("WriteAllBytesAtomicAsync", "content-1"),
                ("CopyFileOpened", "content-2"),
                ("ReplaceFileAsync", "ancestor"),
                ("ReplaceFileAsync", "ours"),
                ("ReplaceFileAsync", "theirs"),
                ("CopyFile", "merged"),
                ("OpenRead", "ancestor"),
                ("OpenRead", "ours"),
                ("OpenRead", "theirs"),
                ("OpenRead", "merged"),
                ("FileExists", "ours.diff"),
                ("OpenRead", "ours.diff"),
                ("WriteAllBytesAtomicAsync", "staged"),
                ("WriteAllBytesAtomicAsync", ".gitattributes"),
                ("CreateDirectory", "checked-out-*"),
                ("FileExists", "checked-out-*/theirs.txt"),
            },
            files.Done);
    }

    /// <summary>
    /// The real file system, each thing done to a path in a question's own scratch of git's recorded by what was done and
    /// the path below the scratch, the scratch itself as '.'; or, where <paramref name="root"/> is named, each thing done to
    /// a path below it, by the path below it. A name's 32 hex digits, given it anew each time, are recorded as '*'.
    /// </summary>
    internal sealed class RecordsScratch(DssHarness.Core.FileSystem.IFileSystem inner, string? root = null) : PassThroughFileSystem(inner)
    {
        /// <summary>Each thing done, and to what below the scratch.</summary>
        public HashSet<(string Done, string Path)> Done { get; } = [];

        /// <summary>Each thing done, and to what below the scratch, in the order done, each time it was done.</summary>
        public List<(string Done, string Path)> InOrder { get; } = [];

        public override void CreateDirectory(string path)
        {
            Record(nameof(CreateDirectory), path);
            base.CreateDirectory(path);
        }

        public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
        {
            Record(nameof(WriteAllBytesAtomicAsync), path);
            return base.WriteAllBytesAtomicAsync(path, contents, cancellationToken);
        }

        public override void CopyFile(string source, string destination, bool overwrite = false)
        {
            Record(nameof(CopyFile), destination);
            base.CopyFile(source, destination, overwrite);
        }

        public override void CopyFile(Stream opened, string destination, bool overwrite = false)
        {
            Record("CopyFileOpened", destination);
            base.CopyFile(opened, destination, overwrite);
        }

        public override Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Record(nameof(ReplaceFileAsync), destination);
            return base.ReplaceFileAsync(source, destination, cancellationToken);
        }

        public override Stream OpenRead(string path)
        {
            Record(nameof(OpenRead), path);
            return base.OpenRead(path);
        }

        public override bool FileExists(string path)
        {
            Record(nameof(FileExists), path);
            return base.FileExists(path);
        }

        public override void DeleteFile(string path)
        {
            Record(nameof(DeleteFile), path);
            base.DeleteFile(path);
        }

        public override void DeleteDirectory(string path)
        {
            Record(nameof(DeleteDirectory), path);
            base.DeleteDirectory(path);
        }

        public override FileStanding? StandingOf(string path)
        {
            Record(nameof(StandingOf), path);
            return base.StandingOf(path);
        }

        public override Stream OpenToWrite(string path)
        {
            Record(nameof(OpenToWrite), path);
            return base.OpenToWrite(path);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            Record(nameof(OpenForAppend), path);
            return base.OpenForAppend(path);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Record(nameof(Hold), directory);
            return base.Hold(anchor, directory, make, asked);
        }

        // Recorded where the path lies below the root, by its name below it; or, with none named, where it lies in a scratch
        // of git's under the temporary directory, by its name below the scratch.
        private void Record(string done, string path)
        {
            var below = System.Text.RegularExpressions.Regex.Replace(
                Path.GetRelativePath(root ?? TemporaryDirectory, path).Replace('\\', '/').TrimEnd('/'),
                "-[0-9a-f]{32}(?![0-9a-f])",
                "-*");

            if (root is not null)
            {
                if (below != ".." && !below.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(below))
                {
                    Add(done, below);
                }

                return;
            }

            var slash = below.IndexOf('/', StringComparison.Ordinal);
            var top = slash < 0 ? below : below[..slash];

            if (top.StartsWith(ScratchDirectory.Prefix + "git-", StringComparison.Ordinal))
            {
                Add(done, slash < 0 ? "." : below[(slash + 1)..]);
            }
        }

        private void Add(string done, string below)
        {
            lock (Done)
            {
                Done.Add((done, below));
                InOrder.Add((done, below));
            }
        }
    }

    /// <summary>
    /// Where the run that requires no filter ends badly, git may have stopped part way through a file it wrote: what it
    /// wrote is written again, alone and whole, and each file that ended well is handed over as the work tree would hold
    /// it, the others said.
    /// </summary>
    [Fact]
    public async Task FilesCheckedOutTogetherThatARunEndingBadlyCutPartWay_AreWrittenAgainWhole()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        File.AppendAllText(temp.Combine(".gitattributes"), "*.upper filter=cap\n");
        await harness.RunGitAsync(temp.Path, ["config", "filter.cap.smudge", "case %f in *bad*) exit 1 ;; esac; tr a-z A-Z # in capitals"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "filter.cap.required", "yes"], cancellationToken);
        var cutting = new CutPartWay(harness.ProcessRunner, checkout: 2, "a.txt");
        var git = new GitClient(cutting, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);
        (string, string)[] files = [("deep/0 bad.upper", blob), ("a.txt", blob), ("a.upper", blob)];

        var (held, why) = await CheckedOutTogetherAsync(git, temp.Path, files, cancellationToken);

        Assert.Equal(["a.txt: one\r\ntwo\r\n", "a.upper: ONE\nTWO\n"], held);
        Assert.Equal(["deep/0 bad.upper: its filter 'cap' failed on it"], why);
        Assert.Equal(3, cutting.CheckOuts);
    }

    /// <summary>
    /// Where a filter git requires serves every file by one process, as a large file store's does, each file it fails on is
    /// told by what git writes without it: it is said, as is one the filter leaves as git stores it, which looks the same,
    /// and every other is checked out through the filter. Where none fails, none is told apart, and each is checked out.
    /// </summary>
    [Fact]
    public async Task FilesCheckedOutTogetherThatOneProcessOfAFilterServes_AreToldApart_WhereItFailsOnOne()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        File.WriteAllText(temp.Combine("numbers"), "1\n");
        File.AppendAllText(temp.Combine(".gitattributes"), "*.served filter=served\n");
        var numbers = (await harness.RunGitAsync(temp.Path, ["hash-object", "-w", "numbers"], cancellationToken)).StandardOutput.Trim();
        var program = TestHost.AssemblyProgram.Replace('\\', '/');
        _ = await harness.RunGitAsync(temp.Path, ["config", "filter.served.process", $"{TestHost.ChildModeVariable}=git-filter '{program}' bad"], cancellationToken);
        _ = await harness.RunGitAsync(temp.Path, ["config", "filter.served.required", "true"], cancellationToken);
        var processes = new CountingProcesses(harness.ProcessRunner);
        var files = new RecordsScratch(harness.FileSystem);
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), fileSystem: files, localVariables: harness.LocalVariables);
        (string, string)[] good = [("a.txt", blob), ("a.served", blob), ("numbers.served", numbers), ("z.served", blob)];

        var (held, why) = await CheckedOutTogetherAsync(git, temp.Path, good, cancellationToken);

        Assert.Equal(["a.txt: one\r\ntwo\r\n", "a.served: ONE\nTWO\n", "numbers.served: 1\n", "z.served: ONE\nTWO\n"], held);
        Assert.Empty(why);
        Assert.Equal(2, processes.Started.Count);

        // Each file of a checkout that ended well looked for through the file system (GitClient.CheckOutEachAsync).
        Assert.Contains(("FileExists", "checked-out-*/z.served"), files.Done);

        (held, why) = await CheckedOutTogetherAsync(git, temp.Path, [("bad.served", blob), .. good], cancellationToken);

        Assert.Equal(["a.txt: one\r\ntwo\r\n", "a.served: ONE\nTWO\n", "z.served: ONE\nTWO\n"], held);
        Assert.Equal(
            [
                "bad.served: its filter 'served' failed on it, or left it as git stores it, and the two cannot be told apart",
                "numbers.served: its filter 'served' failed on it, or left it as git stores it, and the two cannot be told apart",
            ],
            why);
        Assert.Equal(
            ["update-index", "checkout-index", "check-attr", "config", "config", "checkout-index", "checkout-index"],
            processes.Started.Skip(2).Select(started => CountingProcesses.Named(started)["git ".Length..]));

        // Each checkout's directory made, each file looked for in it, and what the filter wrote held to what git writes
        // without it read, through the file system (GitClient.CheckOutEachAsync).
        Assert.Superset(
            new HashSet<(string, string)> { ("CreateDirectory", "checked-out-*"), ("FileExists", "checked-out-*/bad.served"), ("OpenRead", "checked-out-*/bad.served") },
            files.Done);
    }

    /// <summary>
    /// A file whose blob is not there and one a filter git requires fails on are each said, with its own reason, and every
    /// other is handed over, through that filter too: what git wrote beside the one it could not is written again without it.
    /// </summary>
    [Fact]
    public async Task FilesCheckedOutTogether_OneMissingAndOneItsFilterFailsOn_AreBothSaid_AndEveryOtherIsHandedOver()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var blob = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        File.AppendAllText(temp.Combine(".gitattributes"), "*.upper filter=upper\n");
        _ = await harness.RunGitAsync(temp.Path, ["config", "filter.upper.smudge", "case %f in *bad*) exit 1 ;; esac; tr a-z A-Z"], cancellationToken);
        _ = await harness.RunGitAsync(temp.Path, ["config", "filter.upper.required", "true"], cancellationToken);

        var (held, why) = await CheckedOutTogetherAsync(
            harness.GitClient,
            temp.Path,
            [("a.upper", blob), ("missing.upper", new string('1', blob.Length)), ("bad.upper", blob), ("z.upper", blob), ("z.txt", blob)],
            cancellationToken);

        Assert.Equal(["a.upper: ONE\nTWO\n", "z.upper: ONE\nTWO\n", "z.txt: one\r\ntwo\r\n"], held);
        Assert.Equal(2, why.Count);
        Assert.StartsWith("missing.upper: git wrote no 'missing.upper': ", why[0], StringComparison.Ordinal);
        Assert.Equal("bad.upper: its filter 'upper' failed on it", why[1]);
    }

    /// <summary>
    /// What <paramref name="git"/> checks out of <paramref name="files"/> together, in their order: each it handed over with
    /// what it holds, and each it did not with why.
    /// </summary>
    private static Task<(IReadOnlyList<string> Held, IReadOnlyList<string> Why)> CheckedOutTogetherAsync(
        IGitClient git,
        string repository,
        IReadOnlyList<(string Path, string Blob)> files,
        CancellationToken cancellationToken)
        => git.CheckedOutTogetherAsync<(IReadOnlyList<string>, IReadOnlyList<string>)>(
            repository,
            files,
            (written, unwritten) => Task.FromResult<(IReadOnlyList<string>, IReadOnlyList<string>)>((
                [.. files.Where(file => !unwritten.ContainsKey(file.Path)).Select(file => $"{file.Path}: {Text(File.ReadAllBytes(Path.Combine(written, file.Path)))}")],
                [.. files.Where(file => unwritten.ContainsKey(file.Path)).Select(file => $"{file.Path}: {unwritten[file.Path]}")])),
            cancellationToken);

    /// <summary>Runs every program through <paramref name="inner"/>, and leaves what it wrote of each file named <paramref name="name"/> unwritten.</summary>
    private sealed class NotWriting(IProcessRunner inner, string name) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            const string Prefix = "--prefix=";
            var ended = await inner.RunAsync(request, cancellationToken);

            if (request.Arguments.FirstOrDefault(argument => argument.StartsWith(Prefix, StringComparison.Ordinal)) is { } prefix)
            {
                foreach (var file in Directory.EnumerateFiles(prefix[Prefix.Length..], name, SearchOption.AllDirectories).ToList())
                {
                    File.Delete(file);
                }
            }

            return ended;
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// A read-only file git is handed a copy of in a question's scratch is copied there with its attributes, read-only as
    /// Windows' own copy keeps it, and the scratch is removed whole once the question is answered, the read-only copy with
    /// it - nothing left under where scratches are made, which a removal that failed would leave, said to no one. Red where
    /// a removal leaves a read-only file in place (WindowsHeld's removal, by FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE).
    /// </summary>
    [Fact]
    public async Task AReadOnlyFileGitIsHandedACopyOf_LeavesNoScratchBehind()
    {
        using var temp = new TempDirectory();
        using var scratches = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        var edited = temp.WriteFile("a.txt", "one\r\nread only\r\n");
        File.SetAttributes(edited, File.GetAttributes(edited) | FileAttributes.ReadOnly);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: new ScratchUnder(harness.FileSystem, scratches.Path), localVariables: harness.LocalVariables);

        try
        {
            var staged = await git.ReadStagedAsync(temp.Path, "a.txt", [new GitContent.File(edited)], cancellationToken);

            Assert.Equal(["one\nread only\n"], staged.Select(Text));
            Assert.Empty(Directory.EnumerateFileSystemEntries(scratches.Path));
        }
        finally
        {
            File.SetAttributes(edited, FileAttributes.Normal);
        }
    }

    /// <summary>A file system whose temporary directory is <paramref name="under"/>, a directory of the test's own.</summary>
    private sealed class ScratchUnder(DssHarness.Core.FileSystem.IFileSystem inner, string under) : PassThroughFileSystem(inner)
    {
        public override string TemporaryDirectory => under;
    }

    /// <summary>
    /// Runs every program through <paramref name="inner"/>. The <paramref name="checkout"/>th checkout of files, once it
    /// has run, is answered as one that ended badly, with the file <paramref name="cut"/> left as a write cut part way
    /// would leave it.
    /// </summary>
    private sealed class CutPartWay(IProcessRunner inner, int checkout, string cut) : IProcessRunner
    {
        private int _checkouts;

        /// <summary>How many checkouts of files were started.</summary>
        public int CheckOuts => _checkouts;

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var ended = await inner.RunAsync(request, cancellationToken);

            if (!request.Arguments.Contains("checkout-index", StringComparer.Ordinal))
            {
                return ended;
            }

            _checkouts++;

            if (_checkouts != checkout)
            {
                return ended;
            }

            const string Prefix = "--prefix=";
            var written = Path.Combine(request.Arguments.First(argument => argument.StartsWith(Prefix, StringComparison.Ordinal))[Prefix.Length..], cut);

            using (var file = new FileStream(written, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                file.SetLength(1);
            }

            return ended with { ExitCode = 1, StandardError = "the disk is full" };
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// A linked worktree keeps its objects in the repository it belongs to, not under itself: read from inside one, the
    /// repository's objects are still found beside the directory of the question's own, and still not written.
    /// </summary>
    [Fact]
    public async Task FromInsideALinkedWorktree_AFileIsStillReadAsGitWouldStoreIt_AndTheRepositoryIsNotWritten()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var committed = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        var linked = elsewhere.Combine("linked");
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", linked], cancellationToken);
        File.WriteAllText(Path.Combine(linked, "a.txt"), "one\r\nchanged in the worktree\r\n");
        var objects = ObjectFiles(temp.Path);

        var staged = await harness.GitClient.ReadStagedAsync(
            linked,
            "a.txt",
            [new GitContent.Blob(committed), new GitContent.File(Path.Combine(linked, "a.txt"))],
            cancellationToken);
        var checkedOut = await harness.GitClient.ReadCheckedOutAsync(linked, "a.txt", staged[1], cancellationToken);

        Assert.Equal(["one\ntwo\n", "one\nchanged in the worktree\n"], staged.Select(Text));
        Assert.Equal("one\r\nchanged in the worktree\r\n", Text(checkedOut));
        Assert.Equal(objects, ObjectFiles(temp.Path));
    }

    /// <summary>
    /// git reads its other object directories from one variable, as a list parted by a colon - a semicolon on Windows -
    /// and a repository may sit under a directory whose name holds that character: its objects are still read.
    /// </summary>
    [Fact]
    public async Task ARepositoryWhosePathHoldsTheCharacterThatPartsGitsListOfObjectDirectories_IsStillRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var repository = Directory.CreateDirectory(temp.Combine(OperatingSystem.IsWindows() ? "one;two" : "one:two \"quoted\"")).FullName;
        var committed = await CommitCheckedOutWithCrlfAsync(harness, repository, cancellationToken);

        var staged = await harness.GitClient.ReadStagedAsync(repository, "a.txt", [new GitContent.Blob(committed), new GitContent.Bytes(Utf8("in hand\r\n"))], cancellationToken);

        Assert.Equal(["one\ntwo\n", "in hand\n"], staged.Select(Text));
    }

    [Fact]
    public async Task ThreeVersions_MergeClean_WhereTheTwoSidesChangedDifferentLines_AndTheMergedBytesAreGits()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        // A byte that is no UTF-8 among them: what is merged is bytes, carried as they are.
        byte[] Version(string first, string last) => [.. Utf8($"{first}\ntwo\ncaf"), 0xE9, .. Utf8($"\nfour\nfive\nsix\n{last}\n")];

        var (merge, merged) = await MergedAsync(Version("one", "seven"), Version("ONE", "seven"), Version("one", "SEVEN"), cancellationToken);

        Assert.True(merge.IsClean);
        Assert.Equal(Version("ONE", "SEVEN"), merged);
        Assert.Equal(0, merge.Conflicts);
        Assert.Empty(merge.Shown);
        Assert.Null(merge.NotMerged);

        // git's own, run by hand on the same three.
        File.WriteAllBytes(temp.Combine("a"), Version("one", "seven"));
        File.WriteAllBytes(temp.Combine("o"), Version("ONE", "seven"));
        File.WriteAllBytes(temp.Combine("t"), Version("one", "SEVEN"));
        await harness.RunGitAsync(temp.Path, ["merge-file", "o", "a", "t"], cancellationToken);

        Assert.Equal(File.ReadAllBytes(temp.Combine("o")), merged);
    }

    [Fact]
    public async Task TwoSidesThatChangedOneLineDifferently_AreAConflict_Counted_AndShownWithBothVersionsAndWhatBothHeld()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        static byte[] Version(string second, string eighth) => Utf8($"one\n{second}\nthree\nfour\nfive\nsix\nseven\n{eighth}\nnine\n");

        var (merge, merged) = await MergedAsync(Version("two", "eight"), Version("OURS", "eight of ours"), Version("THEIRS", "eight of theirs"), cancellationToken);

        Assert.False(merge.IsClean);
        Assert.Null(merge.Blob);
        Assert.Null(merged);
        Assert.Null(merge.NotMerged);
        Assert.Equal(2, merge.Conflicts);
        Assert.Equal("2 place(s)", merge.ConflictsSaid);
        Assert.Equal(
            [
                "<<<<<<< the main tree", "OURS", "||||||| what both held", "two", "=======", "THEIRS", ">>>>>>> the agent",
                "<<<<<<< the main tree", "eight of ours", "||||||| what both held", "eight", "=======", "eight of theirs", ">>>>>>> the agent",
            ],
            merge.Shown);
    }

    [Fact]
    public async Task AChangeBothSidesMadeAlike_MergesClean_Once()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var (merge, merged) = await MergedAsync(Utf8("one\ntwo\nthree\n"), Utf8("one\nBOTH\nthree\n"), Utf8("one\nBOTH\nthree\n"), cancellationToken);

        Assert.True(merge.IsClean);
        Assert.Equal("one\nBOTH\nthree\n", Text(merged));

        // Counted for each side, since each made it.
        Assert.Equal((1, 1), (merge.OursHunks, merge.TheirsHunks));
    }

    /// <summary>
    /// A file may hold a line that reads as a conflict's marker - a document about merging does. The markers of its merge
    /// are made longer than any such line, so the line is merged like any other and never taken for a conflict.
    /// </summary>
    [Fact]
    public async Task AFileHoldingALineOfSevenOpeningMarks_IsStillMerged_AndItsLineIsNotShownAsAConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        static byte[] Version(string first, string fifth) => Utf8($"{first}\n<<<<<<< not a marker\n=======\n>>>>>>> nor this\n{fifth}\nsix\n");

        var (clean, merged) = await MergedAsync(Version("one", "five"), Version("ONE", "five"), Version("one", "FIVE"), cancellationToken);

        Assert.True(clean.IsClean);
        Assert.Equal(Version("ONE", "FIVE"), merged);

        var (conflict, _) = await MergedAsync(Version("one", "five"), Version("one", "OURS"), Version("one", "THEIRS"), cancellationToken);

        Assert.Equal(1, conflict.Conflicts);
        Assert.Equal(
            ["<<<<<<<< the main tree", "OURS", "|||||||| what both held", "five", "========", "THEIRS", ">>>>>>>> the agent"],
            conflict.Shown);
    }

    /// <summary>
    /// Each of a conflict's marks alone, beginning a line of a file, makes the markers longer than it: a line of any one
    /// of them would read as the marker made of it.
    /// </summary>
    [Theory]
    [InlineData('<')]
    [InlineData('=')]
    [InlineData('>')]
    [InlineData('|')]
    public async Task ALineOfSevenOfAnyOneMark_MakesTheMarkersLonger(char mark)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        byte[] Version(string fifth) => Utf8($"one\n{new string(mark, 7)} not a marker\nthree\nfour\n{fifth}\nsix\n");

        var (conflict, _) = await MergedAsync(Version("five"), Version("OURS"), Version("THEIRS"), cancellationToken);

        Assert.Equal(1, conflict.Conflicts);
        Assert.Equal(
            ["<<<<<<<< the main tree", "OURS", "|||||||| what both held", "five", "========", "THEIRS", ">>>>>>>> the agent"],
            conflict.Shown);
    }

    [Fact]
    public async Task ABinaryFile_IsNotMerged_InGitsWords_AndIsNotAnErrorOfTheQuestion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        static byte[] Version(byte changed) => [0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, changed, 0x00, 0x0A, 0xFF];

        var (merge, _) = await MergedAsync(Version(1), Version(2), Version(3), cancellationToken);

        Assert.False(merge.IsClean);
        Assert.Equal(0, merge.Conflicts);
        Assert.Empty(merge.Shown);
        Assert.False(string.IsNullOrWhiteSpace(merge.NotMerged), "git's reason was not kept.");
    }

    /// <summary>
    /// Conflicts are counted by their markers, never by git's exit code, which cuts its count at 127: eight hundred are
    /// eight hundred, and every one is shown whole, the last as the first. Red where the count is git's code, or where
    /// only the first few are shown.
    /// </summary>
    [Fact]
    public async Task EightHundredConflicts_AreCountedByTheirMarkers_AndEveryOneIsShownWhole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Eight hundred lines the two sides changed differently, each among lines neither changed.
        static byte[] Version(string changed)
            => Utf8(string.Concat(Enumerable.Range(0, 800).Select(at => $"kept {at} a\nkept {at} b\nkept {at} c\nkept {at} d\n{changed} {at}\n")));

        var (merge, _) = await MergedAsync(Version("line"), Version("ours"), Version("theirs"), cancellationToken);

        Assert.False(merge.IsClean);
        Assert.Equal(800, merge.Conflicts);
        Assert.Equal("800 place(s)", merge.ConflictsSaid);
        Assert.Equal(800 * 7, merge.Shown.Count);
        Assert.Equal(["<<<<<<< the main tree", "ours 5", "||||||| what both held", "line 5", "=======", "theirs 5", ">>>>>>> the agent"], merge.Shown.Skip(35).Take(7));
        Assert.Equal(["<<<<<<< the main tree", "ours 799", "||||||| what both held", "line 799", "=======", "theirs 799", ">>>>>>> the agent"], merge.Shown.TakeLast(7));
    }

    /// <summary>
    /// The change a commit made to a file is told the same by a comparison and by a history's walk, however the person's
    /// configuration has git write one: of a text by its lines, wherever they stand; of a binary file by its blobs; of a file
    /// whose name is no plain text, whose type changed or whose mode did, and of an empty one.
    /// </summary>
    [Fact]
    public async Task TheChangesOfACommit_AreToldAsItsHistorysAre_WhateverTheConfiguration()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        async Task GitAsync(params string[] arguments) => await harness.RunGitAsync(temp.Path, arguments, cancellationToken);
        async Task<string> HeadAsync() => (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        temp.WriteFile("a.txt", "1\n\n3\n4\n5\n6\n7\n8\n");
        temp.WriteFile("run.sh", "run\n");
        temp.WriteFile("type", "a.txt");
        await harness.CommitAllAsync(temp.Path, "before", cancellationToken);
        var before = await HeadAsync();

        temp.WriteFile("a.txt", "1\n\n3\n4\n5 more\n6\n7\n8\n");
        temp.WriteFile("\u0061\u00e7\u00e3o b.txt", "named\n");
        temp.WriteFile("empty", string.Empty);
        File.WriteAllBytes(Path.Combine(temp.Path, "binary"), [0, 1, 2]);
        await GitAsync("add", ".");
        await GitAsync("update-index", "--chmod=+x", "run.sh");
        var link = (await harness.RunGitAsync(temp.Path, ["rev-parse", ":type"], cancellationToken)).StandardOutput.Trim();
        await GitAsync("update-index", "--cacheinfo", $"120000,{link},type");
        await GitAsync("commit", "--quiet", "--message", "after");
        var after = await HeadAsync();

        foreach (var (key, value) in new[] { ("diff.context", "0"), ("diff.noprefix", "true"), ("diff.mnemonicPrefix", "true"), ("diff.algorithm", "patience"), ("diff.renames", "copies"), ("diff.suppressBlankEmpty", "true"), ("log.showSignature", "true"), ("color.ui", "always") })
        {
            await GitAsync("config", key, value);
        }

        var changed = await harness.GitClient.ListFilePatchesAsync(temp.Path, [(after, null), (after, before), (before, after)], cancellationToken);
        string[] names = ["a.txt", "\u0061\u00e7\u00e3o b.txt", "binary", "empty", "run.sh", "type"];

        Assert.Equal(names.Order(StringComparer.Ordinal), changed[0].Select(file => file.Path.Text).Order(StringComparer.Ordinal));
        Assert.Equal(changed[0].SelectMany(file => file.Patches), changed[1].SelectMany(file => file.Patches));
        Assert.Equal(2, Assert.Single(changed[0], file => file.Kind == 'T').Patches.Count);
        Assert.Equal(("100644", "100755"), changed[0].Where(file => file.Path.Text == "run.sh").Select(file => (file.ModeBefore, file.ModeAfter)).Single());

        var walked = await harness.GitClient.ListPatchesAsync(temp.Path, after, [before], names, cancellationToken);

        Assert.Equal(changed[0].SelectMany(file => file.Patches).Order(StringComparer.Ordinal), walked.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(changed[2].SelectMany(file => file.Patches), walked.Contains);
        Assert.Single(await harness.GitClient.ListPatchesAsync(temp.Path, after, [before], ["binary"], cancellationToken));
        Assert.Empty(await harness.GitClient.ListPatchesAsync(temp.Path, after, [after], names, cancellationToken));

        // Asked of one git with the commit compared with another first, each is told against its own.
        await GitAsync("commit", "--quiet", "--allow-empty", "--message", "empty");
        var empty = await HeadAsync();
        var mixed = await harness.GitClient.ListFilePatchesAsync(temp.Path, [(empty, before), (empty, null), (after, empty), (after, null)], cancellationToken);

        Assert.Equal([names.Length, 0, 0, names.Length], mixed.Select(files => files.Count));

        // The same lines changed lower in the file are the same change; another binary file is another.
        await GitAsync("checkout", "--quiet", "--force", "--detach", before);
        temp.WriteFile("a.txt", "0\n0\n0\n0\n0\n1\n\n3\n4\n5\n6\n7\n8\n");
        await harness.CommitAllAsync(temp.Path, "above", cancellationToken);
        var above = await HeadAsync();
        temp.WriteFile("a.txt", "0\n0\n0\n0\n0\n1\n\n3\n4\n5 more\n6\n7\n8\n");
        File.WriteAllBytes(Path.Combine(temp.Path, "binary"), [0, 1, 3]);
        await harness.CommitAllAsync(temp.Path, "beside", cancellationToken);
        var beside = await harness.GitClient.ListPatchesAsync(temp.Path, await HeadAsync(), [above], names, cancellationToken);

        Assert.Equal(["a.txt"], changed[0].Where(file => file.Patches.All(beside.Contains)).Select(file => file.Path.Text));
    }

    /// <summary>
    /// The commits no ref reaches are told with what they were made on, however many are asked for: more ids than any command
    /// line holds, most of them of no object there.
    /// </summary>
    [Fact]
    public async Task TheCommitsBeyondEveryRef_AreListed_HoweverManyAreAskedFor()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("a.txt", "a");
        await harness.CommitAllAsync(temp.Path, "kept", cancellationToken);
        var kept = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("a.txt", "b");
        await harness.CommitAllAsync(temp.Path, "left", cancellationToken);
        var left = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["reset", "--quiet", "--hard", kept], cancellationToken);

        var listed = await harness.GitClient.ListBeyondEveryRefAsync(
            temp.Path,
            [.. Enumerable.Range(1, 2000).Select(at => at.ToString("x40", System.Globalization.CultureInfo.InvariantCulture)), left, kept],
            [],
            cancellationToken);

        var only = Assert.Single(listed);
        Assert.Equal((left, kept), (only.Id, Assert.Single(only.Parents)));

        // One a ref of the repository it borrows from names is kept, with all it reaches.
        Assert.Empty(await harness.GitClient.ListBeyondEveryRefAsync(temp.Path, [left], [left], cancellationToken));
        Assert.Equal((1, 0), (
            await harness.GitClient.CountCommitsAsync(temp.Path, [left, "--not", "--all"], cancellationToken),
            await harness.GitClient.CountCommitsAsync(temp.Path, [left], cancellationToken, [left])));

        // One the repository holds no object of, as it borrows none, keeps nothing of it and ends no question.
        Assert.Equal(
            await harness.GitClient.CountCommitsAsync(temp.Path, [left], cancellationToken),
            await harness.GitClient.CountCommitsAsync(temp.Path, [left], cancellationToken, [new string('1', 40)]));
    }

    /// <summary>A conflict of any length is shown whole: fifty lines of one side, every one of them. Red where its lines are cut.</summary>
    [Fact]
    public async Task AConflictOfFiftyLines_IsShownWhole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        static byte[] Version(string changed, int lines) => Utf8("first\n" + string.Concat(Enumerable.Range(0, lines).Select(at => $"{changed} {at}\n")) + "last\n");

        var (merge, _) = await MergedAsync(Version("line", 1), Version("ours", 50), Version("theirs", 2), cancellationToken);

        // Opening marker, fifty of ours, the marker of what both held, its one line, the divider, two of theirs, the closing marker.
        Assert.Equal(1, merge.Conflicts);
        Assert.Equal(1 + 50 + 1 + 1 + 1 + 2 + 1, merge.Shown.Count);
        Assert.Equal("<<<<<<< the main tree", merge.Shown[0]);
        Assert.Equal("ours 49", merge.Shown[50]);
        Assert.Equal(">>>>>>> the agent", merge.Shown[^1]);
    }

    [Fact]
    public async Task TheHunksOfEachSide_AreCountedAsGitCountsThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        static byte[] Version(params int[] changed)
            => Utf8(string.Concat(Enumerable.Range(1, 30).Select(line => changed.Contains(line) ? $"CHANGED {line}\n" : $"line {line}\n")));

        // Ours: two runs of changed lines. Theirs: three, one of them two lines long.
        var (merge, merged) = await MergedAsync(Version(), Version(2, 10), Version(16, 17, 22, 29), cancellationToken);

        Assert.True(merge.IsClean);
        Assert.Equal(Version(2, 10, 16, 17, 22, 29), merged);
        Assert.Equal((2, 3), (merge.OursHunks, merge.TheirsHunks));
    }

    [Fact]
    public async Task TheHistoryOfAPath_ListsEachVersionWithItsCommit_NewestFirst_StopsAtItsBound_AndSaysItStopped()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        async Task<string> CommitAsync(string file, string content)
        {
            temp.WriteFile(file, content);
            await harness.CommitAllAsync(temp.Path, $"{file}: {content}", cancellationToken);

            return (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        }

        async Task<string> BlobAsync(string commit, string file)
            => (await harness.RunGitAsync(temp.Path, ["rev-parse", $"{commit}:{file}"], cancellationToken)).StandardOutput.Trim();

        var first = await CommitAsync("a.txt", "first");
        var other = await CommitAsync("b.txt", "another file");
        await CommitAsync("unrelated.txt", "neither of them");
        var second = await CommitAsync("a.txt", "second");
        var third = await CommitAsync("a.txt", "third");
        var again = await CommitAsync("a.txt", "first");

        var whole = await harness.GitClient.ListHeldInHistoryAsync(temp.Path, "HEAD", ["a.txt", "b.txt", "never.txt"], cancellationToken);

        Assert.Equal(5, whole.Commits);

        // The commit that changed only the other file holds the first version too, and is no version of its own: each run
        // is named by its newest commit - for b.txt, the commit that changed a.txt alone and holds its blob as it stood.
        Assert.Equal(
            [
                new GitHeldAt(again, await BlobAsync(first, "a.txt")),
                new GitHeldAt(third, await BlobAsync(third, "a.txt")),
                new GitHeldAt(second, await BlobAsync(second, "a.txt")),
                new GitHeldAt(other, await BlobAsync(first, "a.txt")),
            ],
            whole.Held["a.txt"]);
        Assert.Equal([new GitHeldAt(again, await BlobAsync(other, "b.txt"))], whole.Held["b.txt"]);
        Assert.Empty(whole.Held["never.txt"]);
    }

    /// <summary>
    /// A merge that kept its own side of a file dropped what the other side held there, and that version was still the
    /// history's: an agent seeded from the other side holds it. Walked as git walks by default, only the side taken is
    /// followed and the version is never found.
    /// </summary>
    [Fact]
    public async Task AVersionAMergeDropped_IsStillListed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("a.txt", "what the main side holds");
        await harness.CommitAllAsync(temp.Path, "a file", cancellationToken);
        var main = (await harness.RunGitAsync(temp.Path, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken)).StandardOutput.Trim();

        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "-b", "side"], cancellationToken);
        temp.WriteFile("a.txt", "what the other side held");
        await harness.CommitAllAsync(temp.Path, "the other side's version", cancellationToken);
        var dropped = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        var droppedBlob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:a.txt"], cancellationToken)).StandardOutput.Trim();

        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", main], cancellationToken);
        temp.WriteFile("other.txt", "something else");
        await harness.CommitAllAsync(temp.Path, "another file on the main side", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["merge", "--quiet", "-s", "ours", "-m", "the other side merged, its file dropped", "side"], cancellationToken);

        var history = await harness.GitClient.ListHeldInHistoryAsync(temp.Path, "HEAD", ["a.txt"], cancellationToken);

        Assert.Contains(new GitHeldAt(dropped, droppedBlob), history.Held["a.txt"]);
    }

    /// <summary>
    /// A path is the path it names, never a pattern: the history of <c>[id].tsx</c> - a name a web project's routes use -
    /// is the commits that changed that file, and not those that changed <c>i.tsx</c> or <c>d.tsx</c> beside it.
    /// </summary>
    [Fact]
    public async Task TheHistoryOfAPathThatReadsAsAPattern_IsTheHistoryOfThatPathAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("[id].tsx", "the route");
        await harness.CommitAllAsync(temp.Path, "a route", cancellationToken);
        var made = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        var blob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:[id].tsx"], cancellationToken)).StandardOutput.Trim();

        foreach (var (file, content) in new[] { ("i.tsx", "one"), ("d.tsx", "two"), ("i.tsx", "three") })
        {
            temp.WriteFile(file, content);
            await harness.CommitAllAsync(temp.Path, $"{file}: {content}", cancellationToken);
        }

        var history = await harness.GitClient.ListHeldInHistoryAsync(temp.Path, "HEAD", ["[id].tsx"], cancellationToken);

        Assert.Equal(1, history.Commits);
        Assert.Equal([new GitHeldAt(made, blob)], history.Held["[id].tsx"]);
    }

    /// <summary>
    /// A path holding a line break - which git allows, and no line of git's input can carry - has its history read too:
    /// named to the walk as an argument, and read from each commit apart, beside a path read the usual way.
    /// </summary>
    [Fact]
    public async Task TheHistoryOfAPathHoldingALineBreak_IsRead_BesideAnotherPaths()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "git for Windows refuses a name holding a line break.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        const string Wrapped = "docs/line\nbreak.md";

        async Task<string> CommitAsync(string message)
        {
            await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", message], cancellationToken);

            return (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        }

        async Task<string> BlobAsync(string commit)
            => (await harness.RunGitAsync(temp.Path, ["rev-parse", $"{commit}:{Wrapped}"], cancellationToken)).StandardOutput.Trim();

        await harness.StageAsync(temp.Path, "\"docs/line\\nbreak.md\"", "first\n", cancellationToken);
        var first = await CommitAsync("a wrapped name");
        await harness.StageAsync(temp.Path, "\"plain.md\"", "beside it\n", cancellationToken);
        var plain = await CommitAsync("another file");
        await harness.StageAsync(temp.Path, "\"docs/line\\nbreak.md\"", "second\n", cancellationToken);
        var second = await CommitAsync("the wrapped name changed");

        var history = await harness.GitClient.ListHeldInHistoryAsync(temp.Path, "HEAD", [Wrapped, "plain.md"], cancellationToken);

        Assert.Equal(2, history.Commits);
        Assert.Equal([new GitHeldAt(second, await BlobAsync(second)), new GitHeldAt(first, await BlobAsync(first))], history.Held[Wrapped]);
        Assert.Equal(
            [new GitHeldAt(plain, (await harness.RunGitAsync(temp.Path, ["rev-parse", $"{plain}:plain.md"], cancellationToken)).StandardOutput.Trim())],
            history.Held["plain.md"]);
    }

    [Fact]
    public async Task TheEntriesOfACommit_AreListedForThePathsAskedAlone_EachWithItsMode()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("plain.txt", "a file");
        temp.WriteFile("run.sh", "#!/bin/sh\n");
        temp.WriteFile("[ab].txt", "a name that reads as a pattern");
        temp.WriteFile("a.txt", "what the pattern would match");
        temp.WriteFile(Path.Combine("dir", "inner.txt"), "inside a directory");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], cancellationToken);

        // Set in the index, so the commit holds them on a file system that keeps no such bit and makes no such link.
        await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=+x", "run.sh"], cancellationToken);
        var target = (await harness.RunGitAsync(temp.Path, ["rev-parse", ":plain.txt"], cancellationToken)).StandardOutput.Trim();
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"120000,{target},link"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "entries of every kind"], cancellationToken);
        var commit = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();

        var entries = await harness.GitClient.ListEntriesAtAsync(
            temp.Path,
            commit,
            ["plain.txt", "run.sh", "[ab].txt", "dir", "dir/inner.txt", "link", "absent.txt"],
            cancellationToken);

        Assert.Equal(["[ab].txt", "dir", "dir/inner.txt", "link", "plain.txt", "run.sh"], entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new GitEntry("100644", "blob", target), entries["plain.txt"]);
        Assert.True(entries["plain.txt"] is { IsBlob: true, IsExecutable: false, IsLink: false });
        Assert.True(entries["run.sh"] is { IsBlob: true, IsExecutable: true, IsLink: false });
        Assert.True(entries["link"] is { IsBlob: true, IsExecutable: false, IsLink: true });
        Assert.True(entries["dir"] is { IsBlob: false, Type: "tree" });
        Assert.True(entries["dir/inner.txt"].IsBlob);
        Assert.Empty(await harness.GitClient.ListEntriesAtAsync(temp.Path, commit, [], cancellationToken));
    }

    [Fact]
    public async Task TheBlobAFileWouldBeStoredAs_IsNamedWithoutStoringIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var committed = await CommitCheckedOutWithCrlfAsync(harness, temp.Path, cancellationToken);
        temp.WriteFile("new.txt", "one\r\ntwo\r\n");
        temp.WriteFile("other.txt", "something else\r\n");
        var objects = ObjectFiles(temp.Path);

        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, ["other.txt", "a.txt", "new.txt"], cancellationToken);

        // The file as checked out and one new to the tree with the same lines are the blob the commit holds.
        Assert.Equal(3, ids.Count);
        Assert.NotEqual(committed, ids[0]);
        Assert.Equal([committed, committed], ids.Skip(1));
        Assert.Equal(objects, ObjectFiles(temp.Path));
        Assert.Empty(await harness.GitClient.ListStagedIdsAsync(temp.Path, [], cancellationToken));
    }

    /// <summary>
    /// A repository that converts line endings on their way in - <c>core.autocrlf</c>, Git for Windows' default, or a
    /// <c>* text=auto</c> attribute - holding <c>crlf.txt</c> committed with carriage returns and <c>lf.txt</c> without
    /// them, both committed before it converted anything.
    /// </summary>
    private static async Task CommitBeforeConvertingAsync(HarnessFactory harness, string repository, string converting, CancellationToken cancellationToken)
    {
        await harness.InitializeGitRepositoryAsync(repository, cancellationToken);
        File.WriteAllText(Path.Combine(repository, "crlf.txt"), "one\r\ntwo\r\n");
        File.WriteAllText(Path.Combine(repository, "lf.txt"), "one\ntwo\n");
        await harness.RunGitAsync(repository, ["-c", "core.autocrlf=false", "add", "crlf.txt", "lf.txt"], cancellationToken);
        await harness.RunGitAsync(repository, ["-c", "core.autocrlf=false", "commit", "-q", "-m", "files committed as they stand"], cancellationToken);

        if (converting == "core.autocrlf")
        {
            await harness.RunGitAsync(repository, ["config", "core.autocrlf", "true"], cancellationToken);
        }
        else
        {
            File.WriteAllText(Path.Combine(repository, ".gitattributes"), "* text=auto\n");
        }
    }

    /// <summary>
    /// The blob named for a file is the one <c>git add</c> records, in either way a repository converts line endings: a
    /// file its index holds with carriage returns keeps them, as git keeps them for a file committed so, while one its
    /// index holds without them, or does not hold at all, is converted. Neither the index nor the objects are written.
    /// (The first was named converted at 0.6.13, a blob git never records.)
    /// </summary>
    [Theory]
    [InlineData("core.autocrlf")]
    [InlineData("text=auto")]
    public async Task TheBlobAFileWouldBeStoredAs_IsTheOneGitAddRecords_ItsCarriageReturnsKeptWhereTheIndexHoldsThem(string converting)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitBeforeConvertingAsync(harness, temp.Path, converting, cancellationToken);
        string[] files = ["crlf.txt", "lf.txt", "new.txt"];

        foreach (var file in files)
        {
            temp.WriteFile(file, "one\r\ntwo\r\nthree\r\n");
        }

        var index = Path.Combine(temp.Path, ".git", "index");
        var indexed = File.ReadAllBytes(index);
        var objects = ObjectFiles(temp.Path);

        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, files, cancellationToken);

        Assert.Equal(indexed, File.ReadAllBytes(index));
        Assert.Equal(objects, ObjectFiles(temp.Path));

        var asTheyStand = await harness.RunGitAsync(temp.Path, ["hash-object", "--no-filters", "crlf.txt"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["add", .. files], cancellationToken);
        var recorded = await harness.RunGitAsync(temp.Path, ["rev-parse", .. files.Select(file => $":{file}")], cancellationToken);

        Assert.Equal(recorded.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), ids);
        Assert.Equal(asTheyStand.StandardOutput.Trim(), ids[0]);
        Assert.NotEqual(ids[0], ids[1]);
        Assert.Equal(ids[1], ids[2]);
    }

    /// <summary>
    /// Each version of a merge is read as <c>git add</c> would store it at the path: where the index holds the path with
    /// carriage returns, a file in place, a file kept elsewhere and bytes in hand all keep theirs, as git keeps them for
    /// a file committed so; where it holds the path without them, the same bytes are converted.
    /// (Converted at 0.6.13, so a merge git makes clean was shown as one conflict over the whole file.)
    /// </summary>
    [Theory]
    [InlineData("core.autocrlf")]
    [InlineData("text=auto")]
    public async Task EachVersionOfAMerge_IsReadAsGitAddWouldStoreIt_ItsCarriageReturnsKeptWhereTheIndexHoldsThem(string converting)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitBeforeConvertingAsync(harness, temp.Path, converting, cancellationToken);
        var committed = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:crlf.txt"], cancellationToken)).StandardOutput.Trim();
        var edited = temp.WriteFile("crlf.txt", "one\r\nedited\r\n");
        var kept = outside.WriteFile("kept", "one\r\nkept\r\n");
        var objects = ObjectFiles(temp.Path);

        var held = await harness.GitClient.ReadStagedAsync(
            temp.Path,
            "crlf.txt",
            [new GitContent.Blob(committed), new GitContent.File(edited), new GitContent.File(kept), new GitContent.Bytes(Utf8("one\r\nin hand\r\n"))],
            cancellationToken);
        var converted = await harness.GitClient.ReadStagedAsync(temp.Path, "lf.txt", [new GitContent.File(kept), new GitContent.Bytes(Utf8("one\r\nin hand\r\n"))], cancellationToken);

        Assert.Equal(["one\r\ntwo\r\n", "one\r\nedited\r\n", "one\r\nkept\r\n", "one\r\nin hand\r\n"], held.Select(Text));
        Assert.Equal(["one\nkept\n", "one\nin hand\n"], converted.Select(Text));
        Assert.Equal(objects, ObjectFiles(temp.Path));

        await harness.RunGitAsync(temp.Path, ["add", "crlf.txt"], cancellationToken);

        Assert.Equal("one\r\nedited\r\n", (await harness.RunGitAsync(temp.Path, ["cat-file", "blob", ":crlf.txt"], cancellationToken)).StandardOutput);
    }

    /// <summary>
    /// Where git keeps a file's carriage returns under a <c>text=auto</c> attribute, every other conversion of its path
    /// still applies, as <c>git add</c> applies it: an <c>ident</c> keyword is collapsed, the line endings kept - for a
    /// file in place and for bytes read as that path alike.
    /// </summary>
    [Fact]
    public async Task AFileWhoseCarriageReturnsGitKeeps_IsStillReadThroughEveryOtherConversionOfItsPath()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitBeforeConvertingAsync(harness, temp.Path, "text=auto", cancellationToken);
        File.AppendAllText(temp.Combine(".gitattributes"), "*.txt ident\n");
        var content = "one\r\n$Id: anything $\r\nthree\r\n";
        temp.WriteFile("crlf.txt", content);

        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, ["crlf.txt"], cancellationToken);
        var read = await harness.GitClient.ReadStagedAsync(temp.Path, "crlf.txt", [new GitContent.Bytes(Utf8(content))], cancellationToken);

        Assert.Equal("one\r\n$Id$\r\nthree\r\n", Text(Assert.Single(read)));

        await harness.RunGitAsync(temp.Path, ["add", "crlf.txt"], cancellationToken);

        Assert.Equal((await harness.RunGitAsync(temp.Path, ["rev-parse", ":crlf.txt"], cancellationToken)).StandardOutput.Trim(), Assert.Single(ids));
    }

    /// <summary>
    /// Telling git how it would store such a file takes <c>--attr-source</c>, which git has from 2.41 on: an older git is
    /// refused before it is asked anything for the file, the refusal naming the version needed and the one installed, never
    /// handed an option it does not know and its failure blamed on the attributes. A git from 2.41 on is asked, however it
    /// names its build, and its version is read once for every question.
    /// </summary>
    [Theory]
    [InlineData("git version 2.40.1", "2.40.1")]
    [InlineData("git version 2.34.1", "2.34.1")]
    [InlineData("git version 2.39.5 (Apple Git-154)", "2.39.5")]
    [InlineData("git version 2.41.0", null)]
    [InlineData("git version 2.47.1.windows.1", null)]
    [InlineData("git version 2.56.GIT", null)]
    public async Task AFileOnlyAttributesDeclaredToGitTellHowToRead_IsReadFromGit241On_AndRefusedBeforeIt(string answer, string? installed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitBeforeConvertingAsync(harness, temp.Path, "text=auto", cancellationToken);
        File.AppendAllText(temp.Combine(".gitattributes"), "*.txt ident\n");
        var content = "one\r\n$Id: anything $\r\nthree\r\n";
        temp.WriteFile("crlf.txt", content);
        var processes = new CountingProcesses(new GitAnsweringItsVersion(harness.ProcessRunner, answer));
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);

        if (installed is not null)
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => git.ListStagedIdsAsync(temp.Path, ["crlf.txt"], cancellationToken));

            Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
            Assert.Equal(
                $"Could not read what the tree holds as git would store it: telling git how it would store 'crlf.txt' takes its "
                    + $"--attr-source, which needs git 2.41 or later, and the git installed is {installed}.",
                refused.Message);
            Assert.DoesNotContain(processes.Started, request => request.Arguments.Any(argument => argument.StartsWith("--attr-source", StringComparison.Ordinal)));
            return;
        }

        var ids = await git.ListStagedIdsAsync(temp.Path, ["crlf.txt"], cancellationToken);
        var read = await git.ReadStagedAsync(temp.Path, "crlf.txt", [new GitContent.Bytes(Utf8(content))], cancellationToken);

        Assert.Equal("one\r\n$Id$\r\nthree\r\n", Text(Assert.Single(read)));
        Assert.Single(processes.Started, request => request.Arguments is ["version"]);

        await harness.RunGitAsync(temp.Path, ["add", "crlf.txt"], cancellationToken);

        Assert.Equal((await harness.RunGitAsync(temp.Path, ["rev-parse", ":crlf.txt"], cancellationToken)).StandardOutput.Trim(), Assert.Single(ids));
    }

    /// <summary>
    /// Where the repository's info/attributes - which outranks any attributes declared to git - says how such a file's line
    /// endings are stored, git cannot be told how it would read it: the question is refused, saying so, never answered with
    /// a blob git would not record.
    /// </summary>
    [Fact]
    public async Task AFileWhoseLineEndingsInfoAttributesDecides_IsRefused_NeverGuessed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await CommitBeforeConvertingAsync(harness, temp.Path, "text=auto", cancellationToken);
        File.Delete(temp.Combine(".gitattributes"));
        temp.WriteFile(".git/info/attributes", "crlf.txt text=auto ident\n");
        temp.WriteFile("crlf.txt", "one\r\n$Id: anything $\r\n");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ListStagedIdsAsync(temp.Path, ["crlf.txt"], cancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            "Could not read what the tree holds as git would store it: the repository's info/attributes decides how 'crlf.txt' is "
                + "stored, and outranks any attributes declared to git, so how git would read it cannot be told.",
            refused.Message);
    }

    /// <summary>
    /// An attribute file the work tree no longer holds is read as <c>git add</c> reads it, from the index: a path its
    /// attributes say is text is converted though the file that says so was deleted.
    /// </summary>
    [Fact]
    public async Task AnAttributeFileOnlyTheIndexHolds_StillSaysHowAFileIsStored()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("sub/.gitattributes", "*.txt text eol=lf\n");
        temp.WriteFile("sub/a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "text, said so in the directory", cancellationToken);
        File.Delete(temp.Combine("sub", ".gitattributes"));
        temp.WriteFile("sub/a.txt", "one\r\ntwo\r\n");

        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, ["sub/a.txt"], cancellationToken);
        var read = await harness.GitClient.ReadStagedAsync(temp.Path, "sub/a.txt", [new GitContent.File(outside.WriteFile("kept", "one\r\nkept\r\n"))], cancellationToken);

        Assert.Equal("one\nkept\n", Text(Assert.Single(read)));

        await harness.RunGitAsync(temp.Path, ["add", "sub/a.txt"], cancellationToken);

        Assert.Equal((await harness.RunGitAsync(temp.Path, ["rev-parse", ":sub/a.txt"], cancellationToken)).StandardOutput.Trim(), Assert.Single(ids));
    }

    /// <summary>
    /// Whether the work tree holds an attribute file as one is the file system's to say, in one look that follows no link:
    /// git is asked what a file's attributes are where that says it is a link, a directory or not there, and where it
    /// cannot say, and not where it says it is a file.
    /// </summary>
    [Theory]
    [InlineData(PathKind.File, false)]
    [InlineData(PathKind.Link, true)]
    [InlineData(PathKind.Directory, true)]
    [InlineData(PathKind.None, true)]
    [InlineData(null, true)]
    public async Task WhetherAnAttributeFileIsThere_IsTheFileSystemsToSay(PathKind? kind, bool asks)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("sub/.gitattributes", "*.txt text eol=lf\n");
        temp.WriteFile("sub/a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "text, said so in the directory", cancellationToken);
        temp.WriteFile("sub/a.txt", "one\r\ntwo\r\n");
        var attributes = temp.Combine("sub", ".gitattributes");
        var processes = new CountingProcesses(harness.ProcessRunner);
        var files = new SaysOf(harness.FileSystem, attributes, () => kind ?? throw new UnauthorizedAccessException("the disk would not say."));
        var git = new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, fileSystem: files);

        var ids = await git.ListStagedIdsAsync(temp.Path, ["sub/a.txt"], cancellationToken);

        await harness.RunGitAsync(temp.Path, ["add", "sub/a.txt"], cancellationToken);
        Assert.Equal((await harness.RunGitAsync(temp.Path, ["rev-parse", ":sub/a.txt"], cancellationToken)).StandardOutput.Trim(), Assert.Single(ids));
        Assert.Equal(asks, processes.Started.Any(request => CountingProcesses.Named(request) == "git check-attr"));
    }

    /// <summary>The real file system, save for what it says is at one path.</summary>
    private sealed class SaysOf(IFileSystem inner, string path, Func<PathKind> kind) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string asked)
            => string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) ? kind() : base.KindOf(asked);
    }

    /// <summary>
    /// A repository that leaves files unexamined - <c>core.ignoreStat</c>, which marks each entry git writes as unchanged -
    /// still has each file read as it stands: the blob named for an edited file is its edit's, never the entry's, and a
    /// file's versions read as git would store them are each its own. (Staged into an index of the question's own, each
    /// was the entry's blob: a stale copy handed over an agent's edit, and two edits merged into neither.)
    /// </summary>
    [Fact]
    public async Task WhereGitIgnoresStat_AnEditedFile_IsStillReadAsItStands()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "core.ignoreStat", "true"], cancellationToken);
        temp.WriteFile("a.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "a file git marks unchanged", cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;
        temp.WriteFile("a.txt", "edited\n");

        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, ["a.txt"], cancellationToken);
        var read = await harness.GitClient.ReadStagedAsync(temp.Path, "a.txt", [new GitContent.Bytes(Utf8("ours\n")), new GitContent.Bytes(Utf8("theirs\n"))], cancellationToken);
        var held = await harness.GitClient.ListHeldAsAtAsync(temp.Path, head, ["a.txt"], cancellationToken);

        Assert.Equal((await harness.RunGitAsync(temp.Path, ["hash-object", "a.txt"], cancellationToken)).StandardOutput.Trim(), Assert.Single(ids));
        Assert.Equal(["ours\n", "theirs\n"], read.Select(Text));
        Assert.Empty(held);
    }

    /// <summary>
    /// A clean filter is run from the work tree's root, as <c>git add</c> runs it, for a version read as the path stores
    /// it as for the file there: one named relative to the root still starts. (Not found where it ran from a tree of the
    /// question's own, and the version read unfiltered.)
    /// </summary>
    [Fact]
    public async Task ACleanFilterNamedFromTheWorkTreesRoot_IsRunForEveryVersionReadAsThePathStoresIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("tools/up.sh", "tr a-z A-Z\n");
        temp.WriteFile(".gitattributes", "*.txt filter=up\n");
        await harness.RunGitAsync(temp.Path, ["config", "filter.up.clean", "sh tools/up.sh"], cancellationToken);
        temp.WriteFile("a.txt", "abc\n");

        var read = await harness.GitClient.ReadStagedAsync(temp.Path, "a.txt", [new GitContent.Bytes(Utf8("in hand\n"))], cancellationToken);
        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, ["a.txt"], cancellationToken);

        Assert.Equal("IN HAND\n", Text(Assert.Single(read)));

        await harness.RunGitAsync(temp.Path, ["add", "a.txt"], cancellationToken);

        Assert.Equal((await harness.RunGitAsync(temp.Path, ["rev-parse", ":a.txt"], cancellationToken)).StandardOutput.Trim(), Assert.Single(ids));
    }

    /// <summary>
    /// A path as long as git takes in the work tree is read as that path stores it, nothing made longer on the way: git
    /// refuses a longer path on Windows where <c>core.longpaths</c> is not set. (Refused where it was read in a tree of the
    /// question's own, further down the system's temporary directory.)
    /// </summary>
    [Fact]
    public async Task APathAsLongAsGitTakesInTheWorkTree_IsReadAsThatPathStoresIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        // 230 characters from the drive to the file's last: within the 260 Windows allows a path, where git needs no
        // core.longpaths, and short of it by less than a temporary tree's own name adds.
        var length = 230 - temp.Path.Length - 1;
        var directories = (length - 50) / 41;
        var path = string.Concat(Enumerable.Range(0, directories).Select(at => $"d{at}".PadRight(40, 'x') + "/")) + "f".PadRight(length - (41 * directories) - 4, 'x') + ".txt";
        temp.WriteFile(path, "one\n");

        var read = await harness.GitClient.ReadStagedAsync(temp.Path, path, [new GitContent.Bytes(Utf8("in hand\n"))], cancellationToken);

        Assert.Equal(230, temp.Combine(path).Length);
        Assert.Equal("in hand\n", Text(Assert.Single(read)));
    }

    /// <summary>
    /// A file where the index holds a file at a directory above it - one the work tree turned into a directory - is read
    /// as any other, as <c>git add</c> would read it, and every other file asked about with it is answered. (The whole
    /// question failed where each was staged: git would not stage it beside the entry in its way.)
    /// </summary>
    [Fact]
    public async Task AFileWhereTheIndexHoldsAFileAboveIt_IsReadAsAnyOther_WithTheRestAskedBesideIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        temp.WriteFile("lib", "a file\n");
        temp.WriteFile("other.txt", "other\n");
        await harness.CommitAllAsync(temp.Path, "a file a directory will replace", cancellationToken);
        File.Delete(temp.Combine("lib"));
        temp.WriteFile("lib/mod.txt", "a module\n");
        temp.WriteFile("other.txt", "edited\n");

        var ids = await harness.GitClient.ListStagedIdsAsync(temp.Path, ["lib/mod.txt", "other.txt"], cancellationToken);
        var hashed = await harness.RunGitAsync(temp.Path, ["hash-object", "lib/mod.txt", "other.txt"], cancellationToken);

        Assert.Equal(hashed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), ids);
    }

    [Fact]
    public async Task Blobs_AreReadAsTheirBytes_AndWhatIsNoBlobGitCanRead_AsNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        byte[] content = [.. Utf8("caf"), 0xE9, 0x00, 0x0A, .. Utf8("more\n")];
        File.WriteAllBytes(temp.Combine("bytes.bin"), content);
        File.WriteAllText(temp.Combine(".gitattributes"), "*.bin -text\n");
        await harness.CommitAllAsync(temp.Path, "bytes that are no text", cancellationToken);
        var blob = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:bytes.bin"], cancellationToken)).StandardOutput.Trim();
        var tree = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD^{tree}"], cancellationToken)).StandardOutput.Trim();

        var read = await harness.GitClient.ReadBlobsAsync(temp.Path, [blob, new string('0', blob.Length), tree, "HEAD:bytes.bin"], cancellationToken);

        Assert.Equal(4, read.Count);
        Assert.Equal(content, read[0]);
        Assert.Null(read[1]);
        Assert.Null(read[2]);
        Assert.Equal(content, read[3]);
        Assert.Empty(await harness.GitClient.ReadBlobsAsync(temp.Path, [], cancellationToken));
    }

    [Fact]
    public async Task WhatGitsAttributesDeclare_IsReadForEveryPathAsked_HoweverMany()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        File.WriteAllText(temp.Combine(".gitattributes"), "*.txt text eol=lf\n*.bin -text\n*.gen merge=union\n*.own merge\n*.never -merge\n");

        // More paths than one command line carries, none of them a file that exists: the attributes are of names.
        string[] many = [.. Enumerable.Range(0, 450).Select(at => $"deep/directory/of/many/files/number-{at}.txt")];

        var declared = await harness.GitClient.ReadAttributesAsync(
            temp.Path,
            ["text", "eol", "merge"],
            ["a.txt", "b.bin", "c.gen", "d.own", "e.never", "with space.other", .. many],
            cancellationToken: cancellationToken);

        Assert.Equal(456, declared.Count);
        Assert.Equal((GitAttributes.Set, "lf", GitAttributes.Unspecified), (declared["a.txt"]["text"], declared["a.txt"]["eol"], declared["a.txt"]["merge"]));
        Assert.Equal((GitAttributes.Unset, GitAttributes.Unspecified), (declared["b.bin"]["text"], declared["b.bin"]["merge"]));
        Assert.Equal("union", declared["c.gen"]["merge"]);
        Assert.Equal(GitAttributes.Set, declared["d.own"]["merge"]);
        Assert.Equal(GitAttributes.Unset, declared["e.never"]["merge"]);
        Assert.All(declared["with space.other"].Values, value => Assert.Equal(GitAttributes.Unspecified, value));
        Assert.All(many, path => Assert.Equal("lf", declared[path]["eol"]));
        Assert.Empty(await harness.GitClient.ReadAttributesAsync(temp.Path, ["text"], [], cancellationToken: cancellationToken));
    }

    /// <summary>
    /// What git's attributes declare for a path whose name begins as a byte order mark does is filed under that path, the
    /// mark kept: read as text, the mark was taken for one and dropped, and the path read as declaring nothing.
    /// </summary>
    [Fact]
    public async Task WhatGitsAttributesDeclare_ForAPathBeginningAsAByteOrderMarkDoes_IsFiledUnderThatPath()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        const string Name = "\uFEFFmarked.reg";
        File.WriteAllText(temp.Combine(".gitattributes"), "*.reg -merge eol=lf\n");

        var declared = await harness.GitClient.ReadAttributesAsync(temp.Path, ["merge", "eol"], [Name, "plain.reg"], cancellationToken: cancellationToken);

        Assert.Equal(["plain.reg", Name], declared.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((GitAttributes.Unset, "lf"), (declared[Name]["merge"], declared[Name]["eol"]));
    }
}

/// <summary>What the git client sends to git, and how it reads answers, against scripted results.</summary>
public sealed class GitClientProtocolTests
{
    private const string NotARepository = "fatal: not a git repository (or any of the parent directories): .git";

    /// <summary>
    /// Every command is told nobody can answer a prompt - git's own, a credential manager's window - as every call of the
    /// forge's tool is; one run within a limit is ended there, and any other runs as long as it takes.
    /// </summary>
    [Fact]
    public async Task EveryCommand_TellsGitNobodyCanAnswerAPrompt_AndOneRunWithinALimitIsGivenIt()
    {
        var (git, requests) = Scripted(Exited(0));

        await git.RunAsync("/repo", ["fetch"], cancellationToken: TestContext.Current.CancellationToken);
        await git.RunWithinAsync("/repo", ["push"], TimeSpan.FromMinutes(3), TestContext.Current.CancellationToken);

        Assert.All(requests, request => Assert.All(UnattendedCommands.Variables, variable => Assert.Equal(variable.Value, request.Environment[variable.Key])));
        Assert.Equal([null, TimeSpan.FromMinutes(3)], requests.Select(request => request.Timeout));
    }

    [Fact]
    public async Task EveryCommand_ClearsEveryVariableGitReadsARepositoryFrom()
    {
        // Each outranks `-C <directory>`. A git hook runs with some of them set, so a harness command
        // invoked from a hook, or from a shell left in another checkout, would read and write a
        // repository nobody named: with GIT_COMMON_DIR naming another repository, deleting a worktree
        // was refused and left it registered. Every name the list gives is cleared, not three of them - git's variable for
        // its command line's settings then holding the tool's own alone, never an inherited one, and the one that keeps
        // objects from being replaced set.
        var (git, requests) = Scripted(Exited(0));

        await git.RunAsync("/repo", ["status"], cancellationToken: TestContext.Current.CancellationToken);

        var environment = Assert.Single(requests).Environment;
        var own = OperatingSystem.IsWindows()
            ? @"'core.fsmonitor=false' 'safe.bareRepository=explicit' 'submodule.recurse=false' 'core.hooksPath=\\.\NUL' 'core.longpaths=true'"
            : "'core.fsmonitor=false' 'safe.bareRepository=explicit' 'submodule.recurse=false' 'core.hooksPath=/dev/null'";

        Assert.Contains(GitOwnSettings.ParametersVariable, LocalNames);
        Assert.Contains(GitOwnSettings.NoReplaceVariable, LocalNames);

        foreach (var name in LocalNames)
        {
            Assert.True(environment.ContainsKey(name), $"{name} was not cleared.");
            Assert.Equal(name == GitOwnSettings.ParametersVariable ? own : name == GitOwnSettings.NoReplaceVariable ? "1" : null, environment[name]);
        }
    }

    [Fact]
    public async Task AnIndexACallerAsksFor_IsSetAfterTheInheritedOneIsCleared()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        var processes = new CountingProcesses(harness.ProcessRunner);

        await new GitClient(processes, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables)
            .IndexExactlyAsync(temp.Path, ["README.md"], cancellationToken);

        var indexed = processes.Started.Where(request => request.Environment.TryGetValue("GIT_INDEX_FILE", out var index) && index is not null).ToList();
        Assert.NotEmpty(indexed);
        Assert.All(indexed, request => Assert.Null(request.Environment["GIT_COMMON_DIR"]));

        // An index of the tool's own is never written with its entries marked unchanged, as core.ignoreStat would mark them.
        Assert.All(indexed, request => Assert.Equal(["-c", "core.ignoreStat=false"], request.Arguments.Take(2)));
    }

    /// <summary>
    /// Every git the tool starts runs untranslated, under <c>LC_ALL=C</c>, set where git starts and never by a caller - a
    /// question whose answer is matched by its words, a command that changes the repository, one that reaches a remote, and
    /// the question that names the variables every other git is started without - but one git runs the repository's hooks
    /// for, which keeps the person's locale whether it runs them or not: a commit, a commit that runs them on purpose, a
    /// checkout behind git's own options, a worktree added, a push. A git that answered a question in the person's
    /// language would answer a reading made in English with words it does not match; a hook made to run under C would
    /// read anything outside ASCII as it never does in the person's shell.
    /// </summary>
    [Fact]
    public async Task EveryGitTheToolStarts_RunsUntranslated_ButOneGitRunsHooksFor()
    {
        var repo = Whole("/repo");
        var (git, requests) = Scripted(Exited(0, $"{repo}\n"));
        var cancellationToken = TestContext.Current.CancellationToken;

        await git.GetRepositoryRootAsync(repo, cancellationToken);
        await git.RunAsync(repo, ["update-ref", "refs/heads/x", "HEAD"], cancellationToken: cancellationToken);
        await git.RunAsync(repo, ["worktree", "remove", Whole("/repo/.worktrees/a")], cancellationToken: cancellationToken);
        await git.RunRemoteAsync(repo, ["ls-remote", "origin"], values: null, standardInput: null, cancellationToken);
        await git.RunAsync(repo, ["commit", "-m", "x"], cancellationToken: cancellationToken);
        await git.RunWithHooksAsync(repo, ["commit", "-m", "y"], TimeSpan.FromMinutes(1), isolation: null, values: null, cancellationToken);
        await git.RunAsync(repo, ["-c", "advice.detachedHead=false", "checkout", "main"], cancellationToken: cancellationToken);
        await git.RunAsync(repo, ["worktree", "add", Whole("/repo/.worktrees/b")], cancellationToken: cancellationToken);
        await git.RunWithHooksAsync(repo, ["push", "origin", "main"], TimeSpan.FromMinutes(1), isolation: null, values: null, cancellationToken);

        Assert.Equal(
            new string?[] { "C", "C", "C", "C", null, null, null, null, null },
            requests.Select(request => request.Environment.GetValueOrDefault(GitOwnSettings.LocaleVariable)));
        Assert.DoesNotContain(requests, request => request.Environment.ContainsKey("LANG"));

        var asked = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Do<ProcessRequest>(asked.Add), Arg.Any<CancellationToken>()).Returns(Exited(0, "GIT_DIR\n"));

        Assert.Equal(["GIT_DIR"], await new GitLocalVariables(runner).NamesAsync(_ => { }, cancellationToken));
        Assert.Equal(("C", GitLocalVariables.QueryArguments), (Assert.Single(asked).Environment[GitOwnSettings.LocaleVariable], asked[0].Arguments));
    }

    /// <summary>
    /// git's answer that a directory is in no repository it can open is an answer, in either wording: below a .git file
    /// naming a repository that is gone - a worktree whose record was deleted - git 2.56 says so in its own words, where
    /// older git said "not a git repository". Read as a failure, deleting such a worktree stopped as unchecked.
    /// </summary>
    [Theory]
    [InlineData(NotARepository)]
    [InlineData("fatal: gitfile does not point to a valid repository: /somewhere/.git")]
    public async Task NotARepository_IsAnAnswer(string answer)
    {
        var (git, _) = Scripted(Exited(128, stderr: answer));
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.False(await git.IsRepositoryAsync("/somewhere", cancellationToken));
        Assert.Null(await git.GetRepositoryRootAsync("/somewhere", cancellationToken));
        Assert.Null(await git.GetMainWorktreeAsync("/somewhere", cancellationToken));
        Assert.Null(await git.GetLocationAsync("/somewhere", cancellationToken));
    }

    [Fact]
    public async Task ARepositoryGitRefuses_IsAFailure_NotAMissingRepository()
    {
        // Reported as "not a repository", this sends the user to `git init` inside a
        // repository that exists, when git's own message names the fix.
        var (git, _) = Scripted(Exited(
            128,
            stderr: "fatal: detected dubious ownership in repository at '/repo'"));

        var exception = await Assert.ThrowsAsync<HarnessException>(() =>
            git.IsRepositoryAsync("/repo", TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, exception.ExitCode);
        Assert.Contains("dubious ownership", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATimeout_IsNeverReadAsNotARepository()
    {
        var (git, _) = Scripted(Exited(-1, stderr: NotARepository, timedOut: true));

        await Assert.ThrowsAsync<HarnessException>(() =>
            git.GetRepositoryRootAsync("/repo", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetMainWorktreeAsync_RecognisesABareRepository()
    {
        var (git, _) = Scripted(Exited(
            0,
            $"worktree {Whole("/srv/repo.git")}\nbare\n\nworktree {Whole("/srv/wt")}\nHEAD 0123456789abcdef0123456789abcdef01234567\ndetached\n\n"));

        var main = await git.GetMainWorktreeAsync(Whole("/srv/wt"), TestContext.Current.CancellationToken);

        Assert.NotNull(main);
        Assert.True(main.IsMain);
        Assert.True(main.IsBare);
        Assert.EndsWith("repo.git", main.Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStatusAsync_CountsARenameOrCopyOnce_WhicheverColumnMarksIt()
    {
        // A rename or copy is followed by its original path, whether the first status column marks
        // it, as for a staged one, or the second, as for one git finds in the work tree. No other
        // entry is followed by one, an unmerged one included.
        var (git, _) = Scripted(Exited(
            0,
            "R  new.txt\0old.txt\0 R moved.txt\0was.txt\0C  copy.txt\0big.txt\0UU f.txt\0?? untracked.txt\0"));

        var entries = await git.GetStatusAsync("/repo", TestContext.Current.CancellationToken);

        Assert.Equal(["R  new.txt", " R moved.txt", "C  copy.txt", "UU f.txt", "?? untracked.txt"], entries.Select(entry => entry.Line));
    }

    [Fact]
    public async Task ListWorktreesAsync_ReadsALock_WithOrWithoutAReason()
    {
        const string Head = "HEAD 0123456789abcdef0123456789abcdef01234567\n";
        var (git, _) = Scripted(Exited(
            0,
            $"worktree {Whole("/repo")}\n{Head}branch refs/heads/main\n\n"
            + $"worktree {Whole("/repo/a")}\n{Head}detached\nlocked on a USB disk\n\n"
            + $"worktree {Whole("/repo/b")}\n{Head}detached\nlocked\n\n"));

        var worktrees = (await git.ListWorktreesAsync(Whole("/repo"), TestContext.Current.CancellationToken)).Placed;

        Assert.Equal(new string?[] { null, "on a USB disk", string.Empty }, worktrees.Select(worktree => worktree.LockReason));
    }

    [Fact]
    public async Task ListWorktreesAsync_ReadsAnUnbornHead_AsNoCommit()
    {
        // git lists the HEAD of an orphan branch, which names no commit yet, as the null object id.
        // Handed back to git as a commit, it fails every command it reaches.
        var (git, _) = Scripted(Exited(
            0,
            $"worktree {Whole("/repo")}\nHEAD 0123456789abcdef0123456789abcdef01234567\nbranch refs/heads/main\n\n"
            + $"worktree {Whole("/repo/a")}\nHEAD 0000000000000000000000000000000000000000\nbranch refs/heads/unborn\n\n"));

        var worktrees = (await git.ListWorktreesAsync(Whole("/repo"), TestContext.Current.CancellationToken)).Placed;

        Assert.Equal(
            new string?[] { "0123456789abcdef0123456789abcdef01234567", null },
            worktrees.Select(worktree => worktree.Commit));
    }

    [Fact]
    public async Task ListIndexAsync_ReadsTheFlagsThatHideAnEdit_AndSubmodules()
    {
        var (git, _) = Scripted(Exited(
            0,
            "H 100644 aaaa 0\tplain.txt\0h 100644 bbbb 0\tassumed.txt\0S 100755 cccc 0\tsparse dir/tool\0H 160000 dddd 0\tlib\0"));

        var entries = await git.ListIndexAsync("/repo", TestContext.Current.CancellationToken);

        Assert.Equal(["plain.txt", "assumed.txt", "sparse dir/tool", "lib"], entries.Select(entry => entry.Path));
        Assert.Equal([false, true, false, false], entries.Select(entry => entry.IsAssumedUnchanged));
        Assert.Equal([false, false, true, false], entries.Select(entry => entry.IsSkipWorktree));
        Assert.Equal([false, false, false, true], entries.Select(entry => entry.IsSubmodule));
    }

    [Fact]
    public async Task IsIgnoredAsync_TreatsATimeout_AsAFailure()
    {
        var (git, _) = Scripted(Exited(1, timedOut: true));

        await Assert.ThrowsAsync<HarnessException>(() =>
            git.IsIgnoredAsync("/repo", ".secret", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EchoedCommands_StreamBothOutputs()
    {
        var (git, requests) = Scripted(Exited(0));

        await git.RunAsync("/repo", ["pull"], echoOutput: true, TestContext.Current.CancellationToken);

        var request = Assert.Single(requests);
        Assert.NotNull(request.OnOutputLine);
        Assert.NotNull(request.OnErrorLine);
    }

    /// <summary>
    /// Where git finds nothing two commits share, that is the answer only where the clone is known to hold its whole
    /// history: a shallow one answers with a parent the other commit's own object names, or asks for the rest; and one
    /// that could not say which - git failing, or a git too old to know the question echoing it back - is neither
    /// answered as two unrelated histories nor called shallow. A merge-base that ran out of time fails, and nothing more
    /// is asked of git.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_AnswersThatNothingIsShared_OnlyWhereTheCloneIsKnownWhole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var (whole, _) = Scripted(Exited(1), Exited(0, "false\n"));
        Assert.Null(await whole.MergeBaseAsync("/repo", "main", ["HEAD"], cancellationToken));

        const string Main = "1111111111111111111111111111111111111111";
        const string Head = "2222222222222222222222222222222222222222";
        const string Other = "3333333333333333333333333333333333333333";

        var (named, _) = Scripted(
            Exited(1), Exited(0, "true\n"), Exited(0, Main + "\n"), Exited(0, Head + "\n"),
            Exited(0, $"tree 4444444444444444444444444444444444444444\nparent {Main}\nparent {Other}\nauthor a\n\nparent {Head} in the message\n"));
        Assert.Equal(Main, await named.MergeBaseAsync("/repo", "main", ["HEAD"], cancellationToken));

        // A message line that reads as a parent is no parent: the header ends at the first empty line.
        var (shallow, _) = Scripted(
            Exited(1), Exited(0, "true\n"), Exited(0, Main + "\n"), Exited(0, Head + "\n"),
            Exited(0, $"tree 4444444444444444444444444444444444444444\nparent {Other}\n\nparent {Main}\n"),
            Exited(0, "tree 4444444444444444444444444444444444444444\n\nmain's root\n"));
        var asked = await Assert.ThrowsAsync<HarnessException>(() => shallow.MergeBaseAsync("/repo", "main", ["HEAD"], cancellationToken));
        Assert.Contains("'main' and 'HEAD'", asked.Message, StringComparison.Ordinal);
        Assert.Contains("git fetch --unshallow", asked.Message, StringComparison.Ordinal);

        var (unknown, _) = Scripted(Exited(1), Exited(128, stderr: "fatal: unable to read the shallow file"));
        var untold = await Assert.ThrowsAsync<HarnessException>(() => unknown.MergeBaseAsync("/repo", "main", ["HEAD"], cancellationToken));
        Assert.Equal(HarnessExit.FileFailed, untold.ExitCode);
        Assert.Contains("could not say whether this clone holds their whole history", untold.Message, StringComparison.Ordinal);
        Assert.Contains("unable to read the shallow file", untold.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("is shallow", untold.Message, StringComparison.Ordinal);

        var (older, _) = Scripted(Exited(1), Exited(0, "--is-shallow-repository\n"));
        var unasked = await Assert.ThrowsAsync<HarnessException>(() => older.MergeBaseAsync("/repo", "main", ["HEAD"], cancellationToken));
        Assert.Contains("could not say whether this clone holds their whole history: '--is-shallow-repository', the question given back, as a git older than 2.31 does: install 2.31 or a later one.", unasked.Message, StringComparison.Ordinal);

        var (timedOut, requests) = Scripted(Exited(1, timedOut: true));
        await Assert.ThrowsAsync<HarnessException>(() => timedOut.MergeBaseAsync("/repo", "main", ["HEAD"], cancellationToken));
        Assert.Single(requests);
    }

    /// <summary>
    /// Measured against several commits in a shallow clone, the first is where they part where any of them names it as a
    /// parent; the first naming one of them is no answer, since it may share more with another than with that one.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_InAShallowClone_AgainstSeveral_AnswersOnlyWithAParentOneOfThemNames()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        const string Main = "1111111111111111111111111111111111111111";
        const string Head = "2222222222222222222222222222222222222222";
        const string Merging = "3333333333333333333333333333333333333333";
        const string Tree = "tree 4444444444444444444444444444444444444444\n";

        var (named, _) = Scripted(
            Exited(1), Exited(0, "true\n"), Exited(0, Main + "\n"), Exited(0, Head + "\n"),
            Exited(0, Tree + "parent 5555555555555555555555555555555555555555\n\n"), Exited(0, Merging + "\n"),
            Exited(0, Tree + $"parent {Main}\n\n"));
        Assert.Equal(Main, await named.MergeBaseAsync("/repo", "main", ["HEAD", Merging], cancellationToken));

        var (naming, _) = Scripted(
            Exited(1), Exited(0, "true\n"), Exited(0, Main + "\n"), Exited(0, Head + "\n"),
            Exited(0, Tree + "\n"), Exited(0, Merging + "\n"), Exited(0, Tree + "\n"),
            Exited(0, Tree + $"parent {Head}\n\n"));
        var asked = await Assert.ThrowsAsync<HarnessException>(() => naming.MergeBaseAsync("/repo", "main", ["HEAD", Merging], cancellationToken));
        Assert.Contains($"'main' and 'HEAD' merged with '{Merging}'", asked.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every name is asked for as the commit it names, after git's options end: one that starts with a dash is a name to
    /// look up, and a short id a blob shares is still its commit's. Several are asked at once, as the commit merging them
    /// would be.
    /// </summary>
    [Fact]
    public async Task MergeBaseAsync_AsksForEachNameAsACommit_AfterTheOptionsEnd()
    {
        const string Base = "1111111111111111111111111111111111111111";
        var (git, requests) = Scripted(Exited(0, Base + "\n"));

        Assert.Equal(Base, await git.MergeBaseAsync("/repo", "--octopus", ["HEAD", "abc1234"], TestContext.Current.CancellationToken));
        Assert.Equal(
            ["merge-base", "--end-of-options", "--octopus^{commit}", "HEAD^{commit}", "abc1234^{commit}"],
            Assert.Single(requests).Arguments);
    }

    /// <summary>
    /// Commits counted in a repository's git directory are asked for with every revision before a '--': that directory is
    /// the command's work tree too, where a file named HEAD always sits, and a git that reads a name both ways refuses it
    /// as ambiguous rather than guessing.
    /// </summary>
    [Fact]
    public async Task CountRepositoryCommitsAsync_EndsTheRevisionsWithADoubleDash()
    {
        var (git, requests) = Scripted(Exited(0, "3\n"));

        var counted = await git.CountRepositoryCommitsAsync(
            "/repo/.git",
            ["HEAD", "--branches", "--not", "--remotes", "--tags"],
            TestContext.Current.CancellationToken);

        Assert.Equal(3, counted);
        Assert.Equal(
            ["--git-dir=/repo/.git", "--work-tree=/repo/.git", "rev-list", "--count", "HEAD", "--branches", "--not", "--remotes", "--tags", "--"],
            Assert.Single(requests).Arguments);
    }

    /// <summary>
    /// What is asked of a repository's git directory alone, and what a repository in the tree holds, is asked so that git
    /// fetches nothing, by any transport that it is given no name of beforehand; the second of the tree's own git, over that repository's work tree and index. Nothing else is.
    /// </summary>
    [Fact]
    public async Task WhatIsAskedOfAnotherRepository_FetchesNothing_AndReadsNoneOfItsConfiguration()
    {
        var token = TestContext.Current.CancellationToken;
        var nested = new NestedRepository("/tree/inner", "/tree/.git/modules/inner");
        var (git, requests) = Scripted(Exited(0, "3\n"), Exited(0, "a1\n"), Exited(0));

        await git.CountRepositoryCommitsAsync("/repo/.git", ["HEAD"], token);
        await git.HasStashAsync("/repo/.git", token);
        Assert.Equal(["--git-dir=/repo/.git", "--work-tree=/repo/.git", "rev-parse", "--verify", "--quiet", "refs/stash"], requests[1].Arguments);

        await git.ListIndexAsync("/tree", token, nested);
        await git.ListTreeFilesAsync("/tree", cancellationToken: token, nested: nested);
        await git.ListIgnoredFilesAsync("/tree", token, nested);

        Assert.True(requests.Count >= 5, $"{requests.Count} were asked");
        Assert.All(requests, request => Assert.Equal("1", request.Environment["GIT_NO_LAZY_FETCH"]));
        Assert.All(requests, request => Assert.Matches("^[0-9a-f]{32}$", request.Environment["GIT_ALLOW_PROTOCOL"]));
        Assert.Distinct(requests.Select(request => request.Environment["GIT_ALLOW_PROTOCOL"]));
        Assert.All(
            requests.Skip(2),
            request => Assert.Equal((nested.WorkTree, nested.Index), (request.Environment["GIT_WORK_TREE"], request.Environment["GIT_INDEX_FILE"])));

        requests.Clear();
        await git.ListIndexAsync("/tree", token);
        await git.ListTreeFilesAsync("/tree", cancellationToken: token);
        await git.ListIgnoredFilesAsync("/tree", token);

        Assert.NotEmpty(requests);
        Assert.All(
            requests,
            request => Assert.Equal(
                (null, null, null, null),
                (request.Environment.GetValueOrDefault("GIT_ALLOW_PROTOCOL"), request.Environment.GetValueOrDefault("GIT_NO_LAZY_FETCH"), request.Environment.GetValueOrDefault("GIT_WORK_TREE"), request.Environment.GetValueOrDefault("GIT_INDEX_FILE"))));
    }

    /// <summary>Whether a clone is shallow is git's answer, and no answer where git fails or echoes a question it does not know.</summary>
    [Fact]
    public async Task IsShallowAsync_IsGitsAnswer_OrNoneWhereGitGivesNone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.True(await Scripted(Exited(0, "true\n")).Client.IsShallowAsync("/repo", cancellationToken));
        Assert.False(await Scripted(Exited(0, "false\n")).Client.IsShallowAsync("/repo", cancellationToken));
        Assert.Null(await Scripted(Exited(0, "--is-shallow-repository\n")).Client.IsShallowAsync("/repo", cancellationToken));
        Assert.Null(await Scripted(Exited(128, stderr: "fatal: not a git repository")).Client.IsShallowAsync("/repo", cancellationToken));
    }

    /// <summary>A git that gives back the question how a repository names its objects, as one older than the least does, is refused naming the least, and never read as one of the default.</summary>
    [Fact]
    public async Task AGitThatGivesTheQuestionBack_IsRefusedNamingTheLeast()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => Scripted(Exited(0, "--show-object-format\n")).Client.EmptyTreeAsync("/repo", TestContext.Current.CancellationToken));

        Assert.Equal(
            "Could not read how the repository at '/repo' names its objects: git answered '--show-object-format', the question given back, as a git older than 2.31 does: install 2.31 or a later one.",
            refused.Message);
    }

    /// <summary>
    /// An answer of other than as many lines as git was asked for is refused in the words it always was: which files the
    /// commit holds cannot be told.
    /// </summary>
    [Fact]
    public async Task HeldAtAsync_RefusesAnAnswerShortOfWhatItAsked_SayingWhichFilesItHoldsCannotBeTold()
    {
        var (git, _) = Scripted(Exited(0, "commit 0123456789abcdef0123456789abcdef01234567\n"));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => git.HeldAtAsync("/repo", "abc", ["a.txt"], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal("git answered 1 line(s) for the 2 it was asked about abc, so which files it holds cannot be told.", refused.Message);
    }

    /// <summary>Where git itself fails, the refusal names the commit whose files could not be read, as it always did.</summary>
    [Fact]
    public async Task HeldAtAsync_WhereGitFails_NamesTheCommitWhoseFilesItCannotRead()
    {
        var (git, _) = Scripted(Exited(128, stderr: "fatal: the remote end hung up unexpectedly"));

        var failed = await Assert.ThrowsAsync<HarnessException>(() =>
            git.HeldAtAsync("/repo", "0123456789abcdef0123456789abcdef01234567", ["a.txt"], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal("Could not read which files 0123456789abcdef0123456789abcdef01234567 holds: fatal: the remote end hung up unexpectedly.", failed.Message);
    }

    /// <summary>
    /// Every git of the tool's own runs with no file-system monitor and no object replaced, and every one but a question
    /// with no hook - each set in git's own variables, once the inherited ones are gone - while one that runs the hooks on
    /// purpose keeps them; in the root of a tree whose git directories were pinned, git is given them, and in any other
    /// directory none. Asked with a verb of worktrees that writes their records, which runs where it is asked in a tree
    /// whose git directories the isolation seals, and outside every pinned tree - every other verb over a pinned tree runs
    /// over its mirror on Linux and macOS (GitMirrorTests holds what meets a pinned tree's mirror).
    /// </summary>
    [Fact]
    public async Task EveryGitOfTheTools_RunsNoMonitor_NoHookButOnPurpose_AndInAPinnedTree_ItsPinnedDirectories()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(Exited(0));
        runner.Locate("git").Returns(HostDoubles.Found("git"));
        var tree = Whole("/r/.worktrees/a1");
        var (own, common) = (Whole("/r/.git/worktrees/a1"), Whole("/r/.git"));
        var pins = new GitDirectoryPins();
        pins.Pin(tree, own, common, written: [tree]);
        var git = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: GitLocalVariables.Fixed(LocalNames), platform: new SaidPlatform(PlatformId.Linux), pins: pins);

        await git.RunAsync(tree, ["worktree", "prune"], cancellationToken: cancellationToken);
        await git.RunAsync(Whole("/r/src"), ["rev-parse", "HEAD"], cancellationToken: cancellationToken);
        await git.RunWithHooksAsync(Whole("/r"), ["commit", "-m", "x"], TimeSpan.FromMinutes(1), isolation: null, values: null, cancellationToken);

        Assert.Equal(["worktree", "prune"], requests[0].Arguments);
        Assert.Equal(
            ("'core.fsmonitor=false' 'safe.bareRepository=explicit' 'submodule.recurse=false' 'core.hooksPath=/dev/null'", own, common, Path.GetFullPath(tree)),
            (requests[0].Environment!["GIT_CONFIG_PARAMETERS"], requests[0].Environment!["GIT_DIR"], requests[0].Environment!["GIT_COMMON_DIR"], requests[0].Environment!["GIT_WORK_TREE"]));
        Assert.Equal(("'core.fsmonitor=false' 'safe.bareRepository=explicit' 'submodule.recurse=false'", (string?)null), (requests[1].Environment!["GIT_CONFIG_PARAMETERS"], requests[1].Environment!["GIT_DIR"]));
        Assert.Equal(("'core.fsmonitor=false' 'safe.bareRepository=explicit'", (string?)null), (requests[2].Environment!["GIT_CONFIG_PARAMETERS"], requests[2].Environment!["GIT_DIR"]));
        Assert.All(requests, request => Assert.Equal("1", request.Environment!["GIT_NO_REPLACE_OBJECTS"]));
        Assert.Equal(@"'core.fsmonitor=false' 'safe.bareRepository=explicit' 'submodule.recurse=false' 'core.hooksPath=\\.\NUL' 'core.longpaths=true'", GitOwnSettingsOn(PlatformId.Windows));
    }

    /// <summary>
    /// The person's ways of reading every pathspec - literal, a glob, none a glob, any letter case - which git calls no
    /// repository's, reach no git of the tool's, one that runs the hooks among them: a pathspec of the tool's would else name
    /// other entries than it says.
    /// </summary>
    [Fact]
    public void ThePersonsWaysOfReadingEveryPathspec_ReachNoGitOfTheTools()
    {
        foreach (var hooksRun in new[] { false, true })
        {
            var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["GIT_LITERAL_PATHSPECS"] = "1",
                ["GIT_GLOB_PATHSPECS"] = "1",
                ["GIT_NOGLOB_PATHSPECS"] = "1",
                ["GIT_ICASE_PATHSPECS"] = "1",
            };

            GitOwnSettings.Apply(environment, PlatformId.Linux, ["add", "-A"], hooksRun, "/r", pins: null);

            Assert.Equal(
                new (string, string?)[] { ("GIT_GLOB_PATHSPECS", null), ("GIT_ICASE_PATHSPECS", null), ("GIT_LITERAL_PATHSPECS", null), ("GIT_NOGLOB_PATHSPECS", null) },
                environment.Where(pair => pair.Key.EndsWith("_PATHSPECS", StringComparison.Ordinal)).Select(pair => (pair.Key, pair.Value)).OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>
    /// On Windows every git of the tool's reaches a path past 260 characters as it reaches any other - one that runs the
    /// hooks as well - and on no other system is it told to, whose git needs no telling: git for Windows without it stops
    /// part way through removing, adding or listing the status of a worktree whose build holds a path that long.
    /// </summary>
    [Fact]
    public void EveryGitOfTheToolsOnWindows_ReachesLongPaths_AndNoOtherSystemsIsTold()
    {
        foreach (var hooksRun in new[] { false, true })
        {
            var windows = new Dictionary<string, string?>(StringComparer.Ordinal);
            var linux = new Dictionary<string, string?>(StringComparer.Ordinal);
            var macos = new Dictionary<string, string?>(StringComparer.Ordinal);
            GitOwnSettings.Apply(windows, PlatformId.Windows, ["worktree", "remove", "--force", "/r/.worktrees/a"], hooksRun, "/r", pins: null);
            GitOwnSettings.Apply(linux, PlatformId.Linux, ["worktree", "remove", "--force", "/r/.worktrees/a"], hooksRun, "/r", pins: null);
            GitOwnSettings.Apply(macos, PlatformId.MacOs, ["worktree", "remove", "--force", "/r/.worktrees/a"], hooksRun, "/r", pins: null);

            Assert.EndsWith($" '{GitOwnSettings.LongPaths}'", windows[GitOwnSettings.ParametersVariable], StringComparison.Ordinal);
            Assert.DoesNotContain("core.longpaths", linux[GitOwnSettings.ParametersVariable], StringComparison.Ordinal);
            Assert.DoesNotContain("core.longpaths", macos[GitOwnSettings.ParametersVariable], StringComparison.Ordinal);
        }

        Assert.Equal("core.longpaths=true", GitOwnSettings.LongPaths);
    }

    /// <summary>
    /// Every comparison of a work tree the tool runs tells a submodule by its commit alone - given right after its
    /// subcommand where it names nothing of submodules, a command that hides them left as it is, and one that would look
    /// into a submodule's work tree refused - and every other command is run as it was asked.
    /// </summary>
    [Fact]
    public void EveryComparisonOfTheTools_TellsASubmoduleByItsCommit_AndNoneLooksIntoItsWorkTree()
    {
        Assert.Equal(
            ["--no-optional-locks", "status", "--ignore-submodules=dirty", "--porcelain=v2", "-z"],
            GitOwnSettings.Arguments(["--no-optional-locks", "status", "--porcelain=v2", "-z"]));
        Assert.Equal(
            ["-c", "a=b", "diff", "--ignore-submodules=dirty", "--no-ext-diff", "--no-textconv", "--name-only", "HEAD", "--"],
            GitOwnSettings.Arguments(["-c", "a=b", "diff", "--name-only", "HEAD", "--"]));
        Assert.Equal(["diff-files", "--ignore-submodules=dirty"], GitOwnSettings.Arguments(["diff-files"]));
        Assert.Equal(["diff-index", "--ignore-submodules=dirty", "HEAD"], GitOwnSettings.Arguments(["diff-index", "HEAD"]));
        Assert.Equal(["status", "--ignore-submodules=all"], GitOwnSettings.Arguments(["status", "--ignore-submodules=all"]));
        Assert.Equal(
            ["diff", "--no-ext-diff", "--no-textconv", "--name-only", "--ignore-submodules=dirty"],
            GitOwnSettings.Arguments(["diff", "--name-only", "--ignore-submodules=dirty"]));
        Assert.Equal(
            ["diff", "--ignore-submodules=dirty", "--no-ext-diff", "--no-textconv", "--", "--ignore-submodules=none"],
            GitOwnSettings.Arguments(["diff", "--", "--ignore-submodules=none"]));
        Assert.Equal(["add", "--", "status"], GitOwnSettings.Arguments(["add", "--", "status"]));
        Assert.Equal(["rev-parse", "HEAD"], GitOwnSettings.Arguments(["rev-parse", "HEAD"]));

        foreach (var looking in new[] { "--ignore-submodules=none", "--ignore-submodules=untracked" })
        {
            var refused = Assert.Throws<ArgumentException>(() => GitOwnSettings.Arguments(["status", looking]));
            Assert.StartsWith($"No git of the tool's looks into a submodule's work tree, which '{looking}' asks.", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A repository an agent made in its tree and put in the index as a submodule's entry - its own configuration naming a
    /// clean filter, a file of its work tree changed - is listed by its commit by every status, diff and listing of the
    /// tool's, and none of them runs anything of that configuration: git never asks the repository's own git about its
    /// work tree.
    /// </summary>
    [Fact]
    public async Task ARepositoryPlantedAsASubmodule_IsListedByItsCommit_AndNoStatusOrDiffOfTheToolsRunsItsFilter()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var marker = temp.Combine("ran.txt");
        await harness.InitializeGitRepositoryAsync(tree, cancellationToken);
        await PlantFilteredRepositoryAsync(harness, tree, "sub", marker, cancellationToken);

        var status = await harness.GitClient.ReadStatusAsync(tree, cancellationToken);
        var since = await harness.GitClient.ListNamesChangedSinceAsync(tree, "HEAD", cancellationToken);
        var working = await harness.GitClient.ListWorkingFilesAsync(tree, cancellationToken);
        var dirty = await harness.GitClient.IsDirtyAsync(tree, cancellationToken);
        var asked = new[] { new[] { "status", "--porcelain" }, ["diff", "--name-only"], ["diff-files", "--name-only"], ["diff-index", "--name-only", "HEAD"] };
        var raw = new List<GitCommandResult>();

        // A comparison asked by its bare arguments is told by the commit as the client's own reads are.
        foreach (var arguments in asked)
        {
            raw.Add(await harness.GitClient.RunAsync(tree, arguments, cancellationToken: cancellationToken));
        }

        Assert.False(File.Exists(marker), "The planted repository's clean filter ran.");
        Assert.All(raw, result => Assert.Equal(0, result.ExitCode));
        var entry = Assert.Single(status);
        Assert.Equal(("sub", 'A', ' '), (entry.Path.Text, entry.Index, entry.WorkTree));
        Assert.Equal(["sub"], since.Select(name => name.Text));
        Assert.Equal(["sub"], working.Select(file => file.Name.Text));
        Assert.True(dirty);
    }

    /// <summary>
    /// Makes a repository of its own at <paramref name="name"/> in <paramref name="tree"/>, as an agent may: its
    /// configuration names a clean filter that writes <paramref name="marker"/> whenever it runs, for every file; it is put
    /// in the tree's index as a submodule's entry naming its commit; and a file of its work tree is changed after, at the
    /// size it had, so a status of its own reads that file again, through the filter - which a status of its own, asked
    /// once, is proved to run. The marker is gone when it returns.
    /// </summary>
    internal static async Task PlantFilteredRepositoryAsync(HarnessFactory harness, string tree, string name, string marker, CancellationToken cancellationToken)
    {
        var planted = Directory.CreateDirectory(Path.Combine(tree, name)).FullName;
        await harness.InitializeGitRepositoryAsync(planted, cancellationToken);

        // Quoted whole, as git reads a configuration value: a semicolon outside quotes starts a comment there.
        File.AppendAllText(Path.Combine(planted, ".git", "config"), $"[filter \"x\"]\n\tclean = \"sh -c 'echo ran >> \\\"{marker.Replace('\\', '/')}\\\"; cat'\"\n");
        File.WriteAllText(Path.Combine(planted, ".gitattributes"), "* filter=x\n");
        File.WriteAllText(Path.Combine(planted, "f.txt"), "f\n");
        await harness.RunGitAsync(planted, ["add", "f.txt", ".gitattributes"], cancellationToken);
        await harness.RunGitAsync(planted, ["commit", "--quiet", "-m", "planted"], cancellationToken);
        var commit = (await harness.RunGitAsync(planted, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        await harness.RunGitAsync(tree, ["update-index", "--add", "--cacheinfo", $"160000,{commit},{name}"], cancellationToken);
        File.WriteAllText(Path.Combine(planted, "f.txt"), "g\n");
        File.Delete(marker);

        var own = await harness.RunGitAsync(planted, ["status", "--porcelain"], cancellationToken);

        Assert.True(File.Exists(marker), $"The planted repository's own status ran no filter: {own.StandardError}");
        File.Delete(marker);
    }

    /// <summary>
    /// The commands git's documentation of its hooks names as running them keep the person's locale, each by its
    /// subcommand after git's own options, read by their one grammar - an option that takes the next word as its value,
    /// <c>--git-dir</c> and <c>--config-env</c> among them, takes it with it - and a worktree's or git-p4's by the one
    /// command of theirs that runs them; so does every command that runs the hooks on purpose, whatever its words; and
    /// every other command runs under C: a hook is the person's code, and behaves as in their shell only in their locale.
    /// </summary>
    [Theory]
    [InlineData(null, "am", "--3way", "patch")]
    [InlineData(null, "commit", "-m", "x")]
    [InlineData(null, "merge", "--no-ff", "topic")]
    [InlineData(null, "pull", "--rebase")]
    [InlineData(null, "rebase", "main")]
    [InlineData(null, "cherry-pick", "abc")]
    [InlineData(null, "revert", "abc")]
    [InlineData(null, "checkout", "main")]
    [InlineData(null, "switch", "main")]
    [InlineData(null, "clone", "url", "dir")]
    [InlineData(null, "worktree", "add", "dir")]
    [InlineData(null, "push", "origin", "main")]
    [InlineData(null, "receive-pack", "dir")]
    [InlineData(null, "send-email", "patch")]
    [InlineData(null, "gc", "--auto")]
    [InlineData(null, "p4", "submit")]
    [InlineData(null, "-C", "/r", "-c", "a=b", "commit")]
    [InlineData(null, "-c", "x=y", "commit")]
    [InlineData(null, "--git-dir", "/r/.git", "commit", "-m", "x")]
    [InlineData(null, "--config-env", "core.x=E", "commit")]
    [InlineData(null, "--work-tree", "/w", "--namespace", "n", "push", "origin")]
    [InlineData("C", "--git-dir", "/r/.git", "status")]
    [InlineData("C", "status", "--porcelain")]
    [InlineData("C", "fetch", "origin")]
    [InlineData("C", "worktree", "remove", "dir")]
    [InlineData("C", "worktree", "list", "--porcelain")]
    [InlineData("C", "update-ref", "refs/heads/x", "HEAD")]
    [InlineData("C", "reset", "--mixed")]
    [InlineData("C", "rev-parse", "--show-toplevel")]
    [InlineData("C", "p4", "sync")]
    [InlineData("C", "version")]
    [InlineData("C", "commit-tree", "abc")]
    [InlineData("C")]
    public void TheCommandsGitRunsHooksFor_KeepThePersonsLocale_EveryOtherRunsUntranslated(string? locale, params string[] arguments)
    {
        foreach (var hooksRun in new[] { false, true })
        {
            var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
            GitOwnSettings.Apply(environment, PlatformId.Linux, arguments, hooksRun, "/r", pins: null);

            // A command that runs the hooks on purpose keeps the person's locale whatever its words: its hooks run.
            Assert.Equal(hooksRun ? null : locale, environment.GetValueOrDefault(GitOwnSettings.LocaleVariable));
        }
    }

    /// <summary>
    /// Whether a command's hooks are set to run nowhere reads its subcommand by the same grammar: a question behind an
    /// option that takes the next word as its value is still the question, and answers where the hooks are as git runs them
    /// for everyone else, while a command git runs hooks for behind one runs none of them.
    /// </summary>
    [Theory]
    [InlineData(true, "--git-dir", "/r/.git", "rev-parse", "--git-path", "hooks")]
    [InlineData(true, "--config-env", "core.x=E", "config", "core.hooksPath")]
    [InlineData(true, "-c", "x=y", "ls-files")]
    [InlineData(false, "--git-dir", "/r/.git", "commit", "-m", "x")]
    [InlineData(false, "--config-env", "core.x=E", "commit")]
    [InlineData(false, "-c", "x=y", "commit")]
    public void TheHooksOff_ReadTheSubcommandPastEveryOptionThatTakesTheNextWord(bool question, params string[] arguments)
    {
        Assert.Equal(question ? null : $"{GitHooks.PathKey}=/dev/null", GitHooks.Off(PlatformId.Linux, arguments));
        Assert.Equal(!question, GitHooks.MayRun(arguments));
    }

    /// <summary>The settings a git command that is no question runs with on <paramref name="system"/>.</summary>
    private static string? GitOwnSettingsOn(PlatformId system)
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        GitOwnSettings.Apply(environment, system, ["checkout", "main"], hooksRun: false, "/r", pins: null);

        return environment[GitOwnSettings.ParametersVariable];
    }

    /// <summary>
    /// A place from the root as git names one on this machine, whole: on Windows below a drive, forward slashes and all -
    /// a git there that answers one with no drive is refused (<see cref="GitClient.Placed"/>).
    /// </summary>
    private static string Whole(string fromTheRoot) => OperatingSystem.IsWindows() ? $"C:{fromTheRoot}" : fromTheRoot;

    private static (GitClient Client, List<ProcessRequest> Requests) Scripted(params ProcessResult[] results)
    {
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();

        // In order, and the last again for every request after it.
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(results[0], results[1..]);
        runner.Locate("git").Returns(HostDoubles.Found("git"));

        return (new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: GitLocalVariables.Fixed(LocalNames)), requests);
    }

    /// <summary>
    /// The names git gives, handed to a client whose runner answers every request alike: asked through it,
    /// the question would be answered as if it were the command under test.
    /// </summary>
    private static readonly string[] LocalNames =
    [
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_CONFIG", "GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT", "GIT_OBJECT_DIRECTORY",
        "GIT_DIR", "GIT_WORK_TREE", "GIT_IMPLICIT_WORK_TREE", "GIT_GRAFT_FILE", "GIT_INDEX_FILE", "GIT_NO_REPLACE_OBJECTS",
        "GIT_REPLACE_REF_BASE", "GIT_PREFIX", "GIT_SHALLOW_FILE", "GIT_COMMON_DIR",
    ];

    private static ProcessResult Exited(int exitCode, string standardOutput = "", string stderr = "", bool timedOut = false)
        => new(exitCode, standardOutput, stderr, TimeSpan.Zero, timedOut);
}

public sealed class GitCommandResultTests
{
    [Fact]
    public void ATimedOutCommand_NeverSucceeds_WhateverItsExitCode()
    {
        var result = new GitCommandResult(0, string.Empty, string.Empty, TimedOut: true);

        Assert.False(result.Succeeded);
        Assert.Contains("time budget", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void FailureMessage_PrefersStandardError_ThenStandardOutput()
    {
        Assert.Equal("from stderr", new GitCommandResult(1, "from stdout", " from stderr \n").FailureMessage);
        Assert.Equal("from stdout", new GitCommandResult(1, "from stdout\n", "  ").FailureMessage);
    }

    [Fact]
    public void FailureMessage_IsNeverEmpty()
    {
        // Callers interpolate it after a colon; nothing after the colon explains nothing.
        Assert.Equal("git exited with code 128.", new GitCommandResult(128, string.Empty, string.Empty).FailureMessage);
    }

    /// <summary>
    /// git's failure ends a sentence with one full stop, whether its words carry one or not, so a message that ends in
    /// them reads whole and a caller's own sentence may follow it.
    /// </summary>
    [Theory]
    [InlineData("fatal: the remote end hung up unexpectedly\n", "fatal: the remote end hung up unexpectedly.")]
    [InlineData("fatal: Need to specify how to reconcile divergent branches.\n", "fatal: Need to specify how to reconcile divergent branches.")]
    [InlineData("", "git exited with code 128.")]
    public void GitsFailure_EndsASentence_WithOneFullStop(string error, string sentence)
        => Assert.Equal(sentence, new GitCommandResult(128, string.Empty, error).FailureSentence);

    /// <summary>
    /// Each line is read as git printed it: every empty line dropped, and nothing else - git ends its lines with a line feed
    /// alone, so a space at either end and every carriage return are the line's own, for a place's name may hold either.
    /// </summary>
    [Fact]
    public void OutputLines_DropsBlankLines_AndTrimsNothing()
    {
        var result = new GitCommandResult(0, "one\r\n\r\ntwo\n\n C:/w/feat \r\nx\r\r\nlast", string.Empty);

        Assert.Equal(["one\r", "\r", "two", " C:/w/feat \r", "x\r\r", "last"], result.OutputLines);
    }

    /// <summary>
    /// git's output is cut into lines at each line feed alone, git's own line ending on every system: a carriage return is
    /// the line's own wherever it is, an empty line is kept where it stands, so a line is read by its position, and a last
    /// line with no line feed after it is still a line; nothing is no line.
    /// </summary>
    [Theory]
    [InlineData("", new string[0])]
    [InlineData("a\n", new[] { "a" })]
    [InlineData("a", new[] { "a" })]
    [InlineData("\na\n", new[] { "", "a" })]
    [InlineData("a\n\n", new[] { "a", "" })]
    [InlineData("a\r\nb\r", new[] { "a\r", "b\r" })]
    [InlineData("\r\n", new[] { "\r" })]
    public void GitsOutput_IsCutAtEachLineFeedAlone_EveryCarriageReturnKept(string output, string[] lines)
    {
        Assert.Equal(lines, GitLines.Of(output));
    }

}

/// <summary>Runs every program through <paramref name="inner"/>, and keeps what each was asked to start.</summary>
internal sealed class CountingProcesses(IProcessRunner inner) : IProcessRunner
{
    private readonly List<ProcessRequest> _started = [];

    /// <summary>Every program started, in order.</summary>
    public IReadOnlyList<ProcessRequest> Started
    {
        get
        {
            lock (_started)
            {
                return [.. _started];
            }
        }
    }

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        lock (_started)
        {
            _started.Add(request);
        }

        var result = await inner.RunAsync(request, cancellationToken);
        _answered[request] = result;
        return result;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<ProcessRequest, ProcessResult> _answered = new(ReferenceEqualityComparer.Instance);

    /// <summary>What <paramref name="request"/>, one of <see cref="Started"/>, was answered; null where it did not end with an answer.</summary>
    public ProcessResult? AnswerTo(ProcessRequest request) => _answered.GetValueOrDefault(request);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);

    /// <summary>
    /// The program <paramref name="request"/> starts and its subcommand - its first argument that is no setting given
    /// before it (<c>-c</c>, <c>-C</c> and their values, or an option of git's own): <c>git status</c>, <c>gh auth</c>.
    /// </summary>
    public static string Named(ProcessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        for (var at = 0; at < request.Arguments.Count; at++)
        {
            var argument = request.Arguments[at];

            if (argument is "-c" or "-C")
            {
                at++;
                continue;
            }

            if (!argument.StartsWith('-'))
            {
                return $"{request.FileName} {argument}";
            }
        }

        return request.FileName;
    }
}

/// <summary>Runs every program through <paramref name="inner"/> but <c>git version</c>, which <paramref name="answer"/> answers.</summary>
internal sealed class GitAnsweringItsVersion(IProcessRunner inner, string answer) : IProcessRunner
{
    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        => request.Arguments is ["version"]
            ? Task.FromResult(new ProcessResult(0, answer + "\n", string.Empty, TimeSpan.Zero, TimedOut: false))
            : inner.RunAsync(request, cancellationToken);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
}

/// <summary>
/// Runs every program through <paramref name="inner"/>, and git's list of worktrees with <see cref="Also"/> printed after
/// what git printed, as git would print one more worktree: lines of git's own form, read by the one parser.
/// </summary>
internal sealed class ListingAlso(IProcessRunner inner) : IProcessRunner
{
    /// <summary>What every listing prints after git's own; nothing where null.</summary>
    public string? Also { get; set; }

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        var result = await inner.RunAsync(request, cancellationToken);

        return Also is { } also && request.Arguments is ["worktree", "list", "--porcelain"]
            ? result with { StandardOutput = result.StandardOutput + also }
            : result;
    }

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
}
