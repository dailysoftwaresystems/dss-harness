using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The rows an agent files: a directory for each, a file for each cell, read strictly.</summary>
public sealed class AgentRowsTests
{
    private const string Id = "D-TEST-AGENT-ROW";

    private static readonly IFileSystem FileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());

    private static readonly Dictionary<string, string> Row = new()
    {
        ["status"] = "open",
        ["priority"] = "P2",
        ["trigger"] = "something the agent found",
        ["closing"] = "the fix",
        ["cross-refs"] = "b.txt",
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Each row directory becomes a row, its cells read from their files and its priority optional.</summary>
    [Fact]
    public void Rows_AreReadFromADirectoryForEach_ACellToAFile()
    {
        using var temp = new TempDirectory();
        OrchestrationKit.WriteRow(temp.Path, "D-AREA-TOPIC-ONE", ("status", "open\n"), ("trigger", "what is wrong\n"), ("closing", "the fix\n"), ("cross-refs", "src/a.c\n"), ("priority", "P1\n"));
        OrchestrationKit.WriteRow(temp.Path, "D-AREA-TOPIC-TWO", ("status", "closed"), ("trigger", "t"), ("closing", ""), ("cross-refs", ""));

        var (rows, problems) = AgentRows.Read(FileSystem, temp.Path);

        Assert.Empty(problems);
        Assert.Collection(
            rows,
            row =>
            {
                Assert.Equal("D-AREA-TOPIC-ONE", row.Id);
                Assert.Equal("open", row.Status);
                Assert.Equal("P1", row.Priority);
                Assert.Equal("what is wrong\n", row.Trigger);
            },
            row =>
            {
                Assert.Equal("D-AREA-TOPIC-TWO", row.Id);
                Assert.Null(row.Priority);
            });
    }

    /// <summary>No rows directory is no rows.</summary>
    [Fact]
    public void NoRowsDirectory_IsNoRows()
    {
        using var temp = new TempDirectory();

        var (rows, problems) = AgentRows.Read(FileSystem, temp.Combine("rows"));

        Assert.Empty(rows);
        Assert.Empty(problems);
    }

    /// <summary>
    /// A draft beside the cells, a file loose in the rows directory, and a row missing a cell are each refused by name,
    /// and the row they are in is not read: a row skipped would die with the worktree unapplied.
    /// </summary>
    [Fact]
    public void Drafts_LooseFiles_AndMissingCells_AreRefusedByName()
    {
        using var temp = new TempDirectory();
        OrchestrationKit.WriteRow(temp.Path, "D-AREA-TOPIC-ONE", ("status", "open"), ("trigger", "t"), ("closing", "c"), ("cross-refs", "x"), ("notes", "a draft"));
        OrchestrationKit.WriteRow(temp.Path, "D-AREA-TOPIC-TWO", ("status", "open"), ("trigger", "t"));
        temp.WriteFile("loose.txt", "stray");

        var (rows, problems) = AgentRows.Read(FileSystem, temp.Path);

        Assert.Empty(rows);
        Assert.Collection(
            problems,
            problem => Assert.StartsWith($"'{temp.Combine("loose.txt")}' is a file directly in the rows directory", problem),
            problem => Assert.StartsWith("'D-AREA-TOPIC-ONE' holds 'notes.txt', which is not one of its cells", problem),
            problem => Assert.Equal("'D-AREA-TOPIC-TWO' is missing closing.txt, cross-refs.txt: a row declares every one of its cells but its priority", problem));
    }

    /// <summary>A cell's file is read as the anchor commands read a cell file: one opening with a byte order mark is refused.</summary>
    [Fact]
    public void ACellWithAByteOrderMark_IsRefused_AsTheAnchorCommandsRefuseOne()
    {
        using var temp = new TempDirectory();
        OrchestrationKit.WriteRow(temp.Path, "D-AREA-TOPIC-ONE", ("status", "open"), ("trigger", "t"), ("closing", "c"), ("cross-refs", "x"));
        File.WriteAllBytes(temp.Combine("D-AREA-TOPIC-ONE", "trigger.txt"), [0xEF, 0xBB, 0xBF, (byte)'t']);

        var (rows, problems) = AgentRows.Read(FileSystem, temp.Path);

        Assert.Empty(rows);
        Assert.Contains("opens with a byte-order mark", Assert.Single(problems));
    }

    /// <summary>
    /// A row an earlier fold applied, which the agent still declares as it did then, is never applied again: a change the
    /// registries took since - the row set to another status by hand - stands through every later fold and the deletion.
    /// </summary>
    [Fact]
    public async Task ARowAnEarlierFoldApplied_IsNeverAppliedAgain_OverAChangeTheRegistriesTookSince()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "gated" }, dryRun: false, Token);

        var again = await kit.FoldAsync("ag", apply: true);

        // Named new again - the command line of the first fold, reused - it is a row the agent filed, made by that fold.
        var deleted = await kit.DeleteAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Contains($"  {Id}: applied by an earlier fold and not declared anew since, so the registries keep what they hold now", again.Details!);
        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains("gated", await StatusAsync(kit), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A row the agent declares anew over one an earlier fold applied is weighed cell by cell against what the registries
    /// took since: their change of a cell the agent left alone is kept, with no option and said in the report, and the
    /// agent's change of another cell goes in.
    /// </summary>
    [Fact]
    public async Task ARowDeclaredAnew_OverOneTheRegistriesChangedSince_KeepsTheirCell_AndWritesTheAgents()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "gated" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "the fix and a test that proves it" });
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Contains($"    its Status keeps what the registries took since its earlier fold: '{AnchorStatus.Render(AnchorState.Gated)}', where the agent's file holds '{AnchorStatus.Render(AnchorState.Open)}'", folded.Details!);
        Assert.Contains(
            folded.Details!,
            line => line.StartsWith("A cell kept is not written into the agent's own file. Before the agent changes that cell again it writes what the registries hold into '", StringComparison.Ordinal)
                && line.EndsWith($"prints the row - or its change, made from the earlier text, is two changes of one cell and is written only with --accept-over.", StringComparison.Ordinal));
        var row = await RowAsync(kit);
        Assert.Contains("gated", row.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("the fix and a test that proves it", row.ClosingWork);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A priority or a trigger the registries changed since the agent's earlier fold stays theirs where the agent declares
    /// the row anew having changed another cell alone: what the agent's file still holds of it is what it declared then,
    /// never written over the registries' change, and the agent's own change goes in beside it.
    /// </summary>
    /// <param name="cell">The cell the registries change: priority or trigger.</param>
    [Theory]
    [InlineData("priority")]
    [InlineData("trigger")]
    public async Task ACellTheRegistriesChangedSince_StaysTheirs_WhereTheAgentChangedAnotherCellAlone(string cell)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        var theirs = cell == "priority" ? new AnchorSetRequest(Id) { Priority = "P1" } : new AnchorSetRequest(Id) { Trigger = "something the registries restated" };
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, theirs, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "the fix and a test that proves it" });

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit);
        Assert.Equal(cell == "priority" ? "P1" : "P2", row.Priority);
        Assert.Equal(cell == "trigger" ? "something the registries restated" : "something the agent found", row.Trigger);
        Assert.Equal("the fix and a test that proves it", row.ClosingWork);
    }

    /// <summary>
    /// A row the registries closed since the agent's earlier fold stays closed and in the done registry while the trigger
    /// the agent restated goes in: the row that results is composed and judged as any change is.
    /// </summary>
    [Fact]
    public async Task ARowTheRegistriesClosed_WhoseTriggerTheAgentRestated_StaysClosed_AndTakesTheTrigger()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "closed" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["trigger"] = "something the agent found and restated" });

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit);
        Assert.Contains("closed", row.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("something the agent found and restated", row.Trigger);
        Assert.Contains($"    its Status keeps what the registries took since its earlier fold: '{AnchorStatus.Render(AnchorState.Closed)}', where the agent's file holds '{AnchorStatus.Render(AnchorState.Open)}'", folded.Details!);
        Assert.Contains(Id, OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry-done.md")));
    }

    /// <summary>A row that does not read refuses the fold whole: nothing of the agent's work is written while its rows cannot go in.</summary>
    [Fact]
    public async Task AMalformedRow_RefusesTheFold_WithNothingWritten()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        OrchestrationKit.WriteRow(kit.Layout.RowsDirectory("ag"), Id, ("status", "open"), ("trigger", "t"));

        var refused = await kit.FoldAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("problem(s) with its rows", refused.Message);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>A new row the anchor service refuses - here, one with no priority - refuses the fold whole, with nothing written.</summary>
    [Fact]
    public async Task ANewRowTheRegistriesRefuse_RefusesTheFold_WithNothingWritten()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, Row.Where(cell => cell.Key != "priority").ToDictionary(cell => cell.Key, cell => cell.Value));

        var refused = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(refused.Details!, line => line.Contains("a new anchor needs a priority", StringComparison.Ordinal));
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A deletion whose fold went in and whose rows then failed to write stops part way: incomplete, its worktree still
    /// there, and its answer says what the fold wrote - in the main tree whatever stopped it after.
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseRowsFailToWrite_AfterItsFold_SaysWhatItWrote_AndKeepsItsWorktree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, Row);
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, new FailingWrites(kit.Harness.AnchorRegistryService));

        var stopped = await agents.DeleteAsync(kit.Main, "o1", "ag", OrchestrationKit.Making(Id), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Equal(
            "Agent 'ag' of 'o1' is folded into the main tree, and applying its rows failed: The registry is being used by another process. "
                + "Its worktree is kept. Correct the cause and run again: the fold finds its own writes recorded as shared, and a row already as "
                + "declared is not written again. Nothing was removed.",
            stopped.Message);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.True(Directory.Exists(worktree));
        AgentVerbFactsTests.Same(new AgentFolded(["b.txt"], [], [], ArmRegistry: null, [], [], [], []), Assert.IsType<AgentVerbFacts>(stopped.Facts).Folded);
    }

    /// <summary>
    /// Rows that fail to write once the fold is in leave the command incomplete, saying so; run again, the fold finds its
    /// own writes shared and the rows go in.
    /// </summary>
    [Fact]
    public async Task RowsThatFailToWrite_AfterTheFold_AreIncomplete_AndARunAgainAppliesThem()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, Row);
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, new FailingWrites(kit.Harness.AnchorRegistryService));

        var stopped = await agents.FoldAsync(kit.Main, "o1", "ag", OrchestrationKit.Making(Id), apply: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' is folded into the main tree, and applying its rows failed", stopped.Message);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));

        // What it wrote is in the main tree whatever stopped it after, and its answer says so - no row among it, none
        // having gone in.
        AgentVerbFactsTests.Same(new AgentFolded(["b.txt"], [], [], ArmRegistry: null, [], [], [], []), Assert.IsType<AgentVerbFacts>(stopped.Facts).Folded);

        var again = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Contains(Id, OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md")));
    }

    /// <summary>
    /// A fold that brings a configuration this build refuses into the main tree leaves the command incomplete, naming
    /// what is in, rather than failing as though nothing had been written: the rows that follow cannot load it.
    /// </summary>
    [Fact]
    public async Task AConfigurationTheFoldBrings_ThatNoLongerLoads_LeavesTheFoldIncomplete()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, Path.Combine(".harness-config", "config.json"), "{");
        kit.FileRow("ag", Id, Row);

        var stopped = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' is folded into the main tree, and applying its rows failed", stopped.Message);
        Assert.Equal("{", OrchestrationKit.Read(kit.Main, Path.Combine(".harness-config", "config.json")));
        AgentVerbFactsTests.Same(new AgentFolded([".harness-config/config.json"], [], [], ArmRegistry: null, [], [], [], []), Assert.IsType<AgentVerbFacts>(stopped.Facts).Folded);
    }

    /// <summary>
    /// A consumer's run: rows holding an id broken at a line after a hyphen, a path broken after its '/', a citation of no
    /// row, and a typo of an existing row's id that declares a priority and closes it refuse the fold whole, each named, with
    /// nothing written - not the agent's file, and no row.
    /// </summary>
    [Fact]
    public async Task RowsTheDoorWouldStoreBroken_OrThatNobodyNamedNew_RefuseTheFoldWhole()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest("D-PROBE-EXISTING-ROW-ONE", "P2", "an open row"), dryRun: false, Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", "D-PROBE-CUT-ID", new Dictionary<string, string>(Row) { ["trigger"] = "cites D-PROBE-EXISTING-\nROW-ONE across a line break after a hyphen" });
        kit.FileRow("ag", "D-PROBE-CUT-PATH", new Dictionary<string, string>(Row) { ["closing"] = "see tests/hir/\ntest_x.cpp for the case" });
        kit.FileRow("ag", "D-PROBE-UNRESOLVED-CITE", new Dictionary<string, string>(Row) { ["cross-refs"] = "[[D-PROBE-NO-SUCH-ROW-ANYWHERE]]" });
        kit.FileRow("ag", "D-PROBE-EXISTING-ROW-ONR", new Dictionary<string, string>(Row) { ["status"] = "closed" });
        var pending = OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md"));
        var done = OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry-done.md"));

        var refused = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making("D-PROBE-CUT-ID", "D-PROBE-CUT-PATH", "D-PROBE-UNRESOLVED-CITE"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("4 problem(s) with its rows", refused.Message);
        Assert.Collection(
            refused.Details!.Where(line => line.StartsWith("  refused: ", StringComparison.Ordinal)),
            line => Assert.StartsWith("  refused: D-PROBE-CUT-ID: The Trigger holds an anchor id cut where a line ends ('D-PROBE-EXISTING-')", line),
            line => Assert.StartsWith(@"  refused: D-PROBE-CUT-PATH: The Closing work holds a path broken across a line after a '/' ('tests/hir/\ntest_x.cpp')", line),
            line => Assert.EndsWith("pass --new D-PROBE-EXISTING-ROW-ONR; rows that begin the same way: D-PROBE-EXISTING-ROW-ONE.", line),
            line => Assert.StartsWith("  refused: D-PROBE-UNRESOLVED-CITE: 'D-PROBE-UNRESOLVED-CITE' cites D-PROBE-NO-SUCH-ROW-ANYWHERE in its Cross-refs", line));
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal(pending, OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md")));
        Assert.Equal(done, OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry-done.md")));
    }

    /// <summary>
    /// A row whose stored text the agent's does not keep is shown in the dry run with its word diff and the command that
    /// writes it; the dry run exits 13, as the --apply that refuses it, writing nothing, does - and writes it once
    /// --accept-lost names the cell.
    /// </summary>
    [Fact]
    public async Task ARowLosingStoredText_IsShownInTheDryRun_AndWrittenOnlyOnceAccepted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Id, "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" }, dryRun: false, Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "another plan" });

        var dry = await kit.FoldAsync("ag", apply: false);
        var deleting = await kit.DeleteAsync("ag", apply: false);
        var refused = await kit.FoldAsync("ag", apply: true);

        // The one consent each dry run lacks, by kind and nothing else: a caller asks its question without reading a line.
        Assert.Equal(RequestStanding.NeedsConsent, Facts(dry).Standing);
        Assert.Equal([ConsentKind.FoldLostRows], Facts(dry).Needs);
        Assert.Equal(RequestStanding.NeedsConsent, Facts(deleting).Standing);
        Assert.Equal([ConsentKind.FoldLostRows], Facts(deleting).Needs);
        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Contains("--accept-lost", dry.Message);
        Assert.Contains($"  {Id}: changes closing (its stored text not kept)", dry.Details!);
        Assert.Contains($"    its closing does not keep its stored text word for word, written only with --accept-lost {Id}:closing: [-the-] {{+another+}} plan [-we agreed-]", dry.Details!);
        Assert.Equal($"to write them: '{ToolPackage.Command} fold-agent o1 ag --apply --accept-lost {Id}:closing'", dry.Details![^1]);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        Assert.Equal("the plan we agreed", (await RowAsync(kit)).ClosingWork);

        var accepted = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptLost = [$"{Id}:closing"] });

        Assert.True(accepted.Succeeded, OrchestrationKit.Describe(accepted));
        Assert.Equal("another plan", (await RowAsync(kit)).ClosingWork);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
        AgentVerbFactsTests.Same(new AgentFolded(["b.txt"], [], [], ArmRegistry: null, [], [AnchorSettings.DefaultPendingAnchorsPath], [Id], []), Facts(accepted).Folded);
    }

    /// <summary>
    /// --new naming no row the agent filed, --accept-lost naming a cell that loses nothing, and --accept-over naming a row
    /// the agent did not file or a cell the two did not both change, refuse the fold; delete-agent holds its rows to the
    /// same checks, and refuses either beside --discard-uncommitted, which folds nothing.
    /// </summary>
    [Fact]
    public async Task NamesThatLetNothingThrough_AreRefused_AndDeleteAgentHoldsItsRowsToTheSameChecks()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);

        var unnamed = await kit.DeleteAsync("ag", apply: false);
        var stale = await kit.FoldAsync("ag", apply: false, new FoldAllowances { New = [Id, "D-TEST-AGENT-NINE"], AcceptLost = [$"{Id}:closing", "D-TEST-AGENT-NINE:closing"] });
        var misspelt = await kit.FoldAsync("ag", apply: false, new FoldAllowances { AcceptLost = [$"{Id}:status"] });
        var unfilled = await kit.FoldAsync("ag", apply: false, new FoldAllowances { AcceptOver = ["D-TEST-AGENT-NINE:closing"] });
        var unweighed = await kit.FoldAsync("ag", apply: false, new FoldAllowances { AcceptOver = [$"{Id}:closing"] });
        var discarding = await kit.DeleteAsync("ag", apply: true, OrchestrationKit.Making(Id), discard: true);

        Assert.Equal(HarnessExit.Refused, unnamed.ExitCode);
        Assert.Contains(unnamed.Details!, line => line.Contains($"'{Id}' has no row in either registry, and it was not named new", StringComparison.Ordinal));

        // A row nobody named new is the one consent that refusal is: it stands as needing one, its facts naming the kind -
        // while the misspelled allowances beside it, refusing for what they name and not for what the request lacks, stand
        // refused as ever.
        var unnamedFacts = Assert.IsType<AgentVerbFacts>(unnamed.Facts);
        Assert.Equal(RequestStanding.NeedsConsent, unnamedFacts.Standing);
        Assert.Equal([ConsentKind.FoldNewRows], unnamedFacts.Needs);

        Assert.Equal(HarnessExit.Refused, stale.ExitCode);
        var staleFacts = Assert.IsType<AgentVerbFacts>(stale.Facts);
        Assert.Equal(RequestStanding.Refused, staleFacts.Standing);
        Assert.Equal([], staleFacts.Needs);
        Assert.Contains($"  refused: --new D-TEST-AGENT-NINE names no row filed in '{kit.Layout.RowsDirectory("ag")}': drop it, or correct the id.", stale.Details!);
        Assert.Contains($"  refused: --accept-lost {Id}:closing names a cell that keeps its stored text here: drop it, or correct it.", stale.Details!);
        Assert.Contains($"  refused: --accept-lost D-TEST-AGENT-NINE:closing names no row filed in '{kit.Layout.RowsDirectory("ag")}': drop it, or correct the id.", stale.Details!);
        Assert.Equal(HarnessExit.UsageError, misspelt.ExitCode);
        Assert.Equal($"--accept-lost '{Id}:status' is not <ID>:<cell>, where the id is an anchor's and the cell is trigger, closing, cross-refs.", misspelt.Message);
        Assert.Equal(HarnessExit.Refused, unfilled.ExitCode);
        Assert.Contains($"  refused: --accept-over D-TEST-AGENT-NINE:closing names no row filed in '{kit.Layout.RowsDirectory("ag")}': drop it, or correct the id.", unfilled.Details!);
        Assert.Equal(HarnessExit.Refused, unweighed.ExitCode);
        Assert.Contains($"  refused: --accept-over {Id}:closing names a cell the registries and the agent did not both change since its earlier fold: drop it, or correct it.", unweighed.Details!);
        Assert.Equal(HarnessExit.UsageError, discarding.ExitCode);
        Assert.Equal("--new lets a fold through what it otherwise refuses, and --discard-uncommitted folds nothing: give one or the other.", discarding.Message);

        var deleted = await kit.DeleteAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal("the fix", (await RowAsync(kit)).ClosingWork);

        // The delete's fold-back rides its answer too: the row it applied among its facts, the fold's output.
        Assert.Equal([Id], Assert.IsType<AgentFolded>(Assert.IsType<AgentVerbFacts>(deleted.Facts).Folded).Rows);
    }

    /// <summary>
    /// A row an earlier fold applied is compared with the registries as it was applied, and held to no rule a write is held
    /// to now: the agent correcting a path its earlier row stored cut folds like any change - its loss of the stored text
    /// accepted, as any is - rather than being refused for the cut the earlier row held.
    /// </summary>
    [Fact]
    public async Task ARowAppliedBeforeARuleItBreaks_IsComparedAsApplied_SoItsCorrectionFolds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Id, "P2", "something the agent found") { ClosingWork = "placeholder", CrossRefs = "b.txt" }, dryRun: false, Token);
        var registry = Path.Combine(kit.Main, ".plans", "_deferred-anchor-registry.md");
        File.WriteAllText(registry, File.ReadAllText(registry).Replace("| placeholder |", "| see src/ main_x.c |", StringComparison.Ordinal));
        await kit.CreateAgentAsync("ag");
        kit.Harness.OrchestrationStore.WriteAppliedRows(
            kit.Layout, "ag", new AppliedRowsRecord { Rows = [new(Id, "open", "something the agent found", "see src/\nmain_x.c", "b.txt") { Priority = "P2" }] });
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "see src/main_x.c", ["cross-refs"] = "b.txt" });

        var folded = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptLost = [$"{Id}:closing"] });

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Equal("see src/main_x.c", (await RowAsync(kit)).ClosingWork);
    }

    /// <summary>
    /// A cell the registries and the agent both changed since the agent's earlier fold, each otherwise, is shown with its
    /// three texts and refuses the fold until --accept-over names it; named, the agent's is written, with no --accept-lost
    /// asked for that cell - and an --accept-lost alone does not write over it. The row is still compared as it was applied,
    /// never as a row whose state cannot be told because that record breaks a rule a write is held to now.
    /// </summary>
    [Fact]
    public async Task ACellTheRegistriesAndTheAgentBothChanged_IsWrittenOnlyWhereAcceptOverNamesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Id, "P2", "something the agent found") { ClosingWork = "placeholder", CrossRefs = "b.txt" }, dryRun: false, Token);
        var registry = Path.Combine(kit.Main, ".plans", "_deferred-anchor-registry.md");
        File.WriteAllText(registry, File.ReadAllText(registry).Replace("| placeholder |", "| see src/ main_x.c, mended by hand |", StringComparison.Ordinal));
        await kit.CreateAgentAsync("ag");
        kit.Harness.OrchestrationStore.WriteAppliedRows(
            kit.Layout, "ag", new AppliedRowsRecord { Rows = [new(Id, "open", "something the agent found", "see src/\nmain_x.c", "b.txt") { Priority = "P2" }] });
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "the fix, made better" });

        var dry = await kit.FoldAsync("ag", apply: false);
        var lostAlone = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptLost = [$"{Id}:closing"] });
        var over = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptOver = [$"{Id}:closing"] });

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Equal(RequestStanding.NeedsConsent, Facts(dry).Standing);
        Assert.Equal([ConsentKind.FoldOverCells], Facts(dry).Needs);
        Assert.Contains($"    its Closing work was changed by the registries and by the agent since its earlier fold, and the agent's is written only with --accept-over {Id}:closing", dry.Details!);
        Assert.Contains("      the registries: see src/ [-main_x.c-] {+main_x.c, mended by hand+}", dry.Details!);
        Assert.Contains("      the agent:      [-see src/ main_x.c-] {+the fix, made better+}", dry.Details!);
        Assert.Contains("      written over the registries': [-see src/ main_x.c, mended by hand-] {+the fix, made better+}", dry.Details!);
        Assert.Equal($"to write them: '{ToolPackage.Command} fold-agent o1 ag --apply --accept-over {Id}:closing'", dry.Details![^1]);
        Assert.Equal(HarnessExit.Refused, lostAlone.ExitCode);
        Assert.Contains($"  refused: {Id}: its closing was changed by the registries and by the agent since an earlier fold of this agent applied it, so the agent's text is written over the registries' only with --accept-over {Id}:closing; the dry run shows the three texts.", lostAlone.Details!);
        Assert.True(over.Succeeded, OrchestrationKit.Describe(over));
        Assert.Equal("the fix, made better", (await RowAsync(kit)).ClosingWork);
        AgentVerbFactsTests.Same(new AgentFolded([], [], [], ArmRegistry: null, [], [AnchorSettings.DefaultPendingAnchorsPath], [Id], [$"{Id}:closing"]), Facts(over).Folded);
    }

    /// <summary>
    /// A row an earlier fold made that the registries have since lost is not made again by a --new the fold's command line
    /// still holds: nothing says what its cells became, and it is refused as such, with nothing written.
    /// </summary>
    [Fact]
    public async Task ARowAnEarlierFoldMade_ThatTheRegistriesLost_IsNotMadeAgain_EvenNamedNew()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        var registry = Path.Combine(kit.Main, ".plans", "_deferred-anchor-registry.md");
        File.WriteAllLines(registry, File.ReadAllLines(registry).Where(line => !line.Contains($"`{Id}`", StringComparison.Ordinal)));
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "the fix and a test" });

        var refused = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains($"  refused: {Id}: the registries no longer hold the row an earlier fold of this agent applied, so nothing says what its cells became. Set the row by hand as it should be.", refused.Details!);
        Assert.DoesNotContain(Id, File.ReadAllText(registry));
    }

    /// <summary>
    /// A cell the registries took since the agent's earlier fold stays kept at every fold while the agent still declares as
    /// it did then - the record of what its last fold applied stays the declaration, never what the registries took, which
    /// would read the agent's unchanged file as its change - and the agent's writing the registries' text into its own file
    /// ends the difference.
    /// </summary>
    [Fact]
    public async Task AKeptCell_StaysKeptAtEveryFold_UntilTheAgentTakesTheRegistriesTextIntoItsOwnFile()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "gated" }, dryRun: false, Token);

        var kept = await kit.FoldAsync("ag", apply: true);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["status"] = "gated" });
        var ended = await kit.FoldAsync("ag", apply: true);

        Assert.True(kept.Succeeded, OrchestrationKit.Describe(kept));
        Assert.Contains($"  {Id}: applied by an earlier fold and not declared anew since, so the registries keep what they hold now", kept.Details!);
        Assert.Contains("gated", await StatusAsync(kit), StringComparison.OrdinalIgnoreCase);
        Assert.True(ended.Succeeded, OrchestrationKit.Describe(ended));
        Assert.Contains($"  {Id}: already as it declares, with nothing to write", ended.Details!);
        Assert.Contains("gated", await StatusAsync(kit), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A kept cell whose agent's file declares none - a priority the earlier fold recorded and the agent no longer does -
    /// is said as that, not as an empty value: the line tells the person which of the two the agent's file holds.
    /// </summary>
    [Fact]
    public async Task AKeptCellWhoseAgentFileDeclaresNone_IsSaidToDeclareNone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Priority = "P1" }, dryRun: false, Token);
        kit.FileRow("ag", Id, Row.Where(cell => cell.Key != "priority").ToDictionary(cell => cell.Key, cell => cell.Value));
        File.Delete(Path.Combine(kit.Layout.RowsDirectory("ag"), Id, "priority" + AgentRows.CellExtension));

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Contains("    its Priority keeps what the registries took since its earlier fold: 'P1', where the agent's file declares none", folded.Details!);
        Assert.Equal("P1", (await RowAsync(kit)).Priority);
    }

    /// <summary>
    /// The agent changing a kept cell later is two changes of it - what the registries took since its earlier fold, and its
    /// own change of what it declared then - and is written only where --accept-over names it, the dry run showing the
    /// three values.
    /// </summary>
    [Fact]
    public async Task AKeptCellTheAgentChangesLater_IsTwoChanges_WrittenOnlyWhereAcceptOverNamesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "gated" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["status"] = "closed" });

        var refused = await kit.FoldAsync("ag", apply: true);
        var written = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptOver = [$"{Id}:status"] });

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains($"  refused: {Id}: its status was changed by the registries and by the agent since an earlier fold of this agent applied it, so the agent's text is written over the registries' only with --accept-over {Id}:status; the dry run shows the three texts.", refused.Details!);
        Assert.True(written.Succeeded, OrchestrationKit.Describe(written));
        Assert.Contains($"    its Status was changed by the registries and by the agent since its earlier fold - then '{AnchorStatus.Render(AnchorState.Open)}', the registries '{AnchorStatus.Render(AnchorState.Gated)}', the agent '{AnchorStatus.Render(AnchorState.Closed)}' - and the agent's is written over the registries', accepted with --accept-over {Id}:status", written.Details!);
        Assert.Contains("closed", await StatusAsync(kit), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A consumer's run, where a Trigger carries its row's verdict: a lane closed a row, the main tree reopened it with a new
    /// trigger and closing, and the lane closed it again - its status file closed as it was, its trigger opening with the
    /// closed mark anew. The verdict is one decision: taken a cell from each side the row would state two, so its status is
    /// weighed as both changed beside its trigger. The dry run names both with the three texts and the command that writes
    /// them, exiting as its --apply does; --apply refuses, saying why, with nothing written; and named, --accept-over writes
    /// the agent's verdict whole, the row closed again and moved to the done registry as set-anchor would move it.
    /// </summary>
    [Fact]
    public async Task ARowTheMainTreeReopened_ThatTheAgentClosesAgain_IsOneVerdict_WrittenWhereAcceptOverNamesItsStatusAndTrigger()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = OrchestrationKit.Settings, Anchors = new AnchorSettings { TriggerCarriesVerdict = true } });
        var closed = new Dictionary<string, string>(Row) { ["status"] = "closed", ["trigger"] = $"{AnchorStatus.ClosedMark} closed by the lane" };
        kit.FileRow("ag", Id, closed);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(
            kit.Main, new AnchorSetRequest(Id) { Status = "open", Trigger = "reopened: the fix did not hold", ClosingWork = "make the fix hold" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(closed) { ["trigger"] = $"{AnchorStatus.ClosedMark} closed again by the lane", ["closing"] = "the fix, made to hold" });
        var pending = OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultPendingAnchorsPath);
        var done = OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultDoneAnchorsPath);

        var dry = await kit.FoldAsync("ag", apply: false);
        var refused = await kit.FoldAsync("ag", apply: true);
        var statusAlone = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptOver = [$"{Id}:status"] });

        const string Verdicts = $"the row would state two verdicts (the Trigger opens with the closed mark, {AnchorStatus.ClosedMark}, and the Status does not read closed)";
        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Equal(RequestStanding.NeedsConsent, Facts(dry).Standing);
        Assert.Equal([ConsentKind.FoldOverCells], Facts(dry).Needs);
        Assert.Equal([$"{Id}:status", $"{Id}:trigger", $"{Id}:closing"], Facts(dry).Planned!.OverCells);
        Assert.Contains(
            $"    its Status carries the row's one verdict with its Trigger, and the registries changed one of the two since its earlier fold and the agent the other, so that, "
            + $"taken one from each, {Verdicts}: it is weighed as both changed - then '{AnchorStatus.Render(AnchorState.Closed)}', the registries "
            + $"'{AnchorStatus.Render(AnchorState.Open)}', the agent '{AnchorStatus.Render(AnchorState.Closed)}' - and the agent's is written only with --accept-over {Id}:status",
            dry.Details!);
        Assert.Contains($"    its Trigger was changed by the registries and by the agent since its earlier fold, and the agent's is written only with --accept-over {Id}:trigger", dry.Details!);
        Assert.Contains($"    its Closing work was changed by the registries and by the agent since its earlier fold, and the agent's is written only with --accept-over {Id}:closing", dry.Details!);
        Assert.DoesNotContain(dry.Details!, line => line.Contains("keeps what the registries took since", StringComparison.Ordinal));
        Assert.Equal($"to write them: '{ToolPackage.Command} fold-agent o1 ag --apply --accept-over {Id}:status --accept-over {Id}:trigger --accept-over {Id}:closing'", dry.Details![^1]);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(
            $"  refused: {Id}: its status carries the row's one verdict with its trigger, and the registries changed one of the two since an earlier fold of this agent applied "
            + $"it and the agent the other, so that, taken one from each, {Verdicts}: it is weighed as both changed, and the agent's text is written over the registries' only "
            + $"with --accept-over {Id}:status; the dry run shows the three texts.",
            refused.Details!);

        // Its status named alone is no decision: the trigger that carries the verdict with it still waits for its consent.
        Assert.Equal(HarnessExit.Refused, statusAlone.ExitCode);
        Assert.Contains(
            $"  refused: {Id}: its trigger was changed by the registries and by the agent since an earlier fold of this agent applied it, so the agent's text is written over "
            + $"the registries' only with --accept-over {Id}:trigger; the dry run shows the three texts.",
            statusAlone.Details!);
        Assert.DoesNotContain(statusAlone.Details!, line => line.Contains($"  refused: {Id}: its status", StringComparison.Ordinal));
        Assert.Equal(pending, OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultPendingAnchorsPath));
        Assert.Equal(done, OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultDoneAnchorsPath));

        var written = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptOver = [$"{Id}:status", $"{Id}:trigger", $"{Id}:closing"] });

        Assert.True(written.Succeeded, OrchestrationKit.Describe(written));
        Assert.Equal([$"{Id}:status", $"{Id}:trigger", $"{Id}:closing"], Facts(written).Folded!.OverCells);
        var row = await RowAsync(kit);
        Assert.Equal(AnchorStatus.Render(AnchorState.Closed), row.Status);
        Assert.Equal($"{AnchorStatus.ClosedMark} closed again by the lane", row.Trigger);
        Assert.Equal("the fix, made to hold", row.ClosingWork);
        Assert.Contains($"`{Id}`", OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultDoneAnchorsPath));
        Assert.DoesNotContain($"`{Id}`", OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultPendingAnchorsPath));
    }

    /// <summary>
    /// Where a Trigger carries its row's verdict, a status the main tree changed since the agent's earlier fold that agrees
    /// with the trigger the agent restated is kept, as any cell only the registries changed is, with no consent asked: the
    /// verdict is weighed as one only where taking a cell from each side would have the row state two.
    /// </summary>
    [Fact]
    public async Task AStatusTheMainTreeChanged_ThatAgreesWithTheTriggerTheAgentRestated_IsKept_WithNoConsentAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = OrchestrationKit.Settings, Anchors = new AnchorSettings { TriggerCarriesVerdict = true } });
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "gated" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["trigger"] = "something the agent found and restated" });

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Contains($"    its Status keeps what the registries took since its earlier fold: '{AnchorStatus.Render(AnchorState.Gated)}', where the agent's file holds '{AnchorStatus.Render(AnchorState.Open)}'", folded.Details!);
        Assert.Empty(Facts(folded).Folded!.OverCells);
        var row = await RowAsync(kit);
        Assert.Equal(AnchorStatus.Render(AnchorState.Gated), row.Status);
        Assert.Equal("something the agent found and restated", row.Trigger);
    }

    /// <summary>
    /// A cell written over cites a row the same fold makes with --new: judged as any cell's text is, against the registries
    /// and the batch's own rows, so the citation is refused where the row is not named new and passes where it is.
    /// </summary>
    [Fact]
    public async Task ACellWrittenOver_CitesARowTheSameFoldMakesWithNew()
    {
        const string Other = "D-TEST-AGENT-CITED";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { CrossRefs = "c.txt" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["cross-refs"] = $"b.txt [[{Other}]]" });
        kit.FileRow("ag", Other, Row);

        var refused = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptOver = [$"{Id}:cross-refs"] });
        var made = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptOver = [$"{Id}:cross-refs"], New = [Other] });

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(refused.Details!, line => line.StartsWith($"  refused: {Other}: '{Other}' has no row in either registry, and it was not named new", StringComparison.Ordinal));
        Assert.True(made.Succeeded, OrchestrationKit.Describe(made));
        Assert.Equal($"b.txt [[{Other}]]", (await RowAsync(kit)).CrossRefs);
        Assert.Contains(Other, OrchestrationKit.Read(kit.Main, Path.Combine(".plans", "_deferred-anchor-registry.md")));
    }

    /// <summary>
    /// The registries changing a row between a fold's check and its write is weighed at the write, under the lock that write
    /// takes: what they took since is kept and the agent's own change goes in, never written over from what the check saw.
    /// </summary>
    [Fact]
    public async Task TheRegistriesChangingARow_BetweenAFoldsCheckAndItsWrite_IsWeighedAtTheWrite_NotWrittenOver()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["trigger"] = "something the agent found and restated" });
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        var registry = Path.Combine(kit.Main, ".plans", "_deferred-anchor-registry.md");
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, new ChangingRegistries(kit.Harness.AnchorRegistryService, registry, "the fix", "changed meanwhile"));

        var folded = await agents.FoldAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, Token);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit);
        Assert.Equal("something the agent found and restated", row.Trigger);
        Assert.Equal("changed meanwhile", row.ClosingWork);
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A dry run whose rows need one consent of each kind exits 13, printing each diff and the one command that gives both,
    /// and that command, as printed, folds.
    /// </summary>
    [Fact]
    public async Task AFoldNeedingOneConsentOfEachKind_ExitsAsItsApplyWould_AndNamesBothInOneCommand()
    {
        const string Other = "D-TEST-AGENT-OTHER";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Other, "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" }, dryRun: false, Token);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        Assert.True((await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id))).Succeeded);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { ClosingWork = "the registries' text" }, dryRun: false, Token);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "the agent's text" });
        kit.FileRow("ag", Other, new Dictionary<string, string>(Row) { ["closing"] = "another plan" });

        var dry = await kit.FoldAsync("ag", apply: false);
        var both = await kit.FoldAsync("ag", apply: true, new FoldAllowances { AcceptLost = [$"{Other}:closing"], AcceptOver = [$"{Id}:closing"] });

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Equal(
            "dry run: folding agent 'ag' of 'o1' writes 0 path(s) into the main tree, removes 0 and applies 2 row(s); 2 cell(s) of its rows need a consent "
            + "--apply refuses it without, writing nothing - 1 that does not keep its stored text word for word (--accept-lost), 1 that the registries and the "
            + "agent both changed (--accept-over) - once each diff above is read: the line 'to write them:' above is the command that does it",
            dry.Message);
        Assert.Equal($"to write them: '{ToolPackage.Command} fold-agent o1 ag --apply --accept-lost {Other}:closing --accept-over {Id}:closing'", dry.Details![^1]);
        Assert.True(both.Succeeded, OrchestrationKit.Describe(both));
        Assert.Equal("another plan", (await kit.Harness.AnchorRegistryService.ReadAsync(kit.Main, [Other], AnchorScope.All, Token)).Results.Single().Matches.Single().Row.ClosingWork);
        Assert.Equal("the agent's text", (await RowAsync(kit)).ClosingWork);
    }

    /// <summary>A dry run exits 0 exactly where the --apply typed after it, nothing having moved, exits 0.</summary>
    [Fact]
    public async Task ADryRunExits0_ExactlyWhereItsApplyTypedAfterItDoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, Row);

        var dry = await kit.FoldAsync("ag", apply: false, OrchestrationKit.Making(Id));
        var applied = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.True(dry.Succeeded, OrchestrationKit.Describe(dry));
        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Equal("two\nagent edit\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A registry the agent changed as a file refuses the fold, naming it, with nothing written: its rows go in through its
    /// rows directory only, which were weighed against the registry the fold would have written over.
    /// </summary>
    [Fact]
    public async Task ARegistryTheAgentChangedAsAFile_RefusesTheFold()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        File.AppendAllText(Path.Combine(worktree, ".plans", "_deferred-anchor-registry.md"), "an edit of the agent's own\n");

        var refused = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(refused.Details!, line => line.StartsWith("  '.plans/_deferred-anchor-registry.md' is an anchor registry, which a fold changes only through the rows", StringComparison.Ordinal));
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// A path a row cites into a directory the fold itself makes at the top of the tree is judged the same before the fold's
    /// files are written as after: refused by the dry run and by --apply alike, with nothing written, never after the files.
    /// </summary>
    [Fact]
    public async Task APathARowCitesIntoADirectoryTheFoldMakes_IsJudgedTheSameBeforeAndAfter()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, Path.Combine("tools", "gen_x.py"), "print('x')\n");
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["trigger"] = "see tools/ gen_x.py for the case" });

        var dry = await kit.FoldAsync("ag", apply: false, OrchestrationKit.Making(Id));
        var applied = await kit.FoldAsync("ag", apply: true, OrchestrationKit.Making(Id));

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        Assert.Contains(dry.Details!, line => line.Contains("holds a path with a space after a '/' ('tools/ gen_x.py'", StringComparison.Ordinal));
        Assert.Equal(HarnessExit.Refused, applied.ExitCode);
        Assert.False(File.Exists(Path.Combine(kit.Main, "tools", "gen_x.py")));
    }

    /// <summary>
    /// The command a dry run names stands on the last line of standard output, and its summary - printed as every
    /// refusal's is, on standard error behind FAIL -, follows it: a dry run that needs a consent exits 13, as its --apply
    /// would, and it still prints all it weighed. The line holds what the dry run was given - a settled path holding a
    /// space, quoted, so it is still one argument - and an --accept-lost for each cell that needs one; run from where the
    /// dry run ran, it folds, listing the loss accepted.
    /// </summary>
    [Fact]
    public async Task TheCommandADryRunNames_StandsJustAboveItsSummary_HoldingWhatTheDryRunWasGiven()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Id, "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" }, dryRun: false, Token);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, Path.Combine("notes", "a b.txt"), "the agent's\n");
        OrchestrationKit.Write(kit.Main, Path.Combine("notes", "a b.txt"), "reconciled by hand\n");
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "another plan" });

        var dry = await CliRunner.RunAsync(["fold-agent", "o1", "ag", "--settled", "notes/a b.txt"], Token, workingDirectory: kit.Main);
        var folded = await CliRunner.RunAsync(
            ["fold-agent", "o1", "ag", "--apply", "--settled", "notes/a b.txt", "--accept-lost", $"{Id}:closing"], Token, workingDirectory: kit.Main);

        Assert.Equal(HarnessExit.Refused, dry.ExitCode);
        var lines = dry.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal($"fold-agent: to write them: '{ToolPackage.Command} fold-agent o1 ag --apply --settled \"notes/a b.txt\" --accept-lost {Id}:closing'", lines[^1]);
        var errors = dry.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal($"fold-agent: FAIL - dry run: folding agent 'ag' of 'o1' writes 0 path(s) into the main tree, hands the agent 1 settled by hand, removes 0 and applies 1 row(s); 1 cell(s) of its rows do not keep their stored text word for word, and --apply refuses it, writing nothing, until each is named with --accept-lost, once its word diff above is read: the line 'to write them:' above is the command that does it", errors[^1]);
        Assert.True(folded.Succeeded, folded.StandardOutput + folded.StandardError);
        Assert.Contains($"    its closing does not keep its stored text word for word, accepted with --accept-lost {Id}:closing: ", folded.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A fold after a review runs with the command line of the fold before it: a --new naming a row that fold made is let
    /// stand as the agent's change of that row goes in, and an --accept-lost naming a row the agent still declares as that
    /// fold applied it is let stand too.
    /// </summary>
    [Fact]
    public async Task AFoldAfterAReview_RunsWithTheCommandLineOfTheFoldBefore()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Other = "D-TEST-AGENT-OTHER";
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Other, "P2", "something the agent found") { ClosingWork = "the plan we agreed", CrossRefs = "b.txt" }, dryRun: false, Token);
        await kit.CreateAgentAsync("ag");
        kit.FileRow("ag", Id, Row);
        kit.FileRow("ag", Other, new Dictionary<string, string>(Row) { ["closing"] = "another plan" });
        var line = new FoldAllowances { New = [Id], AcceptLost = [$"{Other}:closing"] };
        Assert.True((await kit.FoldAsync("ag", apply: true, line)).Succeeded);
        kit.FileRow("ag", Id, new Dictionary<string, string>(Row) { ["closing"] = "the fix and a test that proves it" });

        var again = await kit.FoldAsync("ag", apply: true, line);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Equal("the fix and a test that proves it", (await RowAsync(kit)).ClosingWork);
    }

    /// <summary>
    /// Rows that cannot be read, or registries they cannot be weighed against, fail the fold naming what cannot be read,
    /// with nothing written - never as a defect of the tool.
    /// </summary>
    [Fact]
    public async Task RowsThatCannotBeWeighed_FailTheFold_NamingWhatCannotBeRead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, Row);
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, new UnreadableRegistries(kit.Harness.AnchorRegistryService));

        var failed = await agents.FoldAsync(kit.Main, "o1", "ag", OrchestrationKit.Making(Id), apply: true, Token);

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not folded: its rows, or the registries they go in, cannot be read - ", failed.Message);
        Assert.Equal("two\n", OrchestrationKit.Read(kit.Main, "b.txt"));
    }

    /// <summary>
    /// Rows or registries that cannot be read leave a dry run as its failure: its own code, and no request weighed - never
    /// a consent nobody gave, since nothing that would have counted one was read. A deletion's dry run alike.
    /// </summary>
    [Fact]
    public async Task RowsThatCannotBeWeighed_LeaveADryRunAsItsFailure_NeverNeedingAConsent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
        kit.FileRow("ag", Id, Row);
        var agents = kit.Harness.Agents(kit.Harness.FileSystem, new UnreadableRegistries(kit.Harness.AnchorRegistryService));

        var folding = await agents.FoldAsync(kit.Main, "o1", "ag", OrchestrationKit.Making(Id), apply: false, Token, json: true);
        var deleting = await agents.DeleteAsync(kit.Main, "o1", "ag", OrchestrationKit.Making(Id), apply: false, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.FileFailed, folding.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not folded: its rows, or the registries they go in, cannot be read - ", folding.Message);
        Assert.Null(Assert.IsType<AgentVerbFacts>(folding.Facts).Standing);
        Assert.Empty(Assert.IsType<AgentVerbFacts>(folding.Facts).Needs);
        Assert.Null(System.Text.Json.Nodes.JsonNode.Parse(Assert.Single(folding.Data))!["request"]);
        Assert.Equal(HarnessExit.FileFailed, deleting.ExitCode);
        Assert.StartsWith("Agent 'ag' of 'o1' was not deleted: its rows, or the registries they go in, cannot be read - ", deleting.Message);
        Assert.Null(Assert.IsType<AgentVerbFacts>(deleting.Facts).Standing);
    }

    private static async Task<AnchorRow> RowAsync(OrchestrationKit kit)
        => Assert.Single(Assert.Single((await kit.Harness.AnchorRegistryService.ReadAsync(kit.Main, [Id], AnchorScope.All, Token)).Results).Matches).Row;

    private static AgentVerbFacts Facts(CommandOutcome outcome) => Assert.IsType<AgentVerbFacts>(outcome.Facts);

    private static async Task<string> StatusAsync(OrchestrationKit kit)
        => Assert.Single(Assert.Single((await kit.Harness.AnchorRegistryService.ReadAsync(kit.Main, [Id], AnchorScope.All, Token)).Results).Matches).Row.Status;

    /// <summary>The anchor service, except that every batch fails to read the registries, as one held by another program would.</summary>
    internal sealed class UnreadableRegistries(IAnchorRegistryService inner) : IAnchorRegistryService
    {
        public Task<AnchorChange> WriteAsync(string startDirectory, AnchorWriteRequest request, bool dryRun, CancellationToken cancellationToken = default)
            => inner.WriteAsync(startDirectory, request, dryRun, cancellationToken);

        public Task<AnchorChange> SetAsync(string startDirectory, AnchorSetRequest request, bool dryRun, CancellationToken cancellationToken = default)
            => inner.SetAsync(startDirectory, request, dryRun, cancellationToken);

        public Task<AnchorBatch> ApplyAsync(string startDirectory, AnchorBatchRequest request, AnchorBatchMode mode, CancellationToken cancellationToken = default)
            => throw new IOException("The registry is being used by another process.");

        public Task<AnchorLookup> ReadAsync(string startDirectory, IReadOnlyList<string> ids, AnchorScope scope, CancellationToken cancellationToken = default)
            => inner.ReadAsync(startDirectory, ids, scope, cancellationToken);

        public Task<IReadOnlyList<AnchorEntry>> ListAsync(string startDirectory, AnchorListFilter filter, CancellationToken cancellationToken = default)
            => inner.ListAsync(startDirectory, filter, cancellationToken);

        public Task<IReadOnlyList<AnchorFinding>> LintAsync(string startDirectory, CancellationToken cancellationToken = default)
            => inner.LintAsync(startDirectory, cancellationToken);

        public Task<AnchorRegistriesHeld> HoldAsync(string startDirectory, AnchorRegistriesHeld? before, CancellationToken cancellationToken = default)
            => inner.HoldAsync(startDirectory, before, cancellationToken);

        public IReadOnlyList<AnchorDoorProblem> Check(AnchorRegistriesHeld held, AnchorComposedRow row, Func<string, bool> beside, IReadOnlyCollection<string> roots)
            => inner.Check(held, row, beside, roots);

        public string? CellText(AnchorCellInput input) => inner.CellText(input);
    }

    /// <summary>The anchor service, except that a batch that would write fails, as a registry held by another program would.</summary>
    private sealed class FailingWrites(IAnchorRegistryService inner) : IAnchorRegistryService
    {
        public Task<AnchorChange> WriteAsync(string startDirectory, AnchorWriteRequest request, bool dryRun, CancellationToken cancellationToken = default)
            => inner.WriteAsync(startDirectory, request, dryRun, cancellationToken);

        public Task<AnchorChange> SetAsync(string startDirectory, AnchorSetRequest request, bool dryRun, CancellationToken cancellationToken = default)
            => inner.SetAsync(startDirectory, request, dryRun, cancellationToken);

        public Task<AnchorBatch> ApplyAsync(string startDirectory, AnchorBatchRequest request, AnchorBatchMode mode, CancellationToken cancellationToken = default)
            => mode != AnchorBatchMode.Apply ? inner.ApplyAsync(startDirectory, request, mode, cancellationToken) : throw new IOException("The registry is being used by another process.");

        public Task<AnchorLookup> ReadAsync(string startDirectory, IReadOnlyList<string> ids, AnchorScope scope, CancellationToken cancellationToken = default)
            => inner.ReadAsync(startDirectory, ids, scope, cancellationToken);

        public Task<IReadOnlyList<AnchorEntry>> ListAsync(string startDirectory, AnchorListFilter filter, CancellationToken cancellationToken = default)
            => inner.ListAsync(startDirectory, filter, cancellationToken);

        public Task<IReadOnlyList<AnchorFinding>> LintAsync(string startDirectory, CancellationToken cancellationToken = default)
            => inner.LintAsync(startDirectory, cancellationToken);

        public Task<AnchorRegistriesHeld> HoldAsync(string startDirectory, AnchorRegistriesHeld? before, CancellationToken cancellationToken = default)
            => inner.HoldAsync(startDirectory, before, cancellationToken);

        public IReadOnlyList<AnchorDoorProblem> Check(AnchorRegistriesHeld held, AnchorComposedRow row, Func<string, bool> beside, IReadOnlyCollection<string> roots)
            => inner.Check(held, row, beside, roots);

        public string? CellText(AnchorCellInput input) => inner.CellText(input);
    }

    /// <summary>
    /// The anchor service, except that a checked batch is followed by the registries changing, as another program writing
    /// them between the fold's measure and its write would.
    /// </summary>
    private sealed class ChangingRegistries(IAnchorRegistryService inner, string registry, string from, string to) : IAnchorRegistryService
    {
        public async Task<AnchorBatch> ApplyAsync(string startDirectory, AnchorBatchRequest request, AnchorBatchMode mode, CancellationToken cancellationToken = default)
        {
            var batch = await inner.ApplyAsync(startDirectory, request, mode, cancellationToken);

            if (mode == AnchorBatchMode.Check)
            {
                File.WriteAllText(registry, File.ReadAllText(registry).Replace(from, to, StringComparison.Ordinal));
            }

            return batch;
        }

        public Task<AnchorChange> WriteAsync(string startDirectory, AnchorWriteRequest request, bool dryRun, CancellationToken cancellationToken = default)
            => inner.WriteAsync(startDirectory, request, dryRun, cancellationToken);

        public Task<AnchorChange> SetAsync(string startDirectory, AnchorSetRequest request, bool dryRun, CancellationToken cancellationToken = default)
            => inner.SetAsync(startDirectory, request, dryRun, cancellationToken);

        public Task<AnchorLookup> ReadAsync(string startDirectory, IReadOnlyList<string> ids, AnchorScope scope, CancellationToken cancellationToken = default)
            => inner.ReadAsync(startDirectory, ids, scope, cancellationToken);

        public Task<IReadOnlyList<AnchorEntry>> ListAsync(string startDirectory, AnchorListFilter filter, CancellationToken cancellationToken = default)
            => inner.ListAsync(startDirectory, filter, cancellationToken);

        public Task<IReadOnlyList<AnchorFinding>> LintAsync(string startDirectory, CancellationToken cancellationToken = default)
            => inner.LintAsync(startDirectory, cancellationToken);

        public Task<AnchorRegistriesHeld> HoldAsync(string startDirectory, AnchorRegistriesHeld? before, CancellationToken cancellationToken = default)
            => inner.HoldAsync(startDirectory, before, cancellationToken);

        public IReadOnlyList<AnchorDoorProblem> Check(AnchorRegistriesHeld held, AnchorComposedRow row, Func<string, bool> beside, IReadOnlyCollection<string> roots)
            => inner.Check(held, row, beside, roots);

        public string? CellText(AnchorCellInput input) => inner.CellText(input);
    }
}
