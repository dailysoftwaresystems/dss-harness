using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What an agent is handed of the main tree's uncommitted state is one moment of it: never the half of a fold, of a
/// side-task's write, or of a commit that was under way as it was read. A worktree is made while another writes, for it is
/// made from a commit; the main tree is weighed and handed over under the lock every writer of it takes.
/// </summary>
public sealed class MainTreeHandOverTests
{
    private const string Folded = "folded";
    private const string Handed = "handed";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A seed asked while a fold stands between two of its files, the fold ending once the seed has weighed the
    /// main tree and holds nothing yet: the seed hands both files of the fold. Red where it hands what it weighed before it held the tree: the first
    /// file alone.
    /// </summary>
    [Fact]
    public async Task ASeed_AskedWhileAFoldWrites_HandsTheWholeFold()
    {
        using var temp = new TempDirectory();
        BetweenTwoFiles? fold = null;
        OnceWeighed? read = null;
        var kit = await OrchestrationKit.PrepareAsync(
            temp,
            processes: inner => read ??= new OnceWeighed(inner, temp.Path),
            files: inner => fold ??= new BetweenTwoFiles(inner, temp.Combine("a.txt"), "one\nby the fold\n", temp.Combine("b.txt")));
        var folds = await kit.CreateAgentAsync(Folded);
        var worktree = await kit.CreateAgentAsync(Handed);
        OrchestrationKit.Write(folds, "a.txt", "one\nby the fold\n");
        OrchestrationKit.Write(folds, "b.txt", "two\nby the fold\n");

        fold!.Armed = true;
        var folding = Task.Run(() => kit.FoldAsync(Folded, apply: true), Token);

        await Task.WhenAny(folding, fold.Reached).WaitAsync(Token);
        Assert.False(folding.IsCompleted, "the fold ended without standing between its two files");
        Assert.Equal(("one\nby the fold\n", "two\n"), (OrchestrationKit.Read(kit.Main, "a.txt"), OrchestrationKit.Read(kit.Main, "b.txt")));

        // The seed has read what the half fold left, and holds nothing yet: the fold ends before it goes on.
        read!.Once = async () =>
        {
            fold.LetOn();
            await folding;
        };

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, Handed, empty: false, force: false, Token);

        Assert.True(folding.IsCompleted, "the seed weighed the main tree and never asked its agent's tree: the fold still stands between its files");
        Assert.True((await folding).Succeeded, OrchestrationKit.Describe(await folding));
        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal(("one\nby the fold\n", "two\nby the fold\n"), (OrchestrationKit.Read(worktree, "a.txt"), OrchestrationKit.Read(worktree, "b.txt")));
    }

    /// <summary>
    /// An agent made, and one seeded again, while a side-task's write stands half done, under the lock the write is made
    /// under: each waits for it and hands the write whole - an agent's worktree made meanwhile, so no write waits for that.
    /// Red where the hand-over takes no lock: it ends with the half.
    /// </summary>
    [Theory]
    [InlineData(AgentService.CreateCommand)]
    [InlineData(AgentService.SeedCommand)]
    public async Task AHandOver_WaitsOutASideTasksWriteUnderWay_AndHandsItWhole(string command)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (command == AgentService.SeedCommand)
        {
            await kit.CreateAgentAsync(Handed);
        }

        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nthe first ha");

        var waits = MachineWideHold.WaitBegins(tree);
        var handing = Task.Run(() => HandAsync(kit, command, Token), Token);

        await Task.WhenAny(handing, waits).WaitAsync(Token);
        Assert.False(handing.IsCompleted, $"{command} ended while a side-task's write stood half done: {(handing.IsCompleted ? OrchestrationKit.Read(kit.Worktree(Handed), "b.txt") : null)}");
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Worktree(Handed), "b.txt"));

        OrchestrationKit.Write(kit.Main, "b.txt", "two\nthe first half, and the second\n");
        sideTask.Dispose();

        var handed = await handing;

        Assert.True(handed.Succeeded, OrchestrationKit.Describe(handed));
        Assert.Equal("two\nthe first half, and the second\n", OrchestrationKit.Read(kit.Worktree(Handed), "b.txt"));
    }

    /// <summary>
    /// An agent made beside a commit of the main tree under way, which holds the tree's lock as a commit step does, writes a
    /// file its hook writes and commits it with another: the agent waits, and holds both as the commit left them, though its
    /// worktree was made from the commit before - so it has nothing of its own to fold - its answer saying its base is not
    /// the main tree's HEAD. Red where it takes no lock: it ends before the commit does.
    /// </summary>
    [Fact]
    public async Task AnAgent_MadeBesideACommitUnderWay_HoldsWhatTheCommitLeft()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nto be committed\n");
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var commit = MachineWideMutex.TryHold(tree, "a test as a commit step");

        Assert.NotNull(commit);

        var waits = MachineWideHold.WaitBegins(tree);
        var making = Task.Run(() => HandAsync(kit, AgentService.CreateCommand, Token), Token);

        await Task.WhenAny(making, waits).WaitAsync(Token);
        Assert.False(making.IsCompleted, "the agent was made while the commit held the main tree");

        OrchestrationKit.Write(kit.Main, "a.txt", "one\nas the hook wrote it\n");
        OrchestrationKit.Write(kit.Main, "c.txt", "three\n");
        await kit.GitAsync(kit.Main, "add", "a.txt", "c.txt");
        await kit.GitAsync(kit.Main, "commit", "-m", "the step's");
        commit.Dispose();

        var made = await making;

        Assert.True(made.Succeeded, OrchestrationKit.Describe(made));
        Assert.Contains(made.Details!, line => line.Contains("is not the main tree's HEAD", StringComparison.Ordinal));
        Assert.Equal(("one\nas the hook wrote it\n", "three\n"), (OrchestrationKit.Read(kit.Worktree(Handed), "a.txt"), OrchestrationKit.Read(kit.Worktree(Handed), "c.txt")));

        var folded = await kit.FoldAsync(Handed, apply: false);

        Assert.Contains("writes 0 path(s)", OrchestrationKit.Describe(folded), StringComparison.Ordinal);
    }

    /// <summary>
    /// A making stopped while it waits for the main tree ends with its stop, its worktree made and nothing handed: the
    /// agent is said to be unfinished, and the seed that line names finishes it.
    /// </summary>
    [Fact]
    public async Task AMaking_StoppedWhileItWaitsForTheMainTree_IsFinishedByTheSeedItNames()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "two\nby hand\n");
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var making = Task.Run(() => HandAsync(kit, AgentService.CreateCommand, stop.Token), Token);

        await Task.WhenAny(making, waits).WaitAsync(Token);
        Assert.False(making.IsCompleted, "the agent was made while a side-task held the main tree");
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => making);
        Assert.Contains(
            OrchestrationReports.Line(AgentService.SeedCommand, OrchestrationKit.Orchestrator, Handed),
            AgentService.MakingUnfinished(kit.Record(Handed), kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, Handed)),
            StringComparison.Ordinal);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Worktree(Handed), "b.txt"));

        sideTask.Dispose();

        var seeded = await HandAsync(kit, AgentService.SeedCommand, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal("two\nby hand\n", OrchestrationKit.Read(kit.Worktree(Handed), "b.txt"));
    }

    /// <summary>
    /// While the main tree holds part of a fold whose process was killed as it wrote - its ledger's entry left writing, or
    /// settled by what the tree held - no agent is handed that part: making one and seeding one are each refused, naming
    /// the run and the path not written, in the cause a run's step waits out, and a making leaves nothing behind; one handed
    /// nothing is made. Once the rest is written, or what was written is put back, both go on. Red where nothing looks: the
    /// agent is handed the part.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task PartOfAKilledFold_IsHandedToNoAgent_UntilItIsWholeOrPutBack(bool settled, bool written)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Folded);
        var worktree = await kit.CreateAgentAsync(Handed);
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "b.txt"] };
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", Folded, planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, fold);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby the fold\n");

        if (settled)
        {
            _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, "fold", Token);
        }

        const string Late = "late";
        var made = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, Late, "model-b", empty: false, session: null, Token);
        var seeded = await HandAsync(kit, AgentService.SeedCommand, Token);

        foreach (var refused in new[] { made, seeded })
        {
            Assert.Equal((HarnessExit.Refused, OutcomeCause.FoldUnfinished), (refused.ExitCode, refused.Cause));
            Assert.Contains($"part of fold '{fold}' of agent '{Folded}' of run '{OrchestrationKit.Orchestrator}'", refused.Message, StringComparison.Ordinal);
            Assert.Contains("b.txt", refused.Message, StringComparison.Ordinal);
        }

        Assert.False(Directory.Exists(kit.Worktree(Late)));
        Assert.Equal("one\n", OrchestrationKit.Read(worktree, "a.txt"));
        await kit.CreateAgentAsync("with-nothing", empty: true);

        OrchestrationKit.Write(kit.Main, written ? "b.txt" : "a.txt", written ? "two\nby the fold\n" : "one\n");

        Assert.Equal(OrchestrationKit.Read(kit.Main, "a.txt"), OrchestrationKit.Read(await kit.CreateAgentAsync(Late), "a.txt"));
        Assert.True((await HandAsync(kit, AgentService.SeedCommand, Token)).Succeeded);
    }

    /// <summary>
    /// A fold cut off and taken back is over: a file it wrote, put back - or committed - and changed since by a person or by
    /// another agent's fold is theirs, and an agent is made and handed it, whichever record tells what the fold had left
    /// there: what its write wrote down, what its agent held, or what its step read once it was cut off. Red where any file held otherwise
    /// than before it is taken for its own: every agent of every run is then refused until that file is committed, and the
    /// refusal asks for the later work to be put back.
    /// </summary>
    /// <param name="tells">Which record tells what the fold left.</param>
    /// <param name="byHand">Whether a person changes the file since, or another agent's fold.</param>
    /// <param name="committed">Whether what the fold wrote was committed by hand rather than put back.</param>
    [Theory]
    [InlineData("its write", true, false)]
    [InlineData("its write", false, false)]
    [InlineData("its write", true, true)]
    [InlineData("its agent", true, false)]
    [InlineData("its agent", false, false)]
    [InlineData("its step", true, false)]
    [InlineData("its step", false, false)]
    public async Task AFoldCutOffAndTakenBack_StopsNoAgent_ThoughItsFileIsChangedAgain(string tells, bool byHand, bool committed)
    {
        const string ByTheFold = "one\nby the fold\n";
        const string Since = "one\nsince\n";
        const string Other = "other";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Folded);
        OrchestrationKit.Write(await kit.CreateAgentAsync(Other), "a.txt", Since);
        var digest = FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(ByTheFold));
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "b.txt"] };
        var told = tells == "its agent" ? FlowOwnChanges.None with { Paths = [new FlowOwnPath("a.txt", null, new FlowOwnHeld(digest))] } : FlowOwnChanges.None;
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", Folded, planned, told, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, fold);
        OrchestrationKit.Write(kit.Main, "a.txt", ByTheFold);

        if (tells == "its write")
        {
            using var writes = ledger.WritesOf(kit.Layout, fold);
            writes.Wrote("a.txt", digest);
        }
        else if (tells == "its step")
        {
            _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, "fold", Token);
        }

        Assert.Equal(OutcomeCause.FoldUnfinished, (await HandAsync(kit, AgentService.CreateCommand, Token)).Cause);

        if (committed)
        {
            await kit.GitAsync(kit.Main, "commit", "-am", "the part, by hand");
        }
        else
        {
            OrchestrationKit.Write(kit.Main, "a.txt", "one\n");
        }

        if (byHand)
        {
            OrchestrationKit.Write(kit.Main, "a.txt", Since);
        }
        else
        {
            var folded = await kit.FoldAsync(Other, apply: true);
            Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        }

        var made = await HandAsync(kit, AgentService.CreateCommand, Token);

        Assert.True(made.Succeeded, OrchestrationKit.Describe(made));
        Assert.Equal((Since, "two\n"), (OrchestrationKit.Read(kit.Worktree(Handed), "a.txt"), OrchestrationKit.Read(kit.Worktree(Handed), "b.txt")));
    }

    /// <summary>
    /// A merge, or a registry, a fold cut off had said it was about to write is its own where the main tree holds what it said, and
    /// no agent is handed it beside a file taken back; one it never came to is none of its work, and one it said and whose file
    /// another changed is that one's: the agent is made. Red where one of no line is taken for written once every copy was, or
    /// where the line that says it is to come is not read.
    /// </summary>
    /// <param name="registry">Whether it is a registry its rows change, rather than a merge.</param>
    /// <param name="said">Whether the fold had said it was about to write it.</param>
    /// <param name="made">Whether the main tree holds what it said, rather than another's change.</param>
    /// <param name="refused">Whether the agent is refused.</param>
    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, false, false)]
    public async Task WhatAFoldCutOffWasAboutToWrite_IsItsOwn_OnlyWhereItSaidItAndTheTreeHoldsIt(bool registry, bool said, bool made, bool refused)
    {
        const string Comes = "two\nmerged\n";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Folded);
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };
        planned = registry ? planned with { Registries = ["b.txt"] } : planned with { Merged = ["b.txt"] };
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", Folded, planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, fold);

        using (var writes = ledger.WritesOf(kit.Layout, fold))
        {
            // Written, and put back since: the tree holds it as before the fold.
            writes.Wrote("a.txt", FileContentHash.Of("one\nby the fold\n"u8));

            if (registry)
            {
                writes.Sharing();
            }

            if (said)
            {
                writes.Coming("b.txt", FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(Comes)));
            }
        }

        OrchestrationKit.Write(kit.Main, "b.txt", made ? Comes : "two\nsince\n");

        var handed = await HandAsync(kit, AgentService.CreateCommand, Token);

        Assert.True(handed.Succeeded == !refused, OrchestrationKit.Describe(handed));
        Assert.Equal(refused ? OutcomeCause.FoldUnfinished : OutcomeCause.None, handed.Cause);
    }

    /// <summary>
    /// The agent made to put right the very step whose fold was cut off is handed the part, which is its work, and so is one
    /// whose making a stop cut off, seeded again; one made to put another step right is refused it. Red where none is let in:
    /// what a person's answer <c>fix</c> sets going could never begin.
    /// </summary>
    [Fact]
    public async Task PartOfAFoldCutOff_IsHandedToTheAgentThatPutsItsStepRight()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync(Folded);
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "items[0].fold", 1, "fold", Folded, new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, fold);
        OrchestrationKit.Write(kit.Main, "a.txt", "one\nby the fold\n");

        var another = await MadeAsync("another", "items[1].fold");
        var mender = await MadeAsync(Handed, "items[0].fold");
        var seeded = await kit.Harness.AgentService.SeedAsync(new AgentSeedRequest(kit.Main, OrchestrationKit.Orchestrator, Handed, Empty: false, Force: true) { Mends = ["items[0].fold"] }, Token);

        Assert.Equal(OutcomeCause.FoldUnfinished, another.Cause);
        Assert.True(mender.Succeeded, OrchestrationKit.Describe(mender));
        Assert.True(seeded.Outcome.Succeeded, OrchestrationKit.Describe(seeded.Outcome));
        Assert.Equal("one\nby the fold\n", OrchestrationKit.Read(kit.Worktree(Handed), "a.txt"));

        async Task<CommandOutcome> MadeAsync(string agent, string mends)
            => (await kit.Harness.AgentService.CreateAsync(new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, agent, "model-b", Empty: false, Session: null, ReadsOnly: false) { ByRun = true, Mends = [mends] }, Token)).Outcome;
    }

    /// <summary>
    /// The temporary of a whole write, there as the main tree was weighed and gone as its turn to be handed comes, is passed
    /// over: the seed hands the rest and goes through. Any other file gone so stops it, naming that file. The tree's managed
    /// block is one an earlier release wrote, without the rule that keeps such a name out of git's listing. Red where a gone
    /// temporary stops it as any file does: an agent's making then fails by chance beside any write.
    /// </summary>
    /// <param name="gone">The file gone.</param>
    /// <param name="passes">Whether it is passed over.</param>
    [Theory]
    [InlineData("b.txt.tmp-1a2b3c4d", true)]
    [InlineData("b.txt.tmp", false)]
    public async Task ATemporaryGoneSinceItWasListed_IsPassedOver_AsNoOtherFileIs(string gone, bool passes)
    {
        const string Changed = "one\nby hand\n";
        using var temp = new TempDirectory();
        GoneOnceHanded? files = null;
        var kit = await OrchestrationKit.PrepareAsync(temp, files: inner => files ??= new GoneOnceHanded(inner, temp.Combine(gone)));
        var ignored = await File.ReadAllLinesAsync(temp.Combine(".gitignore"), Token);
        Assert.Contains(TemporaryBeside.IgnoreRule, ignored);
        await File.WriteAllLinesAsync(temp.Combine(".gitignore"), ignored.Where(line => line != TemporaryBeside.IgnoreRule), Token);
        await kit.Harness.CommitAllAsync(kit.Main, "a block of an earlier release", Token);
        var worktree = await kit.CreateAgentAsync(Handed);
        OrchestrationKit.Write(kit.Main, "a.txt", Changed);
        OrchestrationKit.Write(kit.Main, gone, "half");
        Assert.Contains(gone, (await kit.Harness.GitClient.ReadStatusAsync(kit.Main, Token)).Select(entry => entry.Path.Text));
        files!.Handed = (Path.Combine(worktree, "a.txt"), Changed);

        var seeded = await HandAsync(kit, AgentService.SeedCommand, Token);

        Assert.False(File.Exists(temp.Combine(gone)), "the file was never taken away: the seed asked nothing once it had handed the first");
        Assert.True(seeded.Succeeded == passes, OrchestrationKit.Describe(seeded));
        Assert.Equal((Changed, false), (OrchestrationKit.Read(worktree, "a.txt"), File.Exists(Path.Combine(worktree, gone))));

        if (!passes)
        {
            Assert.Contains(gone, seeded.Message, StringComparison.Ordinal);
        }
    }

    private static Task<CommandOutcome> HandAsync(OrchestrationKit kit, string command, CancellationToken cancellationToken)
        => command == AgentService.CreateCommand
            ? kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, Handed, "model-b", empty: false, session: null, cancellationToken)
            : kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, Handed, empty: false, force: false, cancellationToken);

    /// <summary>
    /// The real file system, except that, armed, the first look at <paramref name="second"/> once <paramref name="first"/>
    /// holds <paramref name="written"/> waits to be let on: whatever writes the two, one after the other, stands between them.
    /// </summary>
    private sealed class BetweenTwoFiles(IFileSystem inner, string first, string written, string second) : PassThroughFileSystem(inner)
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _on = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _stood;

        public bool Armed { get; set; }

        /// <summary>Completes once the writer stands between the two.</summary>
        public Task Reached => _reached.Task;

        public void LetOn() => _on.TrySetResult();

        public override PathKind KindOf(string path)
        {
            Stand(path);
            return base.KindOf(path);
        }

        public override PathKind KindOf(string path, bool linkKind)
        {
            Stand(path);
            return base.KindOf(path, linkKind);
        }

        private void Stand(string path)
        {
            if (Armed
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase)
                && File.ReadAllText(first) == written
                && Interlocked.Exchange(ref _stood, 1) == 0)
            {
                _reached.TrySetResult();
                _on.Task.WaitAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        }
    }

    /// <summary>The real file system, except that <paramref name="gone"/> is taken away at the first look at anything once the file <see cref="Handed"/> names holds what it says.</summary>
    private sealed class GoneOnceHanded(IFileSystem inner, string gone) : PassThroughFileSystem(inner)
    {
        /// <summary>The file handed first, and what it holds then; null until the row is ready.</summary>
        public (string File, string Text)? Handed { get; set; }

        public override PathKind KindOf(string path)
        {
            TakeAway();
            return base.KindOf(path);
        }

        public override PathKind KindOf(string path, bool linkKind)
        {
            TakeAway();
            return base.KindOf(path, linkKind);
        }

        private void TakeAway()
        {
            if (Handed is { } handed && File.ReadAllText(handed.File) == handed.Text)
            {
                File.Delete(gone);
            }
        }
    }

    /// <summary>
    /// The real processes, except that <see cref="Once"/>, set, is awaited once: before the first git asked of another tree
    /// after git's status of <paramref name="main"/>, which is where a hand-over has read all it reads of that tree's git.
    /// </summary>
    private sealed class OnceWeighed(IProcessRunner inner, string main) : IProcessRunner
    {
        private Func<Task>? _once;
        private volatile bool _read;

        public Func<Task>? Once
        {
            set
            {
                _read = false;
                Volatile.Write(ref _once, value);
            }
        }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var ofMain = request.WorkingDirectory is not { } directory || string.Equals(Path.GetFullPath(directory), Path.GetFullPath(main), StringComparison.OrdinalIgnoreCase);

            if (!ofMain && _read && Interlocked.Exchange(ref _once, null) is { } once)
            {
                await once();
            }

            var result = await inner.RunAsync(request, cancellationToken);

            if (ofMain && CountingProcesses.Named(request) == "git status")
            {
                _read = true;
            }

            return result;
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
