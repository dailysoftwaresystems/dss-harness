using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The run's write-ahead ledger of its folds and what a fold family step keeps in its directory: each path a fold means to
/// write with what the main tree held there before, written before the verb is called, and what it left there after - a
/// crash between the two settled by the next attempt from what the tree holds - every record held strictly, and a run
/// whose ledger holds a fold no commit took counted unfinished.
/// </summary>
public sealed class FoldLedgerTests : AsTheEngineRuns
{
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly DateTimeOffset At = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// An intent names every path the plan writes, merges, removes and every registry file its rows change - each once,
    /// with what the main tree holds there now, none where it holds no file - and the rows it applies, before anything is
    /// written; and the ids are f&lt;n&gt; in the order intended.
    /// </summary>
    [Fact]
    public async Task AnIntent_RecordsWhatEachPathHeldBefore_EveryPathOnce()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "before\n");
        Directory.CreateDirectory(Path.Combine(temp.Path, ".plans"));
        File.WriteAllText(Path.Combine(temp.Path, ".plans", "r.md"), "rows\n");
        var planned = new AgentPlanned([], [], ["h.txt"], ["m.txt"], "arms.txt")
        {
            Written = ["a.txt", "new.txt"],
            Deleted = ["gone.txt"],
            Registries = [".plans/r.md", "a.txt"],
            Rows = ["R-1"],
        };

        var first = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var second = await ledger.IntendAsync(layout, temp.Path, "fold", 2, "fold", "a1", planned with { Written = [] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        var entry = harness.OrchestrationStore.ReadFolds(layout)!.Of(first)!;

        Assert.Equal(("f1", "f2"), (first, second));
        Assert.Equal((FlowFoldEntry.Intended, (bool?)true), (entry.State, entry.RecordsWrite));
        Assert.Contains("\"recordsWrite\":true", File.ReadAllText(layout.FoldsFile), StringComparison.Ordinal);
        Assert.Null(entry.SettledAt);
        Assert.Equal(
            [("a.txt", "written"), ("new.txt", "written"), ("m.txt", "merged"), ("arms.txt", "merged"), ("gone.txt", "deleted"), (".plans/r.md", "registry")],
            entry.Paths.Select(path => (path.Path, path.What)));
        Assert.Equal(FileContentHash.Of("before\n"u8), entry.Paths[0].Before);
        Assert.Null(entry.Paths[1].Before);
        Assert.Equal(FileContentHash.Of("rows\n"u8), entry.Paths[^1].Before);
        Assert.All(entry.Paths, path => Assert.Null(path.Changed));
        Assert.Equal(["R-1"], entry.Rows);

        // An intent nobody settled holds what cannot be told, whatever the main tree holds.
        Assert.Equal([first, second], FoldLedger.Uncommitted(harness.OrchestrationStore.ReadFolds(layout), new HashSet<string>(StringComparer.Ordinal)).Select(fold => fold.Id));

        // An intent marks nothing committed, and no commit is written before one stages.
        Assert.All(entry.Paths, path => Assert.Null(path.Committed));
        Assert.Empty(harness.OrchestrationStore.ReadFolds(layout)!.Commits);
    }

    /// <summary>
    /// An intent keeps what its agent changed itself under its own id before the ledger names it, and a move keeps its own
    /// the same way: where it cannot be kept, no entry is written, so no entry ever names what is not there. A
    /// command run by hand told none, and keeps none.
    /// </summary>
    [Fact]
    public async Task AnEntry_IsNamedOnlyOnceWhatItsAgentChangedIsKept()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };
        var told = OwnChanges();
        var blocking = Path.Combine(layout.Directory, OrchestratorLayout.OwnChangesDirectoryName);
        Directory.CreateDirectory(layout.Directory);
        File.WriteAllText(blocking, "a file where the directory goes\n");

        await Assert.ThrowsAnyAsync<Exception>(() => ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, told, OrchestrationKit.Spelt, Token));
        Assert.ThrowsAny<Exception>(() => ledger.Move(layout, "refresh", "a1", ["a.txt"], (told, OrchestrationKit.Spelt)));
        Assert.Null(harness.OrchestrationStore.ReadFolds(layout));

        File.Delete(blocking);
        var fold = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, told, OrchestrationKit.Spelt, Token);
        var move = ledger.Move(layout, "refresh", "a1", ["a.txt"], (told with { Owner = null }, OrchestrationKit.Spelt));
        var byHand = ledger.Move(layout, instance: null, "a1", ["b.txt"], told: null);
        var read = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal(("f1", "m1", "m2"), (fold, move, byHand));
        Assert.Equal(((bool?)true, (bool?)null), (read.Of(fold)!.Told, read.Of(fold)!.Began));
        Assert.Equal((2, "m1", "refresh", At, (bool?)true), (read.Moves.Count, read.Moves[0].Id, read.Moves[0].Instance, read.Moves[0].At, read.Moves[0].Told));
        Assert.Equal(("m2", (string?)null, (bool?)null), (read.Moves[1].Id, read.Moves[1].Instance, read.Moves[1].Told));
        Assert.Equal(["f1", "f1"], read.Moves.Select(entry => entry.After));
        Assert.Equal(["a.txt", "b.txt"], read.Moves.Select(entry => Assert.Single(entry.Paths)));
        Assert.Equal(JsonSerializer.Serialize(told), JsonSerializer.Serialize(harness.OrchestrationStore.ReadOwnChanges(layout, fold)));
        Assert.Null(harness.OrchestrationStore.ReadOwnChanges(layout, move)!.Owner);
        Assert.Null(harness.OrchestrationStore.ReadOwnChanges(layout, byHand));
        Assert.Contains("\"instance\":null", File.ReadAllText(layout.FoldsFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// What an agent changed itself is kept as one of the work item it names among the run's instances, as the engine holds
    /// them, as a reader of whose it is holds it: a fold's intent or a move whose change names a step of an item, a step of
    /// none, or an instance the run's tree cannot read writes nothing of the ledger and no file of the change - in a run
    /// this build began, whose ids are keys, as in an earlier release's.
    /// </summary>
    [Fact]
    public async Task WhatAnAgentChangedItself_IsKeptAsTheWorkItemsItNamesAmongTheRun_OrNothingIsWritten()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };
        var keyed = new FlowInstanceTree(keyed: true);
        var item = keyed.ItemAt(keyed.Member(keyed.IterationAt(keyed.Member(null, "rounds", 1), 1), "items", 1), 0);
        var another = new FlowInstanceTree(keyed: true);
        var elsewhere = another.ItemAt(another.Member(null, "items", 1), 0);
        var told = OwnChanges();

        foreach (var (owner, ids) in new[] { ("final-review", OrchestrationKit.Spelt), ("rounds#1.items[0].fold", OrchestrationKit.Spelt), (keyed.Member(item, "fold", 1), keyed), (elsewhere, keyed) })
        {
            var refused = $"its owner '{owner}' is not a work item's instance";

            Assert.Contains(refused, (await Assert.ThrowsAsync<InvalidOperationException>(() => ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, told with { Owner = owner }, ids, Token))).Message, StringComparison.Ordinal);
            Assert.Contains(refused, Assert.Throws<InvalidOperationException>(() => ledger.Move(layout, "refresh", "a1", ["a.txt"], (told with { Owner = owner }, ids))).Message, StringComparison.Ordinal);
            Assert.Null(harness.OrchestrationStore.ReadFolds(layout));
            Assert.False(Directory.Exists(Path.Combine(layout.Directory, OrchestratorLayout.OwnChangesDirectoryName)) && Directory.EnumerateFileSystemEntries(Path.Combine(layout.Directory, OrchestratorLayout.OwnChangesDirectoryName)).Any());
        }

        var fold = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, told with { Owner = item }, keyed, Token);

        Assert.Equal(item, harness.OrchestrationStore.ReadOwnChanges(layout, fold, keyed)!.Owner);
    }

    /// <summary>That a told fold's write began stands from its beginning on, whatever became of it; one that never began never says it did.</summary>
    [Fact]
    public async Task ThatAWriteBegan_StandsWhateverBecameOfIt()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };

        var cut = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, OwnChanges(), OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, layout, temp.Path, cut);
        var writing = harness.OrchestrationStore.ReadFolds(layout)!.Of(cut)!;
        _ = await ledger.SettleInterruptedAsync(layout, temp.Path, "fold", Token);
        var failed = await ledger.IntendAsync(layout, temp.Path, "fold", 2, "fold", "a1", planned, OwnChanges(), OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, failed);
        _ = ledger.Settle(layout, failed, HarnessExit.CommandFailed);
        var refused = await ledger.IntendAsync(layout, temp.Path, "fold", 3, "fold", "a1", planned, OwnChanges(), OrchestrationKit.Spelt, Token);
        _ = ledger.Settle(layout, refused, HarnessExit.Refused);
        var never = await ledger.IntendAsync(layout, temp.Path, "fold", 4, "fold", "a1", planned, OwnChanges(), OrchestrationKit.Spelt, Token);
        _ = await ledger.SettleInterruptedAsync(layout, temp.Path, "fold", Token);

        Assert.Equal((FlowFoldEntry.Writing, (bool?)true), (writing.State, writing.Began));
        Assert.Equal(
            [
                (cut, FlowFoldEntry.Interrupted, (bool?)true),
                (failed, FlowFoldEntry.Failed, (bool?)true),
                (refused, FlowFoldEntry.Refused, (bool?)null),
                (never, FlowFoldEntry.Interrupted, (bool?)null),
            ],
            harness.OrchestrationStore.ReadFolds(layout)!.Folds.Select(fold => (fold.Id, fold.State, fold.Began)));
    }

    /// <summary>
    /// What an agent changed itself is read strictly: the schema this build writes; an owner that is a work item's own
    /// instance among the run's; a declaration, a file, both its sides, a path as it was weighed, an edge and a doubt each whole, of a kind
    /// the engine has and each said once, sides only where they differ; and that an owner is not known, or the main tree
    /// held what the agent did, said by true alone.
    /// </summary>
    [Theory]
    [InlineData("schema", "its schema is 2, and this build reads 1")]
    [InlineData("ownerNoItem", "its owner 'final-review' is not a work item's instance")]
    [InlineData("ownerStep", "its owner 'rounds#1.items[0].fold' is not a work item's instance")]
    [InlineData("nameless", "a declaration it names has no id or no name")]
    [InlineData("declarationKind", "'file' is not a kind of declaration")]
    [InlineData("declarationChange", "'moved' is not what becomes of a declaration")]
    [InlineData("declarationPath", "a changed path, '/a.cs', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("declarationParent", "'csharp:A.Go()' is declared inside nothing it names")]
    [InlineData("declarationKnown", "'csharp:A.Go()' says its owner is known, which it says by leaving it out")]
    [InlineData("declarationTwice", "it names 'csharp:A.Go()' of 'a.cs' twice")]
    [InlineData("filePath", "a changed path, '/a.cs', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("fileChange", "'moved' is not what becomes of a file")]
    [InlineData("fileKind", "'other' is not a kind of change of a file")]
    [InlineData("fileKnown", "'a.cs' says its owner is known, which it says by leaving it out")]
    [InlineData("fileTwice", "it says 'a.cs' is outside twice")]
    [InlineData("sidePath", "a path whose sides it keeps, '/a.cs', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("sideDigest", "a side of 'a.cs' is kept under 'abc', which is no SHA-256 digest")]
    [InlineData("sideNotRun", "a side of 'a.cs' says what it is not, which it says by leaving it out")]
    [InlineData("sideNoLink", "a side of 'a.cs' says what it is not, which it says by leaving it out")]
    [InlineData("sideLinkRun", "a side of 'a.cs' is a link, which cannot be run")]
    [InlineData("sidesAlike", "both sides of 'a.cs' hold the same")]
    [InlineData("sidesNone", "both sides of 'a.cs' hold the same")]
    [InlineData("sidesKnown", "the sides of 'a.cs' say their owner is known, which they say by leaving it out")]
    [InlineData("sidesNoRows", "the sides of 'a.cs' say no rows change it, which they say by leaving it out")]
    [InlineData("sidesTwice", "it keeps the sides of 'a.cs' twice")]
    [InlineData("weighedPath", "a path it weighed, '/a.cs', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("weighedContent", "a side of 'a.cs' was weighed to hold 'abc', which names no content")]
    [InlineData("weighedNotRun", "what was weighed at a side of 'a.cs' says what it is not, which it says by leaving it out")]
    [InlineData("weighedNoLink", "what was weighed at a side of 'a.cs' says what it is not, which it says by leaving it out")]
    [InlineData("weighedAlike", "both sides of 'a.cs' were weighed to hold the same")]
    [InlineData("weighedNone", "both sides of 'a.cs' were weighed to hold the same")]
    [InlineData("weighedNotInMain", "it says the main tree did not hold 'a.cs' alike, which it says by leaving it out")]
    [InlineData("weighedTwice", "it says what was weighed at 'a.cs' twice")]
    [InlineData("beforeAndUnheld", "it says both what its changes changed was before them and why that could not be told")]
    [InlineData("unheldWhy", "it says what its changes changed was before them could not be told, and not why")]
    [InlineData("beforePath", "a path of what its changes changed was before, '/a.cs', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("beforeTwice", "it says what 'csharp:A.Go()' changed was before it twice")]
    [InlineData("beforePlace", "what its changes changed was before them names a place by nothing")]
    [InlineData("beforeLackingNone", "it says something was lacking on a side of its changes, and not what, or of which files")]
    [InlineData("beforeLackingWhy", "it says its resolver lacked something, and not what")]
    [InlineData("doubtPath", "a path in doubt, '/a.cs', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("doubtWhy", "a doubt it names does not say why")]
    public void WhatAnAgentChangedItself_IsStrict(string wrong, string problem)
    {
        var sound = OwnChanges();
        var (node, file, sides, before, weighed) = (sound.Declarations[0], sound.Files[0], sound.Sides[0], sound.Before!, sound.Paths[0]);
        var was = before.Changes[0];

        Assert.Null(sound.Problem());
        Assert.Null((sound with { Owner = null, Before = null, Unheld = "the run has no codebase graph" }).Problem());

        // What another build told is the graph's to keep as none: its shape alone is held here.
        Assert.Null((sound with { Before = before with { Revision = 0, Extractors = [] } }).Problem());
        Assert.Null((sound with { Sides = [sides, sides with { Rows = true }, sides with { Path = "b.cs", Before = null, After = new FlowOwnSide(new string('3', 64), Link: true) }] }).Problem());
        Assert.Null((sound with { Paths = [weighed with { Before = null, InMain = null }, weighed with { Path = "b.cs", Before = new FlowOwnHeld(new string('3', 64), Link: true) }, weighed with { Path = "c.cs", After = null }] }).Problem());
        Assert.Null(FlowOwnChanges.None.Problem());

        var broken = wrong switch
        {
            "schema" => sound with { Schema = 2 },
            "ownerNoItem" => sound with { Owner = "final-review" },
            "ownerStep" => sound with { Owner = "rounds#1.items[0].fold" },
            "nameless" => sound with { Declarations = [node with { Name = " " }] },
            "declarationKind" => sound with { Declarations = [node with { Kind = CodeNodeKinds.File }] },
            "declarationChange" => sound with { Declarations = [node with { Change = "moved" }] },
            "declarationPath" => sound with { Declarations = [node with { Path = "/a.cs" }] },
            "declarationParent" => sound with { Declarations = [node with { Parent = " " }] },
            "declarationKnown" => sound with { Declarations = [node with { OwnerUnknown = false }] },
            "declarationTwice" => sound with { Declarations = [node, node with { Change = CodeChanges.Added }] },
            "filePath" => sound with { Files = [file with { Path = "/a.cs" }] },
            "fileChange" => sound with { Files = [file with { Change = "moved" }] },
            "fileKind" => sound with { Files = [file with { Kind = "other" }] },
            "fileKnown" => sound with { Files = [file with { OwnerUnknown = false }] },
            "fileTwice" => sound with { Files = [file, file] },
            "sidePath" => sound with { Sides = [sides with { Path = "/a.cs" }] },
            "sideDigest" => sound with { Sides = [sides with { Before = new FlowOwnSide("abc") }] },
            "sideNotRun" => sound with { Sides = [sides with { After = new FlowOwnSide(new string('2', 64), Executable: false) }] },
            "sideNoLink" => sound with { Sides = [sides with { After = new FlowOwnSide(new string('2', 64), Link: false) }] },
            "sideLinkRun" => sound with { Sides = [sides with { After = new FlowOwnSide(new string('2', 64), Executable: true, Link: true) }] },
            "sidesAlike" => sound with { Sides = [sides with { After = sides.Before! with { } }] },
            "sidesNone" => sound with { Sides = [sides with { Before = null, After = null }] },
            "sidesKnown" => sound with { Sides = [sides with { OwnerUnknown = false }] },
            "sidesNoRows" => sound with { Sides = [sides with { Rows = false }] },
            "sidesTwice" => sound with { Sides = [sides, sides with { After = null }] },
            "weighedPath" => sound with { Paths = [weighed with { Path = "/a.cs" }] },
            "weighedContent" => sound with { Paths = [weighed with { After = new FlowOwnHeld("abc") }] },
            "weighedNotRun" => sound with { Paths = [weighed with { Before = weighed.Before! with { Executable = false } }] },
            "weighedNoLink" => sound with { Paths = [weighed with { After = weighed.After! with { Link = false } }] },
            "weighedAlike" => sound with { Paths = [weighed with { After = weighed.Before! with { } }] },
            "weighedNone" => sound with { Paths = [weighed with { Before = null, After = null }] },
            "weighedNotInMain" => sound with { Paths = [weighed with { InMain = false }] },
            "weighedTwice" => sound with { Paths = [weighed, weighed with { After = null }] },
            "beforeAndUnheld" => sound with { Unheld = "the run has no codebase graph" },
            "unheldWhy" => sound with { Before = null, Unheld = " " },
            "beforePath" => sound with { Before = before with { Changes = [was with { Change = was.Change with { Path = "/a.cs" } }] } },
            "beforeTwice" => sound with { Before = before with { Changes = [was, was with { Held = false }] } },
            "beforePlace" => sound with { Before = before with { Steps = new Dictionary<string, IReadOnlyList<GraphStep>>(before.Steps) { [" "] = [] } } },
            "beforeLackingNone" => sound with { Before = before with { Lacking = [before.Lacking![0] with { Files = [] }] } },
            "beforeLackingWhy" => sound with { Before = before with { Lacking = [before.Lacking![0] with { Lack = new ExtractLack("csharp", " ") }] } },
            "doubtPath" => sound with { Doubts = [new FlowOwnDoubt("/a.cs", "gone")] },
            "doubtWhy" => sound with { Doubts = [new FlowOwnDoubt(null, " ")] },
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "no such case"),
        };

        // Whose work item its owner is is read among the run's instances, by the reader that holds them.
        var ids = new FlowInstanceTree(keyed: false);
        Assert.Null(sound.Problem(ids));
        Assert.Equal(problem, broken.Problem(ids));
    }

    /// <summary>
    /// A move in the ledger is read strictly: ids m&lt;n&gt; in the order written; a step's instance, an agent's name, a fold
    /// of the ledger's it came after or none, and at least one path, each once; and its change told by a step of the run
    /// alone, which tells none where it could not weigh it.
    /// </summary>
    [Theory]
    [InlineData("misnumbered", "its move 'm3' is out of order: ids are m<n>, in the order written")]
    [InlineData("id", "its move 'f1': 'f1' is not a move's id")]
    [InlineData("instance", "its move 'm1': 'a..b' is not an instance id")]
    [InlineData("after", "a move of it comes after the fold 'f1', which it holds none of")]
    [InlineData("noPaths", "its move 'm1': it names no path")]
    [InlineData("rooted", "its move 'm1': a path it names, '/a.txt', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("pathTwice", "its move 'm1': it names a path twice")]
    [InlineData("toldFalse", "its move 'm1': it says its change was not told, which it says by leaving it out")]
    [InlineData("toldByHand", "its move 'm1': it says its change was told, and names no step of the run, and only a step tells one")]
    public void TheLedgersMoves_AreStrict(string wrong, string problem)
    {
        var move = new FlowOwnMove("m1", "refresh", "a1", At, After: null, ["a.txt"], Told: true);
        var ledger = new FlowFoldLedgerFile(1, "r1", [])
        {
            Moves = [move, move with { Id = "m2", Instance = null, Told = null }, move with { Id = "m3", Told = null }],
        };

        Assert.Null(ledger.Problem());
        Assert.Equal($"its move 'm1': its agent: {OrchestrationRules.NameProblem("../a1")}", (ledger with { Moves = [move with { Agent = "../a1" }] }).Problem());

        FlowOwnMove[] moves = wrong switch
        {
            "misnumbered" => [move, move with { Id = "m3" }],
            "id" => [move with { Id = "f1" }],
            "instance" => [move with { Instance = "a..b" }],
            "after" => [move with { After = "f1" }],
            "noPaths" => [move with { Paths = [] }],
            "rooted" => [move with { Paths = ["/a.txt"] }],
            "pathTwice" => [move with { Paths = ["a.txt", "a.txt"] }],
            "toldFalse" => [move with { Told = false }],
            "toldByHand" => [move with { Instance = null }],
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "no such case"),
        };

        Assert.Equal(problem, (ledger with { Moves = moves }).Problem());
    }

    /// <summary>
    /// A settle records what the fold reports it left at each path and whether that is what it held: applied for a fold
    /// that went through, stopped for one that stopped part way; a refusal wrote nothing and settles nothing - it holds
    /// nothing a commit would take.
    /// </summary>
    [Fact]
    public async Task ASettle_RecordsWhatTheFoldLeft_AndARefusalHoldsNothing()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "before\n");
        File.WriteAllText(Path.Combine(temp.Path, "gone.txt"), "there\n");
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "same.txt"], Deleted = ["gone.txt"] };
        File.WriteAllText(Path.Combine(temp.Path, "same.txt"), "same\n");

        var applied = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "after\n");
        File.Delete(Path.Combine(temp.Path, "gone.txt"));
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, applied);
        ledger.Settle(layout, applied, HarnessExit.Success);

        var refused = await ledger.IntendAsync(layout, temp.Path, "fold", 2, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        ledger.Settle(layout, refused, HarnessExit.Refused);

        var stopped = await ledger.IntendAsync(layout, temp.Path, "fold", 3, "fold", "a1", planned with { Deleted = [] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "part way\n");
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, stopped);
        ledger.Settle(layout, stopped, HarnessExit.Incomplete);

        var file = harness.OrchestrationStore.ReadFolds(layout)!;
        var first = file.Of(applied)!;

        Assert.Equal("applied", first.State);
        Assert.NotNull(first.SettledAt);
        Assert.Equal((FileContentHash.Of("after\n"u8), true), (first.Paths[0].Left, first.Paths[0].Changed));
        Assert.Equal((FileContentHash.Of("same\n"u8), false), (first.Paths[1].Left, first.Paths[1].Changed));
        Assert.Equal(((string?)null, true), (first.Paths[2].Left, first.Paths[2].Changed));
        Assert.Equal(FlowFoldEntry.Refused, file.Of(refused)!.State);
        Assert.All(file.Of(refused)!.Paths, path => Assert.Null(path.Changed));
        Assert.Equal("stopped", file.Of(stopped)!.State);
        Assert.True(file.Of(stopped)!.Paths[0].Changed);

        // The main tree unread, every fold that changed a path is counted; a refusal changed none.
        Assert.Equal([applied, stopped], FoldLedger.Uncommitted(file, differing: null).Select(entry => entry.Id));
        Assert.True(FoldLedger.OwesAny(file));

        // A path git ignores holds no run unfinished, though no commit took it.
        Assert.False(FoldLedger.OwesAny(file with { Folds = [.. file.Folds.Select(fold => fold with { Paths = [.. fold.Paths.Select(path => path.Changed == true ? path with { Ignored = true } : path)] })] }));

        // Read, a fold holds what a commit would take where a path it changed differs from HEAD there - and nothing where
        // every one is committed, by hand or otherwise, or put back as HEAD holds it.
        Assert.Equal([applied, stopped], FoldLedger.Uncommitted(file, new HashSet<string>(["a.txt"], StringComparer.Ordinal)).Select(entry => entry.Id));
        Assert.Equal([applied], FoldLedger.Uncommitted(file, new HashSet<string>(["gone.txt"], StringComparer.Ordinal)).Select(entry => entry.Id));
        Assert.Empty(FoldLedger.Uncommitted(file, new HashSet<string>(["same.txt", "other.txt"], StringComparer.Ordinal)));
    }

    /// <summary>
    /// A settle records a fold that failed - a code no refusal answers with, which a verb may answer after writing part of
    /// it - as failed, with what it reports it left at each path: never as refused, which settles nothing and so would
    /// hide what it wrote.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.CommandFailed)]
    [InlineData(HarnessExit.InternalError)]
    public async Task ASettleOfAFoldThatFailed_RecordsWhatItLeft(int exitCode)
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };

        var failed = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "part of it\n");
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, failed);
        var settled = ledger.Settle(layout, failed, exitCode);
        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal(FlowFoldEntry.Failed, settled.State);
        Assert.Equal((FileContentHash.Of("part of it\n"u8), true), (file.Of(failed)!.Paths[0].Left, file.Of(failed)!.Paths[0].Changed));
        Assert.Equal([failed], FoldLedger.Uncommitted(file, differing: null).Select(entry => entry.Id));
        Assert.Equal([failed], FoldLedger.Ungraphed(file).Select(entry => entry.Id));
        Assert.Null(file.Problem());
    }

    /// <summary>
    /// What a commit owes is each path a settled fold upstream of it changed - once, in the order the ledger first names
    /// it - with what the newest settled fold of any step left there, the step that left it, and every fold of any step
    /// that owes it; never a path no upstream fold changed, one a refusal or an intent names, or one a commit of the run
    /// took; one marked ignored is named apart, for git is asked of it again at each commit, and asked, the mark is set or
    /// cleared, and it is owed again of every fold that changed it; and an intent of an upstream fold nobody settled is
    /// named apart.
    /// </summary>
    [Fact]
    public async Task WhatACommitOwes_IsEachPathItsUpstreamFoldsChanged_AsTheNewestFoldLeftIt()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "same.txt"), "same\n");

        var mine = await FoldedAsync(ledger, layout, temp.Path, "items[0].fold", ("a.txt", "mine\n"), ("r.md", "row one\n"), ("same.txt", "same\n"));
        var theirs = await FoldedAsync(ledger, layout, temp.Path, "items[1].fold", ("b.txt", "theirs\n"), ("r.md", "row one\nrow two\n"));
        var refused = await ledger.IntendAsync(layout, temp.Path, "items[0].fold", 2, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["c.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        ledger.Settle(layout, refused, HarnessExit.Refused);

        var owed = FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["items[0].fold"]);

        Assert.Equal(
            [("a.txt", FileContentHash.Of("mine\n"u8), "items[0].fold"), ("r.md", FileContentHash.Of("row one\nrow two\n"u8), "items[1].fold")],
            owed.Paths.Select(path => (path.Path, path.Digest, path.LeftBy)));
        Assert.Equal([mine], owed.Paths[0].Folds);
        Assert.Equal([mine, theirs], owed.Paths[1].Folds);

        // What the tree held there before the oldest fold that owes it: none for a file a fold made.
        Assert.Equal(((string?)null, (string?)null), (owed.Paths[0].Before, owed.Paths[1].Before));
        Assert.Empty(owed.Unsettled);
        Assert.Empty(FoldLedger.Owed(null, ["items[0].fold"]).Paths);
        Assert.Empty(FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["elsewhere"]).Paths);

        // A path a commit of the run took is owed no more - by any fold; one git ignores is named apart, marked so.
        var staged = ledger.Staging(layout, "items[1].commit", 1, Head, [new FlowCommitPath("r.md", owed.Paths[1].Digest)], [mine, theirs]);
        ledger.Committed(layout, staged, Head);
        ledger.Ignored(layout, ["a.txt"], new HashSet<string>(["a.txt"], StringComparer.Ordinal));

        var left = FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["items[0].fold"]);

        Assert.Empty(left.Paths);
        Assert.Equal(["a.txt"], left.Ignored);
        Assert.Equal(["b.txt"], FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["items[1].fold"]).Paths.Select(path => path.Path));
        Assert.True(harness.OrchestrationStore.ReadFolds(layout)!.Of(mine)!.Paths[0].Ignored);

        // Another fold of it, not asked of git yet, is owed alone; asked again where git no longer ignores it, the mark is
        // cleared, and what is owed of it is owed of both.
        var again = await FoldedAsync(ledger, layout, temp.Path, "items[0].fold", ("a.txt", "mine again\n"));
        left = FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["items[0].fold"]);

        Assert.Equal([again], Assert.Single(left.Paths).Folds);
        Assert.Equal(["a.txt"], left.Ignored);

        ledger.Ignored(layout, ["a.txt"], new HashSet<string>(StringComparer.Ordinal));
        left = FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["items[0].fold"]);

        Assert.Null(harness.OrchestrationStore.ReadFolds(layout)!.Of(mine)!.Paths[0].Ignored);
        Assert.Equal([mine, again], left.Paths[0].Folds);
        Assert.Equal(((string?)null, FileContentHash.Of("mine again\n"u8)), (left.Paths[0].Before, left.Paths[0].Digest));
        Assert.Empty(left.Ignored);

        // An intent of an upstream fold nobody settled is named, its paths owed by nobody yet.
        _ = await ledger.IntendAsync(layout, temp.Path, "items[0].fold", 3, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["d.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        Assert.Equal(["f5"], FoldLedger.Owed(harness.OrchestrationStore.ReadFolds(layout), ["items[0].fold"]).Unsettled.Select(fold => fold.Id));
    }

    /// <summary>
    /// A fold that settled after a commit staged its set, writing a path of it again, is not marked taken by that commit:
    /// the commit took what the folds it names left, and the newer fold's path is owed still.
    /// </summary>
    [Fact]
    public async Task AFoldSettledAfterTheSetWasStaged_IsNotMarkedTakenByIt()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var first = await FoldedAsync(ledger, layout, temp.Path, "fold", ("a.txt", "one\n"));
        var staged = ledger.Staging(layout, "commit", 1, Head, [new FlowCommitPath("a.txt", FileContentHash.Of("one\n"u8))], [first]);
        var later = await FoldedAsync(ledger, layout, temp.Path, "again", ("a.txt", "two\n"));

        ledger.Committed(layout, staged, Other);
        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal(("c1", (string?)null), (file.Of(first)!.Paths[0].Committed, file.Of(later)!.Paths[0].Committed));
        Assert.Equal(["a.txt"], FoldLedger.Owed(file, ["again"]).Paths.Select(path => path.Path));
    }

    /// <summary>
    /// What the main tree holds otherwise than its HEAD is every path git's status names - both of a rename's - each once;
    /// a name that is not UTF-8 names no file this tool can ask about, and is not among them.
    /// </summary>
    [Fact]
    public void WhatDiffers_IsEveryPathTheStatusNames_BothOfARenames()
        => Assert.Equal(
            ["a.txt", "new.txt", "old.txt"],
            FoldLedger.DifferingOf(
            [
                new GitStatusEntry('R', ' ', new GitName("new.txt", IsUtf8: true), new GitName("old.txt", IsUtf8: true)),
                new GitStatusEntry(' ', 'M', new GitName("a.txt", IsUtf8: true), null),
                new GitStatusEntry('A', 'M', new GitName("a.txt", IsUtf8: true), null),
                new GitStatusEntry('?', '?', GitName.FromBytes("caf\u00e9.txt"), null),
            ]).Order(StringComparer.Ordinal));

    /// <summary>
    /// A commit's staged set is written before anything is staged, then marked committed with the commit that took it -
    /// each of its paths marked taken in every fold it names that owes it, and no other path - or unstaged, its paths owed
    /// still; a path git ignores is marked so in every fold that owes it, one a commit took left as it is. Taken or ignored, a path holds a run unfinished
    /// no more, whatever the main tree says; each set is settled once.
    /// </summary>
    [Fact]
    public async Task AStagedSet_IsMarkedCommittedOrUnstaged_AndWhatItTookIsOwedNoMore()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var fold = await FoldedAsync(ledger, layout, temp.Path, "fold", ("a.txt", "a\n"), ("b.txt", "b\n"), ("e.txt", "e\n"));

        var unstaged = ledger.Staging(layout, "commit", 1, null, [new FlowCommitPath("a.txt", FileContentHash.Of("a\n"u8))], [fold]);
        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal(("c1", FlowCommitEntry.Staged, (string?)null, (DateTimeOffset?)null, At), (unstaged, file.Commits[0].State, file.Commits[0].Head, file.Commits[0].SettledAt, file.Commits[0].StagedAt));
        Assert.Equal([fold], file.Commits[0].Folds);

        ledger.Unstaged(layout, unstaged);
        var committed = ledger.Staging(layout, "commit", 2, Head, [new FlowCommitPath("a.txt", FileContentHash.Of("a\n"u8))], [fold]);
        ledger.Committed(layout, committed, Other);
        ledger.Ignored(layout, ["a.txt", "e.txt", "elsewhere.txt"], new HashSet<string>(["a.txt", "e.txt", "elsewhere.txt"], StringComparer.Ordinal));
        file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal((FlowCommitEntry.Unstaged, (string?)null), (file.Commits[0].State, file.Commits[0].Sha));
        Assert.Equal(("c2", FlowCommitEntry.Committed, Other, Head), (file.Commits[1].Id, file.Commits[1].State, file.Commits[1].Sha, file.Commits[1].Head));
        Assert.NotNull(file.Commits[1].SettledAt);
        Assert.Equal([("a.txt", "c2", (bool?)null), ("b.txt", null, null), ("e.txt", null, true)], file.Of(fold)!.Paths.Select(path => (path.Path, path.Committed, path.Ignored)));
        Assert.Null(file.Problem());

        // What is left owed is b.txt alone: a commit by hand of it ends the run's hold, and the main tree unread holds it.
        Assert.Equal([fold], FoldLedger.Uncommitted(file, differing: null).Select(entry => entry.Id));
        Assert.Empty(FoldLedger.Uncommitted(file, new HashSet<string>(["a.txt", "e.txt"], StringComparer.Ordinal)));

        var settledTwice = Assert.Throws<HarnessException>(() => ledger.Committed(layout, committed, Other));

        Assert.Equal((HarnessExit.InternalError, "the run's ledger of its folds holds no staged commit 'c2' to settle"), (settledTwice.ExitCode, settledTwice.Message));
        Assert.Throws<HarnessException>(() => ledger.Unstaged(layout, "c9"));
    }

    /// <summary>
    /// The ledger's commits are read strictly: ids c&lt;n&gt; in the order staged; a state the engine has, settled exactly when
    /// it is no longer staged and naming its commit exactly where it is committed; commits' ids where it names any; a path
    /// once, relative, with a digest or none for a deletion; the folds it settles, each a fold the ledger holds; and a fold
    /// path marked taken by a commit the ledger holds as committed, or ignored, only where its fold changed it - never both.
    /// </summary>
    [Theory]
    [InlineData("misnumbered", "its commit 'c3' is out of order: ids are c<n>, in the order staged")]
    [InlineData("id", "its commit 'x1': 'x1' is not a commit's id")]
    [InlineData("instance", "its commit 'c1': 'a..b' is not an instance id")]
    [InlineData("attempt", "its commit 'c1': its attempt is 0, and the first is 1")]
    [InlineData("state", "its commit 'c1': 'done' is not a state a commit stands in")]
    [InlineData("head", "its commit 'c1': its head, 'HEAD', is not a commit's id")]
    [InlineData("sha", "its commit 'c1': its commit, 'HEAD', is not a commit's id")]
    [InlineData("digest", "its commit 'c1': 'a.txt' has 'xyz', which is not a SHA-256 digest")]
    [InlineData("stagedSettled", "its commit 'c1': it is settled exactly when it is no longer staged")]
    [InlineData("committedNoSha", "its commit 'c1': it names the commit that took its paths exactly where it is committed")]
    [InlineData("unstagedSha", "its commit 'c1': it names the commit that took its paths exactly where it is committed")]
    [InlineData("noPaths", "its commit 'c1': it stages no path")]
    [InlineData("pathTwice", "its commit 'c1': 'a.txt' is named twice")]
    [InlineData("rooted", "its commit 'c1': a committed path, '/a.txt', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("noFolds", "its commit 'c1': it names the folds its paths settle, by id")]
    [InlineData("foldTwice", "its commit 'c1': it names a fold twice")]
    [InlineData("notAFold", "its commit 'c1': it names the folds its paths settle, by id")]
    [InlineData("unknownFold", "its commit 'c1' names the fold 'f9', which it holds none of")]
    [InlineData("takenByNone", "its fold 'f1' says 'a.txt' was committed by 'c2', which it holds as no commit made")]
    [InlineData("takenByStaged", "its fold 'f1' says 'a.txt' was committed by 'c1', which it holds as no commit made")]
    [InlineData("takenUnchanged", "its fold 'f1': 'a.txt' says a commit took it, or that git ignores it, where the fold changed nothing there")]
    [InlineData("ignoredUnchanged", "its fold 'f1': 'a.txt' says a commit took it, or that git ignores it, where the fold changed nothing there")]
    [InlineData("both", "its fold 'f1': 'a.txt' says both that a commit took it and that git ignores it")]
    [InlineData("notIgnored", "its fold 'f1': 'a.txt' says git does not ignore it: only that it does is written")]
    [InlineData("takenById", "its fold 'f1': 'a.txt' says 'c' took it, which is not a commit's id")]
    public void TheLedgersCommits_AreStrict(string wrong, string problem)
    {
        var path = new FlowFoldPath("a.txt", "written", Digest, Left: null, Changed: true, Committed: "c1");
        var fold = new FlowFoldEntry("f1", "fold", 1, "fold", "a1", "applied", At, [path], [], SettledAt: At);
        var commit = new FlowCommitEntry("c1", "commit", 1, FlowCommitEntry.Committed, Head, [new FlowCommitPath("a.txt", null)], ["f1"], At, At, Other);
        var ledger = new FlowFoldLedgerFile(1, "r1", [fold]) { Commits = [commit] };

        Assert.Null(ledger.Problem());

        var broken = wrong switch
        {
            "misnumbered" => ledger with { Commits = [commit, commit with { Id = "c3" }] },
            "id" => ledger with { Commits = [commit with { Id = "x1" }] },
            "instance" => ledger with { Commits = [commit with { Instance = "a..b" }] },
            "attempt" => ledger with { Commits = [commit with { Attempt = 0 }] },
            "state" => ledger with { Commits = [commit with { State = "done" }] },
            "head" => ledger with { Commits = [commit with { Head = "HEAD" }] },
            "sha" => ledger with { Commits = [commit with { Sha = "HEAD" }] },
            "digest" => ledger with { Commits = [commit with { Paths = [new FlowCommitPath("a.txt", "xyz")] }] },
            "stagedSettled" => ledger with { Folds = [fold with { Paths = [path with { Committed = null }] }], Commits = [commit with { State = FlowCommitEntry.Staged, Sha = null }] },
            "committedNoSha" => ledger with { Commits = [commit with { Sha = null }] },
            "unstagedSha" => ledger with { Folds = [fold with { Paths = [path with { Committed = null }] }], Commits = [commit with { State = FlowCommitEntry.Unstaged }] },
            "noPaths" => ledger with { Commits = [commit with { Paths = [] }] },
            "pathTwice" => ledger with { Commits = [commit with { Paths = [.. commit.Paths, .. commit.Paths] }] },
            "rooted" => ledger with { Commits = [commit with { Paths = [new FlowCommitPath("/a.txt", Digest)] }] },
            "noFolds" => ledger with { Commits = [commit with { Folds = [] }] },
            "foldTwice" => ledger with { Commits = [commit with { Folds = ["f1", "f1"] }] },
            "notAFold" => ledger with { Commits = [commit with { Folds = ["f1", "fx"] }] },
            "unknownFold" => ledger with { Commits = [commit with { Folds = ["f1", "f9"] }] },
            "takenByNone" => ledger with { Folds = [fold with { Paths = [path with { Committed = "c2" }] }] },
            "takenByStaged" => ledger with { Commits = [commit with { State = FlowCommitEntry.Staged, SettledAt = null, Sha = null }] },
            "takenUnchanged" => ledger with { Folds = [fold with { Paths = [path with { Left = Digest, Changed = false }] }] },
            "ignoredUnchanged" => ledger with { Folds = [fold with { Paths = [path with { Left = Digest, Changed = false, Committed = null, Ignored = true }] }] },
            "both" => ledger with { Folds = [fold with { Paths = [path with { Ignored = true }] }] },
            "notIgnored" => ledger with { Folds = [fold with { Paths = [path with { Committed = null, Ignored = false }] }] },
            "takenById" => ledger with { Folds = [fold with { Paths = [path with { Committed = "c" }] }] },
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "no such case"),
        };

        Assert.Equal(problem, broken.Problem());
    }

    /// <summary>A ledger written before there were commits or moves reads as one with none, and one with commits reads back whole.</summary>
    [Fact]
    public async Task TheLedgersCommits_ReadBackWhole_AndALedgerWithoutThemReadsAsNone()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var fold = await FoldedAsync(ledger, layout, temp.Path, "fold", ("a.txt", "a\n"));

        EarlierRelease.KeepWhole(layout.FoldsFile, harness.OrchestrationStore.ReadFolds(layout)!, document =>
        {
            Assert.True(document.Remove("commits"));
            Assert.True(document.Remove("moves"));
        });

        Assert.Empty(harness.OrchestrationStore.ReadFolds(layout)!.Commits);
        Assert.Empty(harness.OrchestrationStore.ReadFolds(layout)!.Moves);

        ledger.Committed(layout, ledger.Staging(layout, "commit", 1, Head, [new FlowCommitPath("a.txt", FileContentHash.Of("a\n"u8)), new FlowCommitPath("gone.txt", null)], [fold]), Other);
        var read = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal([new FlowCommitPath("a.txt", FileContentHash.Of("a\n"u8)), new FlowCommitPath("gone.txt", null)], read.Commits[0].Paths);
        Assert.Equal(("commit", 1, Head, Other), (read.Commits[0].Instance, read.Commits[0].Attempt, read.Commits[0].Head, read.Commits[0].Sha));
        Assert.Contains("\"digest\":null", File.ReadAllText(layout.FoldsFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a commit of a run weighs is told by reading each of its folds three times, however many paths they owe: as the
    /// ledger's index is made, as one of the step's, and as one that owes; the newest to name each path and each that owes it
    /// are found as the folds go by, never looked for again for each path.
    /// </summary>
    [Fact]
    public void WhatACommitOwes_IsToldByReadingEachFoldThreeTimes()
    {
        const int Count = 2_000;
        var folds = new ReadFolds([
            .. Enumerable.Range(1, Count).Select(n => new FlowFoldEntry(
                FlowFoldEntry.IdOf(n), "fold", 1, "fold", "a1", FlowFoldEntry.Applied, At, [new FlowFoldPath($"src/{n}.txt", "written", null, Digest, Changed: true), new FlowFoldPath("all.txt", "written", null, Digest, Changed: true)], [], SettledAt: At)),
        ]);

        var owed = FoldLedger.Owed(new FlowFoldLedgerFile(1, "r1", folds), ["fold"]);

        Assert.Equal(3 * Count, folds.Given);
        Assert.Equal(Count + 1, owed.Paths.Count);
        Assert.Equal(["f1"], owed.Paths[0].Folds);
        Assert.Equal(("all.txt", Count), (owed.Paths[1].Path, owed.Paths[1].Folds.Count));
    }

    /// <summary>The folds of a ledger, counting each as it is read.</summary>
    private sealed class ReadFolds(IReadOnlyList<FlowFoldEntry> folds) : IReadOnlyList<FlowFoldEntry>
    {
        /// <summary>How many folds were read, one read again counted again.</summary>
        public int Given { get; private set; }

        public int Count => folds.Count;

        public FlowFoldEntry this[int index]
        {
            get
            {
                Given++;
                return folds[index];
            }
        }

        public IEnumerator<FlowFoldEntry> GetEnumerator()
        {
            foreach (var fold in folds)
            {
                Given++;
                yield return fold;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// What the run's graph is owed is every settled fold - one that wrote, one that stopped part way, one a crash cut off -
    /// until the graph is said to have taken it; an intent and a refusal owe it nothing.
    /// </summary>
    [Fact]
    public async Task TheFoldsTheGraphIsOwed_AreTheSettledOnes_UntilEachIsTaken()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };

        var applied = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "after\n");
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, applied);
        ledger.Settle(layout, applied, HarnessExit.Success);
        var refused = await ledger.IntendAsync(layout, temp.Path, "fold", 2, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        ledger.Settle(layout, refused, HarnessExit.Refused);
        var interrupted = await ledger.IntendAsync(layout, temp.Path, "fold", 3, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        _ = await ledger.SettleInterruptedAsync(layout, temp.Path, "fold", Token);
        _ = await ledger.IntendAsync(layout, temp.Path, "other", 1, "fold", "a2", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        Assert.Equal([applied, interrupted], FoldLedger.Ungraphed(harness.OrchestrationStore.ReadFolds(layout)).Select(entry => entry.Id));
        Assert.Equal(["a.txt"], FoldLedger.Changed(FoldLedger.Ungraphed(harness.OrchestrationStore.ReadFolds(layout))));

        ledger.Graphed(layout, [applied]);

        Assert.Equal([interrupted], FoldLedger.Ungraphed(harness.OrchestrationStore.ReadFolds(layout)).Select(entry => entry.Id));
        Assert.True(harness.OrchestrationStore.ReadFolds(layout)!.Of(applied)!.Graphed);
        Assert.Empty(FoldLedger.Ungraphed(null));
    }

    /// <summary>
    /// What a crash or a throw out of its verb left unsettled is settled interrupted by the step's next attempt: a fold that
    /// recorded what it left under its hold, by that, the tree unread - a side-task's write let in once it let go never
    /// taken for the fold's; an intent whose verb never began to write, as it found each path, whatever a side-task wrote
    /// there since; and only a fold cut off part way through its write, from the tree, marked so. Another instance's
    /// intent is left as it is, and nothing is settled twice.
    /// </summary>
    [Fact]
    public async Task WhatACrashLeft_IsSettledByWhatTheFoldRecorded_AndOnlyAWriteCutOffIsReadFromTheTree()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "b\n");

        var written = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "the fold's\n");
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, written);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "a side-task's, once the fold let go\n");

        var never = await ledger.IntendAsync(layout, temp.Path, "items[0].fold", 1, "fold", "a2", new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "a side-task's, after the crash\n");

        var cut = await ledger.IntendAsync(layout, temp.Path, "items[1].fold", 1, "fold", "a3", new AgentPlanned([], [], [], [], null) { Written = ["c.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, layout, temp.Path, cut);
        File.WriteAllText(Path.Combine(temp.Path, "c.txt"), "part of the fold's\n");

        var other = await ledger.IntendAsync(layout, temp.Path, "items[2].fold", 1, "fold", "a4", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        foreach (var instance in new[] { "fold", "items[0].fold", "items[1].fold" })
        {
            Assert.Single(await ledger.SettleInterruptedAsync(layout, temp.Path, instance, Token));
        }

        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.All(new[] { written, never, cut }, id => Assert.Equal(FlowFoldEntry.Interrupted, file.Of(id)!.State));
        Assert.Equal((FileContentHash.Of("the fold's\n"u8), (bool?)true, (bool?)null), (file.Of(written)!.Paths[0].Left, file.Of(written)!.Paths[0].Changed, file.Of(written)!.ReadFromTree));
        Assert.Equal((FileContentHash.Of("b\n"u8), (bool?)false, (bool?)null), (file.Of(never)!.Paths[0].Left, file.Of(never)!.Paths[0].Changed, file.Of(never)!.ReadFromTree));
        Assert.Equal((FileContentHash.Of("part of the fold's\n"u8), (bool?)true, (bool?)true), (file.Of(cut)!.Paths[0].Left, file.Of(cut)!.Paths[0].Changed, file.Of(cut)!.ReadFromTree));
        Assert.Equal(FlowFoldEntry.Intended, file.Of(other)!.State);
        Assert.Null(file.Problem());
        Assert.Contains("\"readFromTree\":true", File.ReadAllText(layout.FoldsFile), StringComparison.Ordinal);
        Assert.Empty(await ledger.SettleInterruptedAsync(layout, temp.Path, "fold", Token));
    }

    /// <summary>
    /// An intent a ledger of an earlier release holds says nothing of whether its verb records its write: that release's
    /// verb recorded nothing of it, so an intent it left unsettled may have written all of it. The next attempt settles it
    /// as a write cut off part way: read from the tree under the main tree's lock, waiting out a side-task that holds it,
    /// and marked so - what it changed owed to the commit - never as it found each path; and no verb's answer of this
    /// release settles it.
    /// </summary>
    [Fact]
    public async Task AnIntentAnEarlierReleaseLeft_IsReadFromTheTreeUnderItsLock_NeverSettledAsFound()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "before\n");
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "new.txt"] };
        var earlier = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var answered = await ledger.IntendAsync(layout, temp.Path, "items[0].fold", 1, "fold", "a2", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        // The ledger as the earlier release wrote it: each entry's members are that release's, none saying its verb records
        // its write or that what its agent changed was told, and no moves beside them.
        EarlierRelease.KeepWhole(layout.FoldsFile, harness.OrchestrationStore.ReadFolds(layout)!, document =>
        {
            _ = document.Remove("moves");

            foreach (var entry in document["folds"]!.AsArray().Select(fold => fold!.AsObject()))
            {
                _ = entry.Remove("recordsWrite");
                _ = entry.Remove("told");
                Assert.Equal(["id", "instance", "attempt", "type", "agent", "state", "intendedAt", "paths", "rows", "settledAt"], entry.Select(member => member.Key));
            }
        });

        // Its verb wrote all of it, then the crash came before it answered.
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "the earlier release's fold\n");
        File.WriteAllText(Path.Combine(temp.Path, "new.txt"), "made\n");

        Assert.Equal(HarnessExit.InternalError, Assert.Throws<HarnessException>(() => ledger.Settle(layout, answered, HarnessExit.Incomplete)).ExitCode);

        using (var hold = await MainTreeWriteLock.HoldAsync(temp.Path, Token))
        {
            Assert.Equal(HarnessExit.InternalError, Assert.Throws<HarnessException>(() => ledger.Writing(layout, answered, hold!)).ExitCode);
        }

        var tree = MainTreeWriteLock.NameFor(temp.Path);
        Task<IReadOnlyList<FlowFoldEntry>> settling;

        using (var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task"))
        {
            Assert.NotNull(sideTask);

            var waits = MachineWideHold.WaitBegins(tree);
            settling = Task.Run(() => ledger.SettleInterruptedAsync(layout, temp.Path, "fold", Token));

            // Bounded, so a settle that never waits fails here rather than holding the suite.
            Assert.Same(waits, await Task.WhenAny(waits, settling).WaitAsync(TimeSpan.FromMinutes(2), Token));
        }

        var settled = Assert.Single(await settling.WaitAsync(TimeSpan.FromMinutes(2), Token));
        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal((earlier, FlowFoldEntry.Interrupted, (bool?)true), (settled.Id, file.Of(earlier)!.State, file.Of(earlier)!.ReadFromTree));
        Assert.Equal(
            [(FileContentHash.Of("the earlier release's fold\n"u8), (bool?)true), (FileContentHash.Of("made\n"u8), true)],
            file.Of(earlier)!.Paths.Select(path => (path.Left, path.Changed)));
        Assert.Equal(["a.txt", "new.txt"], FoldLedger.Owed(file, ["fold"]).Paths.Select(path => path.Path));
        Assert.Equal(FlowFoldEntry.Intended, file.Of(answered)!.State);
        Assert.Null(file.Problem());
    }

    /// <summary>
    /// A fold's write is recorded through the ledger by its verb under the main tree's lock it is made under - begun, then
    /// what it left - and a settle after the verb answered reads nothing of the tree, which a side-task's write that waited
    /// on that lock may have changed since: a fold whose write was recorded is settled by what it recorded, a refusal's code
    /// over it failed, never refused, which would hide it; one whose verb never began to write stands as it found each
    /// path, owed by no commit, whatever a side-task wrote there meanwhile. A hold let go records nothing, and a verb that
    /// went through without a write recorded, or answered with its write begun and unrecorded, is the engine's fault, the
    /// entry left for the next attempt to settle.
    /// </summary>
    [Fact]
    public async Task ASettle_IsByWhatTheFoldRecordedUnderItsHold_NeverWhatTheTreeHoldsAfter()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "before\n");
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "new.txt"] };

        var applied = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "the fold's\n");
        File.WriteAllText(Path.Combine(temp.Path, "new.txt"), "made\n");
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, applied);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "a side-task's, once the fold let go\n");
        ledger.Settle(layout, applied, HarnessExit.Success);

        var stopped = await ledger.IntendAsync(layout, temp.Path, "fold", 2, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "a side-task's, while the fold waited\n");
        ledger.Settle(layout, stopped, HarnessExit.Incomplete);

        var refusedAfterWriting = await ledger.IntendAsync(layout, temp.Path, "fold", 3, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "written, then refused\n");
        await OrchestrationKit.WrittenAsync(ledger, layout, temp.Path, refusedAfterWriting);
        ledger.Settle(layout, refusedAfterWriting, HarnessExit.Refused);

        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal(
            [(FileContentHash.Of("the fold's\n"u8), (bool?)true), (FileContentHash.Of("made\n"u8), true)],
            file.Of(applied)!.Paths.Select(path => (path.Left, path.Changed)));
        Assert.Equal("stopped", file.Of(stopped)!.State);
        Assert.All(file.Of(stopped)!.Paths, path => Assert.Equal((path.Before, (bool?)false), (path.Left, path.Changed)));
        Assert.Equal(FileContentHash.Of("a side-task's, once the fold let go\n"u8), file.Of(stopped)!.Paths[0].Before);
        Assert.Equal(FlowFoldEntry.Failed, file.Of(refusedAfterWriting)!.State);
        Assert.Equal((FileContentHash.Of("written, then refused\n"u8), (bool?)true), (file.Of(refusedAfterWriting)!.Paths[0].Left, file.Of(refusedAfterWriting)!.Paths[0].Changed));
        Assert.Equal([applied, refusedAfterWriting], FoldLedger.Uncommitted(file, differing: null).Select(entry => entry.Id));
        Assert.Null(file.Problem());

        var unwritten = await ledger.IntendAsync(layout, temp.Path, "fold", 4, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var begun = await ledger.IntendAsync(layout, temp.Path, "fold", 5, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, layout, temp.Path, begun);
        var letGo = await MainTreeWriteLock.HoldAsync(temp.Path, Token);
        letGo!.Dispose();

        Assert.Throws<InvalidOperationException>(() => ledger.Writing(layout, unwritten, letGo));
        Assert.Equal(HarnessExit.InternalError, Assert.Throws<HarnessException>(() => ledger.Settle(layout, unwritten, HarnessExit.Success)).ExitCode);
        Assert.Equal(HarnessExit.InternalError, Assert.Throws<HarnessException>(() => ledger.Settle(layout, begun, HarnessExit.Incomplete)).ExitCode);
        Assert.Equal(HarnessExit.InternalError, Assert.Throws<HarnessException>(() => ledger.Settle(layout, applied, HarnessExit.Success)).ExitCode);

        file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal((FlowFoldEntry.Intended, FlowFoldEntry.Writing), (file.Of(unwritten)!.State, file.Of(begun)!.State));
        Assert.Equal([applied, refusedAfterWriting, unwritten, begun], FoldLedger.Uncommitted(file, differing: null).Select(entry => entry.Id));
        Assert.Equal([unwritten, begun], FoldLedger.Owed(file, ["fold"]).Unsettled.Select(entry => entry.Id));
    }

    /// <summary>
    /// A fold cut off part way through its write is read from the tree under the main tree's lock: where a side-task holds
    /// it, the settle waits it out and reads the path as the side-task left it whole, never part way through its write; a
    /// stop while it waits leaves the fold for the next attempt; and an instance with nothing to read - none unsettled, or
    /// an intent that never began to write - takes no lock at all.
    /// </summary>
    [Fact]
    public async Task AWriteACrashCutOff_IsReadUnderTheTreesLock_NeverPartWayThroughASideTasksWrite()
    {
        using var temp = new TempDirectory();
        var (harness, layout, ledger) = Ledger(temp);
        var planned = new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] };
        var crashed = await ledger.IntendAsync(layout, temp.Path, "fold", 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var waiting = await ledger.IntendAsync(layout, temp.Path, "items[1].fold", 1, "fold", "a2", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var never = await ledger.IntendAsync(layout, temp.Path, "items[2].fold", 1, "fold", "a3", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, layout, temp.Path, crashed);
        await OrchestrationKit.WritingAsync(ledger, layout, temp.Path, waiting);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "written before the crash\n");
        var tree = MainTreeWriteLock.NameFor(temp.Path);
        Task<IReadOnlyList<FlowFoldEntry>> settling;

        using (var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task"))
        {
            Assert.NotNull(sideTask);
            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "part of a side-task's\n");

            // Bounded, so a settle that waits where it must not fails here rather than holding the suite.
            Assert.Empty(await ledger.SettleInterruptedAsync(layout, temp.Path, "none", Token).WaitAsync(TimeSpan.FromMinutes(2), Token));
            Assert.Single(await ledger.SettleInterruptedAsync(layout, temp.Path, "items[2].fold", Token).WaitAsync(TimeSpan.FromMinutes(2), Token));

            var waits = MachineWideHold.WaitBegins(tree);
            settling = Task.Run(() => ledger.SettleInterruptedAsync(layout, temp.Path, "fold", Token));

            Assert.Same(waits, await Task.WhenAny(waits, settling).WaitAsync(TimeSpan.FromMinutes(2), Token));

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var stopsWaiting = MachineWideHold.WaitBegins(tree);
            var stopped = Task.Run(() => ledger.SettleInterruptedAsync(layout, temp.Path, "items[1].fold", stop.Token));

            await stopsWaiting.WaitAsync(TimeSpan.FromMinutes(2), Token);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped.WaitAsync(TimeSpan.FromMinutes(2), Token));

            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "a side-task's, whole\n");
        }

        var settled = Assert.Single(await settling.WaitAsync(TimeSpan.FromMinutes(2), Token));
        var file = harness.OrchestrationStore.ReadFolds(layout)!;

        Assert.Equal((crashed, FlowFoldEntry.Interrupted, (bool?)true), (settled.Id, file.Of(crashed)!.State, file.Of(crashed)!.ReadFromTree));
        Assert.Equal(FileContentHash.Of("a side-task's, whole\n"u8), file.Of(crashed)!.Paths[0].Left);
        Assert.Equal(FlowFoldEntry.Writing, file.Of(waiting)!.State);
        Assert.Equal((FlowFoldEntry.Interrupted, (bool?)null), (file.Of(never)!.State, file.Of(never)!.ReadFromTree));
    }

    /// <summary>
    /// What a path holds is read as the file there: a link to a file as the file it leads to; a directory, a link that leads
    /// nowhere and nothing at all hold no file.
    /// </summary>
    [Fact]
    public async Task WhatAPathHolds_IsTheFileThere_ALinkFollowed()
    {
        using var temp = new TempDirectory();
        var (harness, _, _) = Ledger(temp);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "held\n");
        Directory.CreateDirectory(Path.Combine(temp.Path, "dir"));
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(Path.Combine(temp.Path, "to-a.txt"), Path.Combine(temp.Path, "a.txt"));
            File.CreateSymbolicLink(Path.Combine(temp.Path, "nowhere.txt"), Path.Combine(temp.Path, "gone.txt"));
        });

        Task<string?> Of(string name) => FileContentHash.OfFileAsync(harness.FileSystem, Path.Combine(temp.Path, name), Token);

        Assert.Equal(FileContentHash.Of("held\n"u8), await Of("a.txt"));
        Assert.Equal(FileContentHash.Of("held\n"u8), await Of("to-a.txt"));
        Assert.Null(await Of("dir"));
        Assert.Null(await Of("nowhere.txt"));
        Assert.Null(await Of("absent.txt"));
    }

    /// <summary>
    /// The ledger is read strictly: ids f&lt;n&gt; in the order intended; settled exactly when it says what became of a
    /// fold, or what it left; what a path left said only once it was recorded, and whether it changed true to what it left;
    /// a path relative to the tree; a state, a type and a kind of path the engine has; an agent's name the agents' rule
    /// holds; a read from the tree said of an interrupted fold alone; a write begun or recorded said only of a verb
    /// that records its write, which an entry says by recordsWrite alone - an earlier release's entry, which leaves it out,
    /// read as one whose verb records nothing of it; that its agent's own change was told said only of such a verb's;
    /// that its write began said of every entry told of that wrote, of one cut off after it began, and of no other; and a
    /// path told again said of one that began, once, of an earlier fold of its agent's that did.
    /// </summary>
    [Theory]
    [InlineData("misnumbered", "its fold 'f3' is out of order: ids are f<n>, in the order intended")]
    [InlineData("unsettled", "its fold 'f1': it is settled exactly when it says what became of it")]
    [InlineData("readWhileIntended", "its fold 'f1': 'a.txt' says what the fold left exactly where it recorded nothing of it")]
    [InlineData("readWhileWriting", "its fold 'f1': 'a.txt' says what the fold left exactly where it recorded nothing of it")]
    [InlineData("writingSettled", "its fold 'f1': it is settled exactly when it says what became of it")]
    [InlineData("changedUntrue", "its fold 'f1': 'a.txt' says it changed where what it left is what it held")]
    [InlineData("rooted", "its fold 'f1': a folded path, '/a.txt', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("state", "its fold 'f1': 'done' is not a state a fold stands in")]
    [InlineData("type", "its fold 'f1': 'refresh' is not a step that folds")]
    [InlineData("what", "its fold 'f1': 'copied' is not what a fold does to 'a.txt'")]
    [InlineData("digest", "its fold 'f1': 'a.txt' has 'x', which is not a SHA-256 digest")]
    [InlineData("twice", "its fold 'f1': 'a.txt' is named twice")]
    [InlineData("readWhileRefused", "its fold 'f1': 'a.txt' says what the fold left exactly where it recorded nothing of it")]
    [InlineData("unreadSettled", "its fold 'f1': 'a.txt' says what the fold left exactly where it was settled")]
    [InlineData("graphedRefused", "its fold 'f1': it says the graph took what it changed where it changed nothing yet, or says it did not")]
    [InlineData("graphedFalse", "its fold 'f1': it says the graph took what it changed where it changed nothing yet, or says it did not")]
    [InlineData("graphedWriting", "its fold 'f1': it says the graph took what it changed where it changed nothing yet, or says it did not")]
    [InlineData("readFromTreeApplied", "its fold 'f1': it says what it left was read from the tree after a crash where it is no interrupted fold, or says it was not")]
    [InlineData("readFromTreeFalse", "its fold 'f1': it says what it left was read from the tree after a crash where it is no interrupted fold, or says it was not")]
    [InlineData("recordsWriteFalse", "its fold 'f1': it says its verb does not record its write, which an entry says by leaving it out")]
    [InlineData("writingUnstamped", "its fold 'f1': it stands writing, which only a verb that records its write writes, and does not say its verb does")]
    [InlineData("writtenUnstamped", "its fold 'f1': it stands written, which only a verb that records its write writes, and does not say its verb does")]
    [InlineData("toldFalse", "its fold 'f1': it says its agent's own change was not told, which an entry says by leaving it out")]
    [InlineData("toldUnstamped", "its fold 'f1': it says its agent's own change was told, which only an entry whose verb records its write does, and does not say its verb does")]
    [InlineData("beganFalse", "its fold 'f1': it says its write never began, which an entry says by leaving it out")]
    [InlineData("beganUntold", "its fold 'f1': it says its write began where it is an intent or a refusal, or its agent's own change was not told")]
    [InlineData("beganIntended", "its fold 'f1': it says its write began where it is an intent or a refusal, or its agent's own change was not told")]
    [InlineData("beganRefused", "its fold 'f1': it says its write began where it is an intent or a refusal, or its agent's own change was not told")]
    [InlineData("appliedUnbegun", "its fold 'f1': it stands applied, and does not say its write began")]
    [InlineData("writingUnbegun", "its fold 'f1': it stands writing, and does not say its write began")]
    [InlineData("writtenUnbegun", "its fold 'f1': it stands written, and does not say its write began")]
    [InlineData("againUnbegun", "its fold 'f1': it says what it told again of another fold where its write never began, or tells nothing again")]
    [InlineData("againNothing", "its fold 'f1': it says what it told again of another fold where its write never began, or tells nothing again")]
    [InlineData("againRooted", "its fold 'f1': a path told again, '/a.txt', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("againMove", "its fold 'f1': it says 'a.txt' is told again of 'm1', which is not a fold's id")]
    [InlineData("againTwice", "its fold 'f1': it says 'a.txt' is told again twice")]
    [InlineData("againItself", "its fold 'f1' told 'a.txt' again of 'f1', which is no fold of its agent's before it whose write began")]
    [InlineData("againLater", "its fold 'f1' told 'a.txt' again of 'f2', which is no fold of its agent's before it whose write began")]
    [InlineData("againOfNoneBegun", "its fold 'f2' told 'a.txt' again of 'f1', which is no fold of its agent's before it whose write began")]
    [InlineData("againOfAnothers", "its fold 'f2' told 'a.txt' again of 'f1', which is no fold of its agent's before it whose write began")]
    public void TheFoldLedger_IsStrict(string wrong, string problem)
    {
        var path = new FlowFoldPath("a.txt", "written", Digest, Left: null, Changed: true);
        var entry = new FlowFoldEntry("f1", "fold", 1, "fold", "a1", "applied", At, [path], [], SettledAt: At, RecordsWrite: true);
        var told = entry with { Told = true, Began = true };
        var ledger = new FlowFoldLedgerFile(1, "r1", [entry]);

        Assert.Null(ledger.Problem());
        Assert.Null((ledger with { Folds = [entry with { RecordsWrite = null }] }).Problem());
        Assert.Null((ledger with { Folds = [entry with { State = FlowFoldEntry.Intended, SettledAt = null, Paths = [path with { Changed = null }], RecordsWrite = null }] }).Problem());
        Assert.Null((ledger with { Folds = [entry with { State = FlowFoldEntry.Written }] }).Problem());
        Assert.Null((ledger with { Folds = [entry with { State = FlowFoldEntry.Interrupted, ReadFromTree = true }] }).Problem());
        Assert.Null((ledger with { Folds = [entry with { State = FlowFoldEntry.Writing, SettledAt = null, Paths = [path with { Changed = null }] }] }).Problem());
        Assert.Null((ledger with { Folds = [told] }).Problem());
        Assert.Null((ledger with { Folds = [told with { State = FlowFoldEntry.Intended, SettledAt = null, Paths = [path with { Changed = null }], Began = null }] }).Problem());
        Assert.Null((ledger with { Folds = [told with { State = FlowFoldEntry.Refused, Paths = [path with { Changed = null }], Began = null }] }).Problem());
        Assert.Null((ledger with { Folds = [told with { State = FlowFoldEntry.Interrupted }] }).Problem());
        Assert.Null((ledger with { Folds = [told with { State = FlowFoldEntry.Interrupted, Began = null }] }).Problem());

        var cut = told with { State = FlowFoldEntry.Interrupted };
        var again = told with { Id = "f2", Again = [new FlowToldAgain("a.txt", "f1")] };

        Assert.Null((ledger with { Folds = [cut, again] }).Problem());

        var broken = wrong switch
        {
            "misnumbered" => ledger with { Folds = [entry, entry with { Id = "f3" }] },
            "unsettled" => ledger with { Folds = [entry with { SettledAt = null }] },
            "readWhileIntended" => ledger with { Folds = [entry with { State = FlowFoldEntry.Intended, SettledAt = null }] },
            "readWhileWriting" => ledger with { Folds = [entry with { State = FlowFoldEntry.Writing, SettledAt = null }] },
            "writingSettled" => ledger with { Folds = [entry with { State = FlowFoldEntry.Writing, Paths = [path with { Changed = null }] }] },
            "changedUntrue" => ledger with { Folds = [entry with { Paths = [path with { Left = Digest }] }] },
            "rooted" => ledger with { Folds = [entry with { Paths = [path with { Path = "/a.txt" }] }] },
            "state" => ledger with { Folds = [entry with { State = "done" }] },
            "type" => ledger with { Folds = [entry with { Type = "refresh" }] },
            "what" => ledger with { Folds = [entry with { Paths = [path with { What = "copied" }] }] },
            "digest" => ledger with { Folds = [entry with { Paths = [path with { Before = "x" }] }] },
            "twice" => ledger with { Folds = [entry with { Paths = [path, path with { What = "merged" }] }] },
            "readWhileRefused" => ledger with { Folds = [entry with { State = FlowFoldEntry.Refused }] },
            "unreadSettled" => ledger with { Folds = [entry with { Paths = [path with { Changed = null }] }] },
            "graphedRefused" => ledger with { Folds = [entry with { State = FlowFoldEntry.Refused, Paths = [path with { Changed = null }], Graphed = true }] },
            "graphedFalse" => ledger with { Folds = [entry with { Graphed = false }] },
            "graphedWriting" => ledger with { Folds = [entry with { State = FlowFoldEntry.Writing, SettledAt = null, Paths = [path with { Changed = null }], Graphed = true }] },
            "readFromTreeApplied" => ledger with { Folds = [entry with { ReadFromTree = true }] },
            "readFromTreeFalse" => ledger with { Folds = [entry with { State = FlowFoldEntry.Interrupted, ReadFromTree = false }] },
            "recordsWriteFalse" => ledger with { Folds = [entry with { RecordsWrite = false }] },
            "writingUnstamped" => ledger with { Folds = [entry with { State = FlowFoldEntry.Writing, SettledAt = null, Paths = [path with { Changed = null }], RecordsWrite = null }] },
            "writtenUnstamped" => ledger with { Folds = [entry with { State = FlowFoldEntry.Written, RecordsWrite = null }] },
            "toldFalse" => ledger with { Folds = [entry with { Told = false }] },
            "toldUnstamped" => ledger with { Folds = [told with { RecordsWrite = null }] },
            "beganFalse" => ledger with { Folds = [told with { State = FlowFoldEntry.Interrupted, Began = false }] },
            "beganUntold" => ledger with { Folds = [told with { Told = null }] },
            "beganIntended" => ledger with { Folds = [told with { State = FlowFoldEntry.Intended, SettledAt = null, Paths = [path with { Changed = null }] }] },
            "beganRefused" => ledger with { Folds = [told with { State = FlowFoldEntry.Refused, Paths = [path with { Changed = null }] }] },
            "appliedUnbegun" => ledger with { Folds = [told with { Began = null }] },
            "writingUnbegun" => ledger with { Folds = [told with { State = FlowFoldEntry.Writing, SettledAt = null, Paths = [path with { Changed = null }], Began = null }] },
            "writtenUnbegun" => ledger with { Folds = [told with { State = FlowFoldEntry.Written, Began = null }] },
            "againUnbegun" => ledger with { Folds = [cut with { Began = null, Again = again.Again }] },
            "againNothing" => ledger with { Folds = [cut with { Again = [] }] },
            "againRooted" => ledger with { Folds = [cut with { Again = [new FlowToldAgain("/a.txt", "f1")] }] },
            "againMove" => ledger with { Folds = [cut with { Again = [new FlowToldAgain("a.txt", "m1")] }] },
            "againTwice" => ledger with { Folds = [cut with { Again = [new FlowToldAgain("a.txt", "f1"), new FlowToldAgain("a.txt", "f2")] }] },
            "againItself" => ledger with { Folds = [cut with { Again = again.Again }] },
            "againLater" => ledger with { Folds = [cut with { Again = [new FlowToldAgain("a.txt", "f2")] }, told with { Id = "f2" }] },
            "againOfNoneBegun" => ledger with { Folds = [cut with { Began = null }, again] },
            "againOfAnothers" => ledger with { Folds = [cut with { Agent = "a2" }, again] },
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "no such case"),
        };

        Assert.Equal(problem, broken.Problem());
    }

    /// <summary>
    /// A line a fold's write writes down is one path with what it left there, none of one it removed, or that what both
    /// trees hold is recorded as shared: one that is neither is never written, and a log that holds one is refused by its line.
    /// </summary>
    /// <param name="path">The path it names.</param>
    /// <param name="digest">What it left there.</param>
    /// <param name="shared">Whether it says what both trees hold is recorded as shared.</param>
    /// <param name="problem">What is wrong with it; null where nothing is.</param>
    [Theory]
    [InlineData("a.txt", Digest, null, null)]
    [InlineData("a.txt", null, null, null)]
    [InlineData(null, null, true, null)]
    [InlineData("a.txt", null, false, "it says nothing is recorded as shared, which it says by leaving it out")]
    [InlineData(null, null, null, "it names a path, or says that what both trees hold is recorded as shared, and never both")]
    [InlineData("a.txt", null, true, "it names a path, or says that what both trees hold is recorded as shared, and never both")]
    [InlineData(null, Digest, true, "it names a path, or says that what both trees hold is recorded as shared, and never both")]
    [InlineData("/a.txt", null, null, "a path it wrote, '/a.txt', is not a path relative to the tree, spelt with forward slashes")]
    [InlineData("a.txt", "x", null, "'a.txt' has 'x', which is not a SHA-256 digest")]
    public void WhatAFoldsWriteWritesDown_IsStrict(string? path, string? digest, bool? shared, string? problem)
    {
        using var temp = new TempDirectory();
        var (harness, layout, _) = Ledger(temp);
        var write = new FlowFoldWrite(path, digest, shared);
        Directory.CreateDirectory(Path.GetDirectoryName(layout.FoldWritesFile("f1"))!);
        File.WriteAllText(layout.FoldWritesFile("f1"), $"{FlowFoldWrite.LineOf(new FlowFoldWrite("first.txt", null))}\n{JsonSerializer.Serialize(write, JsonStateFile.LineOptions)}\n");

        Assert.Equal(problem, write.Problem());

        if (problem is null)
        {
            Assert.Equal([new FlowFoldWrite("first.txt", null), write], harness.OrchestrationStore.ReadFoldWrites(layout, "f1"));
        }
        else
        {
            Assert.Equal($"Refusing to write down of a fold's write a line that would not read back: {problem}.", Assert.Throws<InvalidOperationException>(() => FlowFoldWrite.LineOf(write)).Message);

            var refused = Assert.Throws<HarnessException>(() => harness.OrchestrationStore.ReadFoldWrites(layout, "f1"));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains($"line 2: {problem}", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A fold's write writes itself down as it goes, where nothing was before: each path it wrote, once it did, and then
    /// that it records what both trees hold as shared. It writes nothing where it wrote nothing. A path that cannot be
    /// written down stops nothing, and none after it is, so none is ever taken for one written that was not; that it
    /// shares them is written all the same, or refused, so nothing is ever shared that is not written down.
    /// </summary>
    [Fact]
    public void AFoldsWrite_WritesItselfDownAsItGoes_AndNeverSharesUnsaid()
    {
        using var temp = new TempDirectory();
        var (harness, layout, _) = Ledger(temp);
        var disk = new FullDiskFileSystem(harness.FileSystem);
        var store = new OrchestrationStore(disk, harness.Output);
        var ledger = new FoldLedger(store, disk, new ManualClock(At));
        var shared = new FlowFoldWrite(null, null, Shared: true);
        Directory.CreateDirectory(Path.GetDirectoryName(layout.FoldWritesFile("f1"))!);
        var left = FlowFoldWrite.LineOf(new FlowFoldWrite("stale.txt", null)) + "\n";
        File.WriteAllText(layout.FoldWritesFile("f1"), left);

        using (var writes = ledger.WritesOf(layout, "f1"))
        {
            Assert.Equal(left, File.ReadAllText(layout.FoldWritesFile("f1")));

            writes.Wrote("a.txt", Digest);
            Assert.Equal([new FlowFoldWrite("a.txt", Digest)], store.ReadFoldWrites(layout, "f1"));

            writes.Wrote("gone.txt", null);
            writes.Sharing();
            Assert.Equal([new FlowFoldWrite("a.txt", Digest), new FlowFoldWrite("gone.txt", null), shared], store.ReadFoldWrites(layout, "f1"));
        }

        using (var none = ledger.WritesOf(layout, "f2"))
        {
            Assert.Empty(store.ReadFoldWrites(layout, "f2"));
        }

        Assert.False(File.Exists(layout.FoldWritesFile("f2")));

        using (var writes = ledger.WritesOf(layout, "f3"))
        {
            writes.Wrote("a.txt", Digest);
            disk.Full = true;
            writes.Wrote("b.txt", Digest);
            Assert.Equal(FullDiskFileSystem.Why, Assert.Throws<IOException>(writes.Sharing).Message);
            disk.Full = false;
            writes.Wrote("c.txt", Digest);
            writes.Sharing();
        }

        Assert.Equal([new FlowFoldWrite("a.txt", Digest), shared], store.ReadFoldWrites(layout, "f3"));

        // Where not even its log can be opened, as another process holds it or as this user may not write there.
        var held = new OrchestrationStore(new Held(harness.FileSystem, layout.FoldWritesFile("f4")), harness.Output);

        using var unopened = new FoldWrites(held, layout, "f4");
        unopened.Wrote("a.txt", Digest);
        Assert.Equal(Held.Why, Assert.Throws<IOException>(unopened.Sharing).Message);

        var denied = new OrchestrationStore(new Held(harness.FileSystem, layout.FoldWritesFile("f5"), denied: true), harness.Output);

        using var forbidden = new FoldWrites(denied, layout, "f5");
        forbidden.Wrote("a.txt", Digest);
        Assert.Equal(Held.Why, Assert.Throws<UnauthorizedAccessException>(forbidden.Sharing).Message);
        Assert.False(File.Exists(layout.FoldWritesFile("f5")));
    }

    /// <summary>
    /// An agent's name in the ledger, in what a step keeps and in a target - which names the target's own directory - is
    /// held to the one rule of agents' names, never only to being there.
    /// </summary>
    [Theory]
    [InlineData("../a1")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData(" ")]
    public void AnAgentsNameInTheRecords_IsHeldToTheNameRule(string agent)
    {
        var rule = OrchestrationRules.NameProblem(agent);
        var path = new FlowFoldPath("a.txt", "written", Digest, Left: null, Changed: true);
        var entry = new FlowFoldEntry("f1", "fold", 1, "fold", agent, "applied", At, [path], [], SettledAt: At);
        var record = new FlowFoldRecord("fold", 1, agent, "fold", [], []);

        Assert.NotNull(rule);
        Assert.Equal($"its fold 'f1': its agent: {rule}", new FlowFoldLedgerFile(1, "r1", [entry]).Problem());
        Assert.Equal($"its agent: {rule}", record.Problem());
        Assert.Equal($"its agent: {rule}", new FlowTargetRecord(agent, FlowTargetRecord.NotStarted, 0).Problem());
    }

    /// <summary>
    /// What a fold family step keeps is read strictly: a standing, a consent and a reason the engine has; a consent given
    /// by an answer that gives one, for something it names; a target that failed names its code, and one not ended none.
    /// </summary>
    [Fact]
    public void TheFoldRecordAndTheTargets_AreStrict()
    {
        var record = new FlowFoldRecord(
            "fold",
            1,
            "a1",
            "fold",
            [new FlowFoldGrant("foldNewRows", ["R-1"], "q1", "allow")],
            [],
            new FlowFoldShown(13, "lacks", ["FoldNewRows"], [], [], "NeedsConsent"),
            new FlowFoldAsked("foldNewRows", ["R-1"], 0));

        Assert.Null(record.Problem());
        Assert.Equal("its dry run: 'Lacking' is not a standing", (record with { Shown = record.Shown! with { Standing = "Lacking" } }).Problem());
        Assert.Equal("its dry run: 'NewRows' is not a consent", (record with { Shown = record.Shown! with { Needs = ["NewRows"] } }).Problem());
        Assert.Equal("its dry run: 'conflict' is not a reason a request is refused for", (record with { Shown = record.Shown! with { Refusals = ["conflict"] } }).Problem());
        Assert.Equal("a consent it was given: 'retry' gives no consent", (record with { Granted = [record.Granted[0] with { Answer = "retry" }] }).Problem());
        Assert.Equal("a consent it was given: it names nothing it was given for", (record with { Granted = [record.Granted[0] with { Named = [] }] }).Problem());
        Assert.Equal("'merge' is not a step of the fold family", (record with { Type = "merge" }).Problem());
        Assert.Equal("its question: its answer stands at -1", (record with { Asked = record.Asked! with { AnswerAt = -1 } }).Problem());

        Assert.Equal("its question: 'retry' is not a question a fold family step asks", (record with { Asked = record.Asked! with { Kind = "retry" } }).Problem());
        Assert.Equal("a consent it was given: 'foldStale' is not a question a fold family step asks", (record with { Granted = [record.Granted[0] with { Kind = "foldStale" }] }).Problem());
        Assert.Null((record with { Granted = [record.Granted[0] with { Kind = "foldOutside", Named = ["../x.txt"] }] }).Problem());
        Assert.Equal("a consent it was given: 'merge' gives no consent", (record with { Granted = [record.Granted[0] with { Answer = "merge" }] }).Problem());
        Assert.Null((record with { Granted = [record.Granted[0] with { Kind = "foldTwoChanges", Answer = "merge" }] }).Problem());

        // A conflict is never answered merge: its question offers no consent to give.
        Assert.Equal("a consent it was given: 'merge' gives no consent", (record with { Granted = [record.Granted[0] with { Kind = "foldConflicts", Answer = "merge" }] }).Problem());

        Assert.Null(new FlowTargetRecord("a2", FlowTargetRecord.Failed, 1, Exit: 13).Problem());
        Assert.Equal("a target that failed names its code", new FlowTargetRecord("a2", FlowTargetRecord.Failed, 1).Problem());
        Assert.Equal("a target that failed names 0, the code of success", new FlowTargetRecord("a2", FlowTargetRecord.Failed, 1, Exit: 0).Problem());
        Assert.Equal("a target done names 0, the code of success, and no other", new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, Exit: 13).Problem());
        Assert.Equal("a target done names 0, the code of success, and no other", new FlowTargetRecord("a2", FlowTargetRecord.Done, 1).Problem());
        Assert.Null(new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, Exit: 0).Problem());
        Assert.Equal("a target notStarted names no code", new FlowTargetRecord("a2", FlowTargetRecord.NotStarted, 1, Exit: 21).Problem());
        Assert.Equal("'gone' is not where a target stands", new FlowTargetRecord("a2", "gone", 0).Problem());
        Assert.Null(new FlowTargetRecord("a2", FlowTargetRecord.Failed, 6, Exit: 13, Cause: "LockHeld", EndedByQuestion: "foldConflicts").Problem());
        Assert.Equal("'Held' is not a cause an ending is recorded with", new FlowTargetRecord("a2", FlowTargetRecord.Failed, 1, Exit: 13, Cause: "Held").Problem());
        Assert.Equal("'None' is not a cause an ending is recorded with", new FlowTargetRecord("a2", FlowTargetRecord.Failed, 1, Exit: 13, Cause: "None").Problem());
        Assert.Equal(
            "only a target that failed names a cause or a question that ended it",
            new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, Exit: 0, Cause: "LockHeld").Problem());
        Assert.Equal(
            "only a target that failed names a cause or a question that ended it",
            new FlowTargetRecord("a2", FlowTargetRecord.NotStarted, 0, EndedByQuestion: "foldConflicts").Problem());
    }

    /// <summary>What a fold family step keeps reads back whole: what its dry run named among it, its plan's every member.</summary>
    [Fact]
    public void TheFoldRecord_ReadsBackWhole()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var planned = new AgentPlanned([], [], [], ["m.txt"], ArmRegistry: null) { Written = ["a.txt"], NewRows = ["R-1"], Registries = [".plans/r.md"] };
        var record = new FlowFoldRecord(
            "items[0].fold",
            2,
            "a1",
            "fold",
            [],
            ["c.txt"],
            new FlowFoldShown(13, "lacks", ["FoldNewRows"], [], ["out.txt"], "NeedsConsent", planned),
            Applied: new FlowFoldApplied(0, "folded", "Sound", new AgentFolded(["a.txt"], [], [], ArmRegistry: null, [new HandedPath("h.txt", null)], [], [], []), planned, "f1"));

        harness.OrchestrationStore.WriteFoldRecord(temp.Path, record);

        AgentVerbFactsTests.Same(record, harness.OrchestrationStore.ReadFoldRecord(temp.Path));
        Assert.Null(harness.OrchestrationStore.ReadFoldRecord(Path.Combine(temp.Path, "none")));
    }

    /// <summary>
    /// A stopped run whose ledger holds a fold no commit took is unfinished - it would fold into the main tree a second run
    /// folds into - and a session is refused, saying so; what is staged is not yet committed, and once a commit takes
    /// the fold's change - one made by hand, which no step of the run made - the run holds nothing in the tree.
    /// </summary>
    [Fact]
    public async Task ARunWithAFoldNotYetCommitted_IsUnfinished_UntilACommitTakesIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n");
        var (other, _) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), cancellationToken: Token);
        new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Release(other);
        // The run's own state says Stopped - written by hand, for the test is of the scan, not of the stop.
        harness.OrchestrationStore.WriteFlow(other, new FlowFile(1, other.Name, "flow", Digest, new Dictionary<string, string>(), "Stopped", new FlowBudgetRecord(0, 0, 0), 0, [], [], At));
        var ledger = new FoldLedger(harness.OrchestrationStore, harness.FileSystem, TimeProvider.System);
        var id = await ledger.IntendAsync(other, temp.Path, "one", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "folded\n");
        await OrchestrationKit.WrittenAsync(ledger, other, temp.Path, id);
        ledger.Settle(other, id, HarnessExit.Success);

        var held = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token));

        Assert.Contains("run 'r1' of this repository is unfinished (stopped; 1 fold in its ledger not yet committed)", held.Message, StringComparison.Ordinal);

        // A ledger that does not read as one cannot say what it holds, and the run is unfinished all the same.
        var written = File.ReadAllText(other.FoldsFile);
        File.WriteAllText(other.FoldsFile, "{");
        var unread = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token));
        File.WriteAllText(other.FoldsFile, written);

        Assert.Contains("run 'r1' of this repository is unfinished (stopped, and whether its ledger holds a fold not yet committed cannot be told: ", unread.Message, StringComparison.Ordinal);

        _ = await harness.RunGitAsync(temp.Path, ["add", "--", "a.txt"], Token);
        var staged = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token));

        Assert.Contains("(stopped; 1 fold in its ledger not yet committed)", staged.Message, StringComparison.Ordinal);

        _ = await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "the fold, committed by hand"], Token);

        Assert.Equal("second", (await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token)).Run.Name);
    }

    /// <summary>
    /// Whether a stopped run's fold is committed is told by what HEAD holds at its path, never by git's status, which does
    /// not look at a path marked assume-unchanged or skip-worktree: one so marked is unfinished all the same - and a fold
    /// of a path git ignores alone, which no commit takes, holds nothing in the tree.
    /// </summary>
    [Fact]
    public async Task ARunsFoldAMarkHidesFromStatus_IsUnfinished_AndOneGitIgnoresHoldsNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "base\n");
        File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "*.log\n");
        _ = await harness.RunGitAsync(temp.Path, ["add", "--", "a.txt", ".gitignore"], Token);
        _ = await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "a base"], Token);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n");
        var (other, _) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), cancellationToken: Token);
        new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Release(other);
        harness.OrchestrationStore.WriteFlow(other, new FlowFile(1, other.Name, "flow", Digest, new Dictionary<string, string>(), "Stopped", new FlowBudgetRecord(0, 0, 0), 0, [], [], At));
        var ledger = new FoldLedger(harness.OrchestrationStore, harness.FileSystem, TimeProvider.System);
        var id = await ledger.IntendAsync(other, temp.Path, "one", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["run.log"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "run.log"), "evidence\n");
        await OrchestrationKit.WrittenAsync(ledger, other, temp.Path, id);
        ledger.Settle(other, id, HarnessExit.Success);

        Assert.Equal("second", (await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token)).Run.Name);

        new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Release(OrchestratorLayout.Of(layout, "second"));
        Directory.Delete(OrchestratorLayout.Of(layout, "second").Directory, recursive: true);
        id = await ledger.IntendAsync(other, temp.Path, "one", 2, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "folded\n");
        await OrchestrationKit.WrittenAsync(ledger, other, temp.Path, id);
        ledger.Settle(other, id, HarnessExit.Success);
        _ = await harness.RunGitAsync(temp.Path, ["update-index", "--assume-unchanged", "--", "a.txt"], Token);

        var held = await Assert.ThrowsAsync<HarnessException>(() => sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "third", cancellationToken: Token));

        Assert.Contains("run 'r1' of this repository is unfinished (stopped; 1 fold in its ledger not yet committed)", held.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stopped run's fold of a path that lies below a link in the main tree now - its directory turned into one, leading
    /// where the rules ignore the very file - is never asked of git, which would read those rules through the link: the
    /// tree holds nothing there, and HEAD holds nothing there either, so the run holds nothing in the tree.
    /// </summary>
    [Fact]
    public async Task ARunsFoldBelowALinkNow_IsNeverAskedOfGitWhetherItIsIgnored()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "base\n");
        _ = await harness.RunGitAsync(temp.Path, ["add", "--", "a.txt"], Token);
        _ = await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "a base"], Token);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var asked = new List<string>();
        var git = new InterceptingGitClient(harness.GitClient) { BeforeFindIgnored = asked.AddRange };
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, git, harness.Platform);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n");
        var (other, _) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), cancellationToken: Token);
        new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Release(other);
        harness.OrchestrationStore.WriteFlow(other, new FlowFile(1, other.Name, "flow", Digest, new Dictionary<string, string>(), "Stopped", new FlowBudgetRecord(0, 0, 0), 0, [], [], At));
        var ledger = new FoldLedger(harness.OrchestrationStore, harness.FileSystem, TimeProvider.System);
        var id = await ledger.IntendAsync(other, temp.Path, "one", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["docs/x.md"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        OrchestrationKit.Write(temp.Path, "docs/x.md", "folded\n");
        await OrchestrationKit.WrittenAsync(ledger, other, temp.Path, id);
        ledger.Settle(other, id, HarnessExit.Success);
        Directory.Delete(Path.Combine(temp.Path, "docs"), recursive: true);
        OrchestrationKit.Write(elsewhere.Path, "x.md", "folded\n");
        OrchestrationKit.Write(elsewhere.Path, ".gitignore", "x.md\n");
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(temp.Path, "docs"), elsewhere.Path));

        Assert.Equal("second", (await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token)).Run.Name);
        Assert.Empty(asked);
    }

    /// <summary>
    /// Whether the tree holds a path otherwise than HEAD is told by the blob git add would record for its file - its
    /// carriage returns kept where the index holds the path with them, as git's safer autocrlf rule keeps them - never by
    /// a hash that reads no index: under core.autocrlf a file HEAD holds with CRLF, the tree's byte for byte, differs in
    /// nothing. One marked assume-unchanged whose file changed differs all the same, as one gone and one HEAD does not
    /// hold do; a path neither holds does not.
    /// </summary>
    [Fact]
    public async Task WhatTheTreeHoldsOtherwiseThanHead_IsToldByTheBlobGitAddWouldRecord_ItsCarriageReturnsKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        _ = await harness.RunGitAsync(temp.Path, ["config", "core.autocrlf", "false"], Token);
        File.WriteAllText(Path.Combine(temp.Path, "crlf.txt"), "one\r\ntwo\r\n");
        File.WriteAllText(Path.Combine(temp.Path, "marked.txt"), "base\n");
        File.WriteAllText(Path.Combine(temp.Path, "gone.txt"), "base\n");
        _ = await harness.RunGitAsync(temp.Path, ["add", "--", "crlf.txt", "marked.txt", "gone.txt"], Token);
        _ = await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "a base"], Token);
        _ = await harness.RunGitAsync(temp.Path, ["config", "core.autocrlf", "true"], Token);
        File.WriteAllText(Path.Combine(temp.Path, "marked.txt"), "changed\n");
        _ = await harness.RunGitAsync(temp.Path, ["update-index", "--assume-unchanged", "--", "marked.txt"], Token);
        File.Delete(Path.Combine(temp.Path, "gone.txt"));
        File.WriteAllText(Path.Combine(temp.Path, "new.txt"), "new\n");

        var differing = await FoldLedger.DifferingAsync(harness.GitClient, harness.FileSystem, temp.Path, ["crlf.txt", "marked.txt", "gone.txt", "new.txt", "never.txt"], Token);

        Assert.Equal(["gone.txt", "marked.txt", "new.txt"], differing.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A path below a link is none the tree holds, whatever the link leads to - the very file HEAD holds, another, or
    /// none: one HEAD holds differs, and one it does not hold does not. Nothing looks it up through the link, and git is
    /// not asked to read it.
    /// </summary>
    [Fact]
    public async Task APathBelowALink_IsNoneTheTreeHolds_AndNothingLooksThroughTheLink()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        OrchestrationKit.Write(elsewhere.Path, "x.md", "x\n");
        OrchestrationKit.Write(elsewhere.Path, "other.md", "never the tree's\n");
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(kit.Main, "docs"), elsewhere.Path));
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"));
        var read = new List<string>();
        var git = new InterceptingGitClient(kit.Harness.GitClient) { BeforeListStagedIds = read.AddRange };

        var differing = await FoldLedger.DifferingAsync(git, files, kit.Main, ["a.txt", "docs/x.md", "docs/other.md", "docs/none.md"], Token);

        Assert.Equal(["docs/x.md"], differing);
        Assert.Equal(["a.txt"], read);
        Assert.Empty(files.Looked);
    }

    /// <summary>
    /// A stopped run's fold committed by hand under core.autocrlf, of a file HEAD holds with CRLF - git add keeping the
    /// carriage returns the index held - holds nothing in the tree: a second run starts.
    /// </summary>
    [Fact]
    public async Task ARunsFoldCommittedByHandWithCarriageReturnsUnderAutocrlf_HoldsNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        _ = await harness.RunGitAsync(temp.Path, ["config", "core.autocrlf", "false"], Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "one\r\n");
        _ = await harness.RunGitAsync(temp.Path, ["add", "--", "a.txt"], Token);
        _ = await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "a file with carriage returns"], Token);
        _ = await harness.RunGitAsync(temp.Path, ["config", "core.autocrlf", "true"], Token);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n");
        var (other, _) = await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), cancellationToken: Token);
        new FlowRunOwner(harness.OrchestrationStore, harness.Identity).Release(other);
        harness.OrchestrationStore.WriteFlow(other, new FlowFile(1, other.Name, "flow", Digest, new Dictionary<string, string>(), "Stopped", new FlowBudgetRecord(0, 0, 0), 0, [], [], At));
        var ledger = new FoldLedger(harness.OrchestrationStore, harness.FileSystem, TimeProvider.System);
        var id = await ledger.IntendAsync(other, temp.Path, "one", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "folded\r\n");
        await OrchestrationKit.WrittenAsync(ledger, other, temp.Path, id);
        ledger.Settle(other, id, HarnessExit.Success);
        _ = await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "the fold, by hand", "--", "a.txt"], Token);

        Assert.Equal("folded\r\n", (await harness.RunGitAsync(temp.Path, ["show", "HEAD:a.txt"], Token)).StandardOutput);
        Assert.Equal("second", (await sessions.CreateAsync(layout, definition, () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), wantedName: "second", cancellationToken: Token)).Run.Name);
    }

    private const string Head = "1111111111111111111111111111111111111111";

    private const string Other = "2222222222222222222222222222222222222222";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What an agent of the first item of a round changed itself, one of each thing it is told by.</summary>
    private static FlowOwnChanges OwnChanges()
        => new(
            FlowOwnChanges.CurrentSchema,
            "rounds#1.items[0]",
            [new FlowOwnDeclaration("csharp:A.Go()", CodeNodeKinds.Member, "A.Go", CodeChanges.Removed, "a.cs", "csharp:A", OwnerUnknown: true)],
            [new FlowOwnFile("a.cs", CodeChanges.Changed, CodeFileChanges.Outside)],
            [new FlowOwnSides("a.cs", new FlowOwnSide(new string('1', 64), Executable: true), new FlowOwnSide(new string('2', 64)), OwnerUnknown: true)],
            [new FlowOwnDoubt("b.cs", "it could not be read")])
        {
            Paths = [new FlowOwnPath("a.cs", new FlowOwnHeld(Head, Executable: true), new FlowOwnHeld(new string('2', 64)), InMain: true)],
            Before = new GraphBefore(
                [new GraphWas(new GraphAffecting("a.cs") { Id = "csharp:A.Go()" }, Held: true, [new GraphStep("declaration csharp:B.Run()", GraphSide.In, CodeEdgeKinds.Calls, CodeConfidences.Exact) { Order = 1 }])],
                new Dictionary<string, IReadOnlyList<GraphStep>> { ["type csharp:A"] = [new GraphStep("declaration csharp:A.Go()", GraphSide.Out, CodeEdgeKinds.Contains, CodeConfidences.Exact)] })
            {
                Revision = 13,
                Lacking = [new GraphLacking(new ExtractLack("csharp", "its tool is not installed here") { Project = "a.csproj", OfASide = true }, ["a.cs"])],
                Extractors = ["csharp 5", "msbuild 6"],
            },
        };

    /// <summary>A fold of <paramref name="instance"/> that wrote each of <paramref name="writes"/> into the tree at <paramref name="main"/>, settled applied.</summary>
    private static async Task<string> FoldedAsync(FoldLedger ledger, OrchestratorLayout layout, string main, string instance, params (string Path, string Text)[] writes)
    {
        var planned = new AgentPlanned([], [], [], [], null) { Written = [.. writes.Select(write => write.Path)] };
        var id = await ledger.IntendAsync(layout, main, instance, 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        foreach (var (path, text) in writes)
        {
            File.WriteAllText(Path.Combine(main, path), text);
        }

        await OrchestrationKit.WrittenAsync(ledger, layout, main, id);
        ledger.Settle(layout, id, HarnessExit.Success);
        return id;
    }

    /// <summary>A ledger over a run of the repository at <paramref name="temp"/>, with the clock at <see cref="At"/>.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FoldLedger Ledger) Ledger(TempDirectory temp)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Directory.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "flow-engine", CreatedAt = At, Parallel = 1 });

        return (harness, layout, new FoldLedger(harness.OrchestrationStore, harness.FileSystem, new ManualClock(At)));
    }
}
