using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary>
/// One attempt of a step read out of its stored stream (<see cref="AgentAttempt"/>): every run that names it - an attempt
/// that went on with an answer is more than one run, each counting its turns from one - its turns numbered across them,
/// its first prompt apart from the engine's later messages, and an earlier compaction record left out for the events it
/// stood for. The one owner the continuation record, the compaction and the engine's handoff read alike.
/// </summary>
public sealed class AgentAttemptTests
{
    /// <summary>
    /// The newest attempt is every run that names it, from the first of them: a compaction or an answer begins a new run
    /// of the same attempt, and what the runs before it did is the attempt's as much as what the last did.
    /// </summary>
    [Fact]
    public void TheNewestAttempt_IsEveryRunThatNamesIt_FromTheFirstOfThem()
    {
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new AssistantMessage("the first attempt", []),
            new RunStarted(2),
            new AssistantMessage("asked", []),
            new RunStarted(2),
            new AssistantMessage("answered", []),
        ];

        Assert.Equal(stream[2..], AgentAttempt.Newest(stream));
        Assert.Equal(stream[2..], AgentAttempt.Of(stream, 2));
        Assert.Equal(stream, AgentAttempt.OfConversation(stream, 1, 2));
    }

    /// <summary>
    /// An attempt another came after has no events of its own any more - a step's stream never goes back to one - and a
    /// stream with no run's beginning recorded is one attempt whole.
    /// </summary>
    [Fact]
    public void AnAttemptAnotherCameAfter_HasNone_AndAStreamOfNoRunIsOneAttempt()
    {
        AgentEvent[] stream = [new RunStarted(1), new AssistantMessage("one", []), new RunStarted(2), new AssistantMessage("two", [])];
        AgentEvent[] bare = [new TurnStarted(1), new AssistantMessage("alone", [])];

        Assert.Empty(AgentAttempt.Of(stream, 1));
        Assert.Equal(bare, AgentAttempt.Newest(bare));
        Assert.Equal(bare, AgentAttempt.Of(bare, 3));
    }

    /// <summary>
    /// An attempt's items: its first prompt apart, the task it was asked; a later run's own first message one of the
    /// engine's by its task alone - the answer it went on with, as the parts a launch is sent hold it, never the run
    /// context or the continuation record beside it - but an earlier compaction record, which stood for the items the
    /// attempt's events hold themselves; every turn numbered across the runs, each run's count going on from the last
    /// turn of the one before.
    /// </summary>
    [Fact]
    public void TheItems_NumberTurnsAcrossRuns_TheTaskApart_AndAnEarlierRecordLeftOut()
    {
        var call = new ToolCallFinished("c-1", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "alpha");
        var launch = AgentRuns.Of(Path.Combine(Path.GetTempPath(), "step"), Path.Combine(Path.GetTempPath(), "work")) with { RunContext = "run facts", UserPrompt = "do the work" };
        var first = AgentPromptParts.FirstMessage(launch, newConversation: true);
        var read = AgentAttempt.Items(
        [
            new RunStarted(1),
            new MessageSent(first, AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("one", [new AgentToolCall("c-1", AgentTools.ViewFile)]),
            call,
            new TurnStarted(2),
            new AssistantMessage("two", []),
            new RunStarted(1),
            new MessageSent($"{AgentCompaction.SaysWhatItIs}2. the rest", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("three", []),
            new RunStarted(1),
            new MessageSent(AgentPromptParts.FirstMessage(launch with { Continuation = AgentContinuationText.Of("the record of the work"), UserPrompt = "the person's answer" }, newConversation: true), AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("four", []),
            new MessageSent("the plan changed", AgentMessageKind.PlanUpdate),
        ]);

        Assert.Equal(first, read.First);
        Assert.Equal(
            [(1, "one"), (2, "two"), (3, "three"), (3, "the person's answer"), (4, "four"), (4, "the plan changed")],
            read.Items.Select(item => (item.Turn, item.Agent?.Text ?? item.Engine!.Text)));
        Assert.Equal(call, Assert.Single(read.Answers).Value);
    }

    /// <summary>
    /// The engine's own handoff reads the whole attempt: a file written before the agent asked and was answered is one the
    /// attempt wrote, though the run that wrote it is not the attempt's last.
    /// </summary>
    [Fact]
    public void TheEnginesHandoff_NamesTheFilesEveryRunOfTheAttemptWrote()
    {
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new ToolCallStarted("c-1", AgentTools.CreateFile, AgentToolRunner.Harness),
            new AssistantMessage("wrote it", [new AgentToolCall("c-1", AgentTools.CreateFile)]),
            new ToolCallFinished("c-1", Ok: true, TimeSpan.Zero, """{"path":"made.txt","content":"x"}""", "ok"),
            new RunStarted(1),
            new AssistantMessage("went on", []),
        ];

        var account = AccountOf(stream);

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "The files the attempt wrote:",
                $"- made.txt ({AgentTools.CreateFile})",
                "What it ran: none.",
                "The agent's last messages, word for word:",
                "went on"),
            account);
    }

    /// <summary>
    /// The engine's own handoff says where the agent last kept that its work stands, with the attempt it was kept in: the
    /// newest call answered as kept of the attempts since the last handoff - an older attempt's where the newest kept none -
    /// and none kept before that handoff, which says itself where the work stands.
    /// </summary>
    [Fact]
    public void TheEnginesHandoff_SaysWhereTheAgentLastKeptItsWorkStands()
    {
        static AgentEvent[] Keeping(string id, int turn, string done, bool ok = true) =>
        [
            new TurnStarted(turn),
            new AssistantMessage(string.Empty, [new AgentToolCall(id, "mcp__dssharness__keep_standing")]),
            new ToolCallFinished(id, ok, TimeSpan.Zero, $$"""{"done":"{{done}}","left":"the printer","next":"print one line"}""", ok ? "kept" : "'done' is blank"),
        ];
        AgentEvent[] cut = [new RunStarted(1), .. Keeping("k-1", 1, "the scanner"), .. Keeping("k-2", 2, "the parser"), .. Keeping("k-3", 3, "nothing", ok: false)];
        AgentEvent[] retried = [.. cut, new RunStarted(2), new TurnStarted(1), new AssistantMessage("I look", [])];

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "Where the work stood, as the agent kept it at iteration 2 of attempt 1:",
                "- Done: the parser",
                "- Left: the printer",
                "- Next: print one line",
                "The files the attempt wrote: none.",
                "What it ran: none.",
                "The agent's last messages: the attempt wrote none."),
            AccountOf(cut));
        Assert.StartsWith($"Where the work stood, as the agent kept it at iteration 2 of attempt 1:{Environment.NewLine}- Done: the parser{Environment.NewLine}", AccountOf(retried), StringComparison.Ordinal);

        AgentEvent[] handed = [.. cut, new HandoffAnswered(Answered: true, WhyNot: null, "the parser stands")];
        Assert.DoesNotContain("Where the work stood", AccountOf(handed), StringComparison.Ordinal);
        Assert.Contains("as the agent kept it at iteration 4 of attempt 1:", AccountOf([.. handed, .. Keeping("k-4", 4, "the printer")]), StringComparison.Ordinal);
    }

    /// <summary>
    /// The calls in flight are those started or named by the model's message with no answer yet - several of one message
    /// among them, each since it started - and none of a launch that was left, a turn thrown away or a run that ended,
    /// whose answers never come.
    /// </summary>
    [Fact]
    public void TheCallsInFlight_AreEachUnansweredOneOfTheLaunchUnderWay()
    {
        var at = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
        AgentToolCall Call(string id, string tool) => new(id, tool);
        List<AgentEvent> stream =
        [
            new RunStarted(1) { At = at },
            new ToolCallStarted("left", AgentTools.ViewFile, AgentToolRunner.Harness) { At = at },
            new LaunchLeft() { At = at },
            new ToolCallStarted("early", AgentTools.ViewFile, AgentToolRunner.Harness) { At = at.AddSeconds(1) },
            new ToolCallFinished("early", Ok: true, TimeSpan.Zero, "{}", "x") { At = at.AddSeconds(2) },
            new AssistantMessage(string.Empty, [Call("early", AgentTools.ViewFile), Call("a", "mcp__dssharness__measure"), Call("b", AgentTools.ViewFile), Call("c", AgentTools.ViewFile)]) { At = at.AddSeconds(3) },
            new ToolCallStarted("a", "mcp__dssharness__measure", AgentToolRunner.Harness) { At = at.AddSeconds(4) },
            new ToolCallFinished("b", Ok: true, TimeSpan.Zero, "{}", "x") { At = at.AddSeconds(5) },
        ];

        Assert.Equal(
            [new AgentOpenCall("a", "measure", at.AddSeconds(4)), new AgentOpenCall("c", AgentTools.ViewFile, at.AddSeconds(3))],
            AgentStreamCalls.Open(stream));
        Assert.Empty(AgentStreamCalls.Open([.. stream, new TurnRestarted("the connection was cut")]));
        Assert.Empty(AgentStreamCalls.Open([.. stream, new RunStarted(1)]));
    }

    /// <summary>The calls in flight are read in work linear in the attempt, each of its events once, at any size.</summary>
    [Fact]
    public void TheCallsInFlight_AreReadInWorkLinearInTheAttempt()
        => LinearWork.HoldsAtAnySize(size =>
        {
            AgentEvent[] attempt = [.. Enumerable.Range(0, size).Select(at => new ToolCallStarted($"c-{at}", AgentTools.ViewFile, AgentToolRunner.Harness))];
            return () => Assert.Equal(size, AgentStreamCalls.Open(attempt).Count);
        });

    /// <summary>What the agent said last is its last message that says something: one that only made calls is passed over.</summary>
    [Fact]
    public void TheLastMessage_IsTheLastThatSaysSomething()
    {
        AgentEvent[] attempt = [new AssistantMessage("first", []), new AssistantMessage("second", []), new AssistantMessage(" \n", [new AgentToolCall("c-1", AgentTools.ViewFile)])];

        Assert.Equal("second", Assert.Single(AgentStreamAccount.LastMessages(attempt, 1)).Text);
        Assert.Equal(["first", "second"], AgentStreamAccount.LastMessages(attempt, 5).Select(message => message.Text));
    }

    /// <summary>
    /// The engine's handoff lists every command the attempt ran, in order, however many, each of which may have written - 5,000
    /// over two days, past the 20 it once listed - for the continuation record holds the handoff
    /// whole, a page at a time.
    /// </summary>
    [Fact]
    public void AnAccountOfFiveThousandCommands_ListsEveryOne()
    {
        var stream = new List<AgentEvent> { new RunStarted(1) };

        for (var each = 1; each <= 5000; each++)
        {
            var id = $"c-{each}";
            stream.Add(new ToolCallStarted(id, AgentProgramCalls.ToolName, AgentToolRunner.Harness));
            stream.Add(new ToolCallFinished(id, Ok: true, TimeSpan.Zero, $$"""{"program":"step","args":["{{each}}"]}""", "ok"));
        }

        var account = AccountOf(stream);

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                [
                    "The files the attempt wrote: none.",
                    "What it ran since the last write, and what each call came to:",
                    """- c-5000: run_program {"program":"step","args":["5000"]} - ok""",
                    "What it ran before the last write: the files may have changed since, so ask anew what you need of it:",
                    .. Enumerable.Range(1, 4999).Select(each => $$"""- c-{{each}}: run_program {"program":"step","args":["{{each}}"]} - ok"""),
                    "The agent's last messages: the attempt wrote none.",
                ]),
            account);
    }

    /// <summary>
    /// What the attempt ran or read is each call whose answer would be asked again, on one line with what it came to: a leg
    /// tool by its name and its typed input - a Claude Code call of the engine's tool server read as the runtime's tool it is -
    /// and a program by its own. A runner may have written the tree, so
    /// what came before it is to be asked anew, its reads counted alone.
    /// </summary>
    [Fact]
    public void WhatItRan_NamesEachCommandAndEachLegToolCall()
    {
        var served = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeTools.ServedName(AgentLegCalls.RunRunnerToolName);
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new ToolCallStarted("c-1", AgentLegCalls.BuildToolName, AgentToolRunner.Harness),
            new ToolCallFinished("c-1", Ok: false, TimeSpan.Zero, "{\n  \"legs\": [\"windows\"],\n  \"keep_going\": true\n}", """{"passed":false,"verdicts":[{"leg":"windows","verdict":"failed"}]}""", Ran: true),
            new ToolCallStarted("c-0", AgentTools.ViewFile, AgentToolRunner.Harness),
            new ToolCallFinished("c-0", Ok: true, TimeSpan.Zero, """{"path":"b.txt"}""", "y"),
            new ToolCallStarted("c-2", AgentProgramCalls.ToolName, AgentToolRunner.Harness),
            new ToolCallFinished("c-2", Ok: true, TimeSpan.Zero, """{"program":"git","args":["status"]}""", "ok"),
            new ToolCallStarted("c-3", AgentMeasureSupport.ToolName, AgentToolRunner.Harness),
            new ToolCallFinished("c-3", Ok: true, TimeSpan.Zero, """{"leg":"windows","tests":["Shape"],"cell":"the plain form"}""", """{"cell":"the plain form","result":"passed"}"""),
            new ToolCallStarted("toolu_4", served, AgentToolRunner.Harness),
            new ToolCallFinished("toolu_4", Ok: true, TimeSpan.Zero, """{"runner":"bench","inputs":{"size":3}}""", """{"passed":true,"verdicts":[{"leg":"windows","verdict":"passed"}]}"""),
            new ToolCallStarted("c-5", AgentTools.ViewFile, AgentToolRunner.Harness),
            new ToolCallFinished("c-5", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "x"),
        ];

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "The files the attempt wrote: none.",
                "What it ran and read since the last write, and what each call came to:",
                """- toolu_4: run_runner {"runner":"bench","inputs":{"size":3}} - passed: windows""",
                """- c-5: view_file {"path":"a.txt"} - x""",
                "What it ran and read before the last write: the files may have changed since, so ask anew what you need of it:",
                """- c-1: build_leg {"legs":["windows"],"keep_going":true} - failed: windows""",
                """- c-2: run_program {"program":"git","args":["status"]} - ok""",
                """- c-3: measure {"leg":"windows","tests":["Shape"],"cell":"the plain form"} - passed""",
                "- 1 read(s) and search(es)",
                "The agent's last messages: the attempt wrote none."),
            AccountOf(stream));
    }

    /// <summary>
    /// A file a tool of the engine's tool server wrote, called by Claude Code - stored by the name Claude Code calls it,
    /// <c>mcp__dssharness__create_file</c> - is one the attempt wrote, named as the runtime names the tool: the handoff reads
    /// a stored tool's name as the one reading of a stream's calls does.
    /// </summary>
    [Fact]
    public void TheEnginesHandoff_NamesAFileClaudeCodeWroteThroughTheEnginesToolServer()
    {
        var served = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeTools.ServedName(AgentTools.CreateFile);
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new ToolCallStarted("toolu_1", served, AgentToolRunner.Harness),
            new AssistantMessage("wrote it", [new AgentToolCall("toolu_1", served)]),
            new ToolCallFinished("toolu_1", Ok: true, TimeSpan.Zero, """{"path":"made.txt","content":"x"}""", "ok"),
        ];

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "The files the attempt wrote:",
                $"- made.txt ({AgentTools.CreateFile})",
                "What it ran: none.",
                "The agent's last messages, word for word:",
                "wrote it"),
            AccountOf(stream));
    }

    /// <summary>The account of the stream's newest attempt, its last message kept, nothing of it kept for a next attempt to read.</summary>
    private static string? AccountOf(IReadOnlyList<AgentEvent> stream)
    {
        var work = AgentAttempt.SinceTold(stream);
        return AgentStreamAccount.Of(work, AgentWorkCalls.Of(work.Events, numbers: null), [], keepMessages: 1, conversations: null);
    }
}
