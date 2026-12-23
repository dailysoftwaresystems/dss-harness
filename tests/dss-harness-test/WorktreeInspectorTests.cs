using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What the look a deletion takes at a worktree reads of git's own files: a <c>.git</c> file's first line whole, however
/// long, and the directories that may hold its submodules' repositories, each walked once however their links lead.
/// </summary>
public sealed class WorktreeInspectorTests
{
    private static readonly WorktreeSettings Relaxed = new() { PathBudgetReserve = 5, PathBudgetMargin = 2 };

    /// <summary>
    /// Where a worktree's path leads cannot be told past a place the walk could not see past: raised as it is, the harness
    /// unable to look - never the file failure (16) a link that could not be followed is - and a removal of the copies under it
    /// looks for none by its spelling and raises it too, so the command ends 13 naming the place, git never asked - never
    /// a line said beside a command that otherwise succeeds.
    /// </summary>
    [Fact]
    public async Task AWorktreePathUntoldPastAPlace_IsRaisedAsIt_AndNoCopyUnderItIsLookedFor()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var untold = new UntoldPast(factory.FileSystem, temp.Combine("locked"));
        var directory = temp.Combine("locked", "o1");
        var git = Substitute.For<IGitClient>();
        var service = new WorktreeService(
            factory.ContextLoader, git, untold, factory.PathBudget, factory.Platform, factory.Output, factory.HostCopies, factory.Local(untold), new RunLock(untold, factory.Output, factory.Identity, factory.HostCopyRecord), factory.ProcessContext);

        Assert.Equal(
            untold.Message(directory),
            Assert.Throws<UntoldPathException>(() => new WorktreeInspector(git, untold, factory.Platform, factory.Output).ResolveLinks(directory)).Message);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => service.RemoveCopiesUnderAsync(temp.Path, directory));

        Assert.Equal(untold.Message(directory), raised.Message);
        Assert.Equal((HarnessExit.Refused, false), (KnownCauses.Meaning(raised).ExitCode, KnownCauses.Meaning(raised).Defect));
        Assert.Empty(git.ReceivedCalls());
    }

    /// <summary>
    /// Where git's record of a worktree moved by hand leads cannot be told past a place the walk could not see past: raised
    /// as it is - the harness unable to look - never the file failure (16) of a record that could not be read. The worktree's
    /// <c>.git</c> file names its record through a link, so the record and the place it names are spelt two ways and each is
    /// walked (<see cref="PathContainment.LeadToOnePlace"/>): spelt alike, they are one place with no walk at all.
    /// </summary>
    [Fact]
    public async Task ARecordOfAMovedWorktreeUntoldPastAPlace_IsRaisedAsIt_NeverAFailureToReadIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "moved", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var record = (await harness.RunGitAsync(created.Path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var elsewhere = temp.Combine("elsewhere");
        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(record));
        var through = temp.Combine("git-through");
        TestLinks.DirectoryLink(through, Path.GetDirectoryName(Path.GetDirectoryName(whole))!);

        Directory.Move(created.Path, elsewhere);
        File.SetAttributes(Path.Combine(elsewhere, ".git"), FileAttributes.Normal);
        await File.WriteAllTextAsync(Path.Combine(elsewhere, ".git"), $"gitdir: {Path.Combine(through, "worktrees", Path.GetFileName(whole))}\n", cancellationToken);

        var untold = new UntoldPast(harness.FileSystem, record);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => new WorktreeInspector(harness.GitClient, untold, harness.Platform, harness.Output).MovedFromAsync(temp.Path, elsewhere, cancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
    }

    /// <summary>
    /// Where the place git's record of a worktree moved by hand names leads cannot be told past a place the walk could not
    /// see past: raised as it is, never the file failure (16) of a record that could not be read.
    /// </summary>
    [Fact]
    public async Task ThePlaceARecordOfAMovedWorktreeNamesUntoldPastAPlace_IsRaisedAsIt_NeverAFailureToReadIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "named", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        // Where git's record says the worktree is, as git spells it.
        var record = (await harness.RunGitAsync(created.Path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var gitdir = (await File.ReadAllTextAsync(Path.Combine(record, "gitdir"), cancellationToken)).Trim();
        var recorded = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(record, gitdir))))!;
        var elsewhere = temp.Combine("elsewhere");

        Directory.Move(created.Path, elsewhere);

        var untold = new UntoldPast(harness.FileSystem, recorded);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => new WorktreeInspector(harness.GitClient, untold, harness.Platform, harness.Output).MovedFromAsync(temp.Path, elsewhere, cancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
    }

    /// <summary>
    /// Where a worktree's directory of submodule repositories leads cannot be told past a place the walk could not see past:
    /// raised as it is, never the file failure (16) of a look for submodule repositories.
    /// </summary>
    [Fact]
    public async Task AModulesDirectoryUntoldPastAPlace_IsRaisedAsIt_NeverAFailureToLookForSubmodules()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "walked", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var administrative = (await harness.RunGitAsync(created.Path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var modules = Directory.CreateDirectory(Path.Combine(administrative, "modules")).FullName;
        var identity = await Inspector(harness).IdentifyAsync(temp.Path, WorktreeAddress.Plain("walked"), created.Path, cancellationToken);
        var untold = new UntoldPast(harness.FileSystem, modules);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => new WorktreeInspector(harness.GitClient, untold, harness.Platform, harness.Output).FindAsync(temp.Path, created.Path, identity, [], cancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
    }

    /// <summary>
    /// A <c>.git</c> file's gitdir line is read whole, as git reads it: a worktree moved by hand whose <c>.git</c> file
    /// names its record in five thousand characters - the record's path spelled with every <c>./</c> it may hold - is
    /// still known for the worktree git records elsewhere, never cut at a length of the code's own and read as no worktree.
    /// Red with the 4,096-character read put back.
    /// </summary>
    [Fact]
    public async Task AFiveThousandCharacterGitdir_IsReadWhole()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "moved", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var record = (await harness.RunGitAsync(created.Path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var root = Path.GetPathRoot(record)!;
        var spelled = Path.Combine(root, string.Concat(Enumerable.Repeat("./", 2500)), record[root.Length..]);
        var elsewhere = temp.Combine("elsewhere");

        Directory.Move(created.Path, elsewhere);

        // Git hides a worktree's .git file, and Windows refuses a write over a hidden file: said plainly again, as a
        // hand that moved the worktree and wrote its gitdir line anew would have to.
        File.SetAttributes(Path.Combine(elsewhere, ".git"), FileAttributes.Archive);
        File.WriteAllText(Path.Combine(elsewhere, ".git"), $"gitdir: {spelled}\n");

        Assert.True(spelled.Length > 5000, $"the gitdir line is only {spelled.Length} characters");

        var moved = await Inspector(harness).MovedFromAsync(temp.Path, elsewhere, cancellationToken);

        Assert.NotNull(moved);
        PathAssert.Same(created.Path, moved);
    }

    /// <summary>
    /// A <c>.git</c> file is read by the one reading of one (<see cref="GitFile.Followed"/>), on every system: a path that is
    /// no UTF-8, which no name the tool takes says, is refused as one that could not be read, and is never taken for none;
    /// one a NUL ends is the path before it, as git hands it on - here no record of a worktree, so none that moved.
    /// </summary>
    [Fact]
    public async Task AGitFileThatNamesWhatNoNameSays_IsRefused_AndOneANulEnds_IsReadAsGitReadsIt()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var file = temp.Combine(".git");
        await File.WriteAllBytesAsync(file, [.. "gitdir: a"u8, 0xFF, .. "\n"u8], token);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Inspector(harness).MovedFromAsync(temp.Path, temp.Path, token));

        // A file of git's records the harness could not read: the code of a file failure it met, as every such read ends.
        Assert.Equal(
            (HarnessExit.FileFailed, $"Could not read '{file}': the path it names is no UTF-8, which no name the tool takes says."),
            (refused.ExitCode, refused.Message));

        await File.WriteAllTextAsync(file, "gitdir: a\0b\n", token);

        Assert.Equal(temp.Combine("a"), await GitFile.NamedAsync(harness.FileSystem, temp.Path, token));
        Assert.Null(await Inspector(harness).MovedFromAsync(temp.Path, temp.Path, token));
    }

    /// <summary>
    /// The walk for a worktree's submodule repositories keeps the directories it has walked, by where their links lead, and
    /// ends at one it meets again: a modules directory holding a link back to itself, a level down, is walked once, and
    /// the look ends with what it found - never going round the link until a path grows too long to name. Red with the
    /// walk that keeps no visited set put back.
    /// </summary>
    [Fact]
    public async Task ASubmoduleWalk_EndsAtARevisitedDirectory()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "looped", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var administrative = (await harness.RunGitAsync(created.Path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var modules = Path.Combine(administrative, "modules");
        var inner = Directory.CreateDirectory(Path.Combine(modules, "lib", "inner")).FullName;
        var back = Path.Combine(inner, "back");

        TestLinks.DirectoryLink(back, modules);

        try
        {
            var inspector = Inspector(harness);
            var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("looped"), created.Path, cancellationToken);
            var findings = await inspector.FindAsync(temp.Path, created.Path, identity, [], cancellationToken);

            Assert.True(findings.HoldsSubmodules);
            Assert.Empty(findings.Submodules);
        }
        finally
        {
            // The link alone, never what it leads to.
            Directory.Delete(back);
        }
    }

    /// <summary>
    /// The record of one worktree that cannot be read is a failure only for a path it could be the record of: the one git names
    /// so a worktree made there - the path's last name, with a number after it where that was taken - whether or not it is. For
    /// any other path, one whose name only starts alike among them, no record names it and none is found. Red where a record
    /// that could not be read is said of every path, or of none (GitWorktreeRecords.Untold).
    /// </summary>
    [Fact]
    public async Task ARecordThatCannotBeRead_FailsTheLookForAPathItCouldBeTheRecordOf_AndNoOther()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        Directory.CreateDirectory(temp.Combine("a"));
        Directory.CreateDirectory(temp.Combine("b"));
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", temp.Combine("a", "feat")], token);
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", temp.Combine("b", "feat")], token);
        var second = (await harness.GitClient.GetLocationAsync(temp.Combine("b", "feat"), token))!.GitDirectory;
        var inspector = new WorktreeInspector(harness.GitClient, new Held(harness.FileSystem, Path.Combine(second, "gitdir")), harness.Platform, harness.Output);

        Assert.Equal("feat1", Path.GetFileName(second));
        Assert.Equal("feat", Path.GetFileName(await inspector.RecordDirectoryAsync(temp.Path, temp.Combine("a", "feat"), token)));
        Assert.Null(await inspector.RecordDirectoryAsync(temp.Path, temp.Combine("elsewhere"), token));
        Assert.Null(await inspector.RecordDirectoryAsync(temp.Path, temp.Combine("fea"), token));

        var untold = await Assert.ThrowsAsync<HarnessException>(() => inspector.RecordDirectoryAsync(temp.Path, temp.Combine("b", "feat"), token));

        Assert.Equal(HarnessExit.FileFailed, untold.ExitCode);
        Assert.Equal($"Could not read git's worktree record '{Path.Combine(Path.GetFullPath(second), "gitdir")}': {Held.Why}", untold.Message.TrimEnd('.'));
    }

    /// <summary>The inspector a deletion looks through, over the harness's own git and disk.</summary>
    private static WorktreeInspector Inspector(HarnessFactory harness)
        => new(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output);

    private static async Task<HarnessFactory> PrepareAsync(TempDirectory temp)
    {
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, new HarnessConfig { Worktrees = Relaxed });
        await harness.CommitAllAsync(temp.Path, "init", TestContext.Current.CancellationToken);

        return harness;
    }
}
