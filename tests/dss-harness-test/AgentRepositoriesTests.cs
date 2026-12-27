using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// An agent's repository: a git repository of its own, borrowing the main checkout's objects through its alternates,
/// holding no ref but its detached HEAD, its configuration the main checkout's included and then its own, and the commit it
/// stands on kept alive in the main checkout before anything of it is made.
/// </summary>
public sealed class AgentRepositoriesTests
{
    private static readonly WorktreeAddress Address = WorktreeAddress.Nested("o1", "a");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A new agent's repository reads the main checkout's objects through its alternates, holds no ref at all, stands
    /// detached at the main checkout's HEAD, and is no worktree git records in the main checkout: nothing done in it can
    /// write the main checkout's refs or objects.
    /// </summary>
    [Fact]
    public async Task ANewAgentRepository_BorrowsMainsObjects_AndHoldsNoRefButItsDetachedHead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.Equal(head, made.BaseCommit);
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token));
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));
        Assert.Equal("test repository", File.ReadAllText(Path.Combine(path, "README.md")));

        // Detached: HEAD names no branch, and no ref of any kind is there to name one.
        Assert.Equal(1, (await harness.GitClient.RunAsync(path, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken: Token)).ExitCode);
        Assert.Equal(string.Empty, (await harness.RunGitAsync(path, ["for-each-ref"], Token)).StandardOutput);
        Assert.Equal(
            [Path.Join(await CommonAsync(harness, main), "objects")],
            (await harness.RunGitAsync(path, ["count-objects", "-v"], Token)).OutputLines
                .Where(line => line.StartsWith("alternate: ", StringComparison.Ordinal))
                .Select(line => PlatformPaths.MadeWhole(line["alternate: ".Length..], OperatingSystem.IsWindows(), directory: true)));
        Assert.Equal(string.Empty, (await harness.RunGitAsync(path, ["status", "--porcelain"], Token)).StandardOutput);

        // The main checkout records no worktree: the repository is not one of its linked worktrees.
        var worktrees = (await harness.GitClient.ListWorktreesAsync(main, Token)).Placed;
        Assert.Equal([(main, true)], worktrees.Select(worktree => (worktree.Path, worktree.IsMain)));
    }

    /// <summary>
    /// A main checkout this process has pinned - every isolated launch of the same run pins it - steers nothing of the
    /// repository's making: git given the pin's own git directory there would take it for the init's target and make
    /// nothing at the path, so the making runs in the repository it makes.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutTheToolHasPinned_StillGetsTheRepositoryMadeAtItsPath()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var git = Path.Combine(main, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(main, git, git, written: [main]);
        var pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);

        var made = await Repositories(harness, pinned).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));
        Assert.Equal(head, made.BaseCommit);
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>
    /// Its configuration includes the main checkout's first, so filters, line endings, remotes and identity are the main
    /// checkout's, live; then what git init probed of the file system; then its own keys, which outrank both: no automatic
    /// housekeeping, the main checkout's large-file store, and the mark naming the main checkout and the agent.
    /// </summary>
    [Fact]
    public async Task ItsConfiguration_IncludesMains_ThenItsOwnKeys_InThatOrder()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var common = await CommonAsync(harness, main);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);

        // What git init writes of this file system, read from a repository made beside it the same way.
        var probe = temp.Combine("probe");
        await harness.RunGitAsync(temp.Path, ["-c", "init.defaultRefFormat=files", "init", "--quiet", "--template=", "--object-format=sha1", probe], Token);

        Assert.Equal(
            [
                $"include.path={Path.Join(common, "config")}",
                .. (await harness.RunGitAsync(probe, ["config", "--file", Path.Combine(probe, ".git", "config"), "--list"], Token)).OutputLines,
                "core.logallrefupdates=true",
                "gc.auto=0",
                "maintenance.auto=false",
                "fetch.writecommitgraph=false",
                $"lfs.storage={Path.Join(common, "lfs")}",
                $"harness.maincheckout={main}",
                "harness.agent=o1/a",
            ],
            (await harness.RunGitAsync(path, ["config", "--file", Path.Combine(path, ".git", "config"), "--list"], Token)).OutputLines);

        // Live: the identity the main checkout's configuration names is the repository's, read through the include.
        Assert.Equal("harness@test.invalid", (await harness.RunGitAsync(path, ["config", "user.email"], Token)).StandardOutput.Trim());
    }

    /// <summary>
    /// The commit is kept alive in the main checkout before anything of the repository is made, and where that cannot be
    /// done nothing is made at all: a repository whose commit nothing keeps alive loses it to the main checkout's first
    /// prune once its branch moves on.
    /// </summary>
    [Fact]
    public async Task ItsKeepalive_IsWrittenBeforeAnythingIsMade_AndAFailureMakesNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);

        var recorded = new InterceptingGitClient(harness.GitClient);
        Assert.Null((await Repositories(harness, recorded).MakeAsync(main, Address, path, Token)).Failure);

        // The order of what was run, by subcommand: the keepalive before git init.
        var order = recorded.Runs.Select(run => run.Arguments.SkipWhile(argument => argument == "-c" || argument.Contains('=', StringComparison.Ordinal)).First()).ToList();
        Assert.Equal(["rev-parse", "config", "update-ref", "init", "checkout", "count-objects"], order);

        var refusing = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["update-ref", ..] ? new GitCommandResult(128, string.Empty, "fatal: the ref store is read-only") : null,
        };
        var second = Path.Combine(Path.GetDirectoryName(path)!, "b");

        var refused = await Repositories(harness, refusing).MakeAsync(main, WorktreeAddress.Nested("o1", "b"), second, Token);

        Assert.Null(refused.BaseCommit);
        Assert.Equal(HarnessExit.FileFailed, refused.Failure!.ExitCode);
        Assert.Equal(
            $"The repository 'o1/b' works in could not be made at '{second}': the commit it is made at, {head!}, could not be kept alive in the main "
            + "checkout as 'refs/harness/worktree-base/o1/b': fatal: the ref store is read-only. Nothing was created.",
            refused.Failure.Message);
        Assert.False(Directory.Exists(second));
        Assert.DoesNotContain(refusing.Runs, run => run.Arguments.Contains("init", StringComparer.Ordinal));
    }

    /// <summary>
    /// A git the system had no room to start, once the repository's directory is made, leaves nothing of it: the making says so
    /// as git's failing, to be tried again, and the next makes it. The directory left behind, holding no repository, would be
    /// refused as no worktree by every step of its agent after.
    /// </summary>
    [Fact]
    public async Task ARepositoryWhoseGitDidNotStart_IsTakenBack_AndMadeByTheNextTry()
    {
        using var temp = new TempDirectory();
        var making = false;
        NoRoomOnce full = null!;
        var harness = new HarnessFactory(processes: inner => full = new NoRoomOnce(inner, request => making && request.Arguments.Contains("init")));
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        making = true;

        var refused = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.True(full.Met);
        Assert.Equal((HarnessExit.ToolMissing, true), (refused.Failure!.ExitCode, refused.Failure.GitFailed));
        Assert.EndsWith("What was made of it was taken back: nothing was created.", refused.Failure.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(path));

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.Equal("test repository", File.ReadAllText(Path.Combine(path, "README.md")));
    }

    /// <summary>
    /// The main checkout's common directory is read as git printed it, never trimmed, and made whole by the one reading of a
    /// place git prints: one that is no whole path - a git answering it relative to where it ran - is refused naming it and
    /// the remedy, and nothing is created.
    /// </summary>
    [Fact]
    public async Task ACommonDirectoryNoReaderCanTell_IsRefused_AndNothingIsCreated()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var answering = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["rev-parse", "--path-format=absolute", "--git-common-dir", ..] ? new GitCommandResult(0, ".git\nsha1\nfalse\n", string.Empty) : null,
        };

        var refused = await Repositories(harness, answering).MakeAsync(main, Address, path, Token);

        Assert.Equal(
            (HarnessExit.FileFailed, $"The repository 'o1/a' works in could not be made at '{path}': git answered '.git' for the common directory of '{main}', which "
                + "is no whole path, read from wherever each program reading it starts, so no place of it can be told; run a git that answers it as a whole path. "
                + "Nothing was created."),
            (refused.Failure!.ExitCode, refused.Failure.Message));
        Assert.False(Directory.Exists(path));
        Assert.DoesNotContain(answering.Runs, run => run.Arguments.Contains("init", StringComparer.Ordinal));
    }

    /// <summary>
    /// The main checkout's configured large-file store is read as git printed it, never trimmed, from its common directory
    /// where relative, by the one reading of a place git prints: a name ending in a space is the repository's store as it is
    /// spelt off Windows, and on Windows, which reads it as another directory wherever it is read whole, refused naming the
    /// value and the setting to set, and nothing is created.
    /// </summary>
    [Fact]
    public async Task AConfiguredLargeFileStore_IsReadAsGitPrintsIt_AndOneNoReaderCanTellIsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var common = await CommonAsync(harness, main);
        await harness.RunGitAsync(main, ["config", "lfs.storage", "store "], Token);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(
                (HarnessExit.FileFailed, $"The repository 'o1/a' works in could not be made at '{path}': git answered 'store ' for lfs.storage of '{main}', "
                    + "which Windows reads as another place wherever it is read whole, so no place of it can be told; set lfs.storage to one in a directory "
                    + "on a drive or a share whose names Windows keeps as they are spelt. Nothing was created."),
                (made.Failure!.ExitCode, made.Failure.Message));
            Assert.False(Directory.Exists(path));

            return;
        }

        Assert.Null(made.Failure);
        Assert.Equal([Path.Join(common, "store ")], (await harness.RunGitAsync(path, ["config", "--null", "lfs.storage"], Token)).StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// A configured large-file store rooted with no drive is read as git-lfs reads it: below the main checkout's common
    /// directory - on Windows, where git-lfs takes <c>/lfs-store</c> and <c>\lfs-store</c> for relative and joins them there,
    /// as on Linux and macOS, where <c>\lfs-store</c> is a name - never refused, the repository made sharing that store.
    /// </summary>
    [Theory]
    [InlineData("/lfs-store")]
    [InlineData(@"\lfs-store")]
    public async Task AConfiguredLargeFileStoreRootedWithNoDrive_IsBelowTheCommonDirectory_AsGitLfsReadsIt(string value)
    {
        Assert.SkipWhen(value.StartsWith('/') && !OperatingSystem.IsWindows(), "Off Windows /lfs-store is a whole path, read as it is, outside the test's own directory.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var common = await CommonAsync(harness, main);
        await harness.RunGitAsync(main, ["config", "lfs.storage", value], Token);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.Equal(
            [Path.Join(common, OperatingSystem.IsWindows() ? "lfs-store" : value)],
            (await harness.RunGitAsync(path, ["config", "--null", "lfs.storage"], Token)).StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// A repository that fails part way - here its checkout - is taken back whole: its directory and the keepalive written
    /// for it go, and what is said is that nothing was created.
    /// </summary>
    [Fact]
    public async Task AFailedCheckout_TakesBackTheDirectoryAndTheKeepalive()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);

        // git's own checkout runs and writes the tree; its answer is then a failure, so the tree is there to be taken back.
        var failing = new InterceptingGitClient(harness.GitClient)
        {
            AfterRun = (arguments, result) => arguments is ["checkout", ..] ? new GitCommandResult(1, string.Empty, "error: the checkout was stopped") : result,
        };

        var made = await Repositories(harness, failing).MakeAsync(main, Address, path, Token);

        Assert.Equal(HarnessExit.FileFailed, made.Failure!.ExitCode);
        Assert.Equal(
            $"The repository 'o1/a' works in could not be made at '{path}': git could not check out {head!} in it: error: the checkout was stopped. "
            + "What was made of it was taken back: nothing was created.",
            made.Failure.Message);
        Assert.False(Directory.Exists(path));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>
    /// A repository whose making is stopped as git checks it out - the caller's stop given there, or a code of its own raised
    /// there, a file failure the harness met - is taken back whole, and ends in the code of what stopped it
    /// (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>): interrupted (130), or the code raised, kept - never git's
    /// failing (20).
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.Cancelled)]
    [InlineData(HarnessExit.FileFailed)]
    public async Task AMakingStoppedAtItsCheckout_EndsInTheCodeOfWhatStoppedIt_TakenBackWhole(int code)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        await stop.CancelAsync();
        Exception raised = code == HarnessExit.Cancelled ? new OperationCanceledException(stop.Token) : new HarnessException(code, "The disk is full.");
        var stopping = new InterceptingGitClient(harness.GitClient)
        {
            AfterRun = (arguments, result) => arguments is ["checkout", ..] ? throw raised : result,
        };

        var made = await Repositories(harness, stopping).MakeAsync(main, Address, path, Token);

        Assert.Equal(
            (code, $"The repository 'o1/a' works in could not be made at '{path}': {raised.Message} What was made of it was taken back: nothing was created."),
            (made.Failure!.ExitCode, made.Failure.Message));
        Assert.False(Directory.Exists(path));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>
    /// A repository that fails part way, whose directory leads past a place the walk could not see past as it is taken
    /// back, raises that place - never a directory that could not be removed, said to be deleted by hand.
    /// </summary>
    [Fact]
    public async Task ATakeBackUntoldPastAPlace_IsRaisedNamingIt_NeverADirectoryThatCouldNotBeRemoved()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var path = outside.Combine("o1", "a");
        var failing = new InterceptingGitClient(harness.GitClient)
        {
            AfterRun = (arguments, result) => arguments is ["checkout", ..] ? new GitCommandResult(1, string.Empty, "error: the checkout was stopped") : result,
        };
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), path);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => new AgentRepositories(failing, untold).MakeAsync(main, Address, path, Token));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// Where the way to the agent's repository inside the main checkout cannot be held - the main checkout's root leads
    /// past a place the walk could not see past - the making raises that place, never a way that could not be held, failed
    /// as such; nothing is made and no commit is kept alive for it.
    /// </summary>
    [Fact]
    public async Task AWayInsideTheMainCheckoutUntoldPastAPlace_IsRaisedNamingIt_NothingMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.Hold), main);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => new AgentRepositories(harness.GitClient, untold).MakeAsync(main, Address, path, Token));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.False(Directory.Exists(path));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>
    /// Made from a main checkout whose history is cut short, the repository is cut short in the same places, so a walk of
    /// its history stops there rather than looking for parents neither store holds.
    /// </summary>
    [Fact]
    public async Task AShallowMain_GivesItsShallowFile()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var origin = temp.Combine("origin");
        Directory.CreateDirectory(origin);
        await harness.InitializeGitRepositoryAsync(origin, Token);
        File.WriteAllText(Path.Combine(origin, "second.txt"), "second\n");
        await harness.CommitAllAsync(origin, "second", Token);

        var shallow = temp.Combine("main");
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--depth", "1", new Uri(origin).AbsoluteUri, shallow], Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(shallow, Token))!.Path;
        var path = Path.Combine(main, "trees", "o1", "a");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.Equal(File.ReadAllText(Path.Combine(main, ".git", "shallow")), File.ReadAllText(Path.Combine(path, ".git", "shallow")));
        Assert.Equal("true", (await harness.RunGitAsync(path, ["rev-parse", "--is-shallow-repository"], Token)).StandardOutput.Trim());
        Assert.Equal("1", (await harness.RunGitAsync(path, ["rev-list", "--count", "HEAD"], Token)).StandardOutput.Trim());
    }

    /// <summary>A main checkout whose objects are named by SHA-256 gives a repository that names them the same way, or it could read none of them.</summary>
    [Fact]
    public async Task ASha256Main_GivesASha256Repository()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "--object-format=sha256", "."], Token);
        HarnessFactory.HoldStill(temp.Path);
        temp.WriteFile("a.txt", "a\n");
        await harness.CommitAllAsync(temp.Path, "one", Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.Equal(64, head!.Length);
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token));
        Assert.Equal("sha256", (await harness.RunGitAsync(path, ["rev-parse", "--show-object-format"], Token)).StandardOutput.Trim());
        Assert.Equal("a\n", File.ReadAllText(Path.Combine(path, "a.txt")));
    }

    /// <summary>
    /// A file git-lfs keeps is checked out from the main checkout's large-file store, which the repository names as its
    /// own: it keeps no store of its own, and nothing of the main checkout's is linked or copied into it.
    /// </summary>
    [Fact]
    public async Task ItsLfsStorage_IsMains_AndNothingIsLinkedIntoIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        Assert.SkipUnless((await harness.GitClient.RunAsync(temp.Path, ["lfs", "version"], cancellationToken: Token)).Succeeded, "git-lfs is not installed, and the store an agent's repository shares is git-lfs's.");

        // Its filters in the main checkout's own configuration alone, which the repository includes; no hooks.
        await harness.RunGitAsync(temp.Path, ["lfs", "install", "--local", "--skip-repo"], Token);
        temp.WriteFile(".gitattributes", "*.bin filter=lfs diff=lfs merge=lfs -text\n");
        temp.WriteFile("big.bin", "large contents\n");
        await harness.CommitAllAsync(temp.Path, "large", Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var common = await CommonAsync(harness, main);

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Null(made.Failure);
        Assert.Equal("large contents\n", File.ReadAllText(Path.Combine(path, "big.bin")));
        Assert.Equal(Path.Join(common, "lfs"), (await harness.RunGitAsync(path, ["config", "lfs.storage"], Token)).StandardOutput.Trim());
        Assert.False(Directory.Exists(Path.Combine(path, ".git", "lfs")));
    }

    /// <summary>
    /// Once the main checkout's branch moves on and its gc prunes everything unreachable, the commit the repository stands
    /// on is still in the store it borrows from - its keepalive reaches it - and git still works there.
    /// </summary>
    [Fact]
    public async Task MainsGcAfterItsBranchMovesOn_KeepsTheBase()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "only here\n");
        await harness.CommitAllAsync(temp.Path, "base", Token);
        var (main, path) = await PlaceAsync(harness, temp);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);

        Assert.Null((await Repositories(harness).MakeAsync(main, Address, path, Token)).Failure);

        // The branch leaves the base behind, nothing but the keepalive reaches it, and gc prunes all else at once.
        File.WriteAllText(Path.Combine(main, "a.txt"), "moved on\n");
        await harness.RunGitAsync(main, ["commit", "--quiet", "--all", "--amend", "-m", "moved on"], Token);
        await harness.RunGitAsync(main, ["reflog", "expire", "--expire=now", "--all"], Token);
        await harness.RunGitAsync(main, ["gc", "--quiet", "--prune=now"], Token);

        Assert.True((await harness.GitClient.RunAsync(main, ["cat-file", "-e", head + "^{commit}"], cancellationToken: Token)).Succeeded);
        Assert.Equal(string.Empty, (await harness.RunGitAsync(path, ["status", "--porcelain"], Token)).StandardOutput);
        Assert.Equal("only here\n", (await harness.RunGitAsync(path, ["show", "HEAD:a.txt"], Token)).StandardOutput);
    }

    /// <summary>
    /// A command run inside an agent's repository, which git names its own main checkout, finds the main checkout its mark
    /// names: the repository is the tree acted on, and every piece of the harness's state - the worktrees root, the run
    /// lock, the orchestrators - resolves in the main checkout, as from inside a linked worktree.
    /// </summary>
    [Fact]
    public async Task LocatingFromInsideAnAgentRepository_FindsItsMainCheckout()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        Assert.Null((await Repositories(harness).MakeAsync(main, Address, path, Token)).Failure);
        Directory.CreateDirectory(Path.Combine(path, "deeper"));

        foreach (var start in new[] { path, Path.Combine(path, "deeper") })
        {
            var layout = await harness.RepositoryLocator.LocateAsync(start, Token);

            PathAssert.Same(path, layout!.RepositoryRoot);
            Assert.Equal(main, layout.MainCheckoutRoot);
            Assert.True(layout.IsWorktree(harness.Platform));
        }

        // The main checkout is still its own.
        var mains = await harness.RepositoryLocator.LocateAsync(main, Token);
        Assert.Equal(new Core.Repository.HarnessLayout(main, main), mains);
    }

    /// <summary>
    /// A main checkout whose <c>.git</c> is a link to a git directory kept elsewhere, as git allows, is located as git locates
    /// it - its own configuration read through the link, the git directory held where it leads - where no live launch's work
    /// writes it; where one's does, which could have put the link there, the link is refused, never followed, in the code
    /// of a file failure the harness met reading the repository's configuration.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMainCheckoutWhoseGitIsALink_IsLocated_ButRefusedWhereTheWorkWritesIt(bool written)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var checkout = temp.Combine("main");
        var store = temp.Combine("store.git");
        Directory.CreateDirectory(checkout);
        await harness.InitializeGitRepositoryAsync(checkout, Token);
        Directory.Move(Path.Combine(checkout, ".git"), store);
        TestLinks.DirectoryLink(Path.Combine(checkout, ".git"), store);
        var root = (await harness.GitClient.GetRepositoryRootAsync(checkout, Token))!;
        var pins = new GitDirectoryPins();

        if (written)
        {
            pins.Pin(root, store, store, written: [root]);
        }

        var locator = new Core.Repository.RepositoryLocator(harness.GitClient, harness.FileSystem, pins);

        if (!written)
        {
            Assert.Equal(new Core.Repository.HarnessLayout(root, root), await locator.LocateAsync(checkout, Token));
            return;
        }

        var link = Path.Combine(root, ".git");
        var refused = await Assert.ThrowsAsync<HarnessException>(() => locator.LocateAsync(checkout, Token));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            $"The configuration of the repository at '{root}' could not be read: '{link}' is reached through the link '{link}', which the tool "
            + "never follows in a place an isolated process writes.",
            refused.Message);
    }

    /// <summary>
    /// A repository whose mark names a main checkout that does not lend it its objects is refused, with why: never taken for
    /// a main checkout of its own, which would put every piece of the harness's state inside the agent's tree.
    /// </summary>
    [Fact]
    public async Task AMarkedRepositoryWhoseMainDoesNotLendIt_IsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var (main, path) = await PlaceAsync(harness, temp);
        Assert.Null((await Repositories(harness).MakeAsync(main, Address, path, Token)).Failure);
        var common = await CommonAsync(harness, main);
        var root = (await harness.GitClient.GetRepositoryRootAsync(path, Token))!;

        File.WriteAllText(Path.Combine(path, ".git", "objects", "info", "alternates"), string.Empty);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.RepositoryLocator.LocateAsync(path, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"'{root}' is an agent's repository of '{main}', which does not lend it its objects: '{Path.Join(common, "objects")}' is not among the object "
            + "directories git reads there. DssHarness keeps its state in the main checkout, and so runs nothing from here; run it from a "
            + $"main checkout, and delete '{root}' once nothing in it is needed.",
            refused.Message);
    }

    /// <summary>
    /// list-worktree lists an agent's repository by its address with the commit it was made at, beside a plain linked
    /// worktree, each said in --json as the kind of tree it is: a repository of its own, or one of git's worktrees.
    /// </summary>
    [Fact]
    public async Task ListWorktree_ListsAnAgentRepositoryByItsAddress_WithItsBase()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var root = new Core.Repository.HarnessLayout(main, main).WorktreesDirectoryUnder(OrchestrationKit.Settings.Root);
        var path = Path.Combine(root, "o1", "a");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var head = (await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token))!;

        Assert.Null((await Repositories(harness).MakeAsync(main, Address, path, Token)).Failure);
        var plain = await harness.WorktreeService.CreateAsync(main, "wt", useRandomName: false, Token);
        Assert.True(plain.Succeeded, plain.Outcome.Message);

        var listed = await harness.WorktreeService.ListAsync(main, Token);
        var text = WorktreeReports.List(listed, new HostCopyListing(), json: false);
        var json = WorktreeReports.List(listed, new HostCopyListing(), json: true);

        Assert.Equal("2 worktree(s)", text.Message);
        Assert.Equal([$"o1/a  base {head}", $"wt  base {head}"], text.Details);
        Assert.True(
            System.Text.Json.Nodes.JsonNode.DeepEquals(
                new System.Text.Json.Nodes.JsonArray(
                    new System.Text.Json.Nodes.JsonObject { ["name"] = "o1/a", ["kind"] = "repository", ["baseCommit"] = head, ["path"] = harness.FileSystem.ResolveLinks(path), ["copies"] = new System.Text.Json.Nodes.JsonArray() },
                    new System.Text.Json.Nodes.JsonObject { ["name"] = "wt", ["kind"] = "worktree", ["baseCommit"] = head, ["path"] = harness.FileSystem.ResolveLinks(plain.Path), ["copies"] = new System.Text.Json.Nodes.JsonArray() }),
                System.Text.Json.Nodes.JsonNode.Parse((string)json.Data![0])!["worktrees"]),
            (string)json.Data![0]);

        // Asked from inside the agent's repository, the command answers as from the main checkout.
        var fromMain = await CliRunner.RunAsync(["list-worktree", "--json", "-C", main], Token);
        var fromInside = await CliRunner.RunAsync(["list-worktree", "--json", "-C", path], Token);

        Assert.Equal(0, fromMain.ExitCode);
        Assert.Equal(fromMain.StandardOutput, fromInside.StandardOutput);
        Assert.Equal(fromMain.ExitCode, fromInside.ExitCode);
    }

    /// <summary>
    /// An orchestrator is not deleted while an agent's repository is below its directory, which is said as the worktree it
    /// is, by its address - never as a directory git records nothing at, which the person would be told to look in and
    /// delete by hand.
    /// </summary>
    [Fact]
    public async Task DeleteOrchestrator_RefusesAnAgentRepositoryBelow_AsAWorktreeNotAsUnrecorded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var main = (await kit.Harness.GitClient.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        Directory.CreateDirectory(kit.Worktrees);
        Assert.Null((await Repositories(kit.Harness).MakeAsync(main, Address, kit.Worktree("a"), Token)).Failure);

        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"Orchestrator 'o1' was not deleted: worktrees are left below '{kit.Worktrees}' - o1/a. Delete each with "
            + $"'{ToolPackage.Command} delete-worktree <address>' first. Nothing was changed.",
            refused.Message);
        Assert.True(Directory.Exists(Path.Combine(kit.Worktree("a"), ".git")));
    }

    /// <summary>
    /// What is below an orchestrator's directory, asked as delete-orchestrator asks it, holds no agent's repository a
    /// deletion takes away while git is asked about it: neither a worktree below nor a directory git records nothing at,
    /// which the person would be told to look in and delete - it is gone.
    /// </summary>
    /// <param name="asked">The command the tree is taken away at.</param>
    /// <param name="started">Whether git had started in it when it went.</param>
    [Theory]
    [InlineData("count-objects", false)]
    [InlineData("count-objects", true)]
    public async Task BelowAnOrchestrator_ARepositoryTakenAwayAsItIsAsked_IsNothing(string asked, bool started)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var main = (await kit.Harness.GitClient.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        Directory.CreateDirectory(kit.Worktrees);
        Assert.Null((await Repositories(kit.Harness).MakeAsync(main, Address, kit.Worktree("a"), Token)).Failure);
        var git = InterceptingGitClient.TakingAway(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Worktree("a"), asked, started);

        var below = await new WorktreeInspector(git, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output)
            .FindWorktreesBelowAsync(main, Path.GetDirectoryName(kit.Worktrees)!, kit.Worktrees, orchestrators: true, Token);

        Assert.Empty(below.Worktrees);
        Assert.Empty(below.Unrecorded);
        Assert.Empty(below.Moved);
        Assert.False(Directory.Exists(kit.Worktree("a")));
    }

    /// <summary>
    /// git that cannot answer about an agent's repository that is still there fails the listing, saying why: only one taken
    /// away while it is asked about is read as no tree, never one git merely could not be asked about.
    /// </summary>
    [Fact]
    public async Task ARepositoryStillThereThatGitCannotAnswerAbout_FailsTheListing()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRunIn = (_, arguments) => arguments.Contains("count-objects", StringComparer.Ordinal)
                ? new GitCommandResult(128, string.Empty, InterceptingGitClient.LostItsDirectory)
                : null,
        };

        var failed = await Assert.ThrowsAsync<HarnessException>(() => Service(harness, harness.FileSystem, git).ListAsync(main, Token));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal($"Which objects the repository at '{path}' borrows could not be read: {InterceptingGitClient.LostItsDirectory}.", failed.Message);
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// An agent's repository holding a change is not deleted, and nothing of it is removed: the refusal names the change and
    /// what keeps it - a fold into the main tree - since a branch or a stash made in it would go with it.
    /// </summary>
    [Fact]
    public async Task AnAgentRepositoryWithAChange_IsRefused_NothingRemoved()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var head = await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);
        File.WriteAllText(Path.Combine(path, "README.md"), "changed\n");

        var refused = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'o1/a' was not deleted, because it has 1 uncommitted change(s) that would be lost: README.md (fold-agent brings them "
            + "into the main tree, or pass --discard-uncommitted to delete them with the worktree); fix that, or pass --force to delete it anyway.",
            refused.Outcome.Message);
        Assert.Equal("changed\n", File.ReadAllText(Path.Combine(path, "README.md")));
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>
    /// A commit made inside an agent's repository, which no ref of the main checkout's reaches, is counted and refuses the
    /// deletion: its own store, deleted with it, is the only place it is.
    /// </summary>
    [Fact]
    public async Task ACommitMadeInside_IsCounted()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        File.WriteAllText(Path.Combine(path, "made.txt"), "made inside\n");
        await harness.CommitAllAsync(path, "inside", Token);
        var inside = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;

        var refused = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'o1/a' was not deleted, because 1 commit(s) up to {inside} were made in its own repository, and no ref of the main "
            + $"checkout's reaches them (run 'git -C {main} fetch {path} HEAD' and branch FETCH_HEAD there, or push them); fix that, or pass "
            + "--force to delete it anyway.",
            refused.Outcome.Message);
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// A commit made inside that HEAD no longer reaches is counted whatever HEAD is - on a branch with no commit yet, back
    /// where the tree was made, on a commit of its own beside it - by the log the repository keeps though the main checkout's
    /// configuration, which it includes, keeps none; and the refusal says how to see and keep it, which does.
    /// </summary>
    [Theory]
    [InlineData("unborn", false)]
    [InlineData("unborn", true)]
    [InlineData("back", false)]
    [InlineData("beside", false)]
    public async Task ACommitItsHeadWasMovedOff_IsCounted_WhateverHeadIs(string head, bool onABranch)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        await harness.RunGitAsync(temp.Path, ["config", "core.logAllRefUpdates", "false"], Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var path = await MakeBelowRootAsync(harness, main);
        var based = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;

        if (onABranch)
        {
            await harness.RunGitAsync(path, ["switch", "--quiet", "-c", "work"], Token);
        }

        await harness.RunGitAsync(path, ["commit", "--quiet", "--allow-empty", "-m", "inside"], Token);
        var inside = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;
        await harness.RunGitAsync(path, head == "unborn" ? ["switch", "--quiet", "--orphan", "fresh"] : ["checkout", "--quiet", "--detach", based], Token);
        var own = string.Empty;

        if (head == "beside")
        {
            await harness.RunGitAsync(path, ["commit", "--quiet", "--allow-empty", "-m", "beside"], Token);
            var beside = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;
            own = $"1 commit(s) up to {beside} were made in its own repository, and no ref of the main checkout's reaches them "
                + $"(run 'git -C {main} fetch {path} HEAD' and branch FETCH_HEAD there, or push them); ";
        }

        Assert.Empty(await harness.GitClient.GetStatusAsync(path, Token));

        var refused = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains(
            $"because {own}1 commit(s) its HEAD does not reach were made in its own repository, and no ref of the main checkout's reaches them "
            + $"(run 'git -C {path} log --all --reflog --not --alternate-refs' to see them, then 'git -C {path} branch <name> <commit>' and "
            + $"'git -C {main} fetch {path} <name>:<name>' for each to keep)",
            refused.Outcome.Message,
            StringComparison.Ordinal);

        // What it says to do does: the commit is seen, and kept by the main checkout's own ref.
        Assert.Contains(inside, (await harness.RunGitAsync(path, ["log", "--format=%H", "--all", "--reflog", "--not", "--alternate-refs"], Token)).OutputLines);
        await harness.RunGitAsync(path, ["branch", "kept", inside], Token);
        await harness.RunGitAsync(main, ["fetch", "--quiet", path, "kept:kept"], Token);

        if (head != "beside")
        {
            Assert.Equal(HarnessExit.Success, (await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token)).Outcome.ExitCode);
        }

        Assert.Equal(inside, await harness.GitClient.ResolveCommitAsync(main, "refs/heads/kept", Token));
    }

    /// <summary>
    /// A commit HEAD was moved off whose work stands elsewhere, or was put in another's place on purpose, keeps nothing from
    /// the deletion: one an amend, a reset or a rebase replaced; one gone away from whose files the main checkout holds as it
    /// left them, folded and not committed, or committed among others and changed since, a part of them so and a part so; and
    /// one whose patch it took, however the person's configuration has git write one.
    /// </summary>
    [Theory]
    [InlineData("amended")]
    [InlineData("reset to its base, its changes folded otherwise")]
    [InlineData("rebased")]
    [InlineData("folded and not committed")]
    [InlineData("folded, committed and changed since")]
    [InlineData("its patch taken")]
    [InlineData("two of them, folded as one")]
    [InlineData("a part committed and a part not")]
    public async Task ACommitLeftOnPurpose_OrWhoseWorkStandsElsewhere_KeepsNothingFromTheDeletion(string how)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        File.WriteAllText(Path.Combine(main, "shared.txt"), string.Concat(Enumerable.Range(1, 30).Select(line => $"{line}\n")));
        await harness.CommitAllAsync(main, "shared", Token);
        var path = await MakeBelowRootAsync(harness, main);
        var based = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;
        Task GitAsync(string directory, params string[] arguments) => harness.RunGitAsync(directory, arguments, Token);
        void Write(string root, string name, string text) => File.WriteAllText(Path.Combine(root, name), text);

        var changed = string.Concat(Enumerable.Range(1, 30).Select(line => line == 25 ? "the agent's\n" : $"{line}\n"));
        Write(path, "shared.txt", changed);
        Write(path, "made.txt", "made\n");
        await harness.CommitAllAsync(path, "inside", Token);
        var inside = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;

        switch (how)
        {
            case "amended":
                Write(path, "made.txt", "made better\n");
                await GitAsync(path, "commit", "--quiet", "--amend", "--all", "--message", "better");
                await GitAsync(path, "reset", "--quiet", "--hard", based);
                break;
            case "reset to its base, its changes folded otherwise":
                await GitAsync(path, "reset", "--quiet", "--soft", based);
                Write(path, "made.txt", "made better\n");
                Write(main, "made.txt", "made better\n");
                await GitAsync(path, "reset", "--quiet", "--hard", based);
                break;
            case "rebased":
                await GitAsync(main, "commit", "--quiet", "--allow-empty", "--message", "since");
                var since = (await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token))!;
                await GitAsync(path, "rebase", "--quiet", since);
                await GitAsync(main, "fetch", "--quiet", path, "HEAD:refs/heads/kept");
                break;
            case "folded and not committed":
                Write(main, "shared.txt", changed);
                Write(main, "made.txt", "made\n");
                await GitAsync(path, "checkout", "--quiet", "--detach", based);
                break;
            case "folded, committed and changed since":
                Write(main, "shared.txt", changed);
                Write(main, "made.txt", "made\n");
                Write(main, "another.txt", "another agent's\n");
                await harness.CommitAllAsync(main, "folds of two", Token);
                Write(main, "made.txt", "changed since\n");
                await harness.CommitAllAsync(main, "since", Token);
                await GitAsync(path, "checkout", "--quiet", "--detach", based);
                break;
            case "its patch taken":
                // Beside another change of the same file, so no version of it is the agent's.
                Write(main, "shared.txt", string.Concat(Enumerable.Range(1, 30).Select(line => line == 3 ? "the main tree's\n" : $"{line}\n")));
                await harness.CommitAllAsync(main, "beside it", Token);
                await GitAsync(main, "fetch", "--quiet", path, "HEAD");
                await GitAsync(main, "cherry-pick", "FETCH_HEAD");
                await GitAsync(path, "checkout", "--quiet", "--detach", based);
                break;
            case "two of them, folded as one":
                Write(path, "made.txt", "made better\n");
                await harness.CommitAllAsync(path, "inside again", Token);
                Write(main, "shared.txt", changed);
                Write(main, "made.txt", "made better\n");
                await harness.CommitAllAsync(main, "fold", Token);
                await GitAsync(path, "checkout", "--quiet", "--detach", based);
                break;
            case "a part committed and a part not":
                Write(main, "shared.txt", changed);
                await harness.CommitAllAsync(main, "a part", Token);
                Write(main, "made.txt", "made\n");
                await GitAsync(path, "checkout", "--quiet", "--detach", based);
                break;
        }

        Assert.NotEqual(inside, await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token));

        var deleted = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.True(HarnessExit.Success == deleted.Outcome.ExitCode, deleted.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// A commit gone away from whose work the main checkout did not take is counted, whatever else there looks like it: a
    /// version its history held before they parted, which the commit took the file back to, or the same change made there and
    /// undone before; the same lines but for their spaces; the object in its store that no ref reaches, fetched, or its own
    /// and amended away.
    /// </summary>
    [Theory]
    [InlineData("a file taken back to an older version")]
    [InlineData("the same change made and undone before")]
    [InlineData("the same lines with other spaces")]
    [InlineData("fetched, and kept by no ref")]
    [InlineData("the main checkout's own, kept by no ref")]
    public async Task ACommitWhoseWorkTheMainCheckoutDidNotTake_IsCounted(string how)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;

        async Task CommitAsync(string root, string text)
        {
            File.WriteAllText(Path.Combine(root, "shared.txt"), text);
            await harness.CommitAllAsync(root, "shared", Token);
        }

        await CommitAsync(main, "one\n");
        await CommitAsync(main, "two\n");

        if (how == "the same change made and undone before")
        {
            await CommitAsync(main, "one\n");
            await CommitAsync(main, "two\n");
        }

        var path = await MakeBelowRootAsync(harness, main);
        var based = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;

        if (how == "the main checkout's own, kept by no ref")
        {
            File.WriteAllText(Path.Combine(main, "shared.txt"), "amended\n");
            await harness.RunGitAsync(main, ["commit", "--quiet", "--amend", "--all", "--message", "amended"], Token);
            var now = (await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token))!;
            await harness.RunGitAsync(path, ["checkout", "--quiet", "--detach", now], Token);
            await harness.RunGitAsync(main, ["update-ref", "refs/harness/worktree-base/o1/a", now], Token);
        }
        else
        {
            await CommitAsync(path, how.StartsWith("the same lines", StringComparison.Ordinal) ? "if\n    two\n" : how.StartsWith("fetched", StringComparison.Ordinal) ? "three\n" : "one\n");

            if (how == "the same lines with other spaces")
            {
                await CommitAsync(main, "if\n\ttwo\n");
            }
            else if (how == "fetched, and kept by no ref")
            {
                await harness.RunGitAsync(main, ["fetch", "--quiet", "--no-write-fetch-head", path, "HEAD"], Token);
            }

            await harness.RunGitAsync(path, ["checkout", "--quiet", "--detach", based], Token);
        }

        var refused = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("because 1 commit(s) its HEAD does not reach were made in its own repository", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
    }

    /// <summary>A commit made in an agent's repository while its commits are counted is counted: with those left asked for first, HEAD reaches it as the rest are.</summary>
    [Fact]
    public async Task ACommitMadeWhileThoseLeftAreLookedFor_IsCounted()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var based = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;
        File.WriteAllText(Path.Combine(path, "left.txt"), "left\n");
        await harness.CommitAllAsync(path, "left", Token);
        await harness.RunGitAsync(path, ["checkout", "--quiet", "--detach", based], Token);
        var made = false;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeListBeyondEveryRef = directory =>
            {
                if (!made)
                {
                    made = true;
                    File.WriteAllText(Path.Combine(directory, "since.txt"), "since\n");
                    harness.CommitAllAsync(directory, "since", Token).GetAwaiter().GetResult();
                }
            },
        };

        var refused = await WorktreeRemovalTests.Service(harness, git).DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.True(made);
        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("because 2 commit(s) its HEAD does not reach were made in its own repository", refused.Outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>However many commits were left, git is asked the same few times, and of those the main checkout took one by one, or as one, none is told.</summary>
    [Fact]
    public async Task HoweverManyWereLeft_GitIsAskedAsOften()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var based = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;
        var asked = 0;
        var git = new InterceptingGitClient(harness.GitClient) { BeforeEveryCall = () => asked++ };
        var counts = new List<int>();

        async Task<IReadOnlySet<string>> LeftAsync()
        {
            asked = 0;
            var left = await new LeftCommits(git, harness.FileSystem).FindAsync(main, path, based, () => RefCommits.OfAsync(harness.GitClient, main, Token), Token);
            counts.Add(asked);
            return left;
        }

        for (var at = 1; at <= 4; at++)
        {
            File.WriteAllText(Path.Combine(path, $"{at}.txt"), $"{at}\n");
            await harness.CommitAllAsync(path, $"{at}", Token);
            await harness.RunGitAsync(path, ["checkout", "--quiet", "--detach", based], Token);

            Assert.Equal(at, (await LeftAsync()).Count);
        }

        for (var at = 1; at <= 3; at++)
        {
            File.WriteAllText(Path.Combine(main, $"{at}.txt"), $"{at}\n");
        }

        await harness.CommitAllAsync(main, "three as one", Token);

        Assert.Single(await LeftAsync());
        Assert.Single(counts.Distinct());
    }

    /// <summary>A commit gone away from of whose files the main checkout holds one and not the other is counted: part of its work stands nowhere else.</summary>
    [Fact]
    public async Task ACommitGoneAwayFrom_OfWhichTheMainCheckoutHoldsAPart_IsCounted()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var based = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;
        File.WriteAllText(Path.Combine(path, "one.txt"), "one\n");
        File.WriteAllText(Path.Combine(path, "two.txt"), "two\n");
        await harness.CommitAllAsync(path, "inside", Token);
        await harness.RunGitAsync(path, ["checkout", "--quiet", "--detach", based], Token);
        File.WriteAllText(Path.Combine(main, "one.txt"), "one\n");

        var refused = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("because 1 commit(s) its HEAD does not reach were made in its own repository", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
    }

    /// <summary>
    /// HEAD's log read as the moves it tells: a commit gone away from is left, until HEAD comes back to it and an amend or a
    /// reset replaces it, by whoever's name holds a tab; one HEAD was at that the next line does not begin at is left by a branch begun with no commit.
    /// </summary>
    [Fact]
    public void WhatHeadsLogSaysWasLeft()
    {
        static string Id(char digit) => new(digit, 40);
        static string Line(char from, char to, string why) => $"{Id(from)} {Id(to)} A\tB <a@example.com> 1700000000 +0000\t{why}\n";
        static string Away(char from, char to) => Line(from, to, $"checkout: moving from {Id(from)} to {Id(to)}");
        var made = Line('0', '1', $"checkout: moving from main to {Id('1')}") + Line('1', 'a', "commit: a");

        Assert.Empty(LeftCommits.LeftBy(string.Empty, Id('1')));
        Assert.Empty(LeftCommits.LeftBy(made, Id('a')));
        Assert.Equal([Id('a')], LeftCommits.LeftBy(made, null));
        Assert.Equal([Id('a')], LeftCommits.LeftBy(made + Away('a', '1'), Id('1')));
        Assert.Empty(LeftCommits.LeftBy(made + Line('a', '1', $"reset: moving to {Id('1')}"), Id('1')));
        Assert.Empty(LeftCommits.LeftBy(made + Line('a', 'b', "commit (amend): b"), Id('b')));
        Assert.Empty(LeftCommits.LeftBy(made + Away('a', '1') + Away('1', 'a') + Line('a', '1', $"reset: moving to {Id('1')}"), Id('1')));
        Assert.Equal([Id('a')], LeftCommits.LeftBy(made + Line('0', 'b', "commit (initial): b"), Id('b')));
    }

    /// <summary>
    /// Its changes waived, an agent's repository is deleted whole, the changes counted in what is said, and both of its
    /// keepalives go with it: nothing of it is left for them to keep.
    /// </summary>
    [Fact]
    public async Task DiscardUncommitted_DeletesItAndItsKeepalive()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        File.WriteAllText(Path.Combine(path, "README.md"), "changed\n");
        await harness.RunGitAsync(main, ["update-ref", "refs/harness/worktree-moving/o1/a", "HEAD"], Token);

        var deleted = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: Token);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal("removed worktree 'o1/a'", deleted.Outcome.Message);
        Assert.Equal([path, "discarded 1 uncommitted change(s): README.md"], deleted.Outcome.Details);
        Assert.False(Directory.Exists(path));
        Assert.Equal(string.Empty, (await harness.RunGitAsync(main, ["for-each-ref", "refs/harness/"], Token)).StandardOutput);
    }

    /// <summary>
    /// The object files git writes read-only in an agent's own store go with it: git has no removal of its own for a
    /// repository, and a deletion that stopped at one would leave half a repository behind.
    /// </summary>
    [Fact]
    public async Task ItsReadOnlyPacks_AreDeleted()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var head = (await harness.GitClient.ResolveCommitAsync(main, "HEAD", Token))!;
        File.WriteAllText(Path.Combine(path, "made.txt"), "made inside\n");
        await harness.CommitAllAsync(path, "inside", Token);
        await harness.RunGitAsync(path, ["repack", "--quiet", "-a", "-d"], Token);
        await harness.RunGitAsync(path, ["reset", "--quiet", "--hard", head], Token);

        // The pack holding the commit made inside is there, and git made it read-only.
        var pack = Assert.Single(Directory.GetFiles(Path.Combine(path, ".git", "objects", "pack"), "*.pack"));
        Assert.True(OperatingSystem.IsWindows()
            ? File.GetAttributes(pack).HasFlag(FileAttributes.ReadOnly)
            : !File.GetUnixFileMode(pack).HasFlag(UnixFileMode.UserWrite));

        var deleted = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal([path], deleted.Outcome.Details);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// Whatever was done inside an agent's repository - commits, a branch and a tag made there, a ref named as one of the
    /// main checkout's - and its deletion forced, the main checkout's refs are as they were before it was made, and its
    /// store whole: nothing of the agent's repository ever reaches the main checkout.
    /// </summary>
    [Fact]
    public async Task MainsRefsStandAsTheyWere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var before = (await harness.RunGitAsync(main, ["for-each-ref"], Token)).StandardOutput;
        var path = await MakeBelowRootAsync(harness, main);

        File.WriteAllText(Path.Combine(path, "made.txt"), "made inside\n");
        await harness.CommitAllAsync(path, "inside", Token);
        await harness.RunGitAsync(path, ["branch", "master"], Token);
        await harness.RunGitAsync(path, ["tag", "v1"], Token);
        await harness.RunGitAsync(path, ["update-ref", "refs/heads/main", "HEAD"], Token);

        var deleted = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: true, deleteEvidence: false, cancellationToken: Token);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal(before, (await harness.RunGitAsync(main, ["for-each-ref"], Token)).StandardOutput);
        Assert.Equal(string.Empty, (await harness.RunGitAsync(main, ["fsck", "--no-dangling", "--no-progress"], Token)).StandardOutput);
    }

    /// <summary>
    /// Forced, an agent's repository holding a change and a commit of its own is deleted unchecked, with its keepalive.
    /// </summary>
    [Fact]
    public async Task Forced_DeletesIt()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        File.WriteAllText(Path.Combine(path, "made.txt"), "made inside\n");
        await harness.CommitAllAsync(path, "inside", Token);
        File.WriteAllText(Path.Combine(path, "README.md"), "changed\n");

        var deleted = await harness.WorktreeService.DeleteAsync(main, "o1/a", force: true, deleteEvidence: false, cancellationToken: Token);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal("removed worktree 'o1/a'", deleted.Outcome.Message);
        Assert.Equal([path], deleted.Outcome.Details);
        Assert.False(Directory.Exists(path));
        Assert.Equal(string.Empty, (await harness.RunGitAsync(main, ["for-each-ref", "refs/harness/"], Token)).StandardOutput);
    }

    /// <summary>
    /// An agent's repository deleted whose directory could not be looked at after is not said to be there still, nor taken
    /// for gone: whether it is could not be told, in the failed look's own code (16), with what finishes it.
    /// </summary>
    [Fact]
    public async Task ADeletedRepositoryThatCannotBeLookedAt_FailsSayingWhy_NeverStillThereNorGone()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);

        var deleted = await Service(harness, new UnlookedAt(harness.FileSystem, path, () => !Directory.Exists(path)))
            .DeleteAsync(main, "o1/a", force: true, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'o1/a', an agent's repository, was deleted, but whether '{path}' still exists could not be told: {UnlookedAt.Why}. ",
            deleted.Outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent's repository is looked at once more just before its files go, as a linked worktree is: a file an agent still
    /// running wrote once its checks had passed, or a commit it made then, which its own store would take with it, refuses
    /// the deletion with nothing of it removed - where it used to be deleted straight after the checks, without a word.
    /// </summary>
    [Fact]
    public async Task WhatCameSinceItsChecks_RefusesItsDeletion_WithNothingRemoved()
    {
        using var temp = new TempDirectory();
        var (harness, main, path) = await InitializedAsync(temp);
        var late = Path.Combine(path, "late.txt");

        // Written as the last check runs, after everything that weighs its work has.
        var written = new ActsAsHoldsAreAsked(harness.FileSystem, () => File.WriteAllText(late, "written by an agent still running\n"));

        var refused = await Service(harness, written).DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'o1/a' was not deleted, because it has 1 uncommitted change(s) that would be lost: late.txt (fold-agent brings them "
            + "into the main tree, or pass --discard-uncommitted to delete them with the worktree); fix that, or pass --force to delete it "
            + "anyway. It changed since it was checked, and nothing of it was removed.",
            refused.Outcome.Message);
        Assert.True(File.Exists(late));
        Assert.True(File.Exists(Path.Combine(path, "README.md")));

        File.Delete(late);
        var committed = new ActsAsHoldsAreAsked(harness.FileSystem, () =>
        {
            File.WriteAllText(late, "committed by an agent still running\n");
            harness.CommitAllAsync(path, "late", Token).GetAwaiter().GetResult();
        });

        var refusedAgain = await Service(harness, committed).DeleteAsync(main, "o1/a", force: false, deleteEvidence: false, cancellationToken: Token);
        var inside = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", Token))!;

        Assert.Equal(HarnessExit.Refused, refusedAgain.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'o1/a' was not deleted, because 1 commit(s) up to {inside} were made in its own repository, and no ref of the main "
            + $"checkout's reaches them (run 'git -C {main} fetch {path} HEAD' and branch FETCH_HEAD there, or push them); fix that, or pass "
            + "--force to delete it anyway. It changed since it was checked, and nothing of it was removed.",
            refusedAgain.Outcome.Message);
        Assert.True(File.Exists(late));
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// A link on the way to where the agent's repository is made inside the main checkout - one a work over it made,
    /// leading into the main checkout's git directory - refuses the making, naming it, before anything is made: the way is
    /// walked by handles held from the main checkout's root, never by its names alone, so neither the directory nor the
    /// repository is made where the link leads, and no commit is kept alive for it.
    /// </summary>
    [Fact]
    public async Task ALinkOnTheWayToTheAgentsRepository_RefusesTheMaking_AndNothingIsMadeWhereItLeads()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var modules = Directory.CreateDirectory(Path.Combine(main, ".git", "modules")).FullName;
        var trees = Path.GetFullPath(Path.Combine(main, "trees"));
        TestLinks.DirectoryLink(trees, modules);
        var path = Path.Combine(trees, "o1", "a");

        var made = await Repositories(harness).MakeAsync(main, Address, path, Token);

        Assert.Equal(HarnessExit.Refused, made.Failure!.ExitCode);
        Assert.Equal(
            $"'{trees}', on the way to '{path}', where the repository 'o1/a' works in is made, is a link, which the making would follow "
                + "wherever it leads - into the main checkout's git directory, or out of it: remove it, or make it a directory. Nothing was created.",
            made.Failure.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(modules));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>
    /// A way inside the main checkout spelt in another letter case - a worktrees root configured so - is inside it where the
    /// system takes one case for another, by the one rule of whether two paths are one place
    /// (<see cref="PathCase.Compared"/>): a link on the way refuses the making, and one made on it after the look
    /// is never followed by the making nor the take-back - the directory made by handles held from the main checkout's root -
    /// so nothing is made where either leads.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWayInsideTheMainCheckoutSpeltInAnotherCase_KeepsItsLinkChecks_WhereTheSystemTakesOneCaseForAnother(bool linkedAfterTheLook)
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only a system that takes one letter case for another holds one place spelt in two cases.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var checkout = Directory.CreateDirectory(temp.Combine("main")).FullName;
        await harness.InitializeGitRepositoryAsync(checkout, Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(checkout, Token))!.Path;
        var modules = Directory.CreateDirectory(Path.Combine(main, ".git", "modules")).FullName;
        var trees = Path.GetFullPath(Path.Combine(main, "trees"));
        var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(main))!, "MAIN", "trees", "o1", "a");
        var linking = new LinksAtTheFirstMakingHold(harness.FileSystem, () => TestLinks.DirectoryLink(trees, modules));

        if (!linkedAfterTheLook)
        {
            TestLinks.DirectoryLink(trees, modules);
        }

        var made = await (linkedAfterTheLook ? new AgentRepositories(harness.GitClient, linking) : Repositories(harness)).MakeAsync(main, Address, path, Token);

        Assert.Equal(
            linkedAfterTheLook
                ? (HarnessExit.FileFailed, $"The repository 'o1/a' works in could not be made at '{path}': '{trees}', on the way to it, became a link once it was "
                    + $"looked at, which the making never follows. What was made of it was taken back, but '{path}' is reached through the link '{trees}', "
                    + "which the take-back never follows: what is there was left as it stands.")
                : (HarnessExit.Refused, $"'{trees}', on the way to '{path}', where the repository 'o1/a' works in is made, is a link, which the making would "
                    + "follow wherever it leads - into the main checkout's git directory, or out of it: remove it, or make it a directory. Nothing was created."),
            (made.Failure!.ExitCode, made.Failure.Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(modules));
    }

    /// <summary>
    /// A link made on the way after it was looked at - here as the directory is about to be made - is never followed: the
    /// directory is made by handles held from the main checkout's root, so the making fails naming the link, in the code of a
    /// file failure the harness met in its own place (16), nothing is made where it leads, the take-back never follows it
    /// either, and the commit kept alive for it is let go. Red where the making answers it as git's not answering.
    /// </summary>
    [Fact]
    public async Task ALinkMadeOnTheWayAfterTheLook_IsNeverFollowed_ByTheMakingNorTheTakeBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var modules = Directory.CreateDirectory(Path.Combine(main, ".git", "modules")).FullName;
        var trees = Path.GetFullPath(Path.Combine(main, "trees"));
        var path = Path.Combine(trees, "o1", "a");
        var linking = new LinksAtTheFirstMakingHold(harness.FileSystem, () => TestLinks.DirectoryLink(trees, modules));
        var repositories = new AgentRepositories(harness.GitClient, linking);

        var made = await repositories.MakeAsync(main, Address, path, Token);

        Assert.Equal((1, HarnessExit.FileFailed), (linking.Linked, made.Failure!.ExitCode));
        Assert.Equal(
            $"The repository 'o1/a' works in could not be made at '{path}': '{trees}', on the way to it, became a link once it was looked at, "
                + $"which the making never follows. What was made of it was taken back, but '{path}' is reached through the link '{trees}', which "
                + "the take-back never follows: what is there was left as it stands.",
            made.Failure.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(modules));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(main, "refs/harness/worktree-base/o1/a", Token));
    }

    /// <summary>The worktree service on <paramref name="fileSystem"/> - and on <paramref name="gitClient"/>, where one is given - everything else the harness's own.</summary>
    private static WorktreeService Service(HarnessFactory harness, IFileSystem fileSystem, IGitClient? gitClient = null)
        => new(harness.ContextLoader, gitClient ?? harness.GitClient, fileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(fileSystem), harness.RunLock, harness.ProcessContext);

    /// <summary>
    /// The real file system, except that the first time a deletion asks what holds a tree - once its checks have passed,
    /// just before the removal - <paramref name="act"/> runs, as an agent still at work would write meanwhile.
    /// </summary>
    private sealed class ActsAsHoldsAreAsked(IFileSystem inner, Action act) : PassThroughFileSystem(inner)
    {
        private bool _acted;

        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        {
            if (!_acted)
            {
                _acted = true;
                act();
            }

            return base.FindHeld(path, cancellationToken);
        }
    }

    /// <summary>The real file system, except that the first hold that makes what it holds runs <paramref name="link"/> first, as a work would meanwhile.</summary>
    private sealed class LinksAtTheFirstMakingHold(IFileSystem inner, Action link) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the link ran.</summary>
        public int Linked { get; private set; }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (make && Linked == 0)
            {
                Linked++;
                link();
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>A repository run through init, its main checkout as git spells it, and an agent's repository made at o1/a below the worktrees root.</summary>
    private static async Task<(HarnessFactory Harness, string Main, string Path)> InitializedAsync(TempDirectory temp)
    {
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings });
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        return (harness, main, await MakeBelowRootAsync(harness, main));
    }

    /// <summary>Makes the agent's repository at o1/a below the worktrees root, failing the test where it is not made.</summary>
    private static async Task<string> MakeBelowRootAsync(HarnessFactory harness, string main)
    {
        var path = Path.Combine(new Core.Repository.HarnessLayout(main, main).WorktreesDirectoryUnder(OrchestrationKit.Settings.Root), "o1", "a");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Assert.Null((await Repositories(harness).MakeAsync(main, Address, path, Token)).Failure);
        return path;
    }

    private static AgentRepositories Repositories(HarnessFactory harness, IGitClient? gitClient = null)
        => new(gitClient ?? harness.GitClient, harness.FileSystem);

    /// <summary>The main checkout as git spells it, and where its agent's repository goes below it, with its parent made.</summary>
    private static async Task<(string Main, string Path)> PlaceAsync(HarnessFactory harness, TempDirectory temp)
    {
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var path = Path.Combine(main, "trees", "o1", "a");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return (main, path);
    }

    /// <summary>The main checkout's git directory, as git spells it absolute, made whole as the tool reads every place git prints.</summary>
    private static async Task<string> CommonAsync(HarnessFactory harness, string main)
        => PlatformPaths.MadeWhole(
            Assert.Single((await harness.RunGitAsync(main, ["rev-parse", "--path-format=absolute", "--git-common-dir"], Token)).OutputLines),
            OperatingSystem.IsWindows(),
            directory: true)!;
}
