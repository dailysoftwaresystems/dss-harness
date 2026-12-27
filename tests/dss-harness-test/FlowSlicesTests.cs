using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Runs;
using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>Which slices of a run are at work, and what list_slices says of them to another slice's agent.</summary>
public sealed class FlowSlicesTests
{
    private const string Mine = ItemSteps.One;

    private const string Other = ItemSteps.Two;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int minute, int second = 0) => new(2026, 12, 22, 10, minute, second, TimeSpan.Zero);

    /// <summary>
    /// Each work item's standing is read from its steps: at work where one runs or is to run, paused where its agent is paused
    /// a step waits for a person or an older issue stopped one, and none runs, over once it ended, and not begun where it is planned alone or nothing of it
    /// started. Those at work and paused are the ones under way.
    /// </summary>
    [Fact]
    public void ASlicesStanding_IsReadFromItsSteps()
    {
        const string Asking = "rounds#1.items[2]";
        const string Ended = "rounds#1.items[3]";
        const string Waiting = "rounds#1.items[4]";
        const string Between = "rounds#1.items[5]";
        const string Stopped = "rounds#1.items[6]";
        var flow = Flow(
            new FlowStepRecord("check", "check", Group: false, nameof(FlowInstanceState.Done), 1, 1, [], [], "validate-plan", Output: JsonNode.Parse("""{"items":[{"name":"lexer"},{"name":"docs","ownedPaths":["docs"]}]}""")),
            Group(Mine, "lexer", """["src/lexer.c","src/lexer.h"]"""),
            Step($"{Mine}.implement", "reason", nameof(FlowInstanceState.Running), 2),
            Group(Other, "parser"),
            Step($"{Other}.agent", "create-agent", nameof(FlowInstanceState.Done), 1) with { WaitsOn = ["the issue 'a hole' (triage)"], Made = "a2" },
            Group(Asking, "printer"),
            Step($"{Asking}.implement", "reason", nameof(FlowInstanceState.Paused), 2),
            Group(Ended, "reader", state: nameof(FlowInstanceState.Done)),
            Step($"{Ended}.implement", "reason", nameof(FlowInstanceState.Done), 1),
            Group(Waiting, "writer", state: nameof(FlowInstanceState.NotStarted)),
            Group(Between, "linker"),
            Step($"{Between}.implement", "reason", nameof(FlowInstanceState.Done), 1),
            Group(Stopped, "loader"),
            Step($"{Stopped}.look", "reason", nameof(FlowInstanceState.Done), 1) with { WaitsOn = ["the issue 'a hole' (triage), which stops it"] });

        var slices = FlowSlices.Of(flow, FlowItems.Of(flow));

        Assert.Equal(
            [
                ("lexer", FlowSliceStanding.AtWork), ("parser", FlowSliceStanding.Paused), ("printer", FlowSliceStanding.Paused), ("reader", FlowSliceStanding.Over),
                ("writer", FlowSliceStanding.NotBegun), ("linker", FlowSliceStanding.AtWork), ("loader", FlowSliceStanding.Paused), ("docs", FlowSliceStanding.NotBegun),
            ],
            slices.All.Select(slice => (slice.Name, slice.Standing)));
        Assert.Equal(["lexer", "parser", "printer", "linker", "loader"], slices.UnderWay.Select(slice => slice.Name));
        Assert.Equal(["src/lexer.c", "src/lexer.h"], slices.All[0].Owns);
        Assert.Equal("Builds the lexer", slices.All[0].Aim);
        Assert.Equal([$"{Mine}.implement"], slices.All[0].Now.Select(step => step.Record.Instance));
        Assert.Equal(["docs"], slices.All[^1].Owns);
        Assert.Same(slices.All[1], slices.Holding($"{Other}.agent"));
        Assert.Null(slices.Holding("check"));
        Assert.Same(slices.All[3], slices.Find("reader").Slice);
        Assert.Equal("slice 'pars' is the whole name of no work item of run 'o1': give a name whole, 'parser'", slices.Find("pars").Refusal);
    }

    /// <summary>
    /// An agent is told of every other slice at work, never its own: what it is to deliver, each step with how long it has run
    /// and the first line of what its agent said last, the paths it owns, and each file it changed itself, folded or not - never
    /// what the main tree handed its worktree. A look writes nothing of the run.
    /// </summary>
    [Fact]
    public async Task TheLook_TellsEveryOtherSlice_ItsStep_ItsAgentsLastWords_AndItsOwnFiles_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "another's, not committed\n");
        var steps = new ItemSteps(kit);
        OrchestrationKit.Write(await steps.AgentAsync(Mine, "a1"), "mine.txt", "mine\n");
        var worktree = await steps.AgentAsync(Other, "a2");
        OrchestrationKit.Write(worktree, "src/parser.cs", "class Parser { }\n");
        OrchestrationKit.Write(worktree, "back.txt", "to go\n");
        await steps.FoldAsync($"{Other}.fold", "a2");
        OrchestrationKit.Write(worktree, "a.txt", "one\ntwo\n");
        File.Delete(Path.Combine(worktree, "back.txt"));
        var implement = $"{Other}.implement";
        FlowStepRecord[] both =
        [
            Group(Mine, "lexer"),
            ItemSteps.Making($"{Mine}.agent", "a1"),
            Step($"{Mine}.implement", "reason", nameof(FlowInstanceState.Running), 2) with { Agent = "a1" },
            Group(Other, "parser", """["src/parser.cs","a.txt"]"""),
            ItemSteps.Making($"{Other}.agent", "a2"),
            Step(implement, "reason", nameof(FlowInstanceState.Running), 2) with { Agent = "a2" },
        ];
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, Flow(both));
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, new RunOwner(kit.Harness.Identity.CurrentMachine, kit.Harness.Identity.CurrentId, At(0), kit.Harness.Identity.Current));

        using (var stream = StoredStream.Open(kit.Harness.FileSystem, kit.Layout.InstanceDirectory(kit.Harness.FileSystem, implement, "a2"), new Masking()))
        {
            await stream.EmitAsync(new RunStarted(1) { At = At(2) });
            await stream.EmitAsync(new AssistantMessage("\nI moved Token into parser.h.\nNext, its tests.", []) { At = At(7, 30) });
        }

        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var before = Files(temp.Path);

        Assert.Equal(
            [
                "parser (at work): Builds the parser",
                $"  step {implement}: running for 6m00s",
                "    last said 30s ago: I moved Token into parser.h. (and 1 line(s) more: harness_read, read-orchestrator-state, this step)",
                "  owns: src/parser.cs, a.txt",
                "  changed so far: a.txt (changed), src/parser.cs (added)",
            ],
            await Look(kit.Harness, new ManualClock(At(8))).LinesAsync(steps.Place(), context, $"{Mine}.implement", Token));
        Assert.Equal(before, Files(temp.Path));

        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, Flow(both[..3]));
        Assert.Equal(["no other slice is at work"], await Look(kit.Harness, new ManualClock(At(8))).LinesAsync(steps.Place(), context, $"{Mine}.implement", Token));
    }

    /// <summary>
    /// A file put back after a fold to what the commit held is no change, whatever each weighing named its content by; one whose
    /// sides the graph could not compare as it was folded is changed and no doubt, for its name is known; and what the run recorded of
    /// a step no agent talks in is never said as an agent's words.
    /// </summary>
    [Fact]
    public async Task AFilePutBack_IsNoChange_AFoldedOneNotCompared_IsNoDoubt_AndTheRunsWords_AreNotAnAgents()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.cs", "class B { }\n");
        await kit.Harness.CommitAllAsync(kit.Main, "b", Token);
        var steps = new ItemSteps(kit);
        var worktree = await steps.AgentAsync(Other, "a2");
        var held = await File.ReadAllTextAsync(Path.Combine(worktree, "a.txt"), Token);
        OrchestrationKit.Write(worktree, "a.txt", "one\ntwo\n");
        await File.WriteAllBytesAsync(Path.Combine(worktree, "b.cs"), [0, 1, 2, 0], Token);
        await steps.FoldAsync($"{Other}.fold", "a2");
        Assert.Equal("b.cs", Assert.Single(kit.Harness.OrchestrationStore.ReadOwnChanges(kit.Layout, "f1")!.Doubts).Path);
        OrchestrationKit.Write(worktree, "a.txt", held);
        kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, Flow(
            Group(Mine, "lexer"),
            Group(Other, "parser"),
            ItemSteps.Making($"{Other}.agent", "a2"),
            Step($"{Other}.verify", "test", nameof(FlowInstanceState.Running), 2)));
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, new RunOwner(kit.Harness.Identity.CurrentMachine, kit.Harness.Identity.CurrentId, At(0), kit.Harness.Identity.Current));

        using (var events = FlowEventLog.Open(kit.Harness.FileSystem, kit.Layout.EventsFile, ([], null)))
        {
            _ = events.Append(At(7), FlowChangeKind.Step, 1, $"{Other}.verify", "verify", attempt: 1, detail: "waits for memory");
        }


        var lines = await Look(kit.Harness, new ManualClock(At(8))).LinesAsync(steps.Place(), await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), Mine, Token);

        Assert.Equal(["  changed so far: b.cs (changed)"], lines.Where(line => line.StartsWith("  changed", StringComparison.Ordinal) || line.StartsWith("  not told", StringComparison.Ordinal)));
        Assert.Contains("    the run last recorded 1m00s ago: waits for memory", lines);
    }

    /// <summary>The look over the runs of <paramref name="harness"/>.</summary>
    internal static FlowSliceLook Look(HarnessFactory harness, TimeProvider clock)
    {
        var runs = new RunStates(harness.FileSystem, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity), harness.Identity, clock);

        return new FlowSliceLook(harness.OrchestrationStore, harness.Identity, new FlowStepStates(harness.FileSystem, harness.OrchestrationStore, runs), harness.ItemChanges, clock);
    }

    private static FlowStepRecord Group(string item, string name, string owned = "[]", string state = nameof(FlowInstanceState.Running))
        => ItemSteps.Group(item, name, carriesOn: item) with
        {
            State = state,
            Item = JsonNode.Parse($$"""{"name":"{{name}}","title":"Builds the {{name}}","ownedPaths":{{owned}}}"""),
        };

    private static FlowStepRecord Step(string instance, string type, string state, int started)
        => new(instance, instance.Split('.')[^1], Group: false, state, 1, 1, [], [], type, At(started), state == nameof(FlowInstanceState.Done) ? At(started + 1) : null) { AttemptBegan = started };

    private static FlowFile Flow(params FlowStepRecord[] steps)
        => new(1, OrchestrationKit.Orchestrator, "flow", "digest", new Dictionary<string, string>(StringComparer.Ordinal), nameof(FlowRunStatus.Running), new FlowBudgetRecord(0, 0, 0), 0, [.. steps], [], At(0));

    /// <summary>Every file below <paramref name="directory"/>, with its length and when it was written.</summary>
    private static IReadOnlyList<(string File, long Length, DateTime Written)> Files(string directory)
        => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => new FileInfo(file)).Select(file => (file.FullName, file.Length, file.LastWriteTimeUtc))];
}
