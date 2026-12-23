using DssHarness.Core.Agents;
using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>The issues a repository keeps for later, as a run's agents file, change, close and look them up through their tools.</summary>
public sealed class FlowIssuesTests
{
    private const string Id = "D-PARSER-DROPS-LAST-LINE";

    private static readonly AgentIssueFields Fields = new()
    {
        Title = "Parser drops last line",
        Problem = "A file with no line break at its end loses its last line.",
        Remaining = "Read the rest of the buffer as a line",
        Priority = "P2",
        InTheWay = "The reader is being replaced",
        LiftedBy = "the new reader landing",
        Places = ["src/Parser.cs"],
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Pending(OrchestrationKit kit) => OrchestrationKit.Read(kit.Main, AnchorSettings.DefaultPendingAnchorsPath);

    /// <summary>The issue tools of <paramref name="agent"/>, those of one run sharing <paramref name="issues"/>.</summary>
    private static async Task<IAgentIssues> ToolsAsync(OrchestrationKit kit, FlowIssues issues, string agent)
        => issues.Of(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), kit.Layout, agent, kit.Worktree(agent))!;

    /// <summary>A repository whose files cite its registry, with <paramref name="agents"/> made in it.</summary>
    private static async Task<(OrchestrationKit Kit, FlowIssues Issues)> ReadyAsync(TempDirectory temp, bool verdicts, params string[] agents)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);

        foreach (var agent in agents)
        {
            await kit.CreateAgentAsync(agent);
        }

        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = OrchestrationKit.Settings, Anchors = new AnchorSettings { CitationRoots = ["src"], TriggerCarriesVerdict = verdicts } });

        return (kit, IssuesOf(kit));
    }

    private static FlowIssues IssuesOf(OrchestrationKit kit) => new(kit.Harness.OrchestrationStore, kit.Harness.AnchorRegistryService, kit.Harness.FileSystem);

    private static async Task<AnchorRow> RowAsync(OrchestrationKit kit, string id)
        => Assert.Single(Assert.Single((await kit.Harness.AnchorRegistryService.ReadAsync(kit.Main, [id], AnchorScope.All, Token)).Results).Matches).Row;

    /// <summary>
    /// An issue filed from its fields is a row of the agent's, its id its title's words, that its fold puts in the registry
    /// with no row named new; the same call again files nothing twice. Red where the fold does not read which rows the
    /// tools filed (AgentService.MeasureRowsAsync), or the id is not the title's.
    /// </summary>
    [Fact]
    public async Task AnIssueFiled_IsFoldedWithItsAgentsWork_UnderTheIdOfItsTitle_AndFiledOnce()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        var tools = await ToolsAsync(kit, issues, "ag");

        var filed = await tools.FileAsync(Fields, Token);
        var again = await tools.FileAsync(Fields with { Places = ["src/Parser.cs"] }, Token);

        Assert.True(filed.Ok, filed.Text);
        Assert.Equal($"filed {Id} (waiting): it goes in as your work is folded; name it by that id where the work belongs", filed.Text);
        Assert.Equal((true, $"filed already: {Id} (waiting); nothing changed"), (again.Ok, again.Text));
        Assert.DoesNotContain(Id, Pending(kit), StringComparison.Ordinal);

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit, Id);
        Assert.Equal((AnchorStatus.Render(AnchorState.Gated), "P2"), (row.Status, row.Priority));
        Assert.Equal(
            "Parser drops last line. A file with no line break at its end loses its last line. In the way: The reader is being replaced. Lifted by: the new reader landing.",
            row.Trigger);
        Assert.Equal(("Read the rest of the buffer as a line.", "`src/Parser.cs`"), (row.ClosingWork, row.CrossRefs));
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
    }

    /// <summary>
    /// What an issue would be refused for is said with nothing filed: an id the repository does not keep, a title no id is made
    /// of, a path cut at a line's end - and nothing of one that would be filed, or added to the one there is, open or closed.
    /// Red where a person is asked about an issue whose filing the door then refuses.
    /// </summary>
    [Fact]
    public async Task WhatAnIssueWouldBeRefusedFor_IsSaid_WithNothingFiled()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        var tools = await ToolsAsync(kit, issues, "ag");
        var fields = Fields with { InTheWay = null, LiftedBy = null, WasThereBefore = true };

        Assert.Empty(await tools.RefusalsAsync(fields, Token));
        Assert.Contains("remaining, done, shown_by or open_again names D-NOT-THERE", Assert.Single(await tools.RefusalsAsync(fields with { Remaining = "Close D-NOT-THERE first" }, Token)), StringComparison.Ordinal);
        Assert.NotEmpty(await tools.RefusalsAsync(fields with { Title = "?" }, Token));
        Assert.Contains("a path broken across a line", Assert.Single(await tools.RefusalsAsync(fields with { Problem = "It is in src/\nParser.cs today" }, Token)), StringComparison.Ordinal);
        Assert.Null(kit.Harness.OrchestrationStore.ReadAgentIssues(kit.Layout, "ag"));

        Assert.True((await tools.FileAsync(fields, Token)).Ok);
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        Assert.Empty(await tools.RefusalsAsync(fields, Token));
        Assert.True((await tools.CloseAsync(Id, "The last line is read", "ParserTests.TheLastLine_IsRead, red before", Token)).Ok);
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        Assert.Empty(await tools.RefusalsAsync(fields with { Problem = "It came back" }, Token));
    }

    /// <summary>
    /// An issue that is there is not filed again: one registered is named, and one another agent of the run filed first is
    /// named with that agent, what the call gave kept beside the caller's work - filed by the caller's fold where the other's
    /// work was dropped, left alone where the other's fold came first. Red where the kept row is lost with the other agent,
    /// or written over the first's.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnIssueAnotherAgentFiledFirst_IsKeptBesideTheCallers_AndFiledWhereTheOthersIsNotIn(bool dropped)
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "first", "second");
        Assert.True((await (await ToolsAsync(kit, issues, "first")).FileAsync(Fields, Token)).Ok);

        var second = await ToolsAsync(kit, issues, "second");
        var refused = await second.FileAsync(Fields with { Problem = "The second's words" }, Token);

        Assert.False(refused.Ok);
        Assert.StartsWith($"not filed again: agent first filed {Id} first, and its work is not folded yet.", refused.Text, StringComparison.Ordinal);

        if (dropped)
        {
            // The first agent's work is dropped with it: what it filed goes nowhere.
            kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "first", agent => agent with { State = AgentStates.Deleted, DeletedAt = DateTimeOffset.UnixEpoch, Abandoned = false });
        }
        else
        {
            var first = await kit.FoldAsync("first", apply: true);
            Assert.True(first.Succeeded, OrchestrationKit.Describe(first));
        }

        Assert.Equal(!dropped, Pending(kit).Contains(Id, StringComparison.Ordinal));

        var folded = await kit.FoldAsync("second", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Equal(dropped, (await RowAsync(kit, Id)).Trigger.Contains("The second's words", StringComparison.Ordinal));

        // It is registered now, so a call names it and keeps nothing.
        var there = await second.FileAsync(Fields with { Problem = "Said a third way" }, Token);
        Assert.False(there.Ok);
        Assert.StartsWith($"not filed: {Id} is there already (waiting): Parser drops last line.", there.Text, StringComparison.Ordinal);
        Assert.Equal((false, Id), (there.Ok, there.Id));
    }

    /// <summary>
    /// Where the agent an issue was kept beside is folded first, its row goes in, and the first filer's own fold adds what it
    /// says to that row, never a second one and never refused. Red where a row filed is refused for the id it came second to
    /// (ComposedIssue).
    /// </summary>
    [Fact]
    public async Task TheFirstFilersFold_AfterTheKeptOne_AddsToTheRow()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "first", "second");
        await (await ToolsAsync(kit, issues, "first")).FileAsync(Fields, Token);
        await (await ToolsAsync(kit, issues, "second")).FileAsync(Fields with { Problem = "The second's words" }, Token);

        var second = await kit.FoldAsync("second", apply: true);
        var first = await kit.FoldAsync("first", apply: true);

        Assert.True(second.Succeeded, OrchestrationKit.Describe(second));
        Assert.True(first.Succeeded, OrchestrationKit.Describe(first));
        var row = await RowAsync(kit, Id);
        Assert.Contains("The second's words.", row.Trigger, StringComparison.Ordinal);
        Assert.Contains("loses its last line.", row.Trigger, StringComparison.Ordinal);
    }

    /// <summary>Every problem of a call is said at once, in the fields' words and none of the registry's, and nothing is written.</summary>
    [Fact]
    public async Task EveryProblemOfACall_IsSaidAtOnce_InTheFieldsWords()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        var tools = await ToolsAsync(kit, issues, "ag");

        var fields = await tools.FileAsync(new AgentIssueFields { Title = "Bad", Problem = " ", Remaining = "do it", Priority = "P1", InTheWay = "a thing", RelatesTo = ["D-NO-SUCH-ISSUE"] }, Token);
        var door = await tools.FileAsync(Fields with { InTheWay = null, LiftedBy = null, Problem = "See D-NONE-OF-THESE and docs/ x_y.md.", Remaining = "As D-NOR-THIS-ONE says" }, Token);

        Assert.Equal(
            (false,
                "not filed: title must hold at least 3 word(s), which the issue's id is made of: say in one short sentence what is wrong; "
                + "problem says nothing: say it in words; in_the_way is given and lifted_by is not: say what would lift it as well; "
                + "relates_to names 'D-NO-SUCH-ISSUE', which is no issue the repository keeps and none you filed"),
            (fields.Ok, fields.Text));
        Assert.False(door.Ok);
        Assert.Contains("D-NONE-OF-THESE", door.Text, StringComparison.Ordinal);
        Assert.Contains("D-NOR-THIS-ONE", door.Text, StringComparison.Ordinal);
        Assert.Contains("a path with a space after a '/'", door.Text, StringComparison.Ordinal);
        Assert.DoesNotMatch("(?i)anchor|registr|\\brow\\b|trigger|closing work", door.Text);
        Assert.False(Directory.Exists(Path.Combine(kit.Layout.AgentDirectory("ag"), OrchestratorLayout.RowsDirectoryName, Id)));
    }

    /// <summary>
    /// A registered issue is only added to, and closed with what was done and what shows it, its whole text kept; it moves
    /// only as the agent's work is folded; a second agent that would change it meanwhile is told who holds it, and one closed
    /// is changed no more. Red where a change drops stored text, or two agents change one issue unseen.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARegisteredIssue_IsAddedToAndClosed_ByOneAgentAtATime_AsItsWorkIsFolded(bool verdicts)
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts, "ag", "other");
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest(Id, "P3", "what a person wrote") { ClosingWork = "what they said remains", CrossRefs = "src/old.cs" }, dryRun: false, Token);
        var tools = await ToolsAsync(kit, issues, "ag");
        var other = await ToolsAsync(kit, issues, "other");

        var changed = await tools.AmendAsync(Id, new AgentIssueFields { Problem = "and what the agent found", Places = ["src/Parser.cs"] }, Token);
        var held = await other.CloseAsync(Id, "done", "a test", Token);
        var closed = await tools.CloseAsync(Id, "The last line is read", "ParserTests.TheLastLine_IsRead, red before", Token);
        var late = await tools.AmendAsync(Id, new AgentIssueFields { Remaining = "more" }, Token);
        var unknown = await tools.CloseAsync("D-NO-SUCH-ISSUE", "done", "a test", Token);

        Assert.Equal((true, $"changed {Id} (open): it goes in as your work is folded"), (changed.Ok, changed.Text));
        Assert.Equal((false, $"{Id} is not closed: agent ag changed it, and its work is not folded yet; say in your report what you would have changed"), (held.Ok, held.Text));
        Assert.Equal((true, $"closed {Id} (closed): it counts once your work passes the run's checks and is folded, and stays open where it is not"), (closed.Ok, closed.Text));
        Assert.Equal((false, $"{Id} is not changed: it is closed already. Where it came back, or the work that closed it is undone, open it again with amend_issue, saying why in open_again; file what is another thing under a title of its own, naming this one in relates_to"), (late.Ok, late.Text));
        Assert.StartsWith("D-NO-SUCH-ISSUE is not closed: it is no issue the repository keeps", unknown.Text, StringComparison.Ordinal);
        Assert.False((await RowAsync(kit, Id)).IsClosed);

        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit, Id);
        Assert.True(row.IsClosed);
        Assert.Equal(verdicts, AnchorStatus.IsClosed(row.Trigger));
        Assert.EndsWith("what a person wrote and what the agent found.", row.Trigger, StringComparison.Ordinal);
        Assert.Equal("what they said remains Done: The last line is read. Shown by: ParserTests.TheLastLine_IsRead, red before.", row.ClosingWork);
        Assert.Equal("src/old.cs · `src/Parser.cs`", row.CrossRefs);
    }

    /// <summary>
    /// An issue the agent filed that no fold took is said anew in the fields a change gives; one that says nothing in its way
    /// is told to count against the run's check; and the open issues that name the same place are said, never refused.
    /// </summary>
    [Fact]
    public async Task AnUnfoldedIssue_IsSaidAnew_AndWhatItCountsAndWhatLooksAlike_IsSaid()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        var tools = await ToolsAsync(kit, issues, "ag");
        await tools.FileAsync(Fields, Token);

        var open = await tools.FileAsync(Fields with { Title = "Parser reads a tab as a space", InTheWay = null, LiftedBy = null }, Token);
        var said = await tools.AmendAsync(Id, new AgentIssueFields { Problem = "Said better", WasThereBefore = true }, Token);

        Assert.True(open.Ok, open.Text);
        Assert.Contains("It says nothing in the way, so the run's check fails it", open.Text, StringComparison.Ordinal);
        Assert.EndsWith($"Open issues that name the same place: {Id}", open.Text, StringComparison.Ordinal);
        Assert.Equal((true, $"changed {Id} (there before): it goes in as your work is folded"), (said.Ok, said.Text));
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        Assert.StartsWith("Parser drops last line. Said better. In the way:", (await RowAsync(kit, Id)).Trigger, StringComparison.Ordinal);
    }

    /// <summary>
    /// A look gives each registered issue and each this run's live agents filed that no fold took, by any word it holds; and a
    /// session begun anew reads what the agents hold from their records.
    /// </summary>
    [Fact]
    public async Task ALook_GivesTheRegisteredIssues_AndThoseTheRunsAgentsFiled()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag", "other");
        await kit.Harness.AnchorRegistryService.WriteAsync(
            kit.Main, new AnchorWriteRequest("D-OLD-THING-ONE", "P3", "**An old thing** is wrong. More of it.") { CrossRefs = "`src/old.cs`" }, dryRun: false, Token);
        await (await ToolsAsync(kit, issues, "ag")).FileAsync(Fields, Token);

        var resumed = IssuesOf(kit);
        var other = await ToolsAsync(kit, resumed, "other");

        Assert.Equal(
            [
                "D-OLD-THING-ONE: kept for later, open - An old thing is wrong (src/old.cs)",
                $"{Id}: kept for later, waiting, filed by agent ag, not folded yet - Parser drops last line (src/Parser.cs)",
            ],
            await other.LinesAsync(null, Token));
        Assert.Equal(
            [$"{Id}: kept for later, waiting, filed by you, not folded yet - Parser drops last line (src/Parser.cs)"],
            await (await ToolsAsync(kit, resumed, "ag")).LinesAsync("BUFFER", Token));
        Assert.Empty(await other.LinesAsync("nothing holds this", Token));
        Assert.StartsWith("not filed again: agent ag filed", (await other.FileAsync(Fields, Token)).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A call costs what it says, however many issues the agent holds and however long the registries are: the registries are
    /// read once, and again only once one was written since, whose rows the next call then goes by; and an issue is a line of
    /// the agent's record, no other line of it written or read again. Red where a call reads the registries whole
    /// (IAnchorRegistryService.HoldAsync), or writes the agent's issues whole (OrchestrationStore.SayOfIssue).
    /// </summary>
    [Fact]
    public async Task ACall_CostsWhatItSays_HoweverManyIssuesAndRowsThereAre()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp, verdicts: false, "ag");
        var (pending, done) = (Path.GetFileName(AnchorSettings.DefaultPendingAnchorsPath), Path.GetFileName(AnchorSettings.DefaultDoneAnchorsPath));
        var separator = AnchorRegistryDocument.SeparatorRow + "\n";
        var rows = string.Concat(Enumerable.Range(0, 500).Select(n => $"| `D-ROW-OF-MANY-{n}` | P3 | {AnchorStatus.Render(AnchorState.Open)} | what is wrong | what is left | `src/{n}.cs` |\n"));
        var registry = Path.Combine(kit.Main, AnchorSettings.DefaultPendingAnchorsPath);
        var text = File.ReadAllText(registry).ReplaceLineEndings("\n");
        Assert.Contains(separator, text, StringComparison.Ordinal);
        File.WriteAllText(registry, text.Replace(separator, separator + rows, StringComparison.Ordinal));

        var files = new CountedFiles(kit.Harness.FileSystem);
        var service = new AnchorRegistryService(kit.Harness.ContextLoader, kit.Harness.AnchorRegistryLocator, kit.Harness.AnchorRegistryLock, files);
        var tools = await ToolsAsync(kit, new FlowIssues(new OrchestrationStore(files, kit.Harness.Output), service, files), "ag");

        // The bytes written to the agent's record, and read of every file, by ten calls whose words are as long each time.
        async Task<(long Record, long Read)> TenAsync(int from)
        {
            files.Forget();

            foreach (var n in Enumerable.Range(from, 10))
            {
                var filed = await tools.FileAsync(Fields with { Title = $"Parser drops line {n}", Places = [$"src/of/{n}.cs"] }, Token);
                Assert.True(filed.Ok, filed.Text);
            }

            return (files.WrittenTo(OrchestratorLayout.IssuesFileName), files.Reads.Values.Sum());
        }

        _ = await TenAsync(100);
        Assert.True(files.ReadFrom(pending) > 0);

        var early = await TenAsync(110);
        Assert.Equal((0, 0), (files.ReadFrom(pending), files.ReadFrom(done)));

        foreach (var more in Enumerable.Range(12, 8))
        {
            _ = await TenAsync(more * 10);
        }

        var late = await TenAsync(200);

        Assert.Equal((0, 0), (files.ReadFrom(pending), files.ReadFrom(done)));

        // Each line names its place among the calls: a digit more for each of the ten.
        Assert.InRange(late.Record, early.Record, early.Record + 10);
        Assert.InRange(late.Read, 0, early.Read + early.Record);

        // Written since, the registries are read once more, and the next calls go by what they hold now.
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest(Id, "P3", "Filed by a person"), dryRun: false, Token);
        files.Forget();
        var there = await tools.FileAsync(Fields, Token);
        var once = files.ReadFrom(pending);
        var again = await tools.FileAsync(Fields, Token);

        Assert.StartsWith($"not filed: {Id} is there already (open): Filed by a person.", there.Text, StringComparison.Ordinal);
        Assert.Equal(Id, there.Id);
        Assert.Equal(there, again);
        Assert.True(once > 0);
        Assert.Equal(once, files.ReadFrom(pending));
    }

    /// <summary>
    /// What a call says is a line of the agent's record and nothing else, so an engine that ends after any call loses none of
    /// it and does none of it by half: a session begun anew goes on from the record, the fold makes the row of it, and a fold
    /// that ended before it noted what it took changes nothing when it runs again. Red where a call writes its row beside the
    /// record, or the fold reads anything but the record.
    /// </summary>
    [Fact]
    public async Task AnEngineThatEndsAfterAnyCall_LosesNothingOfAnIssue_AndFoldsItOnce()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: true, "ag");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest("D-OLD-THING-ONE", "P3", "An old thing is wrong"), dryRun: false, Token);

        // Each call in a session of its own, the one before it ended as the call was answered.
        Assert.True((await (await ToolsAsync(kit, issues, "ag")).FileAsync(Fields, Token)).Ok);
        Assert.True((await (await ToolsAsync(kit, IssuesOf(kit), "ag")).AmendAsync(Id, new AgentIssueFields { Problem = "Said better" }, Token)).Ok);
        Assert.True((await (await ToolsAsync(kit, IssuesOf(kit), "ag")).AmendAsync("D-OLD-THING-ONE", new AgentIssueFields { Problem = "Found as well" }, Token)).Ok);
        Assert.True((await (await ToolsAsync(kit, IssuesOf(kit), "ag")).CloseAsync("D-OLD-THING-ONE", "It is right", "a test", Token)).Ok);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(kit.Layout.AgentDirectory("ag"), OrchestratorLayout.RowsDirectoryName)));

        var record = File.ReadAllBytes(kit.Layout.IssuesFile("ag"));
        var folded = await kit.FoldAsync("ag", apply: true);
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));

        var filed = await RowAsync(kit, Id);
        var old = await RowAsync(kit, "D-OLD-THING-ONE");
        Assert.StartsWith("Parser drops last line. Said better. In the way:", filed.Trigger, StringComparison.Ordinal);
        Assert.True(old.IsClosed);
        Assert.EndsWith("An old thing is wrong Found as well.", old.Trigger, StringComparison.Ordinal);
        Assert.Equal("Done: It is right. Shown by: a test.", old.ClosingWork);

        // The fold ended with the registries written and its record not.
        File.WriteAllBytes(kit.Layout.IssuesFile("ag"), record);
        File.Delete(kit.Layout.AppliedRowsFile("ag"));
        var again = await kit.FoldAsync("ag", apply: true);

        Assert.True(again.Succeeded, OrchestrationKit.Describe(again));
        Assert.Equal((filed.RawLine, old.RawLine), ((await RowAsync(kit, Id)).RawLine, (await RowAsync(kit, "D-OLD-THING-ONE")).RawLine));

        // What a fold took in is never made again: a person's change since stands.
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Trigger = "Said by a person", Status = "open" }, dryRun: false, Token);
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        Assert.Equal("Said by a person", (await RowAsync(kit, Id)).Trigger);
    }

    /// <summary>
    /// A call whose line cannot be written does nothing, and the same call made again does all of it. Red where a call is
    /// taken as made before its line is on the disk.
    /// </summary>
    [Fact]
    public async Task ACallWhoseLineIsNotWritten_IsNotMade_AndIsMadeAgain()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await ReadyAsync(temp, verdicts: false, "ag");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest(Id, "P3", "what a person wrote"), dryRun: false, Token);
        var files = new FullDisk(kit.Harness.FileSystem);
        var tools = await ToolsAsync(kit, new FlowIssues(new OrchestrationStore(files, kit.Harness.Output), kit.Harness.AnchorRegistryService, files), "ag");
        Assert.True((await tools.AmendAsync(Id, new AgentIssueFields { Problem = "and more" }, Token)).Ok);

        files.Full = true;
        await Assert.ThrowsAnyAsync<Exception>(() => tools.CloseAsync(Id, "done", "a test", Token));
        files.Full = false;
        var closed = await tools.CloseAsync(Id, "done", "a test", Token);

        Assert.True(closed.Ok, closed.Text);
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        var row = await RowAsync(kit, Id);
        Assert.True(row.IsClosed);
        Assert.Equal("Done: done. Shown by: a test.", row.ClosingWork);
    }

    /// <summary>
    /// An issue is filed whatever the length of its title: nothing is named by its id. Red where a directory is.
    /// </summary>
    [Fact]
    public async Task AnIssueOfALongTitle_IsFiledAndFolded()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        var title = string.Join(' ', Enumerable.Repeat("parser", 80));

        var filed = await (await ToolsAsync(kit, issues, "ag")).FileAsync(Fields with { Title = title }, Token);

        Assert.True(filed.Ok, filed.Text);
        Assert.InRange(filed.Id!.Length, 300, int.MaxValue);
        var folded = await kit.FoldAsync("ag", apply: true);
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.StartsWith("Parser parser", (await RowAsync(kit, filed.Id)).Trigger, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What an agent adds to an issue and what a person adds to it meanwhile both stay, the agent going on from there and its
    /// fold asking no consent. Red where a change keeps the row it makes, made of the text it began from.
    /// </summary>
    [Fact]
    public async Task TwoAdditionsToOneIssue_BothStay_AndNoConsentIsAsked()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest(Id, "P3", "what a person wrote") { ClosingWork = "do it" }, dryRun: false, Token);
        var tools = await ToolsAsync(kit, issues, "ag");
        Assert.True((await tools.AmendAsync(Id, new AgentIssueFields { Problem = "The agent's first" }, Token)).Ok);

        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Trigger = "what a person wrote, and then said", Priority = "P1" }, dryRun: false, Token);
        var more = await tools.AmendAsync(Id, new AgentIssueFields { Problem = "The agent's second" }, Token);
        await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { ClosingWork = "do it, all of it" }, dryRun: false, Token);
        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(more.Ok, more.Text);
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit, Id);
        Assert.Equal(
            ("what a person wrote, and then said The agent's first. The agent's second.", "P1", "do it, all of it"),
            (row.Trigger, row.Priority, row.ClosingWork));
    }

    /// <summary>
    /// A closed issue is opened again only by saying why: an agent's own close that no fold took is taken back whole, and one
    /// that is in is open with the reason added, waiting where it says what is in its way, nothing it said lost. Red where
    /// work that is undone leaves its issue closed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AClosedIssue_IsOpenedAgain_WithItsReason(bool verdicts)
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts, "ag", "other");
        const string Wrote = "what a person wrote. In the way: a thing. Lifted by: another.";
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest(Id, "P3", Wrote) { Status = "gated", ClosingWork = "do it" }, dryRun: false, Token);
        var tools = await ToolsAsync(kit, issues, "ag");

        var early = await tools.AmendAsync(Id, new AgentIssueFields { OpenAgain = "why not" }, Token);
        await tools.CloseAsync(Id, "Half of it", "a test", Token);
        var back = await tools.AmendAsync(Id, new AgentIssueFields { OpenAgain = "The other half cannot be done" }, Token);
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);

        Assert.Equal((false, $"{Id} is not changed: open_again is given and the issue is open: leave it out"), (early.Ok, early.Text));
        Assert.Equal((true, $"opened again {Id} (waiting): it goes in as your work is folded"), (back.Ok, back.Text));
        var untouched = await RowAsync(kit, Id);
        Assert.Equal((AnchorStatus.Render(AnchorState.Gated), Wrote, "do it"), (untouched.Status, untouched.Trigger, untouched.ClosingWork));

        await tools.CloseAsync(Id, "All of it", "a test", Token);
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        Assert.True((await RowAsync(kit, Id)).IsClosed);

        // Its work undone by another agent, whose fold opens it.
        var undoing = await ToolsAsync(kit, issues, "other");
        var filedAgain = await undoing.FileAsync(Fields, Token);
        var opened = await undoing.AmendAsync(Id, new AgentIssueFields { OpenAgain = "The work is undone", Places = ["src/Parser.cs"] }, Token);
        var folded = await kit.FoldAsync("other", apply: true);

        Assert.StartsWith($"not filed: {Id} is there already (closed): what a person wrote. Where it came back,", filedAgain.Text, StringComparison.Ordinal);
        Assert.Contains("open_again", filedAgain.Text, StringComparison.Ordinal);
        Assert.Equal((true, $"opened again {Id} (waiting): it goes in as your work is folded"), (opened.Ok, opened.Text));
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit, Id);
        Assert.Equal(
            (AnchorStatus.Render(AnchorState.Gated), Wrote, "do it Done: All of it. Shown by: a test. Open again: The work is undone.", "`src/Parser.cs`"),
            (row.Status, row.Trigger, row.ClosingWork, row.CrossRefs));
    }

    /// <summary>
    /// The issues said to name the same place are those open as they stand now: never one whose agent's work was dropped, nor
    /// one its agent closed. Red where what an agent once said of a place is said for good.
    /// </summary>
    [Fact]
    public async Task TheIssuesThatNameTheSamePlace_AreThoseOpenNow()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "gone", "ag");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest("D-OLD-THING-ONE", "P3", "An old thing") { CrossRefs = "`src/Parser.cs`" }, dryRun: false, Token);
        await (await ToolsAsync(kit, issues, "gone")).FileAsync(Fields, Token);
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "gone", agent => agent with { State = AgentStates.Deleted, DeletedAt = DateTimeOffset.UnixEpoch, Abandoned = false });
        var tools = await ToolsAsync(kit, issues, "ag");
        await tools.FileAsync(Fields with { Title = "Parser keeps a closed one" }, Token);
        await tools.CloseAsync("D-PARSER-KEEPS-A-CLOSED-ONE", "done", "a test", Token);

        var one = await tools.FileAsync(Fields with { Title = "Parser reads a tab" }, Token);
        await tools.CloseAsync("D-OLD-THING-ONE", "done", "a test", Token);
        var two = await tools.FileAsync(Fields with { Title = "Parser reads a blank" }, Token);

        Assert.EndsWith("Open issues that name the same place: D-OLD-THING-ONE", one.Text, StringComparison.Ordinal);
        Assert.EndsWith("Open issues that name the same place: D-PARSER-READS-A-TAB", two.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// An issue its agent opened again, one the registries hold closed that it opened, and one whose place was given between
    /// backticks are all said to name their place. Red where a closed one is let go of the place for good, or a place is kept
    /// otherwise than the row spells it.
    /// </summary>
    [Fact]
    public async Task AnIssueOpenedAgain_IsAmongThoseThatNameItsPlace()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest("D-OLD-THING-ONE", "P3", "An old thing") { Status = "closed", CrossRefs = "`src/Parser.cs`" }, dryRun: false, Token);
        var tools = await ToolsAsync(kit, issues, "ag");
        await tools.FileAsync(Fields with { Places = ["`src/Parser.cs`"] }, Token);
        await tools.CloseAsync(Id, "done", "a test", Token);

        var none = await tools.FileAsync(Fields with { Title = "Parser reads a tab", Places = ["src/Parser.cs"] }, Token);
        await tools.AmendAsync(Id, new AgentIssueFields { OpenAgain = "It came back" }, Token);
        await tools.AmendAsync("D-OLD-THING-ONE", new AgentIssueFields { OpenAgain = "It came back" }, Token);
        var all = await tools.FileAsync(Fields with { Title = "Parser reads a blank" }, Token);

        Assert.DoesNotContain("Open issues that name", none.Text, StringComparison.Ordinal);
        Assert.EndsWith($"Open issues that name the same place: D-OLD-THING-ONE, {Id}, D-PARSER-READS-A-TAB", all.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// What an agent changes of an issue it filed says what is so now of a row another's fold put in first, as of any row: its
    /// priority and what it waits on, said before that fold or after it, and kept by a change that says nothing of them. Red
    /// where the registries' own are kept and the change is answered as made.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatAnAgentChangesOfItsOwnIssue_StaysWhereAnothersFoldPutItInFirst(bool early)
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "first", "second");
        var plain = Fields with { InTheWay = null, LiftedBy = null };
        var tools = await ToolsAsync(kit, issues, "first");
        await tools.FileAsync(plain, Token);
        await (await ToolsAsync(kit, issues, "second")).FileAsync(plain with { Problem = "The second's words" }, Token);
        var change = new AgentIssueFields { Priority = "P0", InTheWay = "a thing", LiftedBy = "another" };
        var changed = early ? await tools.AmendAsync(Id, change, Token) : null;

        Assert.True((await kit.FoldAsync("second", apply: true)).Succeeded);
        var theirs = await RowAsync(kit, Id);
        changed ??= await tools.AmendAsync(Id, change, Token);
        var more = await tools.AmendAsync(Id, new AgentIssueFields { Remaining = "And a test" }, Token);
        var folded = await kit.FoldAsync("first", apply: true);

        Assert.Equal(("P2", AnchorStatus.Render(AnchorState.Open)), (theirs.Priority, theirs.Status));
        Assert.Equal((true, $"changed {Id} (waiting): it goes in as your work is folded"), (changed.Ok, changed.Text));
        Assert.Equal((true, $"changed {Id} (waiting): it goes in as your work is folded"), (more.Ok, more.Text));
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit, Id);
        Assert.Equal(("P0", AnchorStatus.Render(AnchorState.Gated)), (row.Priority, row.Status));
        Assert.Contains("The second's words.", row.Trigger, StringComparison.Ordinal);
        Assert.EndsWith("In the way: a thing. Lifted by: another.", row.Trigger, StringComparison.Ordinal);

        // What was there before the work is so said too.
        Assert.True((await tools.AmendAsync(Id, new AgentIssueFields { WasThereBefore = true }, Token)).Ok);
        Assert.True((await kit.FoldAsync("first", apply: true)).Succeeded);
        Assert.Equal(AnchorStatus.Render(AnchorState.Disclosed), (await RowAsync(kit, Id)).Status);
    }

    /// <summary>
    /// An agent opens an issue again whose row is closed beneath its own close no fold noted - by a person meanwhile, or by its
    /// own fold that ended before it said what it took: the issue is open, and says why. Red where only the agent's close is
    /// taken back and the row stays closed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnIssueClosedBeneathItsAgentsOwnClose_IsOpenedAgain_WithItsReason(bool person)
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: true, "ag");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest(Id, "P3", "what a person wrote") { ClosingWork = "do it" }, dryRun: false, Token);
        var tools = await ToolsAsync(kit, issues, "ag");
        Assert.True((await tools.CloseAsync(Id, "All of it", "a test", Token)).Ok);

        if (person)
        {
            await kit.Harness.AnchorRegistryService.SetAsync(kit.Main, new AnchorSetRequest(Id) { Status = "closed", Trigger = $"{AnchorStatus.Render(AnchorState.Closed)}. what a person wrote" }, dryRun: false, Token);
        }
        else
        {
            var record = File.ReadAllBytes(kit.Layout.IssuesFile("ag"));
            Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
            File.WriteAllBytes(kit.Layout.IssuesFile("ag"), record);
            File.Delete(kit.Layout.AppliedRowsFile("ag"));
            tools = await ToolsAsync(kit, IssuesOf(kit), "ag");
        }

        Assert.True((await RowAsync(kit, Id)).IsClosed);
        var opened = await tools.AmendAsync(Id, new AgentIssueFields { OpenAgain = "The work is undone" }, Token);
        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.Equal((true, $"opened again {Id} (open): it goes in as your work is folded"), (opened.Ok, opened.Text));
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        var row = await RowAsync(kit, Id);
        Assert.Equal(
            (AnchorStatus.Render(AnchorState.Open), "what a person wrote", "do it Done: All of it. Shown by: a test. Open again: The work is undone."),
            (row.Status, row.Trigger, row.ClosingWork));
    }

    /// <summary>
    /// How far a fold took an agent's calls is what the record of them says: a fold that ended before it wrote the rows it
    /// applied holds nothing against another agent. Red where any other file is asked.
    /// </summary>
    [Fact]
    public async Task AFoldThatEndedAfterItNotedTheCalls_HoldsNothingAgainstAnotherAgent()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: false, "ag", "other");
        await kit.Harness.AnchorRegistryService.WriteAsync(kit.Main, new AnchorWriteRequest(Id, "P3", "what a person wrote"), dryRun: false, Token);
        Assert.True((await (await ToolsAsync(kit, issues, "ag")).AmendAsync(Id, new AgentIssueFields { Problem = "and more" }, Token)).Ok);
        var other = await ToolsAsync(kit, issues, "other");
        Assert.False((await other.AmendAsync(Id, new AgentIssueFields { Priority = "P1" }, Token)).Ok);

        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        File.Delete(kit.Layout.AppliedRowsFile("ag"));
        var free = await other.AmendAsync(Id, new AgentIssueFields { Priority = "P1" }, Token);

        Assert.Equal((true, $"changed {Id} (open): it goes in as your work is folded"), (free.Ok, free.Text));
    }

    /// <summary>
    /// A pipe an agent writes after a backslash is no matter of its: the issue is filed, and reads as a cell shows one. A title
    /// that opens with a closure's mark is refused in the fields' words. Red where the table's own rules reach the agent.
    /// </summary>
    [Fact]
    public async Task WhatATableTakesOtherwise_IsSettledOrSaidInTheFieldsWords()
    {
        using var temp = new TempDirectory();
        var (kit, issues) = await ReadyAsync(temp, verdicts: true, "ag");
        var tools = await ToolsAsync(kit, issues, "ag");

        var piped = await tools.FileAsync(Fields with { Problem = """Read `grep "a\|b"` again""" }, Token);
        var marked = await tools.FileAsync(Fields with { Title = $"{AnchorStatus.ClosedMark} Parser is done now" }, Token);

        Assert.True(piped.Ok, piped.Text);
        Assert.Equal(
            (false, $"not filed: title opens with {AnchorStatus.ClosedMark}, which says the issue is closed: say in words what is wrong"),
            (marked.Ok, marked.Text));
        Assert.True((await kit.FoldAsync("ag", apply: true)).Succeeded);
        Assert.Contains("""`grep "a\[|]b"` again""", (await RowAsync(kit, Id)).Trigger, StringComparison.Ordinal);
    }

    /// <summary>A disk that takes no more of an agent's record of its issues while it is full.</summary>
    private sealed class FullDisk(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public bool Full { get; set; }

        public override DssHarness.Core.FileSystem.IAppendFile OpenForAppend(string path) => base.OpenForAppend(Checked(path));

        public override DssHarness.Core.FileSystem.IAppendFile OpenExistingForAppend(string path) => base.OpenExistingForAppend(Checked(path));

        private string Checked(string path)
            => Full && Path.GetFileName(path) == OrchestratorLayout.IssuesFileName ? throw new IOException("There is not enough space on the disk.") : path;
    }

    /// <summary>A repository that keeps no registry its files cite gives no issue tools, as orient's <c>anchors</c> says of it.</summary>
    [Fact]
    public async Task ARepositoryThatKeepsNoIssues_GivesNoTools()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        Assert.Null(IssuesOf(kit).Of(context, kit.Layout, "ag", kit.Main));
    }

    /// <summary>
    /// An issue's id is its title's words in capitals behind the prefix, accents and apostrophes aside; too few words make
    /// none. A title in another script has one as well, the same on every system: a digest of its words after those of the
    /// letters A to Z. Red where such a title makes none, or the machine's own tables are asked.
    /// </summary>
    [Theory]
    [InlineData("The parser drops a file's last line.", "D-THE-PARSER-DROPS-A-FILES-LAST-LINE")]
    [InlineData("  Caf\u00e9 \u2014 na\u00efve_read, twice! ", "D-CAFE-NAIVE_READ-TWICE")]
    [InlineData("Cafe\u0301 na\u0131ve \ud55c read", "D-CAFE-NAIVE-READ-8301C394-F0D7C72F")]
    [InlineData("\u89e3\u6790\u5668\u4e22\u5931\u6700\u540e\u4e00\u884c", "D-D21FEB2A-5AB523C8-07254723")]
    [InlineData("\u041f\u0430\u0440\u0441\u0435\u0440 \u0442\u0435\u0440\u044f\u0435\u0442 \u043f\u043e\u0441\u043b\u0435\u0434\u043d\u0438\u0439 UTF8!", "D-UTF8-347A743A-4FBFF521")]
    [InlineData("\u043f\u0430\u0440\u0441\u0435\u0440, \u0442\u0435\u0440\u044f\u0435\u0442 \u043f\u043e\u0441\u043b\u0435\u0434\u043d\u0438\u0438\u0306 utf8", "D-UTF8-347A743A-4FBFF521")]
    [InlineData("Two words", null)]
    [InlineData("...", null)]
    public void AnIssuesId_IsItsTitlesWords(string title, string? id)
    {
        var made = IssueRows.IdOf(title, new AnchorIdRules("D", 3));

        Assert.Equal(id, made.Id);
        Assert.Equal(id is null, made.Problem is not null);
        Assert.True(id is null || new AnchorIdRules("D", 3).IsMintable(id));
    }

    /// <summary>Two titles whose words in the letters A to Z alone are the same are two issues.</summary>
    [Fact]
    public void TitlesThatDifferInAnotherScript_AreTwoIssues()
    {
        var rules = new AnchorIdRules("D", 3);

        Assert.NotEqual(IssueRows.IdOf("The parser drops \u89e3", rules).Id, IssueRows.IdOf("The parser drops \u6790", rules).Id);
    }

    /// <summary>
    /// Composing an issue's row is work linear in what the calls say, however many they are and however much its row grew, and
    /// each addition its row holds already is left out. Red where each addition searches the whole cell.
    /// </summary>
    [Fact]
    public void AnIssuesRow_IsComposedInWorkLinearInItsCalls()
    {
        var settings = new AnchorSettings();
        var there = new AnchorRow(0, string.Empty, [string.Empty, $" `{Id}` ", " P3 ", $" {AnchorStatus.Render(AnchorState.Open)} ", " what is wrong ", " what is left ", " `src/a.cs` ", string.Empty], Id);

        AnchorComposedRow Of(int calls) => ComposedIssue.RowOf(
            Id,
            [.. Enumerable.Range(0, calls).SelectMany(n => new AgentIssueSaid[]
            {
                new() { Changed = new() { Problem = $"The reader drops the line of the file numbered {n}", Remaining = "Read it", Places = [$"src/{n % 7}.cs"] } },
                new() { Closed = new($"It is read {n}", "a test") },
                new() { Changed = new() { OpenAgain = "It is not read" } },
            })],
            settings);

        _ = LinearWork.Holds(calls => { var row = Of(calls); return () => row.Over(there); }, 200);

        var made = Of(3).Over(there)!;
        Assert.Equal(
            "what is wrong The reader drops the line of the file numbered 0. The reader drops the line of the file numbered 1. The reader drops the line of the file numbered 2.",
            made.Trigger);
        Assert.Equal(("what is left Read it.", "`src/a.cs` \u00b7 `src/0.cs` \u00b7 `src/1.cs` \u00b7 `src/2.cs`"), (made.ClosingWork, made.CrossRefs));
    }

    /// <summary>
    /// A cell that grows holds what the one comparison of cells says it holds, of every run of words, and one it grew from is
    /// as it was whichever of the two grows again. Red where a run is told to stand that does not, or one that stands is added.
    /// </summary>
    [Fact]
    public void ACellThatGrows_HoldsWhatTheComparisonOfCellsSaysItDoes()
    {
        var random = new Random(77);
        string Words(int most) => string.Join(' ', Enumerable.Range(0, random.Next(1, most)).Select(_ => "abc"[random.Next(3)]));

        foreach (var _ in Enumerable.Range(0, 200))
        {
            var text = Words(6);
            var cell = new GrownCell(text);

            foreach (var step in Enumerable.Range(0, 30))
            {
                var added = Words(7);
                var held = AnchorCellComparison.Fate(added, text) is AnchorCellFate.Same or AnchorCellFate.Respaced or AnchorCellFate.Kept;
                var grown = cell.Adding(added);

                Assert.Equal(held ? text : $"{text} {added}", grown.Text());
                Assert.Equal(text, cell.Text());

                // The other growth of the same cell is dropped every third time, as a call refused is.
                if (step % 3 != 0)
                {
                    (cell, text) = (grown, grown.Text());
                }
            }
        }
    }

    /// <summary>A row says what is in its way only where it says both what is and what would lift it, each in words.</summary>
    [Theory]
    [InlineData("It is wrong. In the way: a thing. Lifted by: another.", true)]
    [InlineData("It is wrong. In the way: a thing.", false)]
    [InlineData("It is wrong. In the way: . Lifted by: another.", false)]
    [InlineData("It is wrong. In the way: a thing. Lifted by: -.", false)]
    [InlineData("Lifted by: another. In the way: a thing.", false)]
    public void ARow_SaysWhatIsInItsWay_WhereItSaysBothParts(string trigger, bool says) => Assert.Equal(says, IssueRows.SaysWhatIsInTheWay(trigger));
}
