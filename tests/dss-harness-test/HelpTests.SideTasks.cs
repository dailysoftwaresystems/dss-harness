using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// What reads .harness-config as the tree's HEAD holds it - an agent's leg tools, a side-task's among them, and a run's
    /// set-ups - is said so by each topic and document that tells of it: refused while the tree's working copy there
    /// differs from HEAD, each file named to commit or revert.
    /// </summary>
    [Fact]
    public void WhatReadsHarnessConfigAsHeadHoldsIt_IsSaidSoWhereverItIsTold()
    {
        var sideTasks = Prose.Words(HelpText.Of("side-tasks").StandardOutput);
        var setUps = Prose.Words(HelpText.Of("setups").StandardOutput);
        var readme = Prose.Document("README.md");
        var tools = Prose.Document("docs", "tools.md");
        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var (text, said) in new[]
        {
            (sideTasks, "by the ground each turn runs on - each reading .harness-config as the main tree's HEAD holds it, so while the "
                + "side-task's agent, or anyone, leaves a file there changed - an action file written, config.json edited - every call "
                + "runs nothing, naming each file to commit or revert."),
            (setUps, $"It is refused, {HarnessExit.Refused}, as well while the tree's .harness-config differs from its HEAD - a file there "
                + "changed, added or removed that is not the tool's own state - naming each file to commit or revert: set-ups' commands are "
                + "read as HEAD holds them, never as an agent, or anyone, left them uncommitted. A host's copy is held to it as well, but "
                + "for the files a sync leaves behind, which the copy lacks by design: one that stands there and differs is named to be "
                + "removed from the copy, for no commit and no sync mends it."),
            (readme, $"(`help setups`), refused ({HarnessExit.Refused}) while the tree's `.harness-config` differs from its HEAD, naming each "
                + "file to commit or revert;"),
            (readme, "and runs nothing while the agent's tree's `.harness-config` differs from its HEAD - an action file the agent wrote "
                + "there, a configuration it changed - answering with each file to commit or revert, for each reads that directory as HEAD "
                + "holds it:"),
            (tools, "a tree whose `.harness-config` differs from its HEAD - every leg tool reads that directory as HEAD holds it, so an "
                + "action file the agent wrote there, or a configuration it changed, runs only once committed - each file named, to commit "
                + "or revert (the tool's own state there, and the credential slots, which no commit holds, never)."),
            (architecture, "So is the run, `13`, while the tree's `.harness-config` differs from its HEAD (`HarnessConfigAtHead`, the one "
                + "owner of the rule the agents' leg tools are held to as well)"),
            (architecture, "so is every leg tool's call - answered unmeasured for `measure`, refused for the others - while the agent's "
                + "tree's `.harness-config` differs from its HEAD, each file named to commit or revert (`HarnessConfigAtHead`)"),
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        // Each leg tool beside measure refuses it as measure answers it: list_tests, build_leg and run_runner.
        Assert.Equal(3, tools.Split("a tree whose `.harness-config` differs from its HEAD, as `measure` answers it.", StringSplitOptions.None).Length - 1);
    }

    /// <summary>
    /// The side-tasks topic says every code its set-up ends on - the install of Claude Code not finished among them, which
    /// a script reading the help would otherwise take for a model cut short - how the second interrupt ends a chat, that
    /// a chat moved to a later model goes on from the conversation so far, and that a side-task that outgrew its context
    /// goes on from a compaction of it, a resume among the ways.
    /// </summary>
    [Fact]
    public void TheSideTasksTopic_SaysEveryCodeItsSetUpEndsOn_AndHowAChatEndsAndMoves()
    {
        var prose = Prose.Words(HelpText.Of("side-tasks").StandardOutput);

        // The agent runs no command line, and what the main tree's lock holds it to, on every client.
        Assert.Contains(
            "It runs no command line: it reads the history through "
                + $"{DssHarness.Core.Agents.Runtime.AgentTools.GitHistory} and this tool's own state through "
                + $"{DssHarness.Core.Agents.Runtime.AgentTools.HarnessRead}, as a step's agent does; and it runs one program over the main tree through run_program, holding the main tree's lock while the program runs.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Where the repository declares legs it is given the leg tools a reason step's agent is - measure, list_tests, build_leg and, "
                + "where it declares runners, run_runner - run over the main tree as the person's own build there would be",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "each leg tool call's records (measures/, listings/, builds/ and runner-runs/, a folder for each call), "
                + "committed/ (each commit's .harness-config those calls read, one copy for each address of it - a digest of what it holds and of the build of the tool that writes it - written once and read by every call whose commit holds it, its files read-only and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a value of its host's env there, a step whose program, start, word or env value lies in it started at, in and handed a copy of the call's own in the call's folder),",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "One write at a time: every write tool of the side-task's agent - the graph tool's edit among them, never its reads - "
                + "holds the main tree's lock for its duration, as the engine's folds and commits do - each side waits the other "
                + "out - and a leg tool's legs hold it in their run's order: each that works in the main tree once its machine "
                + "admits it, for its work, never while it waits for its slot, a long leg holding the folds back for as long as "
                + "it runs; the chat says when its write or its legs waited; and a lock that cannot be taken refuses the write "
                + "or the legs it was taken for, saying why, the chat going on.",
            prose,
            StringComparison.Ordinal);

        Assert.Contains(
            $"{HarnessExit.ToolMissing} a client that cannot start where the entry that would serve first is on it - no claude, no npm; "
                + $"{HarnessExit.FileFailed} an owner file that cannot be written, which refuses it before anything is written, and a "
                + "file of it that could not be read or written - a full disk, a file another program holds - "
                + "which a chat says in a line of the chat where a turn or a launch met it, going on; one met before the chat "
                + "began ends it, its records named, and one met as it ended is said after the chat's own ending, which it makes "
                + $"{HarnessExit.FileFailed} where that was 0; "
                + $"{HarnessExit.Incomplete} the install of "
                + $"Claude Code could not reach the registry - an install is waited for to its end, told every {DssHarness.Core.Waiting.Waits.SaidEvery.TotalMinutes} minutes; and in one shot besides, {HarnessExit.CommandFailed} "
                + "the model failed past its retries and fallback, "
                + $"{HarnessExit.Incomplete} cut short by the account's limit, a stall or the clock, {HarnessExit.Cancelled} interrupted.",
            prose,
            StringComparison.Ordinal);

        // What a one shot's launches left is told by the answer, for no chat is there to be told it, and where its document holds it.
        Assert.Contains(
            "With --prompt or --prompt-file it answers one message once, prints the agent's final text and exits - what its launches "
                + "left and could not take away, where no line of a wait told it, said once in the line it ends on;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "--json answers with one document instead - its summary that line, what it used, cost and did every try's together however "
                + "it ended, its left everything the launches left, null where they left nothing - and --json without a prompt is a usage error",
            prose,
            StringComparison.Ordinal);

        Assert.Contains(
            "a second, /exit or the end of input ends it: a turn under way is cut and its result read - within "
                + $"{DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.InterruptBound.TotalSeconds:0} s - and the lines the agent had not "
                + "taken are dropped, so what the turn used, cost and spent is kept - a launch that ended on its own as the person "
                + "left says how, its error in a line, and what the end of a cut one left is a line of the chat as it ends; what was "
                + "met beside a stop on its way out - a launch's result that could not be written - then what a cut turn left, on a "
                + "client that stores its conversations, and what a stop of the command left are in the chat's last words, as a one "
                + "shot's answer says them after the stop's; a launch still waiting its turn at the gate - a limit not lifted, its wait said in the chat - is never begun. Each interrupt "
                + "says whether a turn of the agent's was "
                + "under way to cut, or none was and nothing is cut - the first while a launch waits at the gate among them, the launch "
                + "begun once the wait passes.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "a launch at work gives way as the person leaving does, and the lines it never took - or took only once the person "
                + "had left, its turn cut at once - go on to the new one;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Ctrl+C there cuts its turn - a Claude Code launch's at that turn's result, an API client's request left where it "
                + "stands, what the provider had said it used counted and a cost it had said nothing of unknown - what it used "
                + $"kept, and it ends interrupted ({HarnessExit.Cancelled}), a launch still waiting its turn at the gate or to be "
                + "tried again never begun;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Ctrl+C interrupts the agent's turn where it stands and leaves the chat open, what was said kept - on a client that "
                + "stores its conversations up to its last whole turn, what the cut request used kept as the turn's;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "On a tier the later models of its order are followed, and said in the chat: a turn moves on at its first failure, a "
                + "decline, a limit, a refused key or a model that cannot be started. A one shot's turn, and each message of a chat "
                + "whose client stores its conversations, whose agent failed on every model it moved through is tried again - after "
                + $"{DssHarness.Core.Agents.SideTasks.SideTaskService.RetryFirstWait.TotalSeconds:0} s, the wait doubled each time up "
                + $"to {DssHarness.Core.Waiting.Waits.SaidEvery.TotalMinutes:0} minutes, each wait said - for as long as it fails in a new way, and ends, said, once a try fails as an "
                + "earlier one did on the same model: a side-task has no limit of a run's, so no count of tries ends it, and an "
                + "interrupt ends a wait as it cuts a turn; a failure of the provider's service past its client's own tries, and a "
                + "refused key, are never tried again. A chat's launch held open is never tried again: it goes on from the "
                + "conversation so far, never from its first message, with the messages no turn answered sent on there.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A side-task whose turn outgrew the model's context - a chat's, or a one shot's, which is asked for a handoff before it does and prints it ('help agent-clients') - keeps no stored conversation to go "
                + "on with, for handed again it would meet the same wall: its next message, in the chat or in a --resume, begins a "
                + "new conversation from the engine's compaction of it, made as a step's conversation is - the whole conversation "
                + "since the last compaction, the person's messages as they were said - and said once, as the turn given it begins.",
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>The side-tasks topic says which failure to write a side-task's owner another name mends, and the code of every other.</summary>
    [Fact]
    public void TheSideTasksTopic_SaysWhichFailureToWriteItsOwnerAnotherNameMends()
        => Assert.Contains(
            $"--name gives it one, refused ({HarnessExit.Refused}) where another side-task holds that name, whose records are named as that one's, "
                + "and where the file system takes no file of that name. An owner file that cannot be written for anything else - a full disk - ends "
                + $"the command, for a new side-task and one opened again alike, in that failure's code ({HarnessExit.FileFailed}).",
            Prose.Words(HelpText.Of("side-tasks").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The side-tasks topic says its agent is pushed nothing of the graph, as a step with the tool is: every message as
    /// the person typed it, on every client and in a launch held open, the map and each message's pack asked of the tool's
    /// own operations, named as the tool names them - so a reader never looks for a map or a pack at a message's head.
    /// </summary>
    [Fact]
    public void TheSideTasksTopic_SaysItsAgentIsPushedNothingOfTheGraph_AndPullsTheMapAndThePack()
    {
        var prose = Prose.Words(HelpText.Of("side-tasks").StandardOutput);

        Assert.Contains(
            "and no narrowing of its reads. Pull, not push, as for a step with the tool: nothing of the graph is pushed into its "
                + "messages - each reaches the agent as the person typed it, on every client, a line posted to a Claude Code launch "
                + "held open for a chat among them - and the repository map, made once from the base as it stands when it is first asked for, "
                + "and the context pack of each message the person types, made as its first page is asked, are asked of the tool's "
                + $"{DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Map)} and "
                + $"{DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Pack)}, from page 1, "
                + $"{DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf(DssHarness.Core.Agents.Runtime.GraphOp.Find)} breaking its "
                + "ties by how near each node is to the last message's work.",
            prose,
            StringComparison.Ordinal);
    }
}
