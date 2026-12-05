using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Tests;

/// <summary>
/// The runner skeleton: it drives a client through the contract end to end - launch, stream, end - over a fake only,
/// with the stored stream always attached and handed each event first, the events numbered by the one pump a run has
/// and stamped when they were posted, both ends of every run written by the runner, and the run's own record written
/// beside its stream once the stream is whole. Nothing here is live, and no provider is named.
/// </summary>
public sealed class AgentRunnerTests
{
    /// <summary>
    /// End to end: the client is launched with its run - the prompt filled from its template, the places as the step
    /// named them, the step's directory its own - what happens is streamed to the caller in order between the runner's
    /// two ends, and how it ended is answered and written beside the stream.
    /// </summary>
    [Fact]
    public async Task TheRunnerDrivesAClient_FromLaunchToStreamToEnd()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient
        {
            Script = async (run, events, _) =>
            {
                await events.EmitAsync(new SessionStarted(FakeClient.ClientName, "model-x", "hash", [], [], HandedConversation: false));
                await events.EmitAsync(new TextDelta("work"));
                await events.EmitAsync(new AssistantMessage("work done", []));

                return Completed(run);
            },
        };

        var seen = new List<AgentEvent>();

        var search = new AgentWebSearch([], 4, new Dictionary<string, DssHarness.Core.Web.Search.WebSearchKey>());
        var entries = new AgentEntries(new AgentProviderConfig { Name = "anthropic" }, new AgentModelConfig { Code = "model-x" }, new AgentClientConfig { MaxRetries = 2 });
        var step = Step(temp, prompt: "do the login form") with { WebSearch = search, Withheld = ["DEPLOY_TOKEN"], Entries = entries };

        var result = await Runner(client).RunAsync(step, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal("do the login form", client.Run!.UserPrompt);
        Assert.Same(search, client.Run.WebSearch);
        Assert.Same(entries, client.Run.Entries);
        Assert.Equal(["DEPLOY_TOKEN"], client.Run.Withheld);
        Assert.Equal("be terse", client.Run.SystemPrompt);
        Assert.Equal(WorkDirectory(temp), client.Run.Workspace.WorkingDirectory);
        Assert.Equal(StepDirectory(temp), client.Run.StepDirectory);
        Assert.Equal(Path.Combine(temp.Path, ".orchestrators", "r1", "agents", "a7", "sessions"), client.Run.SessionsDirectory);

        Assert.Equal(["runStarted", "sessionStarted", "textDelta", "assistantMessage", "runFinished"], seen.Select(Kind));
        Assert.Equal(["runStarted", "sessionStarted", "assistantMessage", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal(new RunStarted(1) { At = seen[0].At, Seq = 1 }, seen[0]);
        // The run's end says the turns its result took, so its stream alone says them.
        Assert.Equal(new RunFinished(AgentRunStatus.Completed) { Turns = 1, At = seen[^1].At, Seq = 5 }, seen[^1]);
        Assert.Equal(JsonSerializer.Serialize(result, JsonStateFile.Options) + "\n", File.ReadAllText(ResultFile(temp)));
    }

    /// <summary>
    /// A Claude Code launch the engine decided runs with no isolation of the operating system's says so as Claude Code
    /// starts, in its own stream, right after the run starts; the client is handed what its whole process runs under, never
    /// the decision its asker releases; and the result records the isolation the launch ran under - one that runs under a
    /// mechanism says no notice and records the mechanism, and so does one whose client throws, its process started.
    /// </summary>
    [Fact]
    public async Task ALaunchWithoutIsolation_SaysSoAtItsStart_AndItsResultRecordsWhatItRanUnder()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var without = new DssHarness.Core.Agents.Isolation.LaunchIsolation("preferred", null, "bubblewrap is not here", "install it");
        var seen = new List<AgentEvent>();

        var result = await Runner(client).RunAsync(Step(temp) with { Isolation = without }, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(["runStarted", "notice", "runFinished"], seen.Select(Kind));
        Assert.Equal(new Notice(without.Notice!) { At = seen[1].At, Seq = 2 }, seen[1]);
        Assert.Null(client.Run!.Isolation);
        Assert.Equal(new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("preferred") { None = "bubblewrap is not here" }, result.Isolation);
        Assert.Contains("\"isolation\": {\n    \"mode\": \"preferred\",\n    \"none\": \"bubblewrap is not here\"\n  }", File.ReadAllText(ResultFile(temp)), StringComparison.Ordinal);

        seen.Clear();
        var under = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = DssHarness.Core.Processes.IsolationProfile.Nothing };
        var isolated = await Runner(client).RunAsync(Step(temp) with { Isolation = under, Attempt = 2 }, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(["runStarted", "runFinished"], seen.Select(Kind));
        Assert.Equal(under.ForClaudeCode, client.Run!.Isolation);
        Assert.Same(under.Mechanism, client.Run.Isolation!.Mechanism);
        Assert.Equal(new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { Mechanism = "bubblewrap", Version = "0.9.0" }, isolated.Isolation);

        var throwing = new FakeClient { Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, Script = (_, _, _) => throw new HarnessException(HarnessExit.CommandFailed, "the client failed") };

        await Assert.ThrowsAsync<HarnessException>(() => Runner(throwing).RunAsync(Step(temp) with { Isolation = under, Attempt = 3 }, events: null, TestContext.Current.CancellationToken));
        Assert.Equal(new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { Mechanism = "bubblewrap", Version = "0.9.0" }, ReadResult(temp).Isolation);
    }

    /// <summary>
    /// A launch over a linked worktree an earlier version of this tool made says so at its start, in its own stream, right
    /// after the run starts - each tree one saying - for inside the isolation git add and git fetch fail there, and the
    /// remedy names the verbs that give the agent a repository of its own.
    /// </summary>
    [Fact]
    public async Task ALaunchOverALegacyLinkedWorktree_SaysSoAtItsStart()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var isolation = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null)
        {
            LegacyWorktrees = [$"'{Path.Combine(temp.Path, "wt")}' is a linked worktree an earlier version made: git add and fetch fail there; delete-agent and a new agent give it a repository of its own"],
        };
        var seen = new List<AgentEvent>();

        await Runner(client).RunAsync(Step(temp) with { Isolation = isolation }, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(["runStarted", "notice", "runFinished"], seen.Select(Kind));
        Assert.Equal(new Notice(isolation.LegacyWorktrees[0]) { At = seen[1].At, Seq = 2 }, seen[1]);
    }

    /// <summary>
    /// A launch under a mechanism that leaves something reached says what at its start, as one under none does; and what its
    /// work made in the trees' git directories that no git may go on over fails its run, saying it, in its result and its
    /// record's end.
    /// </summary>
    [Fact]
    public async Task ALaunchUnderAMechanismThatLeavesSomething_SaysIt_AndOneThatMadeAPointer_Fails()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, Script = (run, _, _) => Task.FromResult(Completed(run)) };
        const string Made = "'x' was made while it ran";
        var leaving = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0") { Leaves = "abstract Unix sockets" }, null, null)
        {
            After = (_, _) => Task.FromResult<string?>(Made),
        };
        var seen = new List<AgentEvent>();

        var result = await Runner(client).RunAsync(Step(temp) with { Isolation = leaving }, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(["runStarted", "notice", "runFinished"], seen.Select(Kind));
        Assert.Equal(new Notice("the agent runs inside bubblewrap, which leaves abstract Unix sockets reached") { At = seen[1].At, Seq = 2 }, seen[1]);
        Assert.Equal((AgentRunStatus.Failed, Made), (result.Status, result.Error));
        Assert.Equal((AgentRunStatus.Failed, Made), (((RunFinished)seen[2]).Status, ((RunFinished)seen[2]).Error));
    }

    /// <summary>
    /// A run the engine keeps elsewhere than an agent's steps - the run's reporter, whose attempt's files belong under
    /// the run's <c>asks/</c> - keeps its stream, its record and its first message there, by the directory its request
    /// names.
    /// </summary>
    [Fact]
    public async Task ARunKeptElsewhereThanAnAgentsSteps_KeepsItsRecordsWhereItsRequestNames()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var asks = Path.Combine(temp.Path, ".orchestrators", "r1", "asks", "20261030T101000Z-1f3ab");

        var result = await Runner(client).RunAsync(Step(temp) with { RecordDirectory = asks }, events: null, TestContext.Current.CancellationToken);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.True(File.Exists(Path.Combine(asks, StoredStream.FileName)), "the stored stream is kept where the request names");
        Assert.True(File.Exists(Path.Combine(asks, AgentRunner.ResultFileName)), "and the run's own record beside it");
        Assert.True(File.Exists(Path.Combine(asks, "user.md")), "and the first user message as sent");
        Assert.False(Directory.Exists(StepDirectory(temp)), "and nothing under the agent's steps");
    }

    /// <summary>
    /// A client that throws leaves a record that says it failed - the run's last line and <c>result.json</c> alike - and
    /// its failure is raised once both are written; where a listener failed too, the run's own failure is the one
    /// answered with.
    /// </summary>
    [Fact]
    public async Task AClientThatThrows_LeavesARecordThatSaysItFailed_AndItsFailureIsRaisedAfter()
    {
        using var temp = new TempDirectory();
        var failing = new CallbackSink(_ => throw new InvalidOperationException("the sink broke"));
        var client = new FakeClient
        {
            Script = async (_, events, _) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));
                throw new HarnessException(HarnessExit.CommandFailed, "the client failed");
            },
        };

        var failed = await Assert.ThrowsAsync<HarnessException>(
            () => Runner(client).RunAsync(Step(temp), failing, TestContext.Current.CancellationToken));

        Assert.Equal("the client failed", failed.Message);
        Assert.Equal(["runStarted", "messageSent", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal("""{"kind":"runFinished","status":"Failed","error":"the client failed"}""", WithoutWhenAndWhere(Lines(temp)[^1]));

        var recorded = ReadResult(temp);

        Assert.Equal(AgentRunStatus.Failed, recorded.Status);
        Assert.Equal("the client failed", recorded.Error);
        Assert.Equal("model-x", recorded.Model);
    }

    /// <summary>
    /// A hard stop ends the run cancelled: the record's last line and <c>result.json</c> say the run was stopped, and the
    /// stop the client threw is raised after them.
    /// </summary>
    [Fact]
    public async Task AHardStop_EndsTheRunCancelled_RecordedBeforeItIsRaised()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));
                await stop.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("never reached");
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Runner(client).RunAsync(Step(temp), events: null, stop.Token).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(["runStarted", "messageSent", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal($$"""{"kind":"runFinished","status":"Cancelled","error":"{{AgentRunner.StoppedError}}"}""", WithoutWhenAndWhere(Lines(temp)[^1]));
        Assert.Equal(AgentRunStatus.Cancelled, ReadResult(temp).Status);
    }

    /// <summary>
    /// The two ends of a run are the runner's own: a client that emits either is refused, and the run ends failed,
    /// saying why - its record holding one end of each kind and no more.
    /// </summary>
    [Fact]
    public async Task AClientThatEmitsAnEndOfTheRun_IsRefused()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient
        {
            Script = async (_, events, _) =>
            {
                await events.EmitAsync(new RunFinished(AgentRunStatus.Completed));
                throw new InvalidOperationException("never reached");
            },
        };

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Runner(client).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken));

        const string Refusal = "'RunFinished' is the runner's own event, which a client never emits: the runner writes each end of every run itself.";

        Assert.Equal(Refusal, refused.Message);
        Assert.Equal(["runStarted", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal($$"""{"kind":"runFinished","status":"Failed","error":"{{Refusal}}"}""", WithoutWhenAndWhere(Lines(temp)[^1]));
    }

    /// <summary>
    /// A client is handed no writer of the step's record: nothing in its run is a sink, the stored stream least of all,
    /// so the one way into the record is the events it emits to the pump, numbered and stamped there and written one at
    /// a time.
    /// </summary>
    [Fact]
    public void AClientsRun_HandsItNoWriterOfTheRecord()
        => Assert.Empty(typeof(AgentRun).GetProperties()
            .Where(property => typeof(IAgentEventSink).IsAssignableFrom(property.PropertyType) || typeof(IDisposable).IsAssignableFrom(property.PropertyType))
            .Select(property => property.Name));

    /// <summary>
    /// A step run again is the same instance, and its next attempt appends to the same stream: each attempt begins with
    /// its own <see cref="RunStarted"/> and is numbered from one again, so the newest attempt is what follows the last
    /// beginning - after an attempt that ended, and after one a kill cut off with no end and a torn line.
    /// </summary>
    [Fact]
    public async Task TheNextAttempt_AppendsToTheSameStream_BeginningWithItsOwnStart()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        await Runner(client).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        // What a kill leaves of attempt 2: its beginning, a message, no end, and a line begun and never ended.
        File.AppendAllText(StreamFile(temp), """{"kind":"runStarted","attempt":2,"at":"2026-10-18T00:00:00+00:00","seq":1}""" + "\n" + "{\"kind\":\"messageS");

        await Runner(client).RunAsync(Step(temp, attempt: 3), events: null, TestContext.Current.CancellationToken);

        var lines = Lines(temp);

        Assert.Equal(
            ["runStarted", "sessionStarted", "assistantMessage", "runFinished", "runStarted", "runStarted", "sessionStarted", "assistantMessage", "runFinished"],
            lines.Select(LineKind));

        var newest = lines.Skip(lines.FindLastIndex(line => LineKind(line) == "runStarted")).ToList();

        // Numbered from one again: the delta, third, was numbered and not stored.
        Assert.Equal(3, (int)JsonNode.Parse(newest[0])!["attempt"]!);
        Assert.Equal([1L, 2L, 4L, 5L], newest.Select(line => (long)JsonNode.Parse(line)!["seq"]!));
    }

    /// <summary>
    /// An attempt is counted from one: a request for any other is refused before anything is opened or written, for a
    /// record whose attempts cannot be told apart is one no continuation can be written from.
    /// </summary>
    [Fact]
    public async Task AnAttemptBelowOne_IsRefused_BeforeAnythingIsWritten()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();

        var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Runner(client).RunAsync(Step(temp, attempt: 0), events: null, TestContext.Current.CancellationToken));

        Assert.Equal("step.Attempt", refused.ParamName);
        Assert.Null(client.Run);
        Assert.False(Directory.Exists(StepDirectory(temp)));
    }

    /// <summary>
    /// The events of a run are numbered by the pump, in order, and every sink is called serially with the same numbered
    /// event: no maker of an event numbers it, and no sink sees another order.
    /// </summary>
    [Fact]
    public async Task TheEventsAreNumberedByThePump_AndEverySinkSeesTheSameOrder()
    {
        using var temp = new TempDirectory();
        var first = new Collecting([]);
        var second = new Collecting([]);
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        await Runner(client).RunAsync(Step(temp), new Split(first, second), TestContext.Current.CancellationToken);

        Assert.Equal([1L, 2L, 3L, 4L, 5L], first.Seen.Select(@event => @event.Seq));
        Assert.Equal(first.Seen.Select(@event => @event.Seq), second.Seen.Select(@event => @event.Seq));

        // The record keeps each number as the pump gave it: the delta's is the one it does not store.
        Assert.Equal([1L, 2L, 4L, 5L], Lines(temp).Select(line => (long)JsonNode.Parse(line)!["seq"]!));
    }

    /// <summary>
    /// An event is stamped when it was posted, not when a sink got it: under backpressure, an event waits behind a slow
    /// sink, and the time it is given is the time it happened.
    /// </summary>
    [Fact]
    public async Task AnEventIsStampedWhenItWasPosted_NotWhenASinkGotIt()
    {
        var clock = new ManualClock();
        var start = clock.GetUtcNow();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<AgentEvent>();
        var record = new CallbackSink(
            @event =>
            {
                if (@event.Seq == 1)
                {
                    gate.Task.Wait(TimeSpan.FromSeconds(30));
                }

                seen.Add(@event);
            });

        var pump = new AgentEventPump(record, clock, TestContext.Current.CancellationToken);

        await pump.EmitAsync(new Notice("first"));
        clock.Advance(TimeSpan.FromSeconds(5));
        await pump.EmitAsync(new Notice("second"));
        clock.Advance(TimeSpan.FromSeconds(5));

        gate.SetResult();
        await pump.DisposeAsync();

        Assert.Equal([start, start.AddSeconds(5)], seen.Select(@event => @event.At));
    }

    /// <summary>
    /// The stored stream is handed each event before any listener is: whatever a listener does with an event, the
    /// record already holds it.
    /// </summary>
    [Fact]
    public async Task TheRecordHasEachEvent_BeforeAnyListenerIsHandedIt()
    {
        using var temp = new TempDirectory();
        var linesWhenSeen = new List<int>();
        var listener = new CallbackSink(
            @event =>
            {
                if (@event is not TextDelta)
                {
                    linesWhenSeen.Add(ReadBeside(StreamFile(temp)).Length);
                }
            });
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        await Runner(client).RunAsync(Step(temp), listener, TestContext.Current.CancellationToken);

        Assert.Equal([1, 2, 3, 4], linesWhenSeen);
    }

    /// <summary>
    /// A listener that hangs holds the run only until the hard stop: then it is let go, the record takes every event
    /// that waited behind it and the run's end, and the run is answered stopped.
    /// </summary>
    [Fact]
    public async Task AHangingListener_IsLetGoAtTheHardStop_AndTheRecordEndsWhole()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var hung = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var listener = new HangingSink(hung.Task, from: 2);
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("one", AgentMessageKind.FirstPrompt));
                await events.EmitAsync(new AssistantMessage("two", []));
                await events.EmitAsync(new AssistantMessage("three", []));
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("never reached");
            },
        };

        var running = Runner(client).RunAsync(Step(temp), listener, stop.Token);

        await listener.Holding.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(["runStarted", "messageSent", "assistantMessage", "assistantMessage", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal(AgentRunStatus.Cancelled, ReadResult(temp).Status);
    }

    /// <summary>
    /// A producer waiting for room behind sinks that hold their ground stops waiting at the hard stop: a sink that hangs
    /// holds no producer past it.
    /// </summary>
    [Fact]
    public async Task AProducerWaitingForRoom_StopsWaitingAtTheHardStop()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var record = new CallbackSink(_ => gate.Task.Wait(TimeSpan.FromSeconds(30)));
        var pump = new AgentEventPump(record, TimeProvider.System, stop.Token);

        var producing = Task.Run(
            async () =>
            {
                for (var count = 0; count < AgentEventPump.Capacity + 10; count++)
                {
                    await pump.EmitAsync(new Notice("n"));
                }
            },
            TestContext.Current.CancellationToken);

        var sprint = await Task.WhenAny(producing, Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken));

        Assert.NotSame(producing, sprint);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => producing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        gate.SetResult();
        await pump.DisposeAsync();
    }

    /// <summary>
    /// A listener that throws gets no more events - the others keep theirs, and the stored stream keeps its record whole -
    /// and its exception is raised once the run has ended: what the agent said is not lost to what a listener did.
    /// </summary>
    [Fact]
    public async Task AListenerThatThrows_GetsNoMoreEvents_AndItsFailureRaisesAfterTheRunEnded()
    {
        using var temp = new TempDirectory();
        var broken = 0;
        var goneBad = false;
        var failing = new CallbackSink(
            @event =>
            {
                if (@event is AssistantMessage)
                {
                    goneBad = true;
                }

                if (goneBad)
                {
                    broken++;
                    throw new InvalidOperationException("the sink broke");
                }
            });
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Runner(client).RunAsync(Step(temp), failing, TestContext.Current.CancellationToken));

        Assert.Equal("the sink broke", failed.Message);

        // It broke once and was given no more: the run finished around it without asking it again.
        Assert.Equal(1, broken);

        // The record is whole: the stream took every event, the failing listener's among them.
        Assert.Equal(["runStarted", "sessionStarted", "assistantMessage", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal(AgentRunStatus.Completed, ReadResult(temp).Status);
    }

    /// <summary>
    /// Where the step's record cannot be written, the run is not one to go on with: the client is stopped through the
    /// token it was handed, the record keeps what it had, and the result - answered, written, and handed to a listener as
    /// the run's end - says the run failed, naming the record and what kept it from being written.
    /// </summary>
    [Fact]
    public async Task WhereTheRecordCannotBeWritten_TheClientIsStopped_AndTheResultSaysTheRunFailedNamingIt()
    {
        using var temp = new TempDirectory();
        var disk = new FullDiskFileSystem(Disk());
        var seen = new List<AgentEvent>();
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("one", AgentMessageKind.FirstPrompt));
                await Until(() => Lines(temp).Count == 2);

                // The record has every line so far; the next is the one the full disk refuses.
                disk.Full = true;
                await events.EmitAsync(new AssistantMessage("two", []));

                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    disk.Full = false;
                }

                throw new InvalidOperationException("never reached");
            },
        };

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System)
            .RunAsync(Step(temp), new Collecting(seen), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {FullDiskFileSystem.Why}";

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(error, result.Error);
        Assert.Equal(["runStarted", "messageSent"], Lines(temp).Select(LineKind));
        Assert.Equal(new RunFinished(AgentRunStatus.Failed, error) { At = seen[^1].At, Seq = 4 }, seen[^1]);
        Assert.Equal(AgentRunStatus.Failed, ReadResult(temp).Status);
        Assert.Equal(error, ReadResult(temp).Error);
    }

    /// <summary>
    /// Where the record fails on an event the client emitted just before it returned, the run's end is made only once that
    /// event has been tried: the client said it completed, and the run failed all the same, its end and its result alike.
    /// </summary>
    [Fact]
    public async Task WhereTheRecordFailsAfterTheClientReturned_TheRunStillFails()
    {
        using var temp = new TempDirectory();
        var disk = new SlowToFail(Disk(), failing: 3, after: TimeSpan.FromMilliseconds(500));
        var seen = new List<AgentEvent>();
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System).RunAsync(Step(temp), new Collecting(seen), TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {SlowToFail.Why}";

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(error, result.Error);
        Assert.Equal(["runStarted", "sessionStarted"], Lines(temp).Select(LineKind));

        // What the client did stands in the failed run's end: the turn it took is said.
        Assert.Equal(new RunFinished(AgentRunStatus.Failed, error) { Turns = 1, At = seen[^1].At, Seq = 5 }, seen[^1]);
        Assert.Equal(error, ReadResult(temp).Error);
    }

    /// <summary>
    /// A record that fails on a line and then will not close either is lost once, not twice: the run is answered failed,
    /// naming the first failure, <c>result.json</c> is written, and what the close raised does not escape before it.
    /// </summary>
    [Fact]
    public async Task WhereTheRecordFailsAndThenWillNotClose_TheRunFailsNamingTheFirstFailure()
    {
        using var temp = new TempDirectory();
        var disk = new WillNotClose(Disk(), failing: 3);
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {WillNotClose.Unwritten}";

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(error, result.Error);
        Assert.Equal(1, disk.Closings);
        Assert.Equal(AgentRunStatus.Failed, ReadResult(temp).Status);
        Assert.Equal(error, ReadResult(temp).Error);
    }

    /// <summary>
    /// A record every line of which was written but that will not close is a record lost all the same: its last lines may
    /// not be on the disk, so the run is answered failed, naming the record and what the close raised, and
    /// <c>result.json</c> says so rather than the close's failure escaping before it is written.
    /// </summary>
    [Fact]
    public async Task WhereTheRecordWillNotClose_TheRunFailsNamingIt()
    {
        using var temp = new TempDirectory();
        var disk = new WillNotClose(Disk(), failing: null);
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be closed whole, so its last lines may not be on the disk: {WillNotClose.Unclosed}";

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(error, result.Error);
        Assert.Equal(["runStarted", "sessionStarted", "assistantMessage", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal(error, ReadResult(temp).Error);
    }

    /// <summary>
    /// A callback on the stop the runner raised for a lost record that throws - the client's, or whoever holds the token -
    /// is kept as a listener's failure is: the run's end and <c>result.json</c> are written, saying the run failed for
    /// its record, and the callback's failure is raised after them.
    /// </summary>
    [Fact]
    public async Task ACallbackOnTheStopThatThrows_IsRaisedAfterTheResultIsWritten()
    {
        using var temp = new TempDirectory();
        var disk = new SlowToFail(Disk(), failing: 3, after: TimeSpan.Zero);
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("one", AgentMessageKind.FirstPrompt));
                token.Register(static () => throw new InvalidOperationException("the callback broke"));
                await events.EmitAsync(new AssistantMessage("two", []));
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("never reached");
            },
        };

        var raised = await Assert.ThrowsAsync<AggregateException>(
            () => new AgentRunner([client], disk, Elevation.User, TimeProvider.System)
                .RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(["the callback broke"], raised.InnerExceptions.Select(inner => inner.Message));
        Assert.Equal(["runStarted", "messageSent"], Lines(temp).Select(LineKind));
        Assert.Equal(AgentRunStatus.Failed, ReadResult(temp).Status);
        Assert.Equal(
            $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {SlowToFail.Why}",
            ReadResult(temp).Error);
    }

    /// <summary>
    /// <c>result.json</c> is written only once the stream is whole: a listener handed the run's end finds the stream
    /// ending in it, and no result written yet.
    /// </summary>
    [Fact]
    public async Task TheResultIsWritten_OnlyOnceTheStreamIsWhole()
    {
        using var temp = new TempDirectory();
        bool? resultThere = null;
        string? lastLine = null;
        var listener = new CallbackSink(
            @event =>
            {
                if (@event is RunFinished)
                {
                    resultThere = File.Exists(ResultFile(temp));
                    lastLine = ReadBeside(StreamFile(temp))[^1];
                }
            });
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        await Runner(client).RunAsync(Step(temp), listener, TestContext.Current.CancellationToken);

        Assert.False(resultThere);
        Assert.Equal("runFinished", LineKind(lastLine!));
        Assert.True(File.Exists(ResultFile(temp)));
    }

    /// <summary>
    /// The run's own record and its stream are written through the file system the runner was given: the stream opened
    /// for appending, and the first user message (<c>user.md</c>, before the client is taken) and <c>result.json</c>
    /// (after the stream's last line) each put in place in one step, so one that is there was written whole.
    /// </summary>
    [Fact]
    public async Task TheRecordsAreWritten_ThroughTheFileSystemTheRunnerWasGiven()
    {
        using var temp = new TempDirectory();
        var disk = new RecordingDisk(Disk());
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        await new AgentRunner([client], disk, Elevation.User, TimeProvider.System).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        Assert.Equal([StreamFile(temp)], disk.Appended);
        Assert.Equal([UserMdFile(temp), ResultFile(temp)], disk.Written);
    }

    /// <summary>
    /// Stream yields what happens as it happens: the first events reach the reader while the client is still at work,
    /// waiting on what the reader does next, and the rest follow until the run has ended.
    /// </summary>
    [Fact]
    public async Task Stream_YieldsWhatHappensAsItHappens()
    {
        using var temp = new TempDirectory();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeClient
        {
            Script = async (run, events, _) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));
                await gate.Task.WaitAsync(TimeSpan.FromSeconds(60));
                await events.EmitAsync(new AssistantMessage("done", []));

                return Completed(run);
            },
        };

        var reading = Runner(client).Stream(Step(temp), TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        var seen = new List<AgentEvent>();

        try
        {
            // The client waits for the gate, which only this reader opens: the two events before it come while it waits.
            for (var count = 0; count < 2; count++)
            {
                Assert.True(await reading.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
                seen.Add(reading.Current);
            }

            gate.SetResult();

            while (await reading.MoveNextAsync())
            {
                seen.Add(reading.Current);
            }
        }
        finally
        {
            await reading.DisposeAsync();
        }

        Assert.Equal(["runStarted", "messageSent", "assistantMessage", "runFinished"], seen.Select(Kind));
        Assert.Equal([1L, 2L, 3L, 4L], seen.Select(@event => @event.Seq));
    }

    /// <summary>
    /// A reader that stops early leaves the run to finish on its own, writing its whole record, and what the run then
    /// raises is seen to: a failure no reader is left to take is never raised unobserved.
    /// </summary>
    [Fact]
    public async Task AReaderThatStopsEarly_LeavesTheRunToFinishAlone_AndItsFailureIsSeenTo()
    {
        using var temp = new TempDirectory();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unobserved = new List<Exception>();
        var client = new FakeClient
        {
            Script = async (_, events, _) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));
                await gate.Task.WaitAsync(TimeSpan.FromSeconds(30));
                throw new InvalidOperationException("the client failed alone");
            },
        };

        void Seen(object? sender, UnobservedTaskExceptionEventArgs raised)
        {
            if (raised.Exception.Flatten().InnerExceptions.Any(inner => inner.Message == "the client failed alone"))
            {
                lock (unobserved)
                {
                    unobserved.Add(raised.Exception);
                }
            }
        }

        TaskScheduler.UnobservedTaskException += Seen;

        try
        {
            Assert.IsType<RunStarted>(await FirstOfAsync(Runner(client), Step(temp)));

            gate.SetResult();

            await Until(() => File.Exists(ResultFile(temp)));
            await Until(() => ReadResult(temp).Status == AgentRunStatus.Failed);

            for (var round = 0; round < 10; round++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Seen;
        }

        Assert.Equal(["runStarted", "messageSent", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Empty(unobserved);
    }

    /// <summary>
    /// Where no client can be taken, the run never began and the configuration is why: a record of the step exists all
    /// the same - its stream's two ends and a <c>result.json</c> saying it was not started and why - since a step that
    /// was not started is a step of the run whose record says so, and the result names where the step's records are.
    /// Nothing else is written there but the stream's claim.
    /// </summary>
    [Fact]
    public async Task WhereNoClientCanBeTaken_TheRunNeverBegan_SayingTheConfiguration()
    {
        using var temp = new TempDirectory();

        var result = await Runner(new FakeClient()).RunAsync(Step(temp, client: "not-there"), events: null, TestContext.Current.CancellationToken);

        Assert.Equal(AgentRunStatus.NotStarted, result.Status);
        Assert.Equal(AgentNotStartedBecause.ConfigurationWrong, result.NotStartedBecause);
        Assert.Equal("No agent client named 'not-there' is registered.", result.Error);
        Assert.Equal(HarnessExit.ConfigInvalid, result.ToOutcome().ExitCode);

        // The lists the plan says are always filled are, even here.
        Assert.Empty(result.Files);
        Assert.Empty(result.Served);
        Assert.Empty(result.Assumptions);

        // The stream's writer leaves its claim beside it, as every writer of an appended record does.
        Assert.Equal(
            [AgentRunner.ResultFileName, StoredStream.FileName, StoredStream.FileName + PhysicalAppendFile.ClaimSuffix],
            Directory.EnumerateFileSystemEntries(StepDirectory(temp)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["runStarted", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal("""{"kind":"runFinished","status":"NotStarted","error":"No agent client named 'not-there' is registered."}""", WithoutWhenAndWhere(Lines(temp)[^1]));
        Assert.Equal(
            """
            {
              "status": "NotStarted",
              "notStartedBecause": "ConfigurationWrong",
              "model": "model-x",
              "turns": 0,
              "toolCalls": 0,
              "duration": "00:00:00",
              "denials": 0,
              "filesWritten": 0,
              "webRequests": 0,
              "compactions": 0,
              "retries": 0,
              "error": "No agent client named 'not-there' is registered.",
              "assumptions": [],
              "questions": [],
              "served": [],
              "files": [],
              "keysRefused": [],
              "sessionFilesRemoved": [],
              "uncontained": []
            }

            """,
            File.ReadAllText(ResultFile(temp)));
    }

    /// <summary>
    /// A step whose output is held to a schema outside the subset every answer is held to never begins: the client is
    /// never asked - no paid request is sent for an answer no gate could read - and the run says the configuration is
    /// why, naming each place in the schema the subset does not read.
    /// </summary>
    [Fact]
    public async Task AStepWhoseOutputSchemaIsOutsideTheSubset_NeverBegins_AndNoClientIsAsked()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();
        const string schema = """{"type":"object","properties":{"answer":{"type":"string"},"text":null},"allOf":[{"if":{},"then":{}}]}""";
        var problems = string.Join("; ", DssHarness.Core.Schemas.JsonSchemaSubset.SubsetProblems(System.Text.Json.Nodes.JsonNode.Parse(schema)!));

        var result = await Runner(client).RunAsync(Step(temp) with { Output = new AgentOutput("advice", schema) }, events: null, TestContext.Current.CancellationToken);

        Assert.Null(client.Run);
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (result.Status, result.NotStartedBecause));
        Assert.NotEmpty(problems);
        Assert.Equal($"The step's output 'advice' is held to a schema this engine does not read: {problems}.", result.Error);
    }

    /// <summary>
    /// A step that names no client is worked by the one there is; where there are two, none is taken, and the run never
    /// began, saying which are registered.
    /// </summary>
    [Fact]
    public async Task WhereTwoClientsAreRegisteredAndNoneIsNamed_TheRunNeverBegan_NamingThem()
    {
        using var temp = new TempDirectory();
        var first = new FakeClient();
        var second = new FakeClient { Name = "other" };

        var result = await new AgentRunner([first, second], Disk(), Elevation.User, TimeProvider.System).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        Assert.Equal(AgentRunStatus.NotStarted, result.Status);
        Assert.Equal(AgentNotStartedBecause.ConfigurationWrong, result.NotStartedBecause);
        Assert.Equal(
            "The step names no agent client, and 2 are registered ('fake', 'other'): where there is more than one, a step names the one it is worked by.",
            result.Error);
        Assert.Null(first.Run);
        Assert.Null(second.Run);
    }

    /// <summary>
    /// The skills a step was given and the session id the engine made before its prompt was written reach the client's
    /// run, for its stream to record the one and its session to begin as the other.
    /// </summary>
    [Fact]
    public async Task TheSkillsAndTheSessionId_ReachTheClientsRun()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();
        var skill = new AgentSkill("review", ".harness-config/skills", "SKILL.md", "digest", "folder digest", "skills/review");
        const string id = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

        await Runner(client).RunAsync(Step(temp) with { Skills = [skill], SessionId = id }, events: null, TestContext.Current.CancellationToken);

        Assert.Equal(id, client.Run!.SessionId);
        Assert.Equal([skill], client.Run.Skills);
    }

    /// <summary>
    /// The prompt is handed to the client as the request gives it - the engine filled it once, and the runner never reads
    /// it as a template again - so a value's braces, a doubled brace and another expander's group all stand as written.
    /// </summary>
    [Fact]
    public async Task ThePrompt_IsHandedAsGiven_NeverReadAsATemplateAgain()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();

        await Runner(client).RunAsync(
            Step(temp, prompt: """do {"red":["a"]} then {b}, leaving {{d}} ${e}"""),
            events: null,
            TestContext.Current.CancellationToken);

        Assert.Equal("""do {"red":["a"]} then {b}, leaving {{d}} ${e}""", client.Run!.UserPrompt);
    }

    /// <summary>
    /// The agent's bound for a handoff is the step's own where it names one, never the stall's, and three minutes where
    /// it names none.
    /// </summary>
    [Theory]
    [InlineData(42, 42)]
    [InlineData(null, 180)]
    [InlineData(0, 180)]
    public async Task TheHandoffBound_IsTheStepsOwn_ElseThreeMinutes(int? handoffSeconds, int bound)
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();

        await Runner(client).RunAsync(Step(temp, handoffSeconds: handoffSeconds), events: null, TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromSeconds(bound), client.Run!.Handoff.Bound);
        Assert.Equal(AgentLimits.DefaultHandoffBound, TimeSpan.FromSeconds(180));
    }

    /// <summary>
    /// How a run ended is the exit code its table gives: asked is the run command's own code, a hard stop is 130, and
    /// the reasons that can be retried are 21, the ones that cannot 20.
    /// </summary>
    [Theory]
    [InlineData(AgentRunStatus.Completed, 0)]
    [InlineData(AgentRunStatus.Asked, 1)]
    [InlineData(AgentRunStatus.Cancelled, 130)]
    [InlineData(AgentRunStatus.HandedOff, 130)]
    [InlineData(AgentRunStatus.Stalled, 21)]
    [InlineData(AgentRunStatus.TimedOut, 21)]
    [InlineData(AgentRunStatus.RateLimited, 21)]
    [InlineData(AgentRunStatus.MaxTurns, 20)]
    [InlineData(AgentRunStatus.Failed, 20)]
    [InlineData(AgentRunStatus.WrongModel, 20)]
    public void HowARunEnded_IsTheExitCodeItsTableGives(AgentRunStatus status, int exitCode)
        => Assert.Equal(exitCode, new AgentRunResult(status) { Served = [new AgentServedModel("model-x", 1)] }.ToOutcome().ExitCode);

    /// <summary>
    /// Where it never began, the exit code says why: a program missing is a tool missing, a key missing and an elevated
    /// tool are refusals, and a configuration that is wrong is one. Every reason there is has its row.
    /// </summary>
    [Theory]
    [InlineData(AgentNotStartedBecause.ProgramMissing, HarnessExit.ToolMissing)]
    [InlineData(AgentNotStartedBecause.KeyMissing, HarnessExit.Refused)]
    [InlineData(AgentNotStartedBecause.ConfigurationWrong, HarnessExit.ConfigInvalid)]
    [InlineData(AgentNotStartedBecause.Elevated, HarnessExit.Refused)]
    public void WhereItNeverBegan_TheExitCodeSaysWhy(AgentNotStartedBecause because, int exitCode)
    {
        Assert.Equal(exitCode, new AgentRunResult(AgentRunStatus.NotStarted, because).ToOutcome().ExitCode);
        Assert.Equal(4, Enum.GetValues<AgentNotStartedBecause>().Length);
    }

    /// <summary>
    /// No agent starts while this tool itself runs elevated: the step is recorded never started before any client is
    /// taken - the client is never handed the run - in the policy's own words, its stream's end and <c>result.json</c>
    /// alike, and its exit is a refusal.
    /// </summary>
    [Fact]
    public async Task WhileTheToolRunsElevated_NoClientIsTaken_AndTheStepIsRecordedNeverStarted()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();

        var result = await new AgentRunner([client], Disk(), new Elevation(elevated: true), TimeProvider.System)
            .RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        const string Said = "The step's agent was not started: this tool itself is running elevated, as root or an administrator: no agent starts while it does.";
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.Elevated, Said), (result.Status, result.NotStartedBecause, result.Error));
        Assert.Null(client.Run);
        Assert.Equal(HarnessExit.Refused, result.ToOutcome().ExitCode);
        Assert.Equal(["runStarted", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal($$"""{"kind":"runFinished","status":"NotStarted","error":"{{Said}}"}""", WithoutWhenAndWhere(Lines(temp)[^1]));

        var recorded = ReadResult(temp);
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.Elevated, Said), (recorded.Status, recorded.NotStartedBecause, recorded.Error));
    }

    /// <summary>
    /// A step whose policy resolves the agent's paths from another directory than the one it starts in is never begun:
    /// that policy would decide for places it is not asked about. No client is taken, and the record says why.
    /// </summary>
    [Fact]
    public async Task AStepWhosePolicyResolvesFromAnotherDirectory_IsNeverStarted()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();
        var elsewhere = temp.Combine("elsewhere");
        var step = Step(temp) with { Ground = PolicyGrounds.Of(elsewhere, [elsewhere], [WorkDirectory(temp)], [], [], []) };

        var result = await Runner(client).RunAsync(step, events: null, TestContext.Current.CancellationToken);

        var said = $"The step's policy resolves the agent's paths from '{elsewhere}', but the agent starts in '{WorkDirectory(temp)}'.";
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, said), (result.Status, result.NotStartedBecause, result.Error));
        Assert.Null(client.Run);
        Assert.Equal((AgentRunStatus.NotStarted, said), (ReadResult(temp).Status, ReadResult(temp).Error));

        // The same directory spelled as the platform folds it is the same: the step is begun.
        var same = await Runner(new FakeClient()).RunAsync(
            Step(temp) with { Ground = PolicyGrounds.Of(WorkDirectory(temp) + Path.DirectorySeparatorChar, [], [WorkDirectory(temp)], [], [], []) },
            events: null,
            TestContext.Current.CancellationToken);

        Assert.NotEqual(AgentRunStatus.NotStarted, same.Status);
    }

    /// <summary>
    /// A step whose ground holds a place the user keeps credentials in that no reader can tell - a variable naming it on a
    /// device that is no drive and no share - is never begun: no action could be kept from it. No client is taken, and the
    /// record says why, naming the variable, and what to do.
    /// </summary>
    [Fact]
    public async Task AStepWhoseGroundHoldsAPlaceNoReaderCanTell_IsNeverStarted()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();
        const string Why = @"GNUPGHOME names '\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg', on a device that is no drive and no share, whose place its text cannot tell, so GnuPG's private keys there cannot be hidden";
        var unplaced = new DssHarness.Core.Agents.Isolation.HiddenPlace(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg\secring.gpg", Directory: false) { Unplaced = Why };
        var step = Step(temp) with { Ground = PolicyGrounds.Of(WorkDirectory(temp), [], [WorkDirectory(temp)], [], [], [], credentialPlaces: [unplaced]) };

        var result = await Runner(client).RunAsync(step, events: null, TestContext.Current.CancellationToken);

        var said = $"The step's agent was not started: {Why}: set the variable to a place on a drive or a share whose names Windows keeps as they are spelt, or unset it, before this tool starts.";
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, said), (result.Status, result.NotStartedBecause, result.Error));
        Assert.Null(client.Run);
        Assert.Equal((AgentRunStatus.NotStarted, said), (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// Whether the policy's directory is the one the agent starts in is asked as the file system there compares names,
    /// whatever the machine's own rule: the directory spelt in another case is the same where that volume finds a name in
    /// any case - the step is begun - and another where it tells cases apart - never begun.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePolicysDirectory_IsTheAgentsAsItsVolumeComparesNames(bool folds)
    {
        using var temp = new TempDirectory();
        var starts = WorkDirectory(temp);
        Directory.CreateDirectory(starts);
        var otherCase = PathCase.OtherCase(starts)!;
        var client = new FakeClient();
        var step = Step(temp) with { Ground = PolicyGrounds.Of(otherCase, [], [starts], [], [], []) };

        var result = await new AgentRunner([client], new CaseOf(Disk(), starts, folds), Elevation.User, TimeProvider.System)
            .RunAsync(step, events: null, TestContext.Current.CancellationToken);

        if (folds)
        {
            Assert.NotEqual(AgentRunStatus.NotStarted, result.Status);
        }
        else
        {
            Assert.Equal(
                (AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, $"The step's policy resolves the agent's paths from '{otherCase}', but the agent starts in '{starts}'."),
                (result.Status, result.NotStartedBecause, result.Error));
            Assert.Null(client.Run);
        }
    }

    /// <summary>
    /// A step whose policy names a directory that cannot be compared with the one the agent starts in - blank, or holding
    /// a character no path does - is never begun either, and recorded as one: the comparison's failure is the
    /// configuration's, never a fault that escapes before the run's records are written.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepWhosePolicyDirectoryCannotBeCompared_IsNeverStarted_AndRecordedSo(bool holdsNul)
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();
        var resolvedFrom = holdsNul ? WorkDirectory(temp) + "\0" : string.Empty;
        var step = Step(temp) with { Ground = PolicyGrounds.Of(resolvedFrom, [], [WorkDirectory(temp)], [], [], []) };

        var result = await Runner(client).RunAsync(step, events: null, TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (result.Status, result.NotStartedBecause));
        Assert.StartsWith(
            $"The step's policy resolves the agent's paths from '{resolvedFrom}', and the agent starts in '{WorkDirectory(temp)}': the two cannot be compared (",
            result.Error,
            StringComparison.Ordinal);
        Assert.Null(client.Run);
        Assert.Equal(["runStarted", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, result.Error), (ReadResult(temp).Status, ReadResult(temp).NotStartedBecause, ReadResult(temp).Error));
    }

    /// <summary>
    /// A result a client answers that does not hold together is no ending the engine could read: the run fails, naming
    /// the client and what is wrong, and <c>result.json</c> says that - never the result as the client answered it. What a
    /// failed run keeps of it stays: what the run did and used and cost, the children it could not end, the session files
    /// it removed, its session and the keys refused; what only its own ending carried goes.
    /// </summary>
    [Fact]
    public async Task AResultThatDoesNotHoldTogether_FailsTheRun_NamingWhy_AndKeepsWhatAFailedRunKeeps()
    {
        using var temp = new TempDirectory();
        var usage = new AgentUsageReport(new AgentUsage(100, 20, 0, 0, 0, 0), [], new AgentCost(Reported: 0.25m));
        var client = new FakeClient
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Session: "s-1", Usage: usage, Turns: 3)
            {
                Limit = new AgentAccountLimit(BalanceSpent: true),
                Uncontained = ["child 41 left a process its container could not reach"],
                SessionFilesRemoved = ["s-1.jsonl"],
                KeysRefused = ["KEY_A"],
            }),
        };

        var result = await Runner(client).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        const string Said = "Client 'fake' answered a result that does not hold together: it ended Completed, and names an account's limit, which only a run that ended RateLimited does.";
        Assert.Equal((AgentRunStatus.Failed, Said, null), (result.Status, result.Error, result.Limit));

        foreach (var kept in new[] { result, ReadResult(temp) })
        {
            Assert.Equal((AgentRunStatus.Failed, Said, "s-1", 3, "done"), (kept.Status, kept.Error, kept.Session, kept.Turns, kept.FinalText));
            Assert.Equal(0.25m, kept.Usage?.Cost?.Usd);
            Assert.Equal(["child 41 left a process its container could not reach"], kept.Uncontained);
            Assert.Equal(["s-1.jsonl"], kept.SessionFilesRemoved);
            Assert.Equal(["KEY_A"], kept.KeysRefused);
        }
    }

    /// <summary>
    /// Where what a failed run would keep of a client's result is itself what does not hold together - a count below
    /// naught, a list never written - the run fails bare, naming why, for no result is written that does not read back.
    /// </summary>
    [Fact]
    public async Task AResultWhoseKeptPartsDoNotHoldTogether_FailsTheRunBare()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Session: "s-1", Turns: -1) { KeysRefused = ["KEY_A"] }),
        };

        var result = await Runner(client).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        const string Said = "Client 'fake' answered a result that does not hold together: its turns is -1, and a count is never below naught.";

        foreach (var bare in new[] { result, ReadResult(temp) })
        {
            Assert.Equal((AgentRunStatus.Failed, Said, "model-x", null, 0, null), (bare.Status, bare.Error, bare.Model, bare.Session, bare.Turns, bare.FinalText));
            Assert.Empty(bare.KeysRefused);
        }
    }

    /// <summary>
    /// A run whose record is lost fails however it ended, and what only its own ending carried goes with that ending: a
    /// run that handed off fails with no handoff, so its result still holds together and is written.
    /// </summary>
    [Fact]
    public async Task WhereTheRecordIsLost_ARunThatHandedOff_FailsWithoutItsHandoff()
    {
        using var temp = new TempDirectory();
        var disk = new SlowToFail(Disk(), failing: 3, after: TimeSpan.FromMilliseconds(500));
        var client = new FakeClient
        {
            Script = async (_, events, _) =>
            {
                await Scripted(events);
                return new AgentRunResult(AgentRunStatus.HandedOff, Turns: 1, Handoff: new AgentHandoff("Done: the form."));
            },
        };

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {SlowToFail.Why}";
        Assert.Equal((AgentRunStatus.Failed, error, null, 1), (result.Status, result.Error, result.Handoff, result.Turns));
        Assert.Equal((AgentRunStatus.Failed, error), (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// A result holds each field to the ending that carries it, and says what is wrong where one does not - each rule its
    /// own sentence - and a run made failed from any ending holds together.
    /// </summary>
    [Fact]
    public void AResult_HoldsEachFieldToTheEndingThatCarriesIt()
    {
        var limit = new AgentAccountLimit(BalanceSpent: false);
        var cases = new (AgentRunResult Result, string? Problem)[]
        {
            (new(AgentRunStatus.Completed, FinalText: "done"), null),
            (new(AgentRunStatus.NotStarted), "it never began, and says not why"),
            (new(AgentRunStatus.Failed, AgentNotStartedBecause.KeyMissing, Error: "x"), "it ended Failed, and says why it never began"),
            (new(AgentRunStatus.RateLimited, Error: "x"), "it ended RateLimited, and names no account's limit"),
            (new(AgentRunStatus.Failed, Error: "x") { Limit = limit }, "it ended Failed, and names an account's limit, which only a run that ended RateLimited does"),
            (new(AgentRunStatus.Failed, Error: "x") { DeclinedFor = "cyber" }, "it ended Failed, and names what a declined request was of, which only a run that ended Refused does"),
            (new(AgentRunStatus.InvalidOutput, StructuredOutput: "{}", Error: "x"), "it ended InvalidOutput, and holds an answer read against its schema, which only a run that completed does"),
            (new(AgentRunStatus.HandedOff), "it ended HandedOff, and says not whether its agent answered the handoff"),
            (new(AgentRunStatus.Failed, Handoff: new AgentHandoff("a"), Error: "x"), "it ended Failed, and holds a handoff, which only a run that handed off does"),
            (new(AgentRunStatus.HandedOff, Handoff: new AgentHandoff()), "its handoff holds neither an answer nor why there is none, and it holds one of them"),
            (new(AgentRunStatus.HandedOff, Handoff: new AgentHandoff("a", "b")), "its handoff holds both an answer and why there is none, and it holds one of them"),
            (new(AgentRunStatus.Asked), "it ended Asked, and asks nothing"),
            (new(AgentRunStatus.Completed) { Questions = [new AgentQuestion("which?", "two stand", "the task", "the build", ["a", "b"], "a", "it is shorter")] }, "it ended Completed, and asks the person, which only a run that ended Asked does"),
            (new(AgentRunStatus.Completed, Error: "x"), "it completed, and says why it failed"),
            (new(AgentRunStatus.Completed, Turns: -1), "its turns is -1, and a count is never below naught"),
            (new(AgentRunStatus.Completed, Duration: TimeSpan.FromSeconds(-1)), "its duration is -00:00:01, and a run never ran for less than naught"),
            (new(AgentRunStatus.Completed) { Served = [new AgentServedModel("m", 0)] }, "it names 'm' as serving from turn 0, and turns are counted from one"),
            (new(AgentRunStatus.Completed) { Files = null! }, "its files is null, and that list is always written"),
            (new((AgentRunStatus)99), "its status 99 is no ending a run has"),
            (new(AgentRunStatus.Failed, Notes: "n", Error: "x"), "it ended Failed, and holds notes, which only a run whose answer read does"),
            (new(AgentRunStatus.HandedOff, Notes: "n", Handoff: new AgentHandoff("a")), "it ended HandedOff, and holds notes, which only a run whose answer read does"),
            (new(AgentRunStatus.InvalidOutput, Error: "x") { Assumptions = [new AgentAssumption("a", "b", "c")] }, "it ended InvalidOutput, and holds assumptions, which only a run whose answer read does"),
            (new(AgentRunStatus.Completed) { Assumptions = [null!] }, "it names an assumption as null"),
            (new(AgentRunStatus.Asked) { Questions = [null!] }, "it names a question as null"),
            (new(AgentRunStatus.Completed) { Served = [null!] }, "it names a model that served it as null"),
            (new(AgentRunStatus.Completed) { Files = ["a.txt", null!] }, "it names a file as null"),
            (new(AgentRunStatus.Completed) { KeysRefused = [null!] }, "it names a key refused as null"),
            (new(AgentRunStatus.Completed) { SessionFilesRemoved = [null!] }, "it names a session file removed as null"),
            (new(AgentRunStatus.Completed) { Uncontained = [null!] }, "it names an uncontained child as null"),
            (new(AgentRunStatus.Completed, Notes: "n") { Assumptions = [new AgentAssumption("a", " ", "c")] }, "its assumptions[0].assumed: is empty; say it, as the schema describes it"),
            (
                new(AgentRunStatus.Asked, Notes: "n") { Questions = [new AgentQuestion("q", "p", "t", "m", ["a", "b"], "a", "w"), new AgentQuestion("q", "p", "t", "m", ["Do X", "Do X"], "Do X", "w")] },
                "its questions[1].options[1]: \"Do X\" stands at options[0] already; each option is a choice of its own"
            ),
            (new(AgentRunStatus.Asked, Notes: "n") { Questions = [new AgentQuestion("q", "p", "t", "m", ["a", "b"], "c", "w")] }, "its questions[0].recommended: \"c\" is none of the 2 options; recommend one of them, word for word"),
        };

        Assert.Equal(cases.Select(@case => @case.Problem), cases.Select(@case => @case.Result.Problem()));

        var endings = new AgentRunResult[]
        {
            new(AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing, Error: "x"),
            new(AgentRunStatus.RateLimited, Error: "x") { Limit = limit },
            new(AgentRunStatus.Refused, Error: "x") { DeclinedFor = "cyber" },
            new(AgentRunStatus.Completed, StructuredOutput: "{}", Notes: "n") { Assumptions = [new AgentAssumption("a", "b", "c")] },
            new(AgentRunStatus.Asked, Notes: "n") { Questions = [new AgentQuestion("q", "p", "t", "m", ["a", "b"], "a", "w")], Assumptions = [new AgentAssumption("a", "b", "c")] },
            new(AgentRunStatus.HandedOff, Handoff: new AgentHandoff(WhyNone: "y")),
        };

        Assert.All(endings, ending => Assert.Null(ending.Problem()));
        Assert.All(endings, ending => Assert.Equal((AgentRunStatus.Failed, "lost", null), (ending.FailedFor("lost").Status, ending.FailedFor("lost").Error, ending.FailedFor("lost").Problem())));
    }

    /// <summary>
    /// The notes an answer left are written, as the client masked them, beside the result as the step's notes.md - before
    /// it, so a result that holds notes is never read without them - and what it assumed is in the result; a run that left
    /// no notes writes none, and a later attempt begins by removing an earlier one's.
    /// </summary>
    [Fact]
    public async Task TheNotesAnAnswerLeft_AreWrittenBesideTheResult()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, Notes: "done; *** kept out") { Assumptions = [new AgentAssumption("a", "b", "c")] }) };

        var result = await Runner(client).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        var written = JsonNode.Parse(File.ReadAllText(ResultFile(temp)))!;
        Assert.Equal("done; *** kept out", File.ReadAllText(Path.Combine(StepDirectory(temp), DssHarness.Core.Orchestration.OrchestratorLayout.StepNotesFileName)));
        Assert.Equal((result.Notes, """[{"about":"a","assumed":"b","why":"c"}]"""), (written["notes"]!.GetValue<string>(), written["assumptions"]!.ToJsonString()));

        using var other = new TempDirectory();
        await Runner(new FakeClient()).RunAsync(Step(other), events: null, TestContext.Current.CancellationToken);

        Assert.False(File.Exists(Path.Combine(StepDirectory(other), DssHarness.Core.Orchestration.OrchestratorLayout.StepNotesFileName)));

        // The step's directory is every attempt's: one that leaves no notes begins without the ones an earlier one left.
        await Runner(new FakeClient()).RunAsync(Step(temp, attempt: 2), events: null, TestContext.Current.CancellationToken);

        Assert.False(File.Exists(Path.Combine(StepDirectory(temp), DssHarness.Core.Orchestration.OrchestratorLayout.StepNotesFileName)));
    }

    /// <summary>
    /// The writer's bounds: a producer that outruns its sinks waits for them - nothing is dropped, nothing faults - and
    /// every event numbered is delivered, past the channel's own capacity and in order.
    /// </summary>
    [Fact]
    public async Task AProducerThatOutrunsItsSinks_WaitsForThem_AndNothingIsDropped()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<long>();
        var slow = new CallbackSink(
            @event =>
            {
                if (@event.Seq == 1)
                {
                    gate.Task.Wait(TimeSpan.FromSeconds(30));
                }

                seen.Add(@event.Seq);
            });

        var pump = new AgentEventPump(slow, TimeProvider.System, TestContext.Current.CancellationToken);

        var posted = AgentEventPump.Capacity + 100;

        var producing = Task.Run(
            async () =>
            {
                for (var count = 0; count < posted; count++)
                {
                    await pump.EmitAsync(new Notice(count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }
            },
            TestContext.Current.CancellationToken);

        // The sinks hold the first event, so the producer fills the channel and waits: it cannot finish while the
        // gate is closed.
        var sprint = await Task.WhenAny(producing, Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken));

        Assert.NotSame(producing, sprint);

        gate.SetResult();

        await producing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await pump.DisposeAsync();

        Assert.Equal(Enumerable.Range(1, posted).Select(count => (long)count), seen);
    }

    /// <summary>The runner is registered as the one way an agent's step is worked, with every client built in so far: claude-code, then claude-api.</summary>
    [Fact]
    public void TheRunnerIsRegistered_InAddDssHarness()
    {
        using var provider = TestRegistrations.Of(new SessionOptions { Command = "test" }, OperationId.New())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

        Assert.IsType<AgentRunner>(provider.GetRequiredService<IAgentRunner>());
        Assert.Equal(["claude-code", "claude-api", "glm"], provider.GetServices<IAgentClient>().Select(client => client.Name));
    }

    /// <summary>The scripted work: a launch, a message with its delta.</summary>
    private static async Task<AgentRunResult> Scripted(IAgentEventSink events)
    {
        await events.EmitAsync(new SessionStarted(FakeClient.ClientName, "model-x", "hash", [], [], HandedConversation: false));
        await events.EmitAsync(new TextDelta("work"));
        await events.EmitAsync(new AssistantMessage("work done", []));

        return new AgentRunResult(AgentRunStatus.Completed, FinalText: "work done", Turns: 1) { Served = [new AgentServedModel("model-x", 1)] };
    }

    private static AgentRunResult Completed(AgentRun run)
        => new(AgentRunStatus.Completed, FinalText: "work done", Turns: 1) { Served = [new AgentServedModel(run.Model ?? "model-x", 1)] };

    /// <summary>A runner over one client, on the real file system and clock.</summary>
    private static AgentRunner Runner(IAgentClient client) => new([client], Disk(), Elevation.User, TimeProvider.System);

    /// <summary>The real file system.</summary>
    private static PhysicalFileSystem Disk() => new(FilePermissionsFactory.Create());

    /// <summary>The first event a stream yields, its reader stopping there: done in a method of its own, so that nothing of the stream outlives it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<AgentEvent> FirstOfAsync(AgentRunner runner, AgentStepRequest step)
    {
        await foreach (var @event in runner.Stream(step, TestContext.Current.CancellationToken))
        {
            return @event;
        }

        throw new InvalidOperationException("The stream yielded nothing.");
    }

    /// <summary>Waits until <paramref name="condition"/> holds, failing the test where it does not within thirty seconds.</summary>
    private static async Task Until(Func<bool> condition)
    {
        var bound = DateTime.UtcNow.AddSeconds(30);

        while (!condition())
        {
            Assert.True(DateTime.UtcNow < bound, "the condition never came to hold");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>One step to work, on a repository of a temporary directory.</summary>
    private static AgentStepRequest Step(
        TempDirectory temp,
        string? client = null,
        string prompt = "do the thing",
        int? handoffSeconds = null,
        int attempt = 1)
        => new(
            "r1",
            "a7",
            "s1",
            attempt,
            AgentDefinition: null,
            Provider: null,
            Client: client,
            Tier: null,
            Model: "model-x",
            Effort: null,
            Fallback: null,
            SystemPrompt: "be terse",
            Prompt: prompt,
            ResumeTemplate: null,
            new AgentWorkspace(
                Worktree: null,
                WorkDirectory(temp),
                temp.Path,
                ExtraRoots: [],
                WorkingDirectory: WorkDirectory(temp),
                RunDirectory: Path.Combine(temp.Path, ".orchestrators", "r1")),
            Output: null,
            Conversation: null,
            new AgentLimits(MaxTurns: 10, MaxBudgetUsd: null, MaxDuration: null, StallSeconds: 7, HandoffSeconds: handoffSeconds),
            Mask: null);

    /// <summary>The agent's work directory, the only place it writes.</summary>
    private static string WorkDirectory(TempDirectory temp)
        => Path.Combine(temp.Path, ".orchestrators", "r1", "work", "a7");

    /// <summary>The step's own directory, where the one owner of the paths puts it.</summary>
    private static string StepDirectory(TempDirectory temp)
        => Path.Combine(temp.Path, ".orchestrators", "r1", "agents", "a7", "steps", "s1");

    /// <summary>The step's stored stream.</summary>
    private static string StreamFile(TempDirectory temp) => Path.Combine(StepDirectory(temp), StoredStream.FileName);

    /// <summary>The run's own record, beside its stream.</summary>
    private static string ResultFile(TempDirectory temp) => Path.Combine(StepDirectory(temp), AgentRunner.ResultFileName);

    /// <summary>The first user message as sent, beside its stream.</summary>
    private static string UserMdFile(TempDirectory temp) => Path.Combine(StepDirectory(temp), "user.md");

    /// <summary>The stream's lines, read beside its writer, which may still hold it.</summary>
    private static List<string> Lines(TempDirectory temp) => [.. ReadBeside(StreamFile(temp))];

    /// <summary>The stream's lines, read beside its writer while it is open.</summary>
    private static string[] ReadBeside(string path)
    {
        using var beside = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reading = new StreamReader(beside);

        return reading.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary><c>result.json</c>, read back by the options it was written with, and held together as it reads.</summary>
    private static AgentRunResult ReadResult(TempDirectory temp)
    {
        var read = JsonSerializer.Deserialize<AgentRunResult>(File.ReadAllText(ResultFile(temp)), JsonStateFile.Options)!;

        Assert.Null(read.Problem());

        return read;
    }

    /// <summary>One line without when it happened and where it falls, which the test cannot know: what it carries, whole.</summary>
    private static string WithoutWhenAndWhere(string line)
    {
        var node = JsonNode.Parse(line)!.AsObject();
        node.Remove("at");
        node.Remove("seq");
        return node.ToJsonString(JsonStateFile.LineOptions);
    }

    /// <summary>One line's event kind, as its own form names it.</summary>
    private static string LineKind(string line) => (string)JsonNode.Parse(line)!["kind"]!;

    /// <summary>One event's kind, as its own form names it.</summary>
    private static string Kind(AgentEvent @event)
        => (string)JsonNode.Parse(JsonSerializer.Serialize(@event, JsonStateFile.LineOptions))!["kind"]!;

    /// <summary>A client that works whatever its script says, remembering the run it was given.</summary>
    private sealed class FakeClient : IAgentClient
    {
        /// <summary>The fake's own name, as a step names it.</summary>
        public const string ClientName = "fake";

        public string Name { get; init; } = ClientName;

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true,
            Thinking: true,
            WritableWhileWorking: true,
            AgentConversationHandling.Rendered,
            SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness,
            AgentToolsOwner.Harness,
            ReportsCost: false,
            ["low", "high"],
            ProviderType: "none",
            ToldModelBy: "the test");

        public AgentRun? Run { get; private set; }

        public Func<AgentRun, IAgentEventSink, CancellationToken, Task<AgentRunResult>> Script { get; init; }
            = (_, events, _) => Scripted(events);

        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            Run = run;
            return await Script(run, events, cancellationToken);
        }
    }

    /// <summary>A sink that collects what it is given.</summary>
    private sealed class Collecting(List<AgentEvent> seen) : IAgentEventSink
    {
        public List<AgentEvent> Seen => seen;

        public ValueTask EmitAsync(AgentEvent @event)
        {
            seen.Add(@event);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A sink that hands each event to two sinks of its own.</summary>
    private sealed class Split(IAgentEventSink first, IAgentEventSink second) : IAgentEventSink
    {
        public async ValueTask EmitAsync(AgentEvent @event)
        {
            await first.EmitAsync(@event);
            await second.EmitAsync(@event);
        }
    }

    /// <summary>A sink that does something with each event, which may fail.</summary>
    private sealed class CallbackSink(Action<AgentEvent> with) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            with(@event);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A sink that takes events until the one numbered <paramref name="from"/>, which it holds for good.</summary>
    private sealed class HangingSink(Task never, long from) : IAgentEventSink
    {
        private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Done once it holds an event.</summary>
        public Task Holding => _holding.Task;

        public ValueTask EmitAsync(AgentEvent @event)
        {
            if (@event.Seq < from)
            {
                return ValueTask.CompletedTask;
            }

            _holding.TrySetResult();
            return new ValueTask(never);
        }
    }

    /// <summary>
    /// The real file system, whose appends to a file opened for appending fail from the one numbered
    /// <paramref name="failing"/> on, each only after <paramref name="after"/>: a disk slow to say it is gone.
    /// </summary>
    private sealed class SlowToFail(IFileSystem inner, int failing, TimeSpan after) : PassThroughFileSystem(inner)
    {
        /// <summary>What the disk says once it fails.</summary>
        public const string Why = "the disk went away";

        public override IAppendFile OpenForAppend(string path) => new Appending(base.OpenForAppend(path), failing, after);

        private sealed class Appending(IAppendFile file, int failing, TimeSpan after) : IAppendFile
        {
            private int _appended;

            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                if (++_appended >= failing)
                {
                    Thread.Sleep(after);
                    throw new IOException(Why);
                }

                file.AppendFlushed(bytes);
            }

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>
    /// The real file system, whose appends to a file opened for appending fail from the one numbered
    /// <paramref name="failing"/> on, where it names one, and whose file then will not close: a disk that failed a flush,
    /// and fails it again when the file is closed.
    /// </summary>
    private sealed class WillNotClose(IFileSystem inner, int? failing) : PassThroughFileSystem(inner)
    {
        /// <summary>What the disk says to an append.</summary>
        public const string Unwritten = "the flush did not reach the disk";

        /// <summary>What the disk says to the close.</summary>
        public const string Unclosed = "the flush did not reach the disk at the close either";

        /// <summary>How many times a file of it was closed.</summary>
        public int Closings { get; private set; }

        public override IAppendFile OpenForAppend(string path) => new Appending(base.OpenForAppend(path), this);

        private sealed class Appending(IAppendFile file, WillNotClose disk) : IAppendFile
        {
            private int _appended;

            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                if (++_appended >= disk.FailingFrom)
                {
                    throw new IOException(Unwritten);
                }

                file.AppendFlushed(bytes);
            }

            public void Dispose()
            {
                disk.Closings++;
                file.Dispose();
                throw new IOException(Unclosed);
            }
        }

        private int FailingFrom => failing ?? int.MaxValue;
    }

    /// <summary>The real file system, recording what is opened for appending and what is written in one step.</summary>
    private sealed class RecordingDisk(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Appended { get; } = [];

        public List<string> Written { get; } = [];

        public override IAppendFile OpenForAppend(string path)
        {
            Appended.Add(path);
            return base.OpenForAppend(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write)
        {
            Written.Add(path);
            base.WriteAtomic(path, write);
        }
    }
}
