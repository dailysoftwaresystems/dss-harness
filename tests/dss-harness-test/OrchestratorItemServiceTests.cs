using System.Diagnostics;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

/// <summary>What read-orchestrator-state --item shows a person of one work item: what it is to do, what its agents say, as they work, and its code so far.</summary>
public sealed class OrchestratorItemServiceTests
{
    private const string Item = ItemSteps.One;

    private const string Implement = $"{Item}.implement";

    private const string Review = $"{Item}.review";

    private const string Disagree = "to have it done another way: amend-orchestrator-request o1 \"<what to do instead>\" --item \"Parser\"";

    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: made
            type: create-agent
            agent: worker.md
          - name: fold
            type: fold
            of: made
        """);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int minute, int second = 0) => new(2026, 12, 22, 10, minute, second, TimeSpan.Zero);

    /// <summary>
    /// The item says what it was planned to do, its steps in the order they began - a repair raised late before a step made
    /// early -, those never begun named together, and each file it changed itself with where the change is: what it folded and
    /// what its worktree holds, never what the main tree handed it. Nothing of the run, the worktree or its git directory is
    /// written.
    /// </summary>
    [Fact]
    public async Task AnItem_SaysItsPlan_ItsSteps_AndTheFilesItChangedItself_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "b.txt", "another's, not committed\n");
        var worktree = await ReadyAsync(kit);
        OrchestrationKit.Write(worktree, "src/parser.cs", "class Parser { }\n");
        await new ItemSteps(kit).FoldAsync($"{Item}.fold", "a1");
        OrchestrationKit.Write(worktree, "a.txt", "one\ntwo\n");
        WriteFlow(kit, StepsOf());
        var before = Files(temp.Path);

        var read = await ReadAsync(kit, new OrchestratorItemAsk("Parser"));

        Assert.Equal((HarnessExit.Success, "work item 'Parser' of run 'o1'"), (read.ExitCode, read.Message));
        Assert.Equal(
            [
                $"work item 'Parser' ({Item}) of run 'o1': running; the run is running, no engine",
                "planned:",
                "  name: Parser",
                "  instructions: Read each line.",
                "    Keep the last.",
                "  ownedPaths:",
                "    - src",
                "steps:",
                $"  {Item}.agent: done after 1m00s, create-agent",
                $"  {Implement}: done after 4m00s, reason, agent a1, which writes its code",
                $"  {Item}.mend: running, reason, agent a1, which writes its code",
                $"  {Review}: notstarted, reason, agent a2, waits for mend",
                $"  never begun: {Item}.redo (skipped)",
                "changed: 2 file(s)",
                "  changed a.txt (in the worktree of agent a1)",
                "  added src/parser.cs (in the main tree, by f1)",
                "what its agents say: read-orchestrator-state o1 --item \"Parser\" --transcript --follow",
                "its code: read-orchestrator-state o1 --item \"Parser\" --diff",
                Disagree,
            ],
            read.Data);
        Assert.Equal(before, Files(temp.Path));

        var item = Document(await ReadAsync(kit, new OrchestratorItemAsk(Item), json: true));
        Assert.Equal(
            ["name", "instance", "state", "ended", "folded", "planned", "agents", "steps", "files", "dropped", "untold", "transcript", "diff"],
            item.AsObject().Select(member => member.Key));
        Assert.Equal(("Parser", Item, "Running", false), ((string?)item["name"], (string?)item["instance"], (string?)item["state"], (bool)item["ended"]!));
        Assert.Equal(["a1"], item["agents"]!.AsArray().Select(agent => (string?)agent));
        Assert.Equal("""[{"path":"a.txt","change":"changed","agent":"a1","fold":null},{"path":"src/parser.cs","change":"added","agent":"a1","fold":"f1"}]""", item["files"]!.ToJsonString());
    }

    /// <summary>
    /// An item an older issue stopped says so of the step, done though it is, and that its agent is paused and what for: never of the
    /// step that made the agent, done long ago, that it waits itself. The same words the run's state says of each.
    /// </summary>
    /// <param name="waits">What the stopped step waits for.</param>
    [Theory]
    [InlineData("the issue 'a hole in the parser' (triage), which stops it")]
    [InlineData("the run to go on past the issue 'a hole in the parser' (triage), which stopped it")]
    public async Task AnItemAnOlderIssueStopped_SaysWhatItsStepWaitsFor_AndThatItsAgentIsPaused(string waits)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        var steps = StepsOf().Select(step => step.Instance switch
        {
            Implement => step with { WaitsOn = [waits] },
            $"{Item}.agent" => step with { WaitsOn = [FlowWaits.GoOn(Implement, waits)] },
            _ => step,
        }).ToArray();
        WriteFlow(kit, steps);

        var read = await ReadAsync(kit, new OrchestratorItemAsk("Parser"));

        Assert.Equal(
            [
                $"  {Item}.agent: done after 1m00s, create-agent, its agent is paused and waits for '{Implement}' to go on, which waits for {waits}",
                $"  {Implement}: done after 4m00s, reason, agent a1, which writes its code, waits for {waits}",
            ],
            read.Data.Where(line => line.Contains(".agent:", StringComparison.Ordinal) || line.Contains(".implement:", StringComparison.Ordinal)));
    }

    /// <summary>
    /// An item is named whole: a part of a name, and one several items have, are refused with the names to choose from, an
    /// instance's spelling tells two alike apart, and one planned that has not begun is found by its name.
    /// </summary>
    [Fact]
    public void AnItem_IsNamedWhole_AndRefusedWithTheNamesToChooseFrom()
    {
        var flow = Flow(
        [
            Group(Item, "Parser"),
            Group(ItemSteps.Two, "Parser tests"),
            Group("remedies[0]", "Parser tests"),
            new FlowStepRecord("check", "check", Group: false, nameof(FlowInstanceState.Done), 1, 1, [], [], "validate-plan", Output: JsonNode.Parse("""{"items":[{"name":"Parser"},{"name":"Docs"}]}""")),
        ]);
        var named = FlowNamedItems.Of(flow, FlowItems.Of(flow));

        Assert.Equal((Item, "Parser"), (named.Find("Parser").Item!.Item, named.Find(Item).Item!.Asked));
        Assert.Equal(("remedies[0]", "remedies[0]"), (named.Find("remedies[0]").Item!.Item, named.Find("remedies[0]").Item!.Asked));
        Assert.Equal((null, "Docs"), (named.Find("Docs").Item!.Item, named.Find("Docs").Item!.Spelling));
        Assert.Equal($"--item 'Parser tests' names 2 work item(s) of run 'o1': name one by its instance, '{ItemSteps.Two}' or 'remedies[0]'", named.Find("Parser tests").Refusal);
        Assert.Equal("--item 'pars' is the whole name of no work item of run 'o1': give a name whole, 'Parser', 'Parser tests' or 'Parser tests'", named.Find("pars").Refusal);
        Assert.Equal("--item names 'Lexer', a work item run 'o1' does not hold: it holds 'Parser', 'Parser tests', 'Parser tests' and 'Docs'", named.Find("Lexer").Refusal);
        Assert.Equal("--item names 'x', a work item run 'o1' does not hold: it holds none yet", new FlowNamedItems("o1", []).Find("x").Refusal);
    }

    /// <summary>Each option that asks something else than one thing of one item is a usage error, told before anything is read.</summary>
    [Fact]
    public async Task WhatAsksTwoThings_OrNone_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        (OrchestratorItemAsk Ask, bool Json, string Why)[] wrong =
        [
            (new(null) { Diff = true }, false, "--diff is of one work item: name it with --item"),
            (new(null) { Transcript = true, Follow = true }, false, "--transcript is of one work item: name it with --item"),
            (new("p") { OfTheRun = ["--steps", "--raw"] }, false, "--item shows one work item, and --steps is of the whole run: give one of them"),
            (new("p") { Transcript = true, Diff = true }, false, "--transcript asks for what a work item's agents say and --diff for its code: give one of them"),
            (new("p") { Follow = true }, false, "--follow goes on with a transcript: give it with --transcript"),
            (new("p") { Transcript = true, Follow = true }, true, "--follow tells a person each line as it is written, and --json answers one document: read a transcript on with --from instead"),
            (new("p") { Transcript = true, Follow = true, Lines = 3 }, false, "--follow tells every line, and --lines a part of them: give one of them"),
            (new("p") { Lines = 3 }, false, "--from and --lines are of a work item's transcript or its diff: give them with --transcript or --diff"),
            (new("p") { Diff = true, Lines = 0 }, false, "--lines takes 1 or more"),
        ];

        foreach (var (ask, json, why) in wrong)
        {
            var read = await ReadAsync(kit, ask, json);
            Assert.Equal((HarnessExit.UsageError, why), (read.ExitCode, read.Message));
        }
    }

    /// <summary>
    /// A transcript tells every client's stream alike, as each was stored by a run: what the agent said and thought, each call
    /// as one line named as the runtime names it, each edit with its file, a call cut off, and the answer a client gives as no
    /// message of its own from the step's record - once.
    /// </summary>
    [Theory]
    [InlineData("claude-api", "", "")]
    [InlineData("claude-code", "mcp__dssharness__", "")]
    [InlineData("glm", "", """{"summary":"Done."}""")]
    public async Task ATranscript_TellsEveryClientsStreamAlike(string client, string prefix, string answered)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        WriteFlow(kit, [Group(Item, "Parser"), Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1", Output = JsonNode.Parse("""{"summary":"Done."}""") }]);
        Stored(
            kit,
            """{"kind":"runStarted","attempt":1,"at":"2026-12-22T10:02:00.1+00:00","seq":1}""",
            $$"""{"kind":"sessionStarted","client":"{{client}}","model":"m-1","systemPromptHash":"b6","tools":["{{prefix}}view_file"],"skills":[],"handedConversation":false,"provider":"p","effort":"low","at":"2026-12-22T10:02:01+00:00","seq":2}""",
            """{"kind":"messageSent","text":"Build it.\nAll of it.","which":"FirstPrompt","at":"2026-12-22T10:02:01+00:00","seq":3}""",
            """{"kind":"turnStarted","turn":1,"at":"2026-12-22T10:02:01+00:00","seq":4}""",
            $$"""{"kind":"toolCallStarted","id":"t1","tool":"{{prefix}}view_file","runner":"Harness","at":"2026-12-22T10:02:02+00:00","seq":5}""",
            $$"""{"kind":"assistantMessage","text":"I read it first.\nThen I write.","calls":[{"id":"t1","name":"{{prefix}}view_file"},{"id":"t2","name":"{{prefix}}replace_in_file"},{"id":"t3","name":"{{prefix}}create_file"},{"id":"t4","name":"{{prefix}}search_files"}],"thinking":"What does it hold?\n\n","at":"2026-12-22T10:02:02+00:00","seq":6}""",
            """{"kind":"toolCallFinished","id":"t1","ok":true,"duration":"00:00:00.2400000","input":"{\"path\": \"a.txt\"}","result":"one\ntwo","ran":true,"at":"2026-12-22T10:02:03+00:00","seq":7}""",
            """{"kind":"toolCallFinished","id":"t2","ok":true,"duration":"00:00:01.2000000","input":"{\"path\":\"a.txt\",\"old_string\":\"one\",\"new_string\":\"1\"}","result":"edited 'a.txt': 2 line(s) now","ran":true,"at":"2026-12-22T10:02:04+00:00","seq":8}""",
            """{"kind":"toolCallFinished","id":"t3","ok":false,"duration":"00:00:00.0100000","input":"{\"path\":\".git/x\",\"content\":\"\"}","result":"'.git/x' is git's own\nand more","ran":false,"at":"2026-12-22T10:02:05+00:00","seq":9}""",
            """{"kind":"usageReported","turn":{"inputTokens":1,"outputTokens":1,"cacheReadTokens":0,"cacheWriteTokens":0,"cacheWrite1hTokens":0,"searches":0},"cumulative":{"inputTokens":1,"outputTokens":1,"cacheReadTokens":0,"cacheWriteTokens":0,"cacheWrite1hTokens":0,"searches":0},"at":"2026-12-22T10:02:05+00:00","seq":10}""",
            answered.Length == 0 ? "no event" : $$"""{"kind":"assistantMessage","text":{{JsonValue.Create(answered).ToJsonString()}},"calls":[],"at":"2026-12-22T10:02:06+00:00","seq":11}""",
            """{"kind":"runFinished","status":"Completed","turns":1,"at":"2026-12-22T10:02:07+00:00","seq":12}""");

        var read = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true });

        string[] answer = ["  answered:", "    summary: Done."];
        Assert.Equal(
            [
                string.Empty,
                $"{Implement} (reason, visit 1, agent a1, which writes its code)",
                $"  note: works on m-1 by {client}, effort low",
                "  told: its task, 2 line(s)",
                "  thinking: What does it hold?",
                "  I read it first.",
                "    Then I write.",
                "  call: view_file {\"path\":\"a.txt\"} - 2 lines (0.2s)",
                "  edit: replace_in_file a.txt - edited 'a.txt': 2 line(s) now (1.2s)",
                "  call: create_file .git/x - refused: '.git/x' is git's own (0.0s)",
                .. answered.Length == 0 ? read.Data.Where(line => line.StartsWith("  note: line 11 of its stream is no event: ", StringComparison.Ordinal)) : answer,
                "  note: search_files was cut off before it answered",
                .. answered.Length == 0 ? answer : [],
                "  ended: done after 4m00s",
                Disagree,
            ],
            read.Data);
        Assert.Single(read.Data, "  answered:");

        var told = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true }, json: true))["transcript"]!["told"]!.AsArray();
        var edit = Assert.Single(told, one => (string?)one!["kind"] == "edit")!;
        Assert.Equal(
            """{"kind":"edit","step":"rounds#1.items[0].implement","at":"2026-12-22 10:02:04","text":"replace_in_file a.txt - edited 'a.txt': 2 line(s) now (1.2s)","call":{"id":"t2","tool":"replace_in_file","ok":true,"seconds":1.2,"input":{"path":"a.txt","old_string":"one","new_string":"1"},"result":"edited 'a.txt': 2 line(s) now","paths":["a.txt"]},"progress":null}""",
            edit.ToJsonString().Replace("\\u0027", "'", StringComparison.Ordinal));
    }

    /// <summary>
    /// Read in parts, a transcript says what it says read whole, whatever ends a part - a call answered on a later one than it
    /// was made on keeps its tool -, and a part opens no stream told whole already. The cursor of one item is no place of another's.
    /// </summary>
    [Fact]
    public async Task ATranscriptReadInParts_SaysWhatItSaysWhole_AndReadsNothingTwice()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        FlowStepRecord[] steps =
        [
            Group(Item, "Parser"),
            Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" },
            Step($"{Item}.test", "test", nameof(FlowInstanceState.Done), 2, 6, 7),
            Step(Review, "reason", nameof(FlowInstanceState.Running), 3, 7) with { Agent = "a2" },
            Group(ItemSteps.Two, "Lexer"),
        ];
        WriteFlow(kit, steps);
        await EmitAsync(
            kit,
            Implement,
            "a1",
            new RunStarted(1),
            new AssistantMessage("Reading.", [new AgentToolCall("t", AgentTools.ViewFile)]),
            new ToolCallFinished("t", Ok: true, TimeSpan.FromSeconds(1), """{"path":"a.txt"}""", "one"),
            new RunFinished(AgentRunStatus.Stalled, "it said nothing"),
            new RunStarted(2),
            new AssistantMessage("Again.", []));
        await EmitAsync(kit, Review, "a2", new RunStarted(1), new AssistantMessage("It holds.", []));

        var whole = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true }, json: true);
        var told = new List<string>();
        string? from = null;
        var more = true;

        for (var part = 0; more && part < 30; part++)
        {
            var read = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, Lines = 1, From = from }, json: true))["transcript"]!;
            told.AddRange(read["told"]!.AsArray().Select(one => one!.ToJsonString()));
            (from, more) = ((string?)read["next"], (bool)read["more"]!);
        }

        Assert.False(more);
        Assert.Equal(Document(whole)["transcript"]!["told"]!.AsArray().Select(one => one!.ToJsonString()), told);
        Assert.Contains(told, line => line.Contains("view_file {", StringComparison.Ordinal));
        Assert.Contains(told, line => line.Contains("attempt 2 begins", StringComparison.Ordinal));

        var layout = kit.Harness.OrchestrationStore.ReadStanding(kit.Layout)!.Layout;
        var view = ItemViewReader.Of(Flow(steps), FlowItems.Of(Flow(steps)), Named(steps)).View();
        var counted = new CountingOpens(kit.Harness.FileSystem);
        Assert.Empty(ItemTranscript.Of(counted, layout, Item, from).Read(view.Steps, lines: null).Told);
        Assert.Empty(counted.Reads);

        await EmitAsync(kit, Review, "a2", new AssistantMessage("But for one line.", []));
        var next = ItemTranscript.Of(counted, layout, Item, from).Read(view.Steps, lines: null).Told;
        Assert.Equal("But for one line.", Assert.Single(next).Text);
        Assert.All(counted.Reads, file => Assert.Contains("a2", file, StringComparison.Ordinal));

        var other = await ReadAsync(kit, new OrchestratorItemAsk("Lexer") { Transcript = true, From = from });
        Assert.Equal((HarnessExit.UsageError, $"'{from}' is no place in this work item's transcript: give the 'next' an earlier reading of it answered."), (other.ExitCode, other.Message));
    }

    /// <summary>
    /// A place in the transcript or the diff of another run is none of this one's, though both name the item alike and both told
    /// it whole: here the run deleted, and made again under its name.
    /// </summary>
    [Fact]
    public async Task APlaceInAnotherRunsTranscriptOrDiff_IsNoneOfThisOnes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await ReadyAsync(kit);
        OrchestrationKit.Write(worktree, "new.txt", "first\n");
        WriteFlow(kit, [Group(Item, "Parser"), Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" }]);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new AssistantMessage("Reading.", []));
        var transcript = (string)Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true }, json: true))["transcript"]!["next"]!;
        var diff = (string)Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true }, json: true))["diff"]!["next"]!;

        var store = kit.Harness.OrchestrationStore;
        var record = store.ReadOrchestrator(kit.Layout)!;
        store.WriteOrchestrator(kit.Layout, record with { CreatedAt = record.CreatedAt.AddSeconds(1) });

        var told = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, From = transcript });
        var shown = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, From = diff });

        Assert.Equal((HarnessExit.UsageError, $"'{transcript}' is no place in this work item's transcript: give the 'next' an earlier reading of it answered."), (told.ExitCode, told.Message));
        Assert.Equal((HarnessExit.UsageError, NoPlace(diff)), (shown.ExitCode, shown.Message));
    }

    /// <summary>
    /// No control character of what an agent said or thought, of its plan or of a file it wrote reaches the terminal, told whole
    /// or followed: each stands as its escape, a tab as it is; the document holds the words as they were said.
    /// </summary>
    [Fact]
    public async Task AControlCharacterOfAnAgentsWordsOrFiles_IsShownAsItsEscape()
    {
        const string clears = "\u001b[2Jgone\u0007\u009b1A\tby a tab";
        const string shown = "\\u001b[2Jgone\\u0007\\u009b1A\tby a tab";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await ReadyAsync(kit);
        OrchestrationKit.Write(worktree, "new.txt", $"{clears}\n");
        var planned = Group(Item, "Parser") with { State = nameof(FlowInstanceState.Done), Item = new JsonObject { ["name"] = "Parser", ["instructions"] = clears } };
        WriteFlow(kit, [planned, Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" }]);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new AssistantMessage(clears, [], $"{clears}\nand on"));

        var item = await ReadAsync(kit, new OrchestratorItemAsk("Parser"));
        var told = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true });
        var diff = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true });
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: true));
        kit.Harness.StandardOutput.GetStringBuilder().Clear();
        Assert.Equal(HarnessExit.Success, (await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, Follow = true })).ExitCode);

        Assert.Contains($"  instructions: {shown}", item.Data);
        Assert.Contains($"  {shown}", told.Data);
        Assert.Contains($"  thinking: {shown}", told.Data);
        Assert.Contains($"+{shown}", diff.Data);
        Assert.Contains($"  {shown}", Lines(kit));
        Assert.DoesNotContain([.. item.Data, .. told.Data, .. diff.Data, .. Lines(kit)], line => line.Any(character => char.IsControl(character) && character != '\t'));

        var document = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true }, json: true))["transcript"]!["told"]!.AsArray();
        Assert.Contains(document, one => (string?)one!["text"] == clears);
    }

    /// <summary>
    /// A call whose input writes a name twice, as a stream of any release may hold one, is told by the transcript and by its
    /// document, which gives the input as the text it is, for no object holds both. Red where the document is not made of it.
    /// </summary>
    [Fact]
    public async Task ACallWhoseInputWritesANameTwice_IsTold_ItsInputAsItWasWritten()
    {
        const string input = """{"path":"a.txt","path":"b.txt"}""";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        WriteFlow(kit, [Group(Item, "Parser") with { State = nameof(FlowInstanceState.Done) }, Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" }]);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new ToolCallStarted("t", AgentTools.ViewFile, AgentToolRunner.Harness), new ToolCallFinished("t", Ok: false, TimeSpan.FromSeconds(1), input, "refused"));

        var told = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true });
        var document = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true }, json: true))["transcript"]!["told"]!.AsArray();

        Assert.Equal(HarnessExit.Success, told.ExitCode);
        Assert.Equal(input, (string?)Assert.Single(document, one => one!["call"] is not null)!["call"]!["input"]);
    }

    /// <summary>
    /// An agent deleted with nothing folded is said, with what became of its work, in the look at its item and in its diff; what
    /// an item changed, which the choice of its tests reads, holds no doubt of it.
    /// </summary>
    [Fact]
    public async Task AnAgentDeletedWithWorkNotFolded_IsSaid_AndIsNoDoubtOfWhatTheItemChanged()
    {
        const string dropped = "  dropped: agent 'a1' was deleted, and what of its work was not folded went with it";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await ReadyAsync(kit);
        OrchestrationKit.Write(worktree, "new.txt", "first\n");
        WriteFlow(kit, [Group(Item, "Parser"), Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" }]);
        Assert.DoesNotContain(dropped, (await ReadAsync(kit, new OrchestratorItemAsk("Parser"))).Data);

        var deleted = await kit.DeleteAsync("a1", apply: true, discard: true);
        Assert.True(deleted.Succeeded, deleted.Message);

        var item = await ReadAsync(kit, new OrchestratorItemAsk("Parser"));
        var diff = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true });
        var document = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser"), json: true));

        Assert.Equal(["changed: nothing that is kept", dropped], item.Data.SkipWhile(line => !line.StartsWith("changed:", StringComparison.Ordinal)).Take(2));
        Assert.Equal([dropped, Disagree], diff.Data);
        Assert.Equal(("""["a1"]""", "[]"), (document["dropped"]!.ToJsonString(), document["untold"]!.ToJsonString()));
    }

    private static string NoPlace(string from) => $"'{from}' is no place in this diff: give the 'next' an earlier reading of it answered, of the same work item and the same file.";

    /// <summary>
    /// A followed item is told as its agents work - what stood, what a stream gains, a step that begins meanwhile - and the
    /// following ends with it, in success.
    /// </summary>
    [Fact]
    public async Task AFollowedItem_IsToldAsItIsWritten_UntilItEnds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: true));
        var building = Step(Implement, "reason", nameof(FlowInstanceState.Running), 1, 2) with { Agent = "a1" };
        WriteFlow(kit, [Group(Item, "Parser"), building]);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new AssistantMessage("First.", []));

        var following = ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, Follow = true });
        await SaidAsync(kit, following, "  First.");
        await EmitAsync(kit, Implement, "a1", new AssistantMessage("Second.", []));
        await SaidAsync(kit, following, "  Second.");
        Assert.False(following.IsCompleted);

        var built = Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" };
        await EmitAsync(kit, Review, "a2", new RunStarted(1), new AssistantMessage("It holds.", []));
        WriteFlow(kit, [Group(Item, "Parser"), built, Step(Review, "reason", nameof(FlowInstanceState.Running), 3, 7) with { Agent = "a2" }]);
        await SaidAsync(kit, following, "  It holds.");
        WriteFlow(kit, [Group(Item, "Parser") with { State = nameof(FlowInstanceState.Done) }, built, Step(Review, "reason", nameof(FlowInstanceState.Done), 3, 7, 8) with { Agent = "a2" }]);

        var end = await following;

        Assert.Equal((HarnessExit.Success, "work item 'Parser' ended: done"), (end.ExitCode, end.Message));
        Assert.Equal(
            [
                string.Empty,
                $"{Implement} (reason, visit 1, agent a1, which writes its code)",
                "  First.",
                "  Second.",
                "  ended: done after 4m00s",
                string.Empty,
                $"{Review} (reason, visit 1, agent a2)",
                "  It holds.",
                "  ended: done after 1m00s",
            ],
            Lines(kit));
        Assert.Contains($"following work item 'Parser' of run 'o1' (running) until it ends; {Disagree}", kit.Harness.StandardOutput.ToString() + kit.Harness.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// A call with no answer yet is told by how far it is, and again only once it moved a tenth on or does something else,
    /// however often it is looked at; one answered is told as every call is. A transcript read once tells the newest state, as the
    /// event itself in --json, and nothing of a call where no engine stands: what a killed one left is no progress.
    /// </summary>
    [Fact]
    public async Task ACallUnderWay_IsToldByHowFarItIs()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: true));
        FlowStepRecord[] steps = [Group(Item, "Parser"), Step(Implement, "reason", nameof(FlowInstanceState.Running), 1, 2) with { Agent = "a1" }];
        WriteFlow(kit, steps);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new AssistantMessage("Now the tests.", [new AgentToolCall("t", "measure")]));
        var directory = StepDirectory(kit, Implement, "a1");

        void Tests(long done, long seq)
            => CallProgressFile.Write(kit.Harness.FileSystem, directory, new ToolCallProgressed("t", "measure", [new WorkUnderWay("test", "win-x64", "test", done, 400)]) { At = At(4), Seq = seq }, Token);

        Tests(120, 9);
        var following = ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, Follow = true });
        await SaidAsync(kit, following, "  now: measure: win-x64 test: 120 of 400 tests");

        var ask = new OrchestratorItemAsk("Parser") { Transcript = true };
        var progress = Document(await ReadAsync(kit, ask, json: true))["transcript"]!["told"]!.AsArray()[^1]!;
        Assert.Equal(
            """{"kind":"progress","step":"rounds#1.items[0].implement","at":"2026-12-22 10:04:00","text":"measure: win-x64 test: 120 of 400 tests","call":null,"progress":{"kind":"toolCallProgressed","id":"t","tool":"measure","work":[{"doing":"test","of":"win-x64","unit":"test","done":120,"total":400}],"at":"2026-12-22T10:04:00+00:00","seq":9}}""",
            progress.ToJsonString().Replace("\\u002B", "+", StringComparison.Ordinal));

        Tests(159, 10);
        Tests(160, 11);
        await SaidAsync(kit, following, "  now: measure: win-x64 test: 160 of 400 tests");
        await EmitAsync(kit, Implement, "a1", new ToolCallFinished("t", Ok: true, TimeSpan.FromSeconds(1), "{}", "passed"));
        await SaidAsync(kit, following, "  call: measure {} - done (1.0s)");
        Assert.DoesNotContain(Lines(kit), line => line.Contains("159 of", StringComparison.Ordinal));
        Assert.DoesNotContain((await ReadAsync(kit, ask)).Data, line => line.StartsWith("  now: ", StringComparison.Ordinal));

        await EmitAsync(kit, Implement, "a1", new AssistantMessage(string.Empty, [new AgentToolCall("t", "measure")]));

        while (Lines(kit).Count(line => line == "  now: measure: win-x64 test: 160 of 400 tests") < 2)
        {
            Assert.False(following.IsCompleted);
            await Task.Delay(20, Token);
        }

        WriteFlow(kit, [steps[0] with { State = nameof(FlowInstanceState.Done) }, steps[1] with { State = nameof(FlowInstanceState.Done), FinishedAt = At(6) }]);
        _ = await following;

        WriteFlow(kit, steps);
        Assert.Contains("  now: measure: win-x64 test: 160 of 400 tests", (await ReadAsync(kit, ask)).Data);
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: false));
        Assert.DoesNotContain((await ReadAsync(kit, ask)).Data, line => line.StartsWith("  now: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A file of the run another program holds as a following looks - a step's stream, the run's state, its step log - ends
    /// nothing: it is said once and looked at again, and every line is told, none twice.
    /// </summary>
    /// <param name="which">The file held.</param>
    [Theory]
    [InlineData("stream")]
    [InlineData("state")]
    [InlineData("steps")]
    public async Task AFollowingWhoseFileIsHeld_LooksAgain_AndTellsEveryLineOnce(string which)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: true));
        var building = Step(Implement, "reason", nameof(FlowInstanceState.Running), 1, 2) with { Agent = "a1" };
        WriteFlow(kit, [Group(Item, "Parser"), building]);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new AssistantMessage("First.", []));
        var file = which switch
        {
            "stream" => Path.Combine(kit.Layout.InstanceNamed(kit.Harness.FileSystem, Implement, "a1").Directory!, StoredStream.FileName),
            "state" => kit.Layout.FlowFile,
            _ => kit.Layout.StepsFile,
        };

        // What it begins from is held first, then what a look well into the following reads.
        var files = new HeldReads(kit.Harness.FileSystem, file) { Refusals = 1 };
        var following = ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, Follow = true }, files: files);
        await SaidAsync(kit, following, "  First.");
        files.Refusals = 1;
        await EmitAsync(kit, Implement, "a1", new AssistantMessage("Second.", []));
        WriteFlow(kit, [Group(Item, "Parser"), building, Group("implement[2]", "Printer")]);
        await SaidAsync(kit, following, "  Second.");
        WriteFlow(kit, [Group(Item, "Parser") with { State = nameof(FlowInstanceState.Done) }, Step(Implement, "reason", nameof(FlowInstanceState.Done), 1, 2, 6) with { Agent = "a1" }, Group("implement[2]", "Printer")]);

        var end = await following;

        Assert.Equal((HarnessExit.Success, "work item 'Parser' ended: done"), (end.ExitCode, end.Message));
        Assert.Equal(0, files.Refusals);
        Assert.Equal(
            [
                string.Empty,
                $"{Implement} (reason, visit 1, agent a1, which writes its code)",
                "  First.",
                "  Second.",
                "  ended: done after 4m00s",
            ],
            Lines(kit).Where(line => !line.StartsWith($"DssHarness: waits for '{file}' to be read for a change of it", StringComparison.Ordinal)));
        Assert.Equal(
            which == "stream" ? 2 : 1,
            (kit.Harness.StandardOutput.ToString() + kit.Harness.StandardError).Split('\n').Count(line => line.Contains($"for what work item 'Parser' says, held by another program, so '{file}' could not be read", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A following ends short of its item where no engine works on the run - what it recorded as it went is told first, and why
    /// it ended said - and where the person leaves, naming what goes on from there.
    /// </summary>
    [Fact]
    public async Task AFollowing_EndsWithTheRun_OrWithThePerson()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await ReadyAsync(kit);
        FlowStepRecord[] steps = [Group(Item, "Parser"), Step(Implement, "reason", nameof(FlowInstanceState.Running), 1, 2) with { Agent = "a1" }];
        WriteFlow(kit, steps);
        await EmitAsync(kit, Implement, "a1", new RunStarted(1), new AssistantMessage("First.", []));
        var ask = new OrchestratorItemAsk("Parser") { Transcript = true, Follow = true };

        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: false));
        var gone = await ReadAsync(kit, ask);
        Assert.Equal((HarnessExit.Incomplete, "no engine works on run 'o1' any more, and it did not record how the run did, and work item 'Parser' has not ended"), (gone.ExitCode, gone.Message));
        Assert.Contains("  First.", Lines(kit));

        WriteFlow(kit, steps, FlowRunStatus.Paused);
        var paused = await ReadAsync(kit, ask);
        Assert.Equal((HarnessExit.Incomplete, "run 'o1' is paused, and work item 'Parser' has not ended"), (paused.ExitCode, paused.Message));

        WriteFlow(kit, steps);
        kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, Engine(kit, stands: true));
        using var leaves = CancellationTokenSource.CreateLinkedTokenSource(Token);
        kit.Harness.StandardOutput.GetStringBuilder().Clear();
        var following = ReadAsync(kit, ask, token: leaves.Token);
        await SaidAsync(kit, following, "  First.");
        await leaves.CancelAsync();
        var left = await following;

        Assert.Equal(HarnessExit.Cancelled, left.ExitCode);
        const string begins = "no longer following work item 'Parser', which goes on; 'read-orchestrator-state o1 --item \"Parser\" --transcript --follow --from ";
        Assert.StartsWith(begins, left.Message, StringComparison.Ordinal);
        var from = left.Message[begins.Length..left.Message.LastIndexOf('\'')];
        Assert.Empty(Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Transcript = true, From = from }, json: true))["transcript"]!["told"]!.AsArray());
    }

    /// <summary>
    /// Following reads a run's facts only where their file was written since, and its step log from the last line read on: one
    /// more change of a run of many steps costs that change. An item followed before it began is found as it begins.
    /// </summary>
    [Fact]
    public async Task Following_ReadsOnlyWhatChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        List<FlowStepRecord> steps =
        [
            new FlowStepRecord("check", "check", Group: false, nameof(FlowInstanceState.Done), 1, 1, [], [], "validate-plan", Output: JsonNode.Parse("""{"items":[{"name":"Parser"}]}""")),
            .. Enumerable.Range(0, 200).Select(at => Step($"s{at}", "commit", nameof(FlowInstanceState.Done), at + 1, 2, 3)),
        ];
        WriteFlow(kit, steps);
        var counted = new CountingOpens(kit.Harness.FileSystem);
        var following = new ItemFollowing(counted, new OrchestrationStore(counted, kit.Harness.Output), kit.Layout, Named([.. steps]));
        Assert.Null(following.State);

        counted.Reads.Clear();
        following.Refresh();
        Assert.Empty(counted.Reads);

        steps.Add(Group(Item, "Parser"));
        WriteFlow(kit, steps);
        following.Refresh();
        Assert.Equal((Item, nameof(FlowInstanceState.Running)), (following.Named.Item, following.State));

        steps.Add(Step(Implement, "reason", nameof(FlowInstanceState.Running), 300, 5) with { Agent = "a1" });
        WriteFlow(kit, steps);
        var whole = new FileInfo(kit.Layout.StepsFile).Length;
        counted.Reads.Clear();
        counted.Bytes = 0;
        following.Refresh();

        Assert.Equal(Implement, Assert.Single(following.Open).Record.Instance);
        Assert.Equal(1, counted.Reads.Count(file => file == kit.Layout.FlowFile));
        Assert.True(counted.Bytes * 4 < whole, $"{counted.Bytes} bytes read for one change of a log of {whole}");
    }

    /// <summary>
    /// The diff holds what the item changed itself: a new file, one taken away, one moved as it was, one that is no text, and
    /// none git ignores - each secret of the configuration masked - and neither the worktree nor any git directory is written.
    /// </summary>
    [Fact]
    public async Task ADiff_HoldsEachKindOfChange_MasksSecrets_AndWritesNothing()
    {
        const string secret = "test-anthropic-value-0123456789";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await SecretAsync(kit, secret);
        var worktree = await ReadyAsync(kit);
        OrchestrationKit.Write(worktree, "new.txt", $"key {secret} end\n");
        File.Delete(Path.Combine(worktree, "b.txt"));
        File.Move(Path.Combine(worktree, "docs", "x.md"), Path.Combine(worktree, "docs", "y.md"));
        File.WriteAllBytes(Path.Combine(worktree, "data.bin"), [0, 1, 2, 255]);
        OrchestrationKit.Write(worktree, "evidence/left.txt", "ignored\n");
        WriteFlow(kit, StepsOf());
        var before = Files(temp.Path);

        var read = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true });

        Assert.Equal(HarnessExit.Success, read.ExitCode);
        Assert.Empty(Files(temp.Path).Except(before).Select(file => file.File));
        Assert.Equal(before, Files(temp.Path));
        Assert.Equal(
            [
                "diff --git a/b.txt b/b.txt",
                "deleted file mode 100644",
                "--- a/b.txt",
                "+++ /dev/null",
                "@@ -1 +0,0 @@",
                "-two",
                "diff --git a/data.bin b/data.bin",
                "new file mode 100644",
                "Binary files /dev/null and b/data.bin differ",
                "diff --git a/docs/x.md b/docs/y.md",
                "similarity index 100%",
                "rename from docs/x.md",
                "rename to docs/y.md",
                "diff --git a/new.txt b/new.txt",
                "new file mode 100644",
                "--- /dev/null",
                "+++ b/new.txt",
                "@@ -0,0 +1 @@",
                "+key *** end",
                Disagree,
            ],
            read.Data.Where(line => !line.StartsWith("index ", StringComparison.Ordinal)));

    }

    /// <summary>
    /// A diff read in parts is the diff whole; code changed since refuses the place given; one file is given alone, and one the
    /// item did not change is refused. A rework that goes on from what the fold took is one change with it, though its fold and
    /// its worktree are told apart in the files.
    /// </summary>
    [Fact]
    public async Task ADiffReadInParts_IsTheDiffWhole_AndAPlaceInItIsRefusedOnceTheCodeChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await ReadyAsync(kit);
        OrchestrationKit.Write(worktree, "new.txt", "first\n");
        OrchestrationKit.Write(worktree, "a.txt", "ONE\n");
        await new ItemSteps(kit).FoldAsync($"{Item}.fold", "a1");
        OrchestrationKit.Write(worktree, "new.txt", "first\nsecond\n");
        WriteFlow(kit, StepsOf());

        var whole = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true }, json: true));
        var lines = whole["diff"]!["lines"]!.AsArray().Select(line => (string)line!).ToList();
        Assert.Equal(["+first", "+second"], lines.SkipWhile(line => !line.StartsWith("diff --git a/new.txt", StringComparison.Ordinal)).Where(line => line.StartsWith('+') && !line.StartsWith("+++", StringComparison.Ordinal)));
        Assert.Equal("""[{"path":"a.txt","change":"changed","agent":"a1","fold":"f1"},{"path":"new.txt","change":"added","agent":"a1","fold":null}]""", whole["files"]!.ToJsonString());

        var first = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, Lines = 5 }, json: true))["diff"]!;
        var from = (string)first["next"]!;
        var rest = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, From = from }, json: true))["diff"]!;
        Assert.Equal((true, false), ((bool)first["more"]!, (bool)rest["more"]!));
        Assert.Equal(lines, [.. first["lines"]!.AsArray().Concat(rest["lines"]!.AsArray()).Select(line => (string)line!)]);

        var one = Document(await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, File = "a.txt" }, json: true))["diff"]!;
        Assert.Equal(lines.TakeWhile(line => !line.StartsWith("diff --git a/new.txt", StringComparison.Ordinal)), one["lines"]!.AsArray().Select(line => (string)line!));
        var none = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, File = "b.txt" });
        Assert.Equal((HarnessExit.UsageError, "--diff names 'b.txt', which this work item did not change: give one of the files --item lists, as it names it"), (none.ExitCode, none.Message));

        var other = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, File = "a.txt", From = from });
        Assert.Equal((HarnessExit.UsageError, NoPlace(from)), (other.ExitCode, other.Message));

        OrchestrationKit.Write(worktree, "new.txt", "first\nthird\n");
        var changed = await ReadAsync(kit, new OrchestratorItemAsk("Parser") { Diff = true, From = from });
        Assert.Equal((HarnessExit.Refused, "The item's code changed since that place in its diff was given: read the diff from its start."), (changed.ExitCode, changed.Message));
    }

    /// <summary>An item planned and not begun says what it is to do, that nothing of it is there yet, and has a transcript of nothing.</summary>
    [Fact]
    public async Task AnItemPlannedAndNotBegun_SaysItsPlan_AndNothingElse()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        WriteFlow(kit, [new FlowStepRecord("check", "check", Group: false, nameof(FlowInstanceState.Done), 1, 1, [], [], "validate-plan", Output: JsonNode.Parse("""{"items":[{"name":"Docs"}]}"""))]);

        var read = await ReadAsync(kit, new OrchestratorItemAsk("Docs"));
        Assert.Equal(["work item 'Docs' of run 'o1': planned, not begun; the run is running, no engine", "planned:", "  name: Docs", "steps: none yet", "changed: nothing yet"], read.Data.Take(5));

        var said = await ReadAsync(kit, new OrchestratorItemAsk("Docs") { Transcript = true });
        Assert.Equal((HarnessExit.Success, "work item 'Docs' has not begun, so nothing was said of it yet"), (said.ExitCode, said.Message));
    }

    /// <summary>The facts of a run's status name, under the steps that run, how one work item at work is looked at - and say none of it where what runs is of none.</summary>
    [Fact]
    public void TheStatusFacts_SayHowAWorkItemAtWorkIsLookedAt()
    {
        const string look = "            one work item as it is done: read-orchestrator-state o1 --item \"Parser\" --transcript --follow; its code so far: read-orchestrator-state o1 --item \"Parser\" --diff";
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                steps:
                  - name: implement
                    type: orient
            """);
        var item = Group("items[0]", "Parser");
        var building = Step("items[0].implement", "reason", nameof(FlowInstanceState.Running), 1, 2) with { Step = "items.implement" };
        var planning = Step("plan", "reason", nameof(FlowInstanceState.Running), 1, 2);

        Assert.Equal(look[2..], Facts(item, building)[2]);
        Assert.DoesNotContain(Facts(item, planning), line => line.Contains("one work item", StringComparison.Ordinal));

        IReadOnlyList<string> Facts(params FlowStepRecord[] steps)
            => FlowStatus.Facts(Flow(steps).PlacedIn(definition), questions: null, updates: null, new FlowEngineState(FlowEngineState.Running, "process 7", []), At(8));
    }

    /// <summary>The agent <c>a1</c> made for the item, with its worktree, and the run's definition.</summary>
    private static async Task<string> ReadyAsync(OrchestrationKit kit)
    {
        kit.Harness.OrchestrationStore.WriteDefinition(kit.Layout, Definition);
        return await new ItemSteps(kit).AgentAsync(Item, "a1");
    }

    /// <summary>The item's steps: its agent made, its builder done, a review that waits, a redo skipped, and a repair raised last that runs.</summary>
    private static FlowStepRecord[] StepsOf() =>
    [
        Group(Item, "Parser"),
        Making(),
        Step(Implement, "reason", nameof(FlowInstanceState.Done), 2, 2, 6) with { Agent = "a1" },
        Step(Review, "reason", nameof(FlowInstanceState.NotStarted)) with { Agent = "a2", WaitsOn = ["mend"] },
        Step($"{Item}.redo", "reason", nameof(FlowInstanceState.Skipped)) with { Agent = "a1" },
        Step($"{Item}.mend", "reason", nameof(FlowInstanceState.Running), 3, 6) with { Agent = "a1" },
    ];

    private static FlowStepRecord Making() => ItemSteps.Making($"{Item}.agent", "a1") with { StartedAt = At(1), FinishedAt = At(2), AttemptBegan = 1 };

    private static FlowStepRecord Group(string item, string name)
        => ItemSteps.Group(item, name, carriesOn: item) with
        {
            Item = name == "Parser" ? JsonNode.Parse("""{"name":"Parser","instructions":"Read each line.\nKeep the last.","ownedPaths":["src"],"tests":[],"noTests":""}""") : new JsonObject { ["name"] = name },
        };

    private static FlowStepRecord Step(string instance, string type, string state, int? began = null, int? started = null, int? finished = null)
        => new(instance, instance.Split('.')[^1], Group: false, state, 1, 1, [], [], type, started is { } from ? At(from) : null, finished is { } to ? At(to) : null) { AttemptBegan = began };

    private static FlowNamedItem Named(FlowStepRecord[] steps)
    {
        var flow = Flow(steps);
        return FlowNamedItems.Of(flow, FlowItems.Of(flow)).Find("Parser").Item!;
    }

    private static FlowFile Flow(IReadOnlyList<FlowStepRecord> steps, FlowRunStatus status = FlowRunStatus.Running)
        => new(1, OrchestrationKit.Orchestrator, "flow", "digest", new Dictionary<string, string>(StringComparer.Ordinal), status.ToString(), new FlowBudgetRecord(0, 0, 0), 0, [.. Made(steps)], [], At(0));

    /// <summary>The steps with the agent the item's code is written in made by one of them.</summary>
    private static IEnumerable<FlowStepRecord> Made(IReadOnlyList<FlowStepRecord> steps)
        => steps.Any(step => step.Agent == "a1") && !steps.Any(step => step.Made == "a1") ? [.. steps, ItemSteps.Making("made", "a1")] : steps;

    private static void WriteFlow(OrchestrationKit kit, IReadOnlyList<FlowStepRecord> steps, FlowRunStatus status = FlowRunStatus.Running)
        => kit.Harness.OrchestrationStore.WriteFlow(kit.Layout, Flow(steps, status));

    private static RunOwner Engine(OrchestrationKit kit, bool stands)
        => new(kit.Harness.Identity.CurrentMachine, kit.Harness.Identity.CurrentId, At(0), stands ? kit.Harness.Identity.Current : "an earlier process's start");

    private static async Task SecretAsync(OrchestrationKit kit, string secret)
    {
        var file = Path.Combine(new Core.Repository.HarnessLayout(kit.Main, kit.Main).MainHarnessDirectory, HarnessLayoutConfig);
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        var agents = AgentProviderTemplates.Read();
        var held = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new HarnessConfig { Providers = [.. agents.Providers], TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase) }, JsonStateFile.Options))!.AsObject();

        foreach (var member in new[] { "providers", "tierConfig" })
        {
            config[member] = held[member]!.DeepClone();
        }

        File.WriteAllText(file, config.ToJsonString());
        await kit.Harness.CommitAllAsync(kit.Main, "providers", Token);
        var slot = Path.Combine(new Core.Repository.HarnessLayout(kit.Main, kit.Main).MainHarnessDirectory, "workflows", ".env", "keys.env");
        Directory.CreateDirectory(Path.GetDirectoryName(slot)!);
        File.WriteAllText(slot, $"ANTHROPIC_API_KEY={secret}\n");
        kit.Harness.FilePermissions.ProtectSecret(slot);
    }

    private const string HarnessLayoutConfig = Core.Repository.HarnessLayout.ConfigFileName;

    private static Task<CommandOutcome> ReadAsync(OrchestrationKit kit, OrchestratorItemAsk ask, bool json = false, CancellationToken? token = null, IFileSystem? files = null)
    {
        var harness = kit.Harness;
        var keys = new AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform);
        var service = new OrchestratorItemService(
            harness.ContextLoader,
            harness.Platform,
            files ?? harness.FileSystem,
            files is null ? harness.OrchestrationStore : new OrchestrationStore(files, harness.Output),
            harness.Identity,
            harness.ItemChanges,
            harness.GitClient,
            keys,
            new TestIsolation { GroundReader = new(harness.FileSystem, harness.Platform, keys) },
            harness.Output,
            TimeProvider.System);

        return RefusedAsAnswered(() => service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ask, json, token ?? Token));
    }

    /// <summary>A refusal the command's one runner answers, as it answers it.</summary>
    private static async Task<CommandOutcome> RefusedAsAnswered(Func<Task<CommandOutcome>> read)
    {
        try
        {
            return await read();
        }
        catch (HarnessException refused)
        {
            return new CommandOutcome(refused.ExitCode, refused.Message);
        }
    }

    private static JsonNode Document(CommandOutcome read)
    {
        Assert.Equal(HarnessExit.Success, read.ExitCode);
        return JsonNode.Parse(Assert.Single(read.Data))!["item"]!;
    }

    private static IReadOnlyList<string> Lines(OrchestrationKit kit)
        => [.. kit.Harness.StandardOutput.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Where(line => !line.StartsWith("read-orchestrator-state:", StringComparison.Ordinal) && !line.StartsWith("create-agent", StringComparison.Ordinal))];

    /// <summary>Waits until the following told <paramref name="line"/>; one that ended without it fails the test.</summary>
    private static async Task SaidAsync(OrchestrationKit kit, Task following, string line)
    {
        while (true)
        {
            // Whether it ended first, then its lines: what it told just before it ended is then seen.
            var ended = following.IsCompleted;

            if (Lines(kit).Contains(line, StringComparer.Ordinal))
            {
                return;
            }

            Assert.False(ended, $"the following ended before it told '{line}'");
            await Task.Delay(20, Token);
        }
    }

    private static string StepDirectory(OrchestrationKit kit, string instance, string agent) => kit.Layout.InstanceDirectory(kit.Harness.FileSystem, instance, agent);

    private static void Stored(OrchestrationKit kit, params string[] lines)
    {
        var directory = StepDirectory(kit, Implement, "a1");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, StoredStream.FileName), string.Concat(lines.Select(line => line + "\n")));
    }

    private static async Task EmitAsync(OrchestrationKit kit, string instance, string agent, params AgentEvent[] events)
    {
        using var stream = StoredStream.Open(kit.Harness.FileSystem, StepDirectory(kit, instance, agent), new Masking());

        foreach (var @event in events)
        {
            await stream.EmitAsync(@event with { At = At(3) });
        }
    }

    /// <summary>Every file below <paramref name="directory"/>, with its length and when it was written.</summary>
    private static IReadOnlyList<(string File, long Length, DateTime Written)> Files(string directory)
        => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => new FileInfo(file)).Select(file => (Path.GetRelativePath(directory, file.FullName), file.Length, file.LastWriteTimeUtc))];

    /// <summary>Keeps which files were opened to be read, and how many bytes were.</summary>
    private sealed class CountingOpens(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Reads { get; } = [];

        public long Bytes { get; set; }

        public override Stream OpenRead(string path)
        {
            Reads.Add(path);
            return new CountingReads(base.OpenRead(path), read => Bytes += read);
        }

        private sealed class CountingReads(Stream inner, Action<int> read) : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => inner.CanSeek;

            public override bool CanWrite => false;

            public override long Length => inner.Length;

            public override long Position { get => inner.Position; set => inner.Position = value; }

            public override void Flush() => throw new UnreachableException();

            public override int Read(byte[] buffer, int offset, int count) => Counted(inner.Read(buffer, offset, count));

            public override int Read(Span<byte> buffer) => Counted(inner.Read(buffer));

            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

            public override void SetLength(long value) => throw new UnreachableException();

            public override void Write(byte[] buffer, int offset, int count) => throw new UnreachableException();

            protected override void Dispose(bool disposing)
            {
                inner.Dispose();
                base.Dispose(disposing);
            }

            private int Counted(int count)
            {
                read(count);
                return count;
            }
        }
    }
}
