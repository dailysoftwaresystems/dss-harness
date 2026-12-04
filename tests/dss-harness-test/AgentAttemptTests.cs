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
            new MessageSent(AgentPromptParts.FirstMessage(launch with { Continuation = "the record of the work", UserPrompt = "the person's answer" }, newConversation: true), AgentMessageKind.FirstPrompt),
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

        var account = AgentStreamAccount.Of(stream, [], keepMessages: 1);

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
    /// The engine's handoff lists every command the attempt ran, in order, however many - an agent of an earlier release
    /// that ran 5,000 over two days among them, past the 20 it once listed - for the continuation record holds the handoff
    /// whole, a page at a time.
    /// </summary>
    [Fact]
    public void AnAccountOfFiveThousandCommands_ListsEveryOne()
    {
        var stream = new List<AgentEvent> { new RunStarted(1) };

        for (var each = 1; each <= 5000; each++)
        {
            var id = $"c-{each}";
            stream.Add(new ToolCallStarted(id, RunCommand, AgentToolRunner.Harness));
            stream.Add(new ToolCallFinished(id, Ok: true, TimeSpan.Zero, $$"""{"program":"step","args":["{{each}}"]}""", "ok"));
        }

        var account = AgentStreamAccount.Of(stream, [], keepMessages: 1);

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                [
                    "The files the attempt wrote: none.",
                    "What it ran and how each ended, in order:",
                    .. Enumerable.Range(1, 5000).Select(each => $"- step {each} (ended ok)"),
                    "The agent's last messages: the attempt wrote none.",
                ]),
            account);
    }

    /// <summary>
    /// What the attempt ran is every call of a tool of the run capability, as the one registry names them, in order: a
    /// leg tool by its name and its typed input on one line - a Claude Code call of the engine's tool server read as the
    /// runtime's tool it is - and a command an earlier release's agent ran by its program and its arguments, each with how
    /// it ended.
    /// </summary>
    [Fact]
    public void WhatItRan_NamesEachCommandAndEachLegToolCall()
    {
        var served = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeTools.ServedName(AgentLegCalls.RunRunnerToolName);
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new ToolCallStarted("c-1", AgentLegCalls.BuildToolName, AgentToolRunner.Harness),
            new ToolCallFinished("c-1", Ok: false, TimeSpan.Zero, "{\n  \"legs\": [\"windows\"],\n  \"keep_going\": true\n}", "red"),
            new ToolCallStarted("c-2", RunCommand, AgentToolRunner.Harness),
            new ToolCallFinished("c-2", Ok: true, TimeSpan.Zero, """{"program":"git","args":["status"]}""", "ok"),
            new ToolCallStarted("c-3", AgentMeasureSupport.ToolName, AgentToolRunner.Harness),
            new ToolCallFinished("c-3", Ok: true, TimeSpan.Zero, """{"leg":"windows","variant":"debug","filter":"Shape","cell":"the plain form"}""", "passed"),
            new ToolCallStarted("toolu_4", served, AgentToolRunner.Harness),
            new ToolCallFinished("toolu_4", Ok: true, TimeSpan.Zero, """{"runner":"bench","inputs":[{"name":"size","value":"3"}]}""", "passed"),
            new ToolCallStarted("c-5", AgentTools.ViewFile, AgentToolRunner.Harness),
            new ToolCallFinished("c-5", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "1\tx"),
        ];

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "The files the attempt wrote: none.",
                "What it ran and how each ended, in order:",
                """- build_leg {"legs":["windows"],"keep_going":true} (failed)""",
                "- git status (ended ok)",
                """- measure {"leg":"windows","variant":"debug","filter":"Shape","cell":"the plain form"} (ended ok)""",
                """- run_runner {"runner":"bench","inputs":[{"name":"size","value":"3"}]} (ended ok)""",
                "The agent's last messages: the attempt wrote none."),
            AgentStreamAccount.Of(stream, [], keepMessages: 1));
    }

    /// <summary>
    /// A conversation an earlier release began holds its agent's commands - each a call of run_command, as the API clients
    /// stored it and as Claude Code called it through the engine's tool server - and the account still tells each, by its
    /// program and its arguments, as that release told them: no agent runs a command now, and what one ran is still the
    /// truth of where its work stood.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesCommands_AreStillTold()
    {
        var served = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeTools.Server;
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new ToolCallStarted("c-1", RunCommand, AgentToolRunner.Harness),
            new ToolCallFinished("c-1", Ok: false, TimeSpan.Zero, """{"program":"dotnet","args":["test","--no-build"]}""", "2 failed"),
            new ToolCallStarted("toolu_2", $"mcp__{served}__{RunCommand}", AgentToolRunner.Harness),
            new ToolCallFinished("toolu_2", Ok: true, TimeSpan.Zero, """{"program":"git","args":["status"]}""", "clean"),
        ];

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "The files the attempt wrote: none.",
                "What it ran and how each ended, in order:",
                "- dotnet test --no-build (failed)",
                "- git status (ended ok)",
                "The agent's last messages: the attempt wrote none."),
            AgentStreamAccount.Of(stream, [], keepMessages: 1));
        Assert.NotNull(AgentTools.Retired(RunCommand));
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
            AgentStreamAccount.Of(stream, [], keepMessages: 1));
    }

    /// <summary>The tool an earlier release gave an agent to run a command with, by the name its streams hold it by.</summary>
    private const string RunCommand = "run_command";
}
