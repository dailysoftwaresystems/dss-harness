using System.Runtime.Versioning;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

public sealed class RepositoryLocatorTests
{
    private static readonly string Main = Path.Combine(TestHost.TemporaryRoot, "locator", "repo");

    private static readonly string Worktree = Path.Combine(Main, ".harness-config", "worktrees", "wt");

    private readonly IGitClient _git = Substitute.For<IGitClient>();

    /// <summary>What git tells of the main worktree, alone in its list.</summary>
    private static Task<(GitWorktree Main, GitWorktreeList Listed)?> Told(GitWorktree? main)
        => Task.FromResult<(GitWorktree Main, GitWorktreeList Listed)?>(main is null ? null : (main, new GitWorktreeList(main.Path, [main], [])));

    [Fact]
    public async Task LocateAsync_ReturnsNull_OutsideARepository()
    {
        _git.GetRepositoryRootAndPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(string Root, string Prefix)?>(null));

        Assert.Null(await new RepositoryLocator(_git, Substitute.For<IFileSystem>()).LocateAsync(Main, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task LocateAsync_PairsTheTreeWithItsMainCheckout()
    {
        _git.GetRepositoryRootAndPrefixAsync(Worktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<(string Root, string Prefix)?>((Worktree, string.Empty)));
        _git.GetMainWorktreeAsync(Worktree, Worktree, Arg.Any<CancellationToken>())
            .Returns(Told(new GitWorktree(Main, "abc", "main", IsMain: true, IsBare: false)));

        var layout = await new RepositoryLocator(_git, Substitute.For<IFileSystem>()).LocateAsync(Worktree, TestContext.Current.CancellationToken);

        Assert.NotNull(layout);
        Assert.Equal(Worktree, layout.RepositoryRoot);
        Assert.Equal(Main, layout.MainCheckoutRoot);
    }

    [Fact]
    public async Task LocateAsync_NeverFallsBackToTheTree_WhenTheMainCheckoutIsUnknown()
    {
        // Inside a worktree that guess is wrong, and worktrees, the run lock and ssh
        // secrets would all resolve inside the worktree.
        _git.GetRepositoryRootAndPrefixAsync(Worktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<(string Root, string Prefix)?>((Worktree, string.Empty)));
        _git.GetMainWorktreeAsync(Worktree, Worktree, Arg.Any<CancellationToken>()).Returns(Told(null));

        var exception = await Assert.ThrowsAsync<HarnessException>(() =>
            new RepositoryLocator(_git, Substitute.For<IFileSystem>()).LocateAsync(Worktree, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, exception.ExitCode);
    }

    [Fact]
    public async Task LocateAsync_RefusesAWorktreeOfABareRepository()
    {
        // A bare repository has no checkout to keep harness state in.
        _git.GetRepositoryRootAndPrefixAsync(Worktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<(string Root, string Prefix)?>((Worktree, string.Empty)));
        _git.GetMainWorktreeAsync(Worktree, Worktree, Arg.Any<CancellationToken>())
            .Returns(Told(new GitWorktree(Main, null, null, IsMain: true, IsBare: true)));

        var exception = await Assert.ThrowsAsync<HarnessException>(() =>
            new RepositoryLocator(_git, Substitute.For<IFileSystem>()).LocateAsync(Worktree, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
        Assert.Contains("bare", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent's repository git names its own main checkout in another letter case than its root is spelt is that
    /// checkout where the system takes one case for another, by the one rule of whether two paths are one place
    /// (<see cref="PathCase.Compared"/>): its mark is read, and the tree is placed under the main checkout the
    /// mark names, never under itself.
    /// </summary>
    [Fact]
    public async Task AnAgentsRepositoryGitSpellsInAnotherCase_IsPlacedUnderItsMarksMainCheckout_WhereTheSystemTakesOneCaseForAnother()
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only a system that takes one letter case for another holds one place spelt in two cases.");

        using var temp = new TempDirectory();
        var main = Directory.CreateDirectory(temp.Combine("main")).FullName.Replace('\\', '/');
        var agent = temp.Combine("agent");
        Directory.CreateDirectory(Path.Combine(agent, ".git"));
        File.WriteAllText(Path.Combine(agent, ".git", "config"), $"[harness]\n\tmainCheckout = {main}\n\tagent = o1/a1\n");
        _git.GetRepositoryRootAndPrefixAsync(agent, Arg.Any<CancellationToken>()).Returns(Task.FromResult<(string Root, string Prefix)?>((agent, string.Empty)));
        _git.GetMainWorktreeAsync(agent, agent, Arg.Any<CancellationToken>())
            .Returns(Told(new GitWorktree(temp.Combine("AGENT"), "abc", "main", IsMain: true, IsBare: false)));
        _git.GetMainWorktreeAsync(main, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<GitWorktree?>(new GitWorktree(main, "abc", "main", IsMain: true, IsBare: false)));
        _git.RunAsync(main, Arg.Is<IReadOnlyList<string>>(arguments => arguments.Contains("--git-common-dir")), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult(0, main + "/.git\n", string.Empty)));
        _git.RunAsync(agent, Arg.Is<IReadOnlyList<string>>(arguments => arguments.Contains("count-objects")), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult(0, $"count: 0\nalternate: {main}/.git/objects\n", string.Empty)));

        var layout = await new RepositoryLocator(_git, new PhysicalFileSystem(FilePermissionsFactory.Create())).LocateAsync(agent, TestContext.Current.CancellationToken);

        Assert.NotNull(layout);
        Assert.Equal((agent, main), (layout.RepositoryRoot, layout.MainCheckoutRoot));
    }
}

/// <summary>
/// The mark of an agent's repository is read from its own configuration file by the tool itself, through its <c>.git</c>
/// held - never by git, which would be handed the file's real name - and parsed only where that file may hold the mark's
/// section: every location of a main checkout reads it, so a file whose values merely spell the section's name - a user's
/// address, a remote's name, a path naming the tool - is never parsed for nothing. A pipe the work put there is refused
/// unopened, and a <c>.git</c> that is a link refused, never followed.
/// </summary>
public sealed class AgentRepositoryMarkTests
{
    private readonly IGitClient _git = Substitute.For<IGitClient>();

    /// <summary>A repository whose own configuration file holds <paramref name="configuration"/>, under a directory of its own.</summary>
    private static string RepositoryHolding(TempDirectory temp, string configuration)
    {
        Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
        File.WriteAllText(Path.Combine(temp.Path, ".git", "config"), configuration);

        return temp.Path;
    }

    private static PhysicalFileSystem Files() => new(FilePermissionsFactory.Create());

    /// <summary>No git was started, nor any program asked of git.</summary>
    private void NoGitAsked() => Assert.Empty(_git.ReceivedCalls());

    /// <summary>What a tree an agent's work writes answers to whether the work writes a place: it does, everywhere.</summary>
    private static readonly Func<string, bool> Written = _ => true;

    [Theory]
    [InlineData("[user]\n\temail = harness@test.invalid\n\tname = Harness Test\n")]
    [InlineData("[remote \"origin\"]\n\turl = https://example.invalid/acme/dss-harness.git\n")]
    [InlineData("[core]\n\texcludesFile = /work/.harness-config/excludes\n# [harnessed] is no section of the mark's\n[harnesses]\n\tkey = value\n")]
    public void AConfigurationWhoseValuesOnlySpellTheSectionsName_HoldsNoMark_AndGitIsNeverAsked(string configuration)
    {
        using var temp = new TempDirectory();
        var repository = RepositoryHolding(temp, configuration);

        Assert.Null(AgentRepositoryMark.Read(Files(), repository, Written));
        NoGitAsked();
    }

    /// <summary>
    /// A file that opens the section, in any case and wherever its header stands, is read as git reads it: the last value
    /// of each of the mark's keys, a key given no value naming nothing, and any key of the section - a subsection's among
    /// them - a mark, whose keys it does not name are empty; and no git is asked.
    /// </summary>
    [Theory]
    [InlineData("[harness]\n\tmainCheckout = \"/work/main\"\n\tagent = \"o1/a1\"\n", "/work/main", "o1/a1")]
    [InlineData("[core]\n\tbare = false\n  [HARNESS]\n\tmainCheckout = \"/work/main\"\n\tagent = \"o1/a1\"\n", "/work/main", "o1/a1")]
    [InlineData("[core] [Harness]\n\tmainCheckout = \"/work/main\"\n\tagent = \"o1/a1\"\n", "/work/main", "o1/a1")]
    [InlineData("[harness]\n\tmaincheckout = /old\n\tMAINCHECKOUT = \"/work/main\" # kept\n\tagent = o1/a1\n\tagent\n", "/work/main", "o1/a1")]
    [InlineData("[harness \"sub\"]\n\tagent = o1/a1\n", "", "")]
    public void AConfigurationThatOpensTheSection_IsReadAsGitReadsIt_ByTheToolItself(string configuration, string mainCheckout, string agent)
    {
        using var temp = new TempDirectory();
        var repository = RepositoryHolding(temp, configuration);

        Assert.Equal(new AgentRepositoryMark(mainCheckout, agent), AgentRepositoryMark.Read(Files(), repository, Written));
        NoGitAsked();
    }

    /// <summary>A repository whose <c>.git</c> is nothing, a file - a linked worktree's - or a directory holding no configuration carries no mark.</summary>
    [Fact]
    public void ARepositoryWhoseGitIsNoDirectoryOrHoldsNoConfiguration_CarriesNoMark()
    {
        using var temp = new TempDirectory();
        var files = Files();

        Assert.Null(AgentRepositoryMark.Read(files, temp.Path, Written));

        File.WriteAllText(Path.Combine(temp.Path, ".git"), "gitdir: /elsewhere\n");
        Assert.Null(AgentRepositoryMark.Read(files, temp.Path, Written));

        File.Delete(Path.Combine(temp.Path, ".git"));
        Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
        Assert.Null(AgentRepositoryMark.Read(files, temp.Path, Written));
        NoGitAsked();
    }

    /// <summary>A file that opens the section and is none git reads is refused, naming it and why.</summary>
    [Fact]
    public void AConfigurationGitWouldNotRead_IsRefused_NamingIt()
    {
        using var temp = new TempDirectory();
        var repository = RepositoryHolding(temp, "[harness]\n\tagent = \"o1/a1\n");

        var refused = Assert.Throws<HarnessException>(() => AgentRepositoryMark.Read(Files(), repository, Written));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            $"The configuration of the repository at '{repository}' could not be read: '{Path.Combine(repository, ".git", "config")}' is none git reads: "
            + "a value's quote is not closed on its line.",
            refused.Message);
        NoGitAsked();
    }

    /// <summary>
    /// A configuration file the disk would not give - denied to this user, or held by another program - is a file failure the
    /// harness met, never the wrapped command failing: it ends in a file failure's own code
    /// (<see cref="HarnessExit.FileFailed"/>), in the failure's own words after the repository's, as git's own files read by
    /// the tool do; only a file that is none git reads ends 20.
    /// </summary>
    [Fact]
    public void AConfigurationTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_NamingTheRepository()
    {
        using var temp = new TempDirectory();
        var repository = RepositoryHolding(temp, "[harness]\n\tagent = o1/a1\n");

        var refused = Assert.Throws<HarnessException>(() => AgentRepositoryMark.Read(new DeniedHolds(Files()), repository, Written));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal($"The configuration of the repository at '{repository}' could not be read: Access to the path is denied.", refused.Message);
        NoGitAsked();
    }

    /// <summary>The real file system, but every directory held to read a file in it is denied to this user.</summary>
    private sealed class DeniedHolds(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => make ? base.Hold(anchor, directory, make, asked) : throw new UnauthorizedAccessException("Access to the path is denied.");
    }

    /// <summary>
    /// A <c>.git</c> that is a link where a live launch's work writes the tree - the work's, which it could have put there -
    /// is refused, never followed: read through it, a mark the work chose would be read wherever it leads, and taken for
    /// none, the tree would be taken for a main checkout. Where no work writes the tree, the person's own repository with its
    /// git directory kept elsewhere, it is followed as git follows it, and the mark read where it leads.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGitThatIsALink_IsRefusedWhereTheWorkWritesTheTree_AndFollowedWhereNoneDoes(bool written)
    {
        using var temp = new TempDirectory();
        var elsewhere = temp.Combine("elsewhere");
        var repository = temp.Combine("repository");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(repository);
        File.WriteAllText(Path.Combine(elsewhere, "config"), "[harness]\n\tmainCheckout = /work/main\n\tagent = o1/a1\n");
        var link = Path.Combine(repository, ".git");
        TestLinks.DirectoryLink(link, elsewhere);

        if (!written)
        {
            Assert.Equal(new AgentRepositoryMark("/work/main", "o1/a1"), AgentRepositoryMark.Read(Files(), repository, _ => false));
            NoGitAsked();
            return;
        }

        var refused = Assert.Throws<HarnessException>(() => AgentRepositoryMark.Read(Files(), repository, Written));

        Assert.Equal(
            $"The configuration of the repository at '{repository}' could not be read: '{link}' is reached through the link '{link}', which the tool "
            + "never follows in a place an isolated process writes.",
            refused.Message);
        NoGitAsked();
    }

    /// <summary>
    /// A configuration file the work replaced with a pipe is refused unopened - counted by the witness
    /// (<see cref="TestLinks.Witnessed(string)"/>), never a time - said, and no git is handed its name: neither the tool's
    /// own read nor any git waits on it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AConfigurationThatIsAPipe_IsRefusedUnopened_AndNoGitIsAsked()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "An open of a pipe waits for ever on Linux and macOS alone.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
        var configuration = Path.Combine(temp.Path, ".git", "config");
        var witness = TestLinks.Witnessed(configuration);

        var refused = Assert.Throws<HarnessException>(() => AgentRepositoryMark.Read(Files(), temp.Path, Written));

        Assert.Equal(0, witness.Release());
        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal($"The configuration of the repository at '{temp.Path}' could not be read: '{configuration}' is a pipe, which is no file to read.", refused.Message);
        NoGitAsked();
    }

    [Theory]
    [InlineData("[harness]", true)]
    [InlineData("[harness \"sub\"]", true)]
    [InlineData("[harness.sub]", true)]
    [InlineData("[HarNess]", true)]
    [InlineData("x = [harness", true)]
    [InlineData("[harness!", true)]
    [InlineData("[harnesses]", false)]
    [InlineData("[harness-x]", false)]
    [InlineData("[harness2]", false)]
    [InlineData("harness = 1", false)]
    [InlineData("[ harness]", false)]
    [InlineData("", false)]
    public void AHeaderMayOpenTheSection_OnlyWhereTheBracketIsFollowedAtOnceByItsName_AndByNoCharacterANameGoesOnWith(string text, bool may)
        => Assert.Equal(may, GitConfigText.MayOpenSection(text, AgentRepositoryMark.SectionName));

    /// <summary>
    /// A mark whose main checkout is spelt in another letter case than git spells that checkout's top, of a repository
    /// that borrows the objects git names in its own spelling, is lent them where the system takes one case for another:
    /// the mark asks the one rule of whether two paths are one place (<see cref="PathCase.Compared"/>), as the
    /// agents' repositories that reuse it do.
    /// </summary>
    [Fact]
    public async Task AMarksMainCheckoutSpeltInAnotherCase_IsLentItsObjects_WhereTheSystemTakesOneCaseForAnother()
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only a system that takes one letter case for another holds one place spelt in two cases.");

        using var temp = new TempDirectory();
        var main = Directory.CreateDirectory(temp.Combine("main")).FullName;
        var tree = Directory.CreateDirectory(temp.Combine("agent")).FullName;
        var respelt = temp.Combine("MAIN");
        _git.GetMainWorktreeAsync(respelt, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<GitWorktree?>(new GitWorktree(main, "abc", "main", IsMain: true, IsBare: false)));
        _git.RunAsync(respelt, Arg.Is<IReadOnlyList<string>>(arguments => arguments.Contains("--git-common-dir")), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult(0, Path.Join(respelt, ".git") + "\n", string.Empty)));
        _git.RunAsync(tree, Arg.Is<IReadOnlyList<string>>(arguments => arguments.Contains("count-objects")), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GitCommandResult(0, $"count: 0\nalternate: {Path.Join(main, ".git", "objects")}\n", string.Empty)));

        Assert.Null(await new AgentRepositoryMark(respelt, "o1/a1").NotLentAsync(_git, Files(), tree, _ => false, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The common directory git answers is read as git printed it, never trimmed, and made whole by the one reading of a
    /// place git prints, and the object directory is <c>objects</c> joined to it so: one that is no whole path - a git
    /// answering it relative to where it ran - is refused naming it and the remedy, never read from wherever the reader
    /// starts.
    /// </summary>
    [Fact]
    public async Task TheCommonDirectoryGitAnswers_IsMadeWholeByTheOneReading_AndOneNoReaderCanTellIsRefused()
    {
        using var temp = new TempDirectory();
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        _git.RunAsync(tree, Arg.Is<IReadOnlyList<string>>(arguments => arguments.Contains("--git-common-dir")), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(new GitCommandResult(0, Path.Join(tree, ".git").Replace('\\', '/') + "\n", string.Empty)),
                Task.FromResult(new GitCommandResult(0, ".git\n", string.Empty)));

        Assert.Equal(Path.Join(tree, ".git", "objects"), await AgentRepositoryMark.ObjectsOfAsync(_git, Files(), tree, TestContext.Current.CancellationToken));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => AgentRepositoryMark.CommonDirectoryAsync(_git, tree, "keeps its git directory", TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, $"git answered '.git' for the common directory of '{tree}', which is no whole path, read from wherever each program reading it "
                + "starts, so no place of it can be told; run a git that answers it as a whole path."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// An alternate object directory git prints that no reader can tell - on Windows one whose last name ends in a space,
    /// whose objects git reads in the directory of that name while every reader handed it whole reads the directory without
    /// the space - is never the object directory its spelling without the space names: the tree does not borrow that one.
    /// </summary>
    [Fact]
    public async Task AnAlternateNoReaderCanTell_IsNeverTheObjectDirectoryWithoutTheSpace_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a directory whose last name ends in a space as another place.");

        using var temp = new TempDirectory();
        var tree = Directory.CreateDirectory(temp.Combine("agent")).FullName;
        var objects = temp.Combine("main", ".git", "objects");
        _git.RunAsync(tree, Arg.Is<IReadOnlyList<string>>(arguments => arguments.Contains("count-objects")), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(new GitCommandResult(0, $"count: 0\nalternate: {objects.Replace('\\', '/')} \n", string.Empty)),
                Task.FromResult(new GitCommandResult(0, $"count: 0\nalternate: {objects.Replace('\\', '/')}\n", string.Empty)));

        Assert.False(await AgentRepositoryMark.BorrowsAsync(_git, tree, objects, TestContext.Current.CancellationToken));
        Assert.True(await AgentRepositoryMark.BorrowsAsync(_git, tree, objects, TestContext.Current.CancellationToken));
    }
}

public sealed class HarnessContextLoaderTests
{
    private static readonly string Main = Path.Combine(TestHost.TemporaryRoot, "loader", "repo");

    private static readonly string Worktree = Path.Combine(Main, ".harness-config", "worktrees", "wt");

    private readonly IRepositoryLocator _locator = Substitute.For<IRepositoryLocator>();
    private readonly IConfigStore _configStore = Substitute.For<IConfigStore>();
    private readonly IGitClient _git = Substitute.For<IGitClient>();
    private readonly IFileSystem _fileSystem = Substitute.For<IFileSystem>();

    public HarnessContextLoaderTests()
    {
        _git.IsInstalled().Returns(true);
    }

    [Fact]
    public async Task LoadAsync_ReportsMissingGit_AsAMissingTool()
    {
        _git.IsInstalled().Returns(false);

        var exception = await Assert.ThrowsAsync<HarnessException>(() => Load(Main));

        Assert.Equal((HarnessExit.ToolMissing, "git is not installed or not on PATH."), (exception.ExitCode, exception.Message));
        _ = _locator.DidNotReceiveWithAnyArgs().LocateAsync(default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// git a look could not place, left to its start, whose start then finds none, is missing as its client said it - 14,
    /// in verify-git's words, with whether it was there could not be established before it started said beside where no
    /// look could establish its place - never in the start's own words alone; another program its owner said missing is
    /// let through as it came. Red where the client's saying ends the load in words of its own
    /// (HarnessContextLoader.LoadAtAsync, UnplacedStarts.OrSaidMissingAsync).
    /// </summary>
    [Fact]
    public async Task LoadAsync_SaysGitMissing_AsVerifyGitDoes_WhereOnlyItsStartFoundNone()
    {
        const string Why = "Executable 'git' was not found on PATH";
        _locator.LocateAsync(Main, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<HarnessLayout?>(new ProgramMissingException(GitClient.GitExecutable, Why, GitClient.Missing(Why))));

        var missing = await Assert.ThrowsAsync<HarnessException>(() => Load(Main));

        _locator.LocateAsync(Main, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<HarnessLayout?>(new ProgramMissingException("ssh", Why, "ssh was not found on this machine.")));

        var another = await Assert.ThrowsAsync<ProgramMissingException>(() => Load(Main));

        Assert.Equal(
            (HarnessExit.ToolMissing, "git is not installed or not on PATH: whether it is there could not be established before it started, and its start found none "
                + "(Executable 'git' was not found on PATH)."),
            (missing.ExitCode, missing.Message));
        Assert.Equal("ssh", another.FileName);
    }

    [Fact]
    public async Task LoadAsync_RefusesADirectoryOutsideARepository()
    {
        _locator.LocateAsync(Main, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(null));

        var exception = await Assert.ThrowsAsync<HarnessException>(() => Load(Main));

        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
    }

    [Fact]
    public async Task LoadAsync_ReportsNotInitialised_WhenTheMainCheckoutHasNoConfiguration()
    {
        _locator.LocateAsync(Main, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<HarnessLayout?>(new HarnessLayout(Main, Main)));
        _fileSystem.FileExists(Arg.Any<string>()).Returns(false);

        var exception = await Assert.ThrowsAsync<HarnessException>(() => Load(Main));

        Assert.Equal(HarnessExit.NotInitialized, exception.ExitCode);
        _configStore.DidNotReceiveWithAnyArgs().Load(default!);
    }

    /// <summary>
    /// config.json is tracked, so a worktree has its own and a branch may legitimately change it.
    /// Read from the main checkout — which is what this did — a worktree could not run anything it had
    /// just written, and nothing said so. Measured by a consumer: a worktree's config replaced with
    /// text that is not JSON left the survey answering normally, from inside the worktree and with
    /// an explicit --directory alike.
    /// </summary>
    [Fact]
    public async Task LoadAsync_ReadsTheWorktreesOwnConfiguration_NotTheMainCheckouts()
    {
        var layout = new HarnessLayout(Worktree, Main);
        var worktreeConfig = Path.Combine(Worktree, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var mainConfig = Path.Combine(Main, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var config = new HarnessConfig();

        _locator.LocateAsync(Worktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(layout));
        _fileSystem.FileExists(worktreeConfig).Returns(true);
        _fileSystem.FileExists(mainConfig).Returns(true);
        _configStore.Load(worktreeConfig).Returns(config);

        var context = await Load(Worktree);

        Assert.Same(layout, context.Layout);
        Assert.Same(config, context.Config);
        _configStore.Received(1).Load(worktreeConfig);
        _configStore.DidNotReceive().Load(mainConfig);
    }

    /// <summary>
    /// A worktree of a branch that predates the harness has no tracked copy to read. The main
    /// checkout's is then the only configuration there is, and using it without a word would be the
    /// same silence the rule above exists to end.
    /// </summary>
    [Fact]
    public async Task AWorktreeWithNoConfigurationOfItsOwn_FallsBackToTheMainCheckout_AndSaysSo()
    {
        var layout = new HarnessLayout(Worktree, Main);
        var worktreeConfig = Path.Combine(Worktree, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var mainConfig = Path.Combine(Main, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var config = new HarnessConfig();

        _locator.LocateAsync(Worktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(layout));
        _fileSystem.FileExists(worktreeConfig).Returns(false);
        _fileSystem.FileExists(mainConfig).Returns(true);
        _configStore.Load(mainConfig).Returns(config);

        var context = await Load(Worktree);

        Assert.Same(config, context.Config);
        _configStore.Received(1).Load(mainConfig);
        Assert.Contains(
            "no '.harness-config/config.json'",
            _errors.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg tool's run loads its tree's context at the commit its call read (IHarnessContextLoader.LoadAtAsync): its
    /// configuration the commit's, read from the commit's file, and the tree's config.json never read - so one written
    /// there after the call's check, which no reader takes, ends nothing, and one that would steer the call steers nothing.
    /// Red where the tree's file is read first (HarnessContextLoader.LoadAtAsync).
    /// </summary>
    [Fact]
    public async Task ALegToolsRun_LoadsItsTreeAtTheCommit_NeverReadingTheTreesConfiguration()
    {
        var layout = new HarnessLayout(Main, Main);
        var committedConfig = new HarnessConfig();
        var committed = CommittedHarness.Of(Main, "c0", Path.Combine(Main, ".harness-config", "runs", "r1", "committed"), committedConfig, committedConfig.Worktrees.Root, PathCase.Compared);

        _locator.LocateAsync(Main, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(layout));
        _fileSystem.FileExists(Arg.Any<string>()).Returns(true);
        _configStore.Load(Arg.Any<string>()).Returns(_ => throw new ConfigException("written since the check, and no reader takes it"));

        var context = await Loader().LoadAtAsync(Main, committed, TestContext.Current.CancellationToken);

        Assert.Equal(
            (committedConfig, committed, Path.Combine(committed.Root, ".harness-config", "config.json"), layout),
            (context.Config, context.Committed, context.ConfigFile, context.Layout));
        _configStore.DidNotReceiveWithAnyArgs().Load(default!);
    }

    /// <summary>
    /// A context made for a leg's copy reads no commit, whatever the context it was made from read: the copy's sync gave
    /// it the commit's files, and its run reads them as its own - so a leg in a copy is handed none, by the one owner of
    /// which commit a leg reads (HarnessContext.Committed). Red where IHarnessContextLoader.ForCopy carries it.
    /// </summary>
    [Fact]
    public void AContextMadeForALegsCopy_ReadsNoCommit()
    {
        var layout = new HarnessLayout(Main, Main);
        var config = new HarnessConfig();
        var committed = CommittedHarness.Of(Main, "c0", Path.Combine(Main, ".harness-config", "runs", "r1", "committed"), config, config.Worktrees.Root, PathCase.Compared);
        var copy = Path.Combine(Main, HarnessLayout.LegsDirectoryName, "abc1234");

        _fileSystem.FileExists(Arg.Any<string>()).Returns(true);
        _configStore.Load(Arg.Any<string>()).Returns(config);

        var made = Loader().ForCopy(new HarnessContext(layout, config) { Committed = committed }, copy);

        Assert.Equal(((CommittedHarness?)null, copy, true), (made.Committed, made.Layout.RepositoryRoot, made.IsSyncedCopy));
    }

    /// <summary>
    /// The repository a tree is of is the same whether a command is typed in it or a run works in it: a tree git holds,
    /// and a copy made for a run, name the main checkout; a copy a sync made, a repository of its own to git, is told by
    /// where it is kept - in a tree's .legs, of that tree's repository, a host's worktree copy, of the main checkout's copy
    /// beside it, anything else, its own.
    /// </summary>
    [Fact]
    public async Task TheRepositoryATreeIsOf_IsTheSame_TypedInItOrWorkedInByARun()
    {
        var config = new HarnessConfig();
        var hostMain = Path.Combine(TestHost.TemporaryRoot, "loader", "host", "repo");
        var hostWorktree = hostMain + ".worktree-o1--xa";
        var localLegCopy = Path.Combine(Worktree, HarnessLayout.LegsDirectoryName, "abc1234");
        var hostLegCopy = Path.Combine(hostWorktree, HarnessLayout.LegsDirectoryName, "abc1234");

        _locator.LocateAsync(Worktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(new HarnessLayout(Worktree, Main)));
        _locator.LocateAsync(hostWorktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(new HarnessLayout(hostWorktree, hostWorktree)));
        _fileSystem.FileExists(new HarnessLayout(hostWorktree, hostWorktree).SyncedCopyMarkerFile).Returns(true);

        Assert.Equal(Main, await RepositoryOf(new HarnessContext(new HarnessLayout(Worktree, Main), config)));
        Assert.Equal(Main, await RepositoryOf(new HarnessContext(new HarnessLayout(localLegCopy, Main), config) { IsSyncedCopy = true }));
        Assert.Equal(Main, await RepositoryOf(new HarnessContext(new HarnessLayout(localLegCopy, localLegCopy), config) { IsSyncedCopy = true }));
        Assert.Equal(hostMain, await RepositoryOf(new HarnessContext(new HarnessLayout(hostMain, hostMain), config) { IsSyncedCopy = true }));
        Assert.Equal(hostMain, await RepositoryOf(new HarnessContext(new HarnessLayout(hostWorktree, hostWorktree), config) { IsSyncedCopy = true }));
        Assert.Equal(hostMain, await RepositoryOf(new HarnessContext(new HarnessLayout(hostLegCopy, hostLegCopy), config) { IsSyncedCopy = true }));
    }

    /// <summary>
    /// The repository a host's tree is of is the main copy the host finds beside it, by the one rule both answers are
    /// given by (<see cref="DssHarness.Core.Sync.HostCopies.MainCopyOfTree"/>), compared as the machine compares paths: a
    /// leg's copy in a '.LEGS' its holder's on a machine that folds case, and a copy of its own on one that does not -
    /// the set-ups a machine shares are shared by the repository this answers, and a host's legs are measured beside the
    /// main copy the other answers, so the two never disagree.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRepositoryOfAHostsTree_IsTheMainCopyTheHostFindsBesideIt_ComparedAsTheMachineComparesPaths(bool foldsCase)
    {
        var platform = HostDoubles.Platform(foldsCase ? PlatformId.Windows : PlatformId.Linux);
        var comparison = foldsCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var hostMain = Path.Combine(TestHost.TemporaryRoot, "loader", "host", "repo");
        var hostWorktree = hostMain + ".worktree-o1--xa";
        var held = new HarnessLayout(hostWorktree, hostWorktree);

        _locator.LocateAsync(hostWorktree, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(held));
        _fileSystem.FileExists(held.SyncedCopyMarkerFile).Returns(true);

        foreach (var tree in new[] { hostMain, hostWorktree, Path.Combine(hostWorktree, HarnessLayout.LegsDirectoryName, "abc1234"), Path.Combine(hostWorktree, ".LEGS", "abc1234") })
        {
            var context = new HarnessContext(new HarnessLayout(tree, tree), new HarnessConfig()) { IsSyncedCopy = true };
            var expected = tree.Contains(".LEGS", StringComparison.Ordinal) && !foldsCase ? tree : hostMain;

            Assert.Equal(expected, await Loader(platform).RepositoryOfAsync(context, TestContext.Current.CancellationToken));
            Assert.Equal(expected, DssHarness.Core.Worktrees.RepositoryTree.MainCheckoutOf(context, DssHarness.Core.Hosts.HostId.Ssh("pi"), comparison));
        }
    }

    /// <summary>
    /// What the hosts' items declare is read from this machine's own items for a command typed here, and taken from what
    /// the machine that sent the legs told for one it asked a host to run: a host's copy holds no item, so read there,
    /// every WSL item's distribution was not known and a leg's run line naming one was refused as an item not read. So for
    /// a leg tool's run too, which loads its tree at the commit its call read - whether it is a synced copy with it - by the
    /// one making of a loaded context, so its WSL legs are admitted as any run's. Red where a context loaded at a commit
    /// drops either (HarnessContextLoader.Made, by LoadAtAsync).
    /// </summary>
    /// <param name="atTheCommit">Whether the context is loaded at a commit, as a leg tool's run loads it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHostsItems_AreReadHereForATypedCommand_AndToldForOneAnotherMachineAsked(bool atTheCommit)
    {
        var layout = new HarnessLayout(Main, Main);
        var configFile = Path.Combine(Main, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var ubuntu = DssHarness.Core.Hosts.HostId.Wsl("ubuntu");
        var secrets = Substitute.For<IHostSecretsStore>();
        var committedConfig = new HarnessConfig();
        var committed = atTheCommit
            ? CommittedHarness.Of(Main, "c0", Path.Combine(Main, ".harness-config", "runs", "r1", "committed"), committedConfig, committedConfig.Worktrees.Root, PathCase.Compared)
            : null;

        _locator.LocateAsync(Main, Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(layout));
        _fileSystem.FileExists(configFile).Returns(true);
        _fileSystem.FileExists(layout.SyncedCopyMarkerFile).Returns(true);
        _configStore.Load(configFile).Returns(new HarnessConfig());
        secrets.ReadFacts(Arg.Any<HarnessLayout>(), ubuntu).Returns(new ItemFacts { File = ".harness-config/wslDistros/ubuntu/.env", Present = true, Distribution = "Read-Here" });

        var told = DssHarness.Core.Hosts.Dispatch.Of(new DssHarness.Core.Hosts.HostAgentRequest
        {
            Kind = DssHarness.Core.Hosts.HostAgentRequestKind.Run,
            Distributions = { ["Ubuntu"] = "Told-There" },
        });

        var served = await Loader(secrets: secrets, origin: CommandOrigin.Served(told)).LoadAtAsync(Main, committed, TestContext.Current.CancellationToken);

        Assert.Equal(("Told-There", true, committed), (served.HostItems.Of(ubuntu).Distribution, served.IsSyncedCopy, served.Committed));
        secrets.DidNotReceiveWithAnyArgs().ReadFacts(default!, default!);

        var typed = await Loader(secrets: secrets).LoadAtAsync(Main, committed, TestContext.Current.CancellationToken);

        Assert.Equal(("Read-Here", true, committed), (typed.HostItems.Of(ubuntu).Distribution, typed.IsSyncedCopy, typed.Committed));
        secrets.Received(1).ReadFacts(Arg.Any<HarnessLayout>(), ubuntu);
    }

    private readonly StringWriter _errors = new();

    private Task<HarnessContext> Load(string directory) => Loader().LoadAsync(directory, TestContext.Current.CancellationToken);

    private Task<string> RepositoryOf(HarnessContext context) => Loader().RepositoryOfAsync(context, TestContext.Current.CancellationToken);

    /// <summary>
    /// The loader over this test's locator, configuration and files, on <paramref name="platform"/> - this machine, where
    /// none is given - reading the hosts' items from <paramref name="secrets"/>, for a command of <paramref name="origin"/>.
    /// </summary>
    private HarnessContextLoader Loader(IHostPlatform? platform = null, IHostSecretsStore? secrets = null, CommandOrigin? origin = null)
    {
        var output = new ConsoleHarnessOutput(new StringWriter(), _errors, verbose: false);

        // No link is on the way to any place here: each leads where it is spelt.
        _fileSystem.ResolveLinks(Arg.Any<string>()).Returns(call => call.Arg<string>());

        return new HarnessContextLoader(
            _locator,
            _configStore,
            _git,
            _fileSystem,
            platform ?? new HostPlatform(),
            output,
            new SyncedCopyToolCheck(new PublishedVersionsDouble(), new RunningToolDouble(), origin ?? CommandOrigin.Typed, output),
            secrets ?? Substitute.For<IHostSecretsStore>(),
            origin ?? CommandOrigin.Typed);
    }
}
