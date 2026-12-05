using System.Collections.Concurrent;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The records orchestrators and agents keep, read strictly: one that does not read as exactly what it must be is refused,
/// named with why and where, and never guessed at.
/// </summary>
public sealed class OrchestrationStoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A record removed between the look and the read - a run's owner released by its engine as a stop watches for it - is
    /// a record that is not there, as one never written: never one that could not be read.
    /// </summary>
    [Fact]
    public void ARecordGoneBetweenTheLookAndTheRead_IsNotThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");

        harness.OrchestrationStore.WriteOwner(layout, new RunOwner("this-machine", 42, DateTimeOffset.UtcNow, "its start"));

        var store = new OrchestrationStore(new GoneAtOpen(harness.FileSystem, layout.OwnerFile), harness.Output);

        Assert.Null(store.ReadOwner(layout));
        Assert.False(File.Exists(layout.OwnerFile));
    }

    /// <summary>
    /// Every record an orchestrator and its agents keep, and every line of their logs, is told to a front end as it is
    /// written - what it is, and its own path - so one following a run reads the files it is handed and puts no path
    /// together, and nothing else is told it.
    /// </summary>
    [Fact]
    public async Task EveryRecordWritten_IsToldToAFrontEnd_WhatItIsAndWhere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var sink = new RecordingSink();

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            var store = new OrchestrationStore(kit.Harness.FileSystem, output);
            var log = new OrchestrationLog(kit.Harness.FileSystem, TimeProvider.System, output);

            store.WriteOrchestrator(kit.Layout, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!);
            store.WriteAgent(kit.Layout, kit.Record("ag"));
            store.WriteSeed(kit.Layout, "ag", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!);
            store.WriteAppliedRows(kit.Layout, "ag", new AppliedRowsRecord { Rows = [] });
            log.Append(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), Token);
        }

        Assert.Equal(
            [
                new RecordWritten("an orchestrator's record", kit.Layout.RecordFile),
                new RecordWritten("an agent's record", kit.Layout.AgentRecordFile("ag")),
                new RecordWritten("an agent's seed", kit.Layout.SeedFile("ag")),
                new RecordWritten("the record of an agent's applied rows", kit.Layout.AppliedRowsFile("ag")),
                new RecordWritten("an orchestrator's log", kit.Layout.LogFile("ag")),
            ],
            sink.Seen.Select(@event => @event with { Operation = null, Sequence = 0, At = default }));
    }

    /// <summary>
    /// An append to an orchestrator's log another update of the file holds - as another process's would - waits for as long
    /// as the holder holds it, never giving up at a window of its own: a quarter of an hour on its clock, told at five, ten
    /// and fifteen minutes as the command's own line naming the file, and the line is written once the holder lets go.
    /// </summary>
    [Fact]
    public async Task AWrite_WaitsWhileTheHolderLives()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var clock = new TimerClock();
        var told = new ConcurrentQueue<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(said => said.Info("test", Arg.Any<string>())).Do(call => told.Enqueue(call.ArgAt<string>(1)));
        var log = new OrchestrationLog(kit.Harness.FileSystem, clock, output);
        var file = kit.Layout.LogFile("ag");
        using var holding = new ManualResetEventSlim();
        using var letGo = new ManualResetEventSlim();

        // Another update of the log holds it, on a thread of its own, until it is let go.
        var holder = Task.Factory.StartNew(
            () => MachineWideFile.Update(file, TimeSpan.FromSeconds(5), () =>
            {
                holding.Set();
                letGo.Wait(Token);
                return true;
            }),
            Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        holding.Wait(Token);

        var append = Task.Run(() => log.Append(kit.Layout, "ag", "test", CommandOutcome.Ok("done")), Token);

        for (var tellings = 0; tellings < 3; tellings++)
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
            clock.Advance(Waits.SaidEvery);
        }

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        Assert.False(append.IsCompleted, "the append waits while the holder holds the log");

        letGo.Set();
        Assert.True(await holder.WaitAsync(ClockDrive.Within, Token));

        Assert.Equal(file, await append.WaitAsync(ClockDrive.Within, Token));
        Assert.Equal(["test"], log.Read(file).Select(entry => entry.Command));
        Assert.Equal(
            [
                $"has waited 5m00s for another process's change of '{file}'",
                $"has waited 10m00s for another process's change of '{file}'",
                $"has waited 15m00s for another process's change of '{file}'",
            ],
            told);
    }

    /// <summary>
    /// A log keeps every line appended to it, in order: each append writes the file again with the lines before it, and a
    /// read takes them a line at a time.
    /// </summary>
    [Fact]
    public async Task ALog_KeepsEveryLineAppendedToIt_InOrder()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var log = new OrchestrationLog(kit.Harness.FileSystem, TimeProvider.System, kit.Harness.Output);
        var file = kit.Layout.LogFile("ag");

        foreach (var at in Enumerable.Range(1, 3))
        {
            log.Append(kit.Layout, "ag", $"command {at}", CommandOutcome.Ok($"done {at}"), Token);
        }

        Assert.Equal(["command 1", "command 2", "command 3"], log.Read(file).Select(entry => entry.Command));
        Assert.Equal(["done 1", "done 2", "done 3"], log.Read(file).Select(entry => entry.Message));
    }

    /// <summary>An agent's record that does not read as one - in any of the ways a hand or a crash leaves it - is refused, naming its file.</summary>
    [Theory]
    [InlineData("not JSON")]
    [InlineData("a member no record has")]
    [InlineData("a member missing")]
    [InlineData("null where a value is declared")]
    [InlineData("a member written twice")]
    [InlineData("another kind")]
    [InlineData("closed with no closing")]
    [InlineData("a session ending in a line break")]
    [InlineData("a closing whose evidence is null")]
    [InlineData("a move of its base to that very base")]
    [InlineData("a move of its base to no commit")]
    [InlineData("what a move of its base was told, and no move")]
    [InlineData("what a move of its base was told, with an empty word")]
    [InlineData("what a move of its base removed, and no move")]
    [InlineData("what a move of its base removed, with an empty name")]
    [InlineData("its own changes not kept")]
    public async Task AnAgentRecordThatDoesNotRead_IsRefused_NamingItsFile(string how)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag", session: "sess1");
        var file = kit.Layout.AgentRecordFile("ag");
        var text = File.ReadAllText(file);
        var based = kit.Record("ag").Base;

        File.WriteAllText(file, how switch
        {
            "not JSON" => "{",
            "a member no record has" => text.Replace("{", "{\n  \"extra\": 1,", StringComparison.Ordinal),
            "a member missing" => text.Replace("  \"model\": \"model-b\",\n", string.Empty, StringComparison.Ordinal),
            "null where a value is declared" => text.Replace("\"model\": \"model-b\"", "\"model\": null", StringComparison.Ordinal),
            "a member written twice" => text.Replace("{", "{\n  \"model\": \"model-c\",", StringComparison.Ordinal),
            "another kind" => text.Replace("\"kind\": \"agent\"", "\"kind\": \"orchestrator\"", StringComparison.Ordinal),
            "closed with no closing" => text.Replace("\"state\": \"live\"", "\"state\": \"closed\"", StringComparison.Ordinal),
            "a closing whose evidence is null" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"closed\",\n  \"abandoned\": false,\n  \"closing\": { \"at\": \"2026-09-29T00:00:00+00:00\", \"evidence\": null, \"stamp\": \"1:1\", \"held\": {} }",
                StringComparison.Ordinal),
            "a move of its base to that very base" => text.Replace("\"state\": \"live\"", $"\"state\": \"live\",\n  \"moving\": \"{based}\"", StringComparison.Ordinal),
            "a move of its base to no commit" => text.Replace("\"state\": \"live\"", "\"state\": \"live\",\n  \"moving\": \"somewhere\"", StringComparison.Ordinal),
            "what a move of its base was told, and no move" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"movingWith\": [ \"--merge\", \"a.txt\" ]",
                StringComparison.Ordinal),
            "what a move of its base was told, with an empty word" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"moving\": \"0123456789abcdef0123456789abcdef01234567\",\n  \"movingWith\": [ \"--merge\", \"\" ]",
                StringComparison.Ordinal),
            "what a move of its base removed, and no move" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"movingRemoved\": [ \"a.txt\" ]",
                StringComparison.Ordinal),
            "what a move of its base removed, with an empty name" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"moving\": \"0123456789abcdef0123456789abcdef01234567\",\n  \"movingRemoved\": [ \"\" ]",
                StringComparison.Ordinal),
            "its own changes not kept" => text.Replace("\"changesKept\": true", "\"changesKept\": false", StringComparison.Ordinal),
            _ => text.Replace("\"session\": \"sess1\"", "\"session\": \"sess1\\n\"", StringComparison.Ordinal),
        });

        Assert.NotEqual(text, File.ReadAllText(file));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(file, refused.Message);
    }

    /// <summary>
    /// A record that says it only reads names its tree - a repository of its own at its address, the worktrees root it was
    /// made under - with the three together, or, written by an older tool before such an agent had a tree, none of them nor
    /// a base; it never records a move of a base, nor a session, nor that changes of its own are kept, and the step its
    /// tree was last brought for is a step's attempt, counted from 1. A record that says nothing - which is every record an
    /// older tool wrote of an agent whose work is folded - holds all of its worktree's members. Each is refused where it is
    /// not so. An <c>access</c> that names no kind of agent is refused on any record, never read as the default kind.
    /// </summary>
    [Theory]
    [InlineData("no worktrees root", "it only reads, and records a worktree and no worktrees root it was made under")]
    [InlineData("a linked worktree", "it only reads, and records its worktree as one of git's linked worktrees, and an agent that only reads is given a 'repository' of its own")]
    [InlineData("a root and no worktree", "it only reads, records no worktree, and records the worktrees root '")]
    [InlineData("a base and no tree", "it only reads, records no worktree, and records the base '")]
    [InlineData("a move of its base", "it only reads, and records a move of a base to")]
    [InlineData("what a move of its base was told", "it only reads, and records what a move of a base was told")]
    [InlineData("what a move of its base removed", "it only reads, and records what a move of a base removed")]
    [InlineData("a session", "it only reads, and records the session 'sess1'")]
    [InlineData("its own changes kept", "it only reads, and says its own changes are kept")]
    [InlineData("an access no agent has", "its access is 'banana', and an agent's is 'read' or 'write'")]
    [InlineData("closed with no closing", "it is closed, and records no closing, or records a deletion")]
    [InlineData("a tree brought for no attempt", "the step its tree was last brought for: its attempt is 0, and an attempt counts from 1")]
    [InlineData("a tree brought for no step", "the step its tree was last brought for: it names no step")]
    public async Task ARecordThatReads_HoldingWhatSuchAnAgentNeverHolds_IsRefused(string what, string why)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        var file = kit.Layout.AgentRecordFile("ag");
        var text = File.ReadAllText(file);

        static string Without(string text, params string[] keys)
            => keys.Aggregate(text, (left, key) => System.Text.RegularExpressions.Regex.Replace(left, $"\n  \"{key}\": [^\n]*,", string.Empty));

        File.WriteAllText(file, what switch
        {
            "no worktrees root" => Without(text, "worktreesRoot"),
            "a linked worktree" => Without(text, "tree"),
            "a root and no worktree" => Without(text, "worktree"),
            "a base and no tree" => Without(text, "worktree", "tree", "worktreesRoot"),
            "a move of its base" => text.Replace("{", "{\n  \"moving\": \"0123456789abcdef0123456789abcdef01234567\",", StringComparison.Ordinal),
            "what a move of its base was told" => text.Replace("{", "{\n  \"movingWith\": [ \"--merge\", \"a.txt\" ],", StringComparison.Ordinal),
            "what a move of its base removed" => text.Replace("{", "{\n  \"movingRemoved\": [ \"a.txt\" ],", StringComparison.Ordinal),
            "a session" => text.Replace("{", "{\n  \"session\": \"sess1\",", StringComparison.Ordinal),
            "its own changes kept" => text.Replace("{", "{\n  \"changesKept\": true,", StringComparison.Ordinal),
            "closed with no closing" => text.Replace("\"state\": \"live\"", "\"state\": \"closed\"", StringComparison.Ordinal),
            "a tree brought for no attempt" => text.Replace("{", "{\n  \"readiedFor\": { \"instance\": \"think\", \"attempt\": 0 },", StringComparison.Ordinal),
            "a tree brought for no step" => text.Replace("{", "{\n  \"readiedFor\": { \"instance\": \" \", \"attempt\": 1 },", StringComparison.Ordinal),
            _ => text.Replace("\"access\": \"read\"", "\"access\": \"banana\"", StringComparison.Ordinal),
        });

        Assert.NotEqual(text, File.ReadAllText(file));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(why, refused.Message);
    }

    /// <summary>
    /// A record an older tool wrote of an agent that only reads - <c>"access": "read"</c> and nothing of a tree, from
    /// before such an agent had one - still reads, as an agent that only reads whose tree is not there: no worktree path,
    /// for its next step's start makes the tree and records it.
    /// </summary>
    [Fact]
    public async Task ARecordAnOlderToolWroteOfAnAgentThatOnlyReads_StillReads_NamingNoTree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Layout.AgentDirectory("ag"));
        File.WriteAllText(
            kit.Layout.AgentRecordFile("ag"),
            "{\n  \"kind\": \"agent\",\n  \"name\": \"ag\",\n  \"orchestrator\": \"o1\",\n  \"model\": \"model-b\",\n  \"createdAt\": \"2026-11-01T00:00:00+00:00\",\n"
                + "  \"access\": \"read\",\n  \"state\": \"live\"\n}\n");

        var record = kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag")!;

        Assert.True(record.Reads);
        Assert.Equal((null, null, null, null), (record.Worktree, record.Tree, record.WorktreesRoot, record.Base));
        Assert.Null(record.WorktreePath(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main)));
    }

    /// <summary>
    /// A record that does not say it only reads names its worktree and the root it was made under, which were
    /// members of the type before there was another kind and are now its own to require; and it names no step its tree
    /// was brought for, for only the tree of an agent that only reads is ever brought anywhere.
    /// </summary>
    [Theory]
    [InlineData("worktree", "it records no worktree, and an agent whose work is folded has one of its own")]
    [InlineData("worktrees root", "it records no worktrees root, and an agent whose work is folded was made under one")]
    [InlineData("a tree brought for a step", "its work is folded, and it records its tree as brought for 'think'")]
    public async Task ARecordThatWrites_MissingItsWorktreeOrItsRoot_OrNamingAStepItsTreeWasBroughtFor_IsRefused(string what, string why)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var file = kit.Layout.AgentRecordFile("ag");
        var record = kit.Record("ag");
        var text = File.ReadAllText(file);

        File.WriteAllText(file, what switch
        {
            "worktree" => text.Replace($"  \"worktree\": \"{record.Worktree}\",\n", string.Empty, StringComparison.Ordinal),
            "a tree brought for a step" => text.Replace("{", "{\n  \"readiedFor\": { \"instance\": \"think\", \"attempt\": 1 },", StringComparison.Ordinal),
            _ => text.Replace($"  \"worktreesRoot\": \"{record.WorktreesRoot}\",\n", string.Empty, StringComparison.Ordinal),
        });

        Assert.NotEqual(text, File.ReadAllText(file));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(why, refused.Message);
    }

    /// <summary>
    /// A record copied from another agent's directory names that agent, and is refused where it is kept: every command
    /// on it acts on the name its record gives, and would act on the other agent.
    /// </summary>
    [Fact]
    public async Task ARecordCopiedFromAnotherAgent_IsRefused_AndNothingActsOnIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        OrchestrationKit.Write(kit.Layout.AgentDirectory("a2"), "agent.json", File.ReadAllText(kit.Layout.AgentRecordFile("a1")));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("a2", apply: true, discard: true));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("it names agent 'a1' of 'o1', and it is kept as 'a2' of 'o1'", refused.Message);
        Assert.Equal(AgentStates.Live, kit.Record("a1").State);
    }

    /// <summary>A seed naming a path with no digest, or an item that is null, is refused: a fold subtracting a seed read as best it can be subtracts the wrong set.</summary>
    [Theory]
    [InlineData("{\n  \"seededAt\": \"2026-09-29T00:00:00+00:00\",\n  \"empty\": false,\n  \"paths\": { \"a.txt\": null }\n}\n")]
    [InlineData("{\n  \"seededAt\": \"2026-09-29T00:00:00+00:00\",\n  \"empty\": false,\n  \"paths\": {},\n  \"absent\": [ null ]\n}\n")]
    [InlineData("{\n  \"seededAt\": \"2026-09-29T00:00:00+00:00\",\n  \"empty\": false,\n  \"paths\": {},\n  \"absent\": [ \"../outside\" ]\n}\n")]
    public async Task ASeedThatDoesNotRead_IsRefused(string seed)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        File.WriteAllText(kit.Layout.SeedFile("ag"), seed);

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(kit.Layout.SeedFile("ag"), refused.Message);
    }

    /// <summary>
    /// A record of the rows an agent's folds applied that names a row twice, or declares one with a status or a priority
    /// that does not read, is refused naming its file: every row it records was one the registries took.
    /// </summary>
    [Theory]
    [InlineData("bogus", "P2", "D-AREA-TOPIC-TWO")]
    [InlineData("open", "P9", "D-AREA-TOPIC-TWO")]
    [InlineData("open", "P2", "D-AREA-TOPIC-ONE")]
    public async Task AnAppliedRowsRecordThatDoesNotRead_IsRefused_NamingItsFile(string status, string priority, string second)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var file = kit.Layout.AppliedRowsFile("ag");

        string Record(string status, string priority, string second)
            => "{\n  \"rows\": [\n"
                + "    { \"id\": \"D-AREA-TOPIC-ONE\", \"status\": \"open\", \"trigger\": \"t\", \"closingWork\": \"c\", \"crossRefs\": \"r\", \"priority\": \"P2\" },\n"
                + $"    {{ \"id\": \"{second}\", \"status\": \"{status}\", \"trigger\": \"t\", \"closingWork\": \"c\", \"crossRefs\": \"r\", \"priority\": \"{priority}\" }}\n"
                + "  ]\n}\n";

        File.WriteAllText(file, Record("closed", "P3", "D-AREA-TOPIC-TWO"));
        Assert.Equal(2, kit.Harness.OrchestrationStore.ReadAppliedRows(kit.Layout, "ag")!.Rows.Count);

        File.WriteAllText(file, Record(status, priority, second));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAppliedRows(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(file, refused.Message);
    }

    /// <summary>
    /// The run's repository map is made once: two steps that start together and both find none take the map's section in
    /// turn, and the second reads the map the first kept rather than make one of its own - so both are given the same
    /// bytes, the prefix a client caches. What it was made from is kept before it, so a map is never kept without it.
    /// </summary>
    [Fact]
    public void TwoStepsThatFindNoMap_KeepOne_TheSecondReadingTheFirsts()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        Exception? whileMaking = null;
        var secondMade = 0;

        // While the first makes its map, the map's section is held: another's take of it - another process's, here
        // another thread's - is refused at once, so no second map is made beside it.
        var first = harness.OrchestrationStore.MapOnce(layout, reads: null, () =>
        {
            // A thread of its own, never this one: a machine-wide section is the thread's that took it, taken again freely.
            var other = new Thread(() => whileMaking = Record.Exception(() => MachineWideFile.Update(layout.GraphMapFile, TimeSpan.Zero, () => 0)));
            other.Start();
            other.Join();
            return (["the first map"], new System.Text.Json.Nodes.JsonObject { ["by"] = "first" });
        }, Token);

        // The second, under the section after it, reads the map the first kept and makes none.
        var second = harness.OrchestrationStore.MapOnce(layout, reads: null, () =>
        {
            secondMade++;
            return (["the second map"], new System.Text.Json.Nodes.JsonObject { ["by"] = "second" });
        }, Token);

        Assert.Equal(HarnessExit.Refused, Assert.IsType<HarnessException>(whileMaking).ExitCode);
        Assert.Equal(("the first map", "the first map", 1, 0), (first.Map, second.Map, first.Pages, secondMade));
        Assert.Equal("the first map", File.ReadAllText(layout.GraphMapFile));
        Assert.Equal("""{"by":"first"}""", System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(layout.GraphMapMetaFileOf(reads: null)))!.ToJsonString());

        // Steps whose read rules differ keep a map each, beside the run's.
        Assert.Equal("a narrowed map", harness.OrchestrationStore.MapOnce(layout, "0123456789abcdef", () => (["a narrowed map"], new System.Text.Json.Nodes.JsonObject()), Token).Map);
        Assert.Equal("a narrowed map", File.ReadAllText(Path.Combine(layout.GraphDirectory, "map-0123456789abcdef.md")));
        Assert.Null(harness.OrchestrationStore.MapOnce(layout, "fedcba9876543210", () => null, Token).Map);
    }

    /// <summary>
    /// A map of several pages is kept with every one of them, its first page last: what it was made from first, as the
    /// maker made it, then the pages after the first, then the first - so a map.md that is there says its pages are, and
    /// no step reads a map whose rest is missing. The count comes back with it, read from the first page's own last line
    /// where the map was kept.
    /// </summary>
    [Fact]
    public void AMapOfSeveralPages_IsKeptWithItsPages_TheFirstPageLast()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var written = new List<string>();
        var store = new OrchestrationStore(new WritingFileSystem(harness.FileSystem, written), harness.Output);

        var made = store.MapOnce(layout, reads: null, () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject { ["by"] = "one" }), Token);

        Assert.Equal((FirstMapPage, 3), (made.Map, made.Pages));
        Assert.Equal(
            [layout.GraphMapMetaFileOf(reads: null), layout.GraphMapPageFileOf(reads: null, 2), layout.GraphMapPageFileOf(reads: null, 3), layout.GraphMapFileOf(reads: null)],
            written);
        Assert.Equal("the second page", File.ReadAllText(layout.GraphMapPageFileOf(reads: null, 2)));
        Assert.Equal("the third page", File.ReadAllText(layout.GraphMapPageFileOf(reads: null, 3)));
        Assert.Equal("""{"by":"one"}""", System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(layout.GraphMapMetaFileOf(reads: null)))!.ToJsonString());

        // A step after reads the first page as it is, and its count from that page.
        var again = store.MapOnce(layout, reads: null, () => throw new InvalidOperationException("the map was made again"), Token);

        Assert.Equal((FirstMapPage, 3), (again.Map, again.Pages));
    }

    /// <summary>
    /// A kept map's count is the one its first page tells every step, never another record's: what the map was made
    /// from, damaged or gone, leaves a step offered every page it is told there is - where a count read from that record
    /// would offer one page to a step told of three, which then asks for the rest and is refused.
    /// </summary>
    [Fact]
    public void AKeptMapsCount_IsTheOneItsFirstPageTells_WhateverBecameOfWhatItWasMadeFrom()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");

        _ = harness.OrchestrationStore.MapOnce(layout, reads: null, () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject()), Token);
        File.WriteAllText(layout.GraphMapMetaFileOf(reads: null), "{ not a record");

        var damaged = harness.OrchestrationStore.MapOnce(layout, reads: null, () => throw new InvalidOperationException("the map was made again"), Token);
        File.Delete(layout.GraphMapMetaFileOf(reads: null));
        var gone = harness.OrchestrationStore.MapOnce(layout, reads: null, () => throw new InvalidOperationException("the map was made again"), Token);

        Assert.Equal((FirstMapPage, 3), (damaged.Map, damaged.Pages));
        Assert.Equal((FirstMapPage, 3), (gone.Map, gone.Pages));
    }

    /// <summary>
    /// A page of a kept map is read by the one reader beside its writer, for the run's steps and a side-task's alike: a
    /// page from where it is kept, with the map's count; one past the last with no text, which the tool refuses with the
    /// range; and one the disk will not give back said with why, never thrown, for the map is a cache.
    /// </summary>
    [Fact]
    public void AKeptMapsPage_IsReadWhereItIsKept_APagePastTheLastHasNone_AndOneTheDiskWillNotGiveIsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var store = harness.OrchestrationStore;
        var (_, pages) = store.MapOnce(layout, "0123456789abcdef", () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject()), Token);

        File.Delete(layout.GraphMapPageFileOf("0123456789abcdef", 3));
        var lost = store.MapPage(layout, "0123456789abcdef", pages, 3);

        Assert.Equal(new GraphMapPage(3, FirstMapPage), store.MapPage(layout, "0123456789abcdef", pages, 1));
        Assert.Equal(new GraphMapPage(3, "the second page"), store.MapPage(layout, "0123456789abcdef", pages, 2));
        Assert.Equal(new GraphMapPage(3, null), store.MapPage(layout, "0123456789abcdef", pages, 4));
        Assert.Equal((0, (string?)null), (lost.Pages, lost.Text));
        Assert.False(string.IsNullOrWhiteSpace(lost.Why), "a page the disk would not give back was not said");
        Assert.False(lost.Why!.EndsWith('.'), lost.Why);
    }

    /// <summary>A map's first page of three, as the map writes it: its lines, then its last line naming the pages.</summary>
    private const string FirstMapPage = "at commit abc, 3 files and 9 declarations: the graph tool answers for the tree as it is now\n"
        + "map page 1 of 3 · the rest is on the pages after it, which a step whose graph is tools asks the graph for";

    /// <summary>A file system that notes each atomic write's path as it lands, around the real one.</summary>
    private sealed class WritingFileSystem(DssHarness.Core.FileSystem.IFileSystem inner, List<string> written) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write)
        {
            written.Add(path);
            base.WriteAtomic(path, write);
        }
    }

    /// <summary>A front end's sink of events, keeping each as it is given.</summary>
    private sealed class RecordingSink : IRunEvents
    {
        public List<RunEvent> Seen { get; } = [];

        public void Emit(RunEvent @event) => Seen.Add(@event);
    }
}
