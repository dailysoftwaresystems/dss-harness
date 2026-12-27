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
        var step = Step(temp, prompt: "do the login form") with { WebSearch = search, Withheld = ["DEPLOY_TOKEN"], Entries = entries, KeepsStanding = true };

        var result = await Runner(client).RunAsync(step, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal("do the login form", client.Run!.UserPrompt);
        Assert.Same(search, client.Run.WebSearch);
        Assert.Same(entries, client.Run.Entries);
        Assert.True(client.Run.KeepsStanding);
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
    /// the decision its asker releases; and the result records the isolation the launch ran under, as the client tells its
    /// process's start - one that runs under a mechanism says no notice and records the mechanism, and so does one whose
    /// client throws, or ends not started, its process started; one whose client throws before it starts one records that
    /// none was needed.
    /// </summary>
    [Fact]
    public async Task ALaunchWithoutIsolation_SaysSoAtItsStart_AndItsResultRecordsWhatItRanUnder()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient
        {
            Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName,
            Script = (run, _, _) =>
            {
                run.ProcessStarted!();
                return Task.FromResult(Completed(run));
            },
        };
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

        var ran = new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { Mechanism = "bubblewrap", Version = "0.9.0" };
        var none = new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess };
        var throwing = new FakeClient
        {
            Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName,
            Script = (run, _, _) =>
            {
                run.ProcessStarted!();
                throw new HarnessException(HarnessExit.CommandFailed, "the client failed");
            },
        };
        var unstarted = new FakeClient { Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, Script = (_, _, _) => throw new HarnessException(HarnessExit.CommandFailed, "the client failed") };
        var notHost = new FakeClient
        {
            Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName,
            Script = (run, _, _) =>
            {
                run.ProcessStarted!();
                return Task.FromResult(AgentEndings.NotStarted(DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, AgentNotStartedBecause.ProgramMissing, "it was not its host", run.Model, run.Mask));
            },
        };

        await Assert.ThrowsAsync<HarnessException>(() => Runner(throwing).RunAsync(Step(temp) with { Isolation = under, Attempt = 3 }, events: null, TestContext.Current.CancellationToken));
        Assert.Equal(ran, ReadResult(temp).Isolation);
        await Assert.ThrowsAsync<HarnessException>(() => Runner(unstarted).RunAsync(Step(temp) with { Isolation = under, Attempt = 4 }, events: null, TestContext.Current.CancellationToken));
        Assert.Equal(none, ReadResult(temp).Isolation);

        var refused = await Runner(notHost).RunAsync(Step(temp) with { Isolation = under, Attempt = 5 }, events: null, TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.NotStarted, ran), (refused.Status, refused.Isolation));
    }

    /// <summary>
    /// A launch over one of git's linked worktrees says so at its start, in its own stream, right
    /// after the run starts - each tree one saying - for inside the isolation git add and git fetch fail there.
    /// </summary>
    [Fact]
    public async Task ALaunchOverALinkedWorktree_SaysSoAtItsStart()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Name = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName, Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var isolation = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null)
        {
            LinkedWorktrees = [$"'{Path.Combine(temp.Path, "wt")}' is one of git's linked worktrees: git add and git fetch fail there inside the isolation"],
        };
        var seen = new List<AgentEvent>();

        await Runner(client).RunAsync(Step(temp) with { Isolation = isolation }, new Collecting(seen), TestContext.Current.CancellationToken);

        Assert.Equal(["runStarted", "notice", "runFinished"], seen.Select(Kind));
        Assert.Equal(new Notice(isolation.LinkedWorktrees[0]) { At = seen[1].At, Seq = 2 }, seen[1]);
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
    /// A run whose record's place its caller held made once and which was removed as the model worked - a run's ask or
    /// analysis over a run deleted meanwhile - stands as it ended: what it answered is given back, never raised for the
    /// result that could not be kept with its place.
    /// </summary>
    [Fact]
    public async Task ARunWhoseHeldPlaceIsRemovedAsItWorks_StandsAsItEnded()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var asks = Path.Combine(temp.Path, ".orchestrators", "r1", "asks", "20261030T101000Z-1f3ab");

        var result = await new AgentRunner([client], new PlaceRemovedAt(Disk(), AgentRunner.ResultFileName), Elevation.User, TimeProvider.System)
            .RunAsync(Step(temp) with { RecordDirectory = asks }, events: null, TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.Completed, "work done"), (result.Status, result.FinalText));
        Assert.False(File.Exists(Path.Combine(asks, AgentRunner.ResultFileName)));
    }

    /// <summary>
    /// Whoever keeps what a run did is told it whatever ended the run - a result that cannot be written, a client's raise -
    /// and where telling it raises too - its own record that cannot be kept - that is raised beside what the run raises,
    /// read together as each is: a full disk and a held file both said, in the first one's code (16), never a defect and
    /// never one in the other's place; and a client's refusal keeps its code, the telling's failure said after it. Red where
    /// the telling's raise takes the place of the write's failure or the client's (AgentRunner.TellRaised).
    /// </summary>
    /// <param name="refuses">Whether the client raises a refusal of its own; else it answers and the result cannot be written.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATellingThatRaisesAsTheRunRaises_IsRaisedBesideWhatTheRunRaised_NeverInItsPlace(bool refuses)
    {
        const string Full = "There is not enough space on the disk.";
        const string Held = "The process cannot access the file because it is being used by another process.";
        using var temp = new TempDirectory();
        var client = new FakeClient
        {
            Script = (run, _, _) => refuses ? throw new HarnessException(HarnessExit.Refused, "the key was refused.") : Task.FromResult(Completed(run)),
        };
        IFileSystem files = refuses ? Disk() : new ResultUnwritten(Disk(), new IOException(Full));
        AgentRunResult? told = null;

        var raised = await Assert.ThrowsAsync<HarnessException>(
            () => new AgentRunner([client], files, Elevation.User, TimeProvider.System).RunAsync(
                Step(temp) with { Raised = ended => { told = ended; throw new IOException(Held); } },
                events: null,
                TestContext.Current.CancellationToken));

        Assert.Equal(
            refuses ? (HarnessExit.Refused, $"the key was refused. Then, met beside it: {Held}") : (HarnessExit.FileFailed, $"{Full} Then, met beside it: {Held}"),
            (raised.ExitCode, raised.Message));
        Assert.Equal(refuses ? AgentRunStatus.Failed : AgentRunStatus.Completed, told?.Status);
    }

    /// <summary>
    /// A client that raises a refusal of its own as its run's result cannot be written - a full disk - is raised with what
    /// the write met beside it: the refusal's code and words first, the failure said after them, neither in the other's
    /// place; whoever keeps what the run did is told it. Red where what the write met is dropped beside what the client
    /// raised (AgentRunner.RunAsync, KnownCauses.BesideFailure).
    /// </summary>
    [Fact]
    public async Task AClientsRaiseWhoseResultCannotBeWritten_IsRaisedWithTheFailureBesideIt()
    {
        const string Full = "There is not enough space on the disk.";
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (_, _, _) => throw new HarnessException(HarnessExit.Refused, "the key was refused.") };
        AgentRunResult? told = null;

        var raised = await Assert.ThrowsAsync<HarnessException>(
            () => new AgentRunner([client], new ResultUnwritten(Disk(), new IOException(Full)), Elevation.User, TimeProvider.System).RunAsync(
                Step(temp) with { Raised = ended => told = ended },
                events: null,
                TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.Refused, $"the key was refused. Then, met beside it: {Full}"), (raised.ExitCode, raised.Message));
        Assert.Equal(AgentRunStatus.Failed, told?.Status);
    }

    /// <summary>
    /// A client that raises once it was handed the run - a refusal of its own - ends the run naming the model its launch
    /// stood on, as a run that answered does, and whoever keeps what the run did is told it so - a run with no order on the
    /// step's own model, and one walked through its order (AgentRunner.OrderedAsync) on the model of the entry it stood
    /// on. Red where a raise's ending names no model a launch stood on (AgentRunner.OrderedAsync).
    /// </summary>
    /// <param name="ordered">Whether the step names an order of one entry; else it runs on its own model.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AClientThatRaisesOnceHandedTheRun_EndsNamingTheModelItsLaunchStoodOn(bool ordered)
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (_, _, _) => throw new HarnessException(HarnessExit.Refused, "the key was refused.") };
        AgentRunResult? told = null;
        var step = Step(temp) with { Raised = ended => told = ended };

        await Assert.ThrowsAsync<HarnessException>(
            () => new AgentRunner([client], Disk(), Elevation.User, TimeProvider.System).RunAsync(
                ordered ? step with { Order = [new AgentRunEntry("model-ordered", "zai", FakeClient.ClientName, Key: null, Effort: null, Usable: true)] } : step,
                events: null,
                TestContext.Current.CancellationToken));

        Assert.Equal((AgentRunStatus.Failed, ordered ? "model-ordered" : "model-x"), (told?.Status, told?.LastModel));
    }

    /// <summary>
    /// A run whose held place is removed inside its result's write - the result's directory found standing, the place gone
    /// before the write's own file is made - stands as it ended, as one removed before the write does: the failure the write
    /// met is the place's removal, never raised as the result's own failure. Red where only a directory's make reads the
    /// removal (PhysicalFileSystem.RaiseWhereRemoved).
    /// </summary>
    [Fact]
    public async Task ARunWhoseHeldPlaceIsRemovedInsideItsResultsWrite_StandsAsItEnded()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var asks = Path.Combine(temp.Path, ".orchestrators", "r1", "asks", "20261030T101000Z-1f3ab");
        Directory.CreateDirectory(asks);
        var disk = Disk();
        using var held = disk.MadeOnce(asks);

        var result = await new AgentRunner([client], new RemovedInsideTheResultsWrite(disk, asks), Elevation.User, TimeProvider.System)
            .RunAsync(Step(temp) with { RecordDirectory = asks }, events: null, TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.Completed, "work done"), (result.Status, result.FinalText));
        Assert.False(Directory.Exists(asks));
    }

    /// <summary>
    /// A file system on which <paramref name="place"/> is removed as the run's result is written: its directory standing as
    /// the write begins, gone before the write's own file is made.
    /// </summary>
    /// <param name="inner">The file system everything is done on.</param>
    /// <param name="place">The place removed.</param>
    private sealed class RemovedInsideTheResultsWrite(IFileSystem inner, string place) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Path.GetFileName(path) == AgentRunner.ResultFileName)
            {
                Directory.Delete(place, recursive: true);
                base.WriteAtomicIntoExisting(path, write, cancellationToken);
                return;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>A file system whose run's result cannot be written, meeting <paramref name="failure"/>.</summary>
    /// <param name="inner">The file system everything else is done on.</param>
    /// <param name="failure">What a write of the result meets.</param>
    private sealed class ResultUnwritten(IFileSystem inner, Exception failure) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Path.GetFileName(path) == AgentRunner.ResultFileName)
            {
                throw failure;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A run whose stored stream cannot be opened - its directory not made, a full disk - is raised as the failure was met,
    /// before any event reaches its listener: the run was never begun (<see cref="RunStarted"/> is the first event of one
    /// that was), no client was asked, and its caller counts no run made. Red where the runner tells its listener the run
    /// began before its stream is open (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task ARunWhoseStreamCannotBeOpened_IsRaisedAsItWasMet_BeforeAnyEvent()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var asks = Path.Combine(temp.Path, ".orchestrators", "r1", "asks", "20261030T101000Z-1f3ab");
        var full = new IOException("There is not enough space on the disk.");
        var seen = new List<AgentEvent>();

        var raised = await Assert.ThrowsAsync<IOException>(
            () => new AgentRunner([client], new UnmadeDirectory(Disk(), asks, full), Elevation.User, TimeProvider.System)
                .RunAsync(Step(temp) with { RecordDirectory = asks }, new Collecting(seen), TestContext.Current.CancellationToken));

        Assert.Same(full, raised);
        Assert.Empty(seen);
        Assert.Null(client.Run);
        Assert.False(Directory.Exists(asks));
    }

    /// <summary>
    /// The continuation a run's first launch sends is made before the run begins: one whose making raises - a record of the
    /// work it reads that does not read - is raised as it was met, the run never begun: no event reaches its listener, no
    /// stream and no result are written, and no client is asked. A run whose launch goes on in the stored conversation its
    /// client is handed sends none of it, and never makes it, nor does one whose first message is its compaction. Red where
    /// the runner makes the continuation only as a launch's first message is written, once the run began, or before a run
    /// whose first launch does not send it (AgentRunner.RunAsync, AgentPromptParts.ContinuationSent).
    /// </summary>
    [Fact]
    public async Task AContinuationTheFirstLaunchSendsThatCannotBeMade_IsRaisedBeforeTheRunBegins_AndOneNoLaunchSendsIsNeverMade()
    {
        using var temp = new TempDirectory();
        var made = 0;
        var unread = new HarnessException(HarnessExit.Refused, "'record' does not read.");
        AgentContinuationText Unreadable() => AgentContinuationText.WhenRead(_ =>
        {
            made++;
            throw unread;
        });
        var client = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var seen = new List<AgentEvent>();

        var raised = await Assert.ThrowsAsync<HarnessException>(
            () => new AgentRunner([client], Disk(), Elevation.User, TimeProvider.System)
                .RunAsync(Step(temp) with { Continuation = Unreadable() }, new Collecting(seen), TestContext.Current.CancellationToken));

        Assert.Same(unread, raised);
        Assert.Equal(1, made);
        Assert.Empty(seen);
        Assert.Null(client.Run);
        Assert.Equal((false, false), (File.Exists(StreamFile(temp)), File.Exists(ResultFile(temp))));

        // The step goes on in the conversation its client is handed: no launch sends the continuation, and the run works.
        var handed = new FakeClient
        {
            Capabilities = new FakeClient().Capabilities with { GoesOnWith = AgentConversationHandling.Handed },
            Script = (run, _, _) => Task.FromResult(Completed(run)),
        };

        var result = await new AgentRunner([handed], Disk(), Elevation.User, TimeProvider.System).RunAsync(
            Step(temp) with { Continuation = Unreadable(), Conversation = new AgentSessionRef(FakeClient.ClientName, string.Empty, "s1") },
            events: null,
            TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.Completed, 1), (result.Status, made));
        Assert.NotNull(handed.Run?.Conversation);

        // A run whose first message is its compaction sends none of it either.
        var compacted = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };

        var fromCompaction = await new AgentRunner([compacted], Disk(), Elevation.User, TimeProvider.System).RunAsync(
            Step(temp) with { Continuation = Unreadable(), Compaction = new AgentCompacted("the record", KeptWordForWord: 1, Reduced: 2, SizeBefore: 300, SizeAfter: 10) },
            events: null,
            TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.Completed, 1, "the record"), (fromCompaction.Status, made, compacted.Run?.Compaction));
    }

    /// <summary>A file system on which <paramref name="directory"/> cannot be made, meeting <paramref name="failure"/>.</summary>
    /// <param name="inner">The file system everything else is done on.</param>
    /// <param name="directory">The directory whose make fails.</param>
    /// <param name="failure">What its make meets.</param>
    private sealed class UnmadeDirectory(IFileSystem inner, string directory, Exception failure) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.Ordinal))
            {
                throw failure;
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>
    /// A run whose own writer meets the place its caller held made once removed as the run works - a launch's first message,
    /// written once a run's ask or analysis was deleted - ends failed in the removal's words and stands as it ended: given
    /// back, never raised for the place its records were to be kept in, its result kept nowhere.
    /// </summary>
    [Fact]
    public async Task ARunWhoseWriterMeetsItsHeldPlaceRemoved_EndsFailedForIt_NeverRaised()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient { Script = (run, _, _) => Task.FromResult(Completed(run)) };
        var asks = Path.Combine(temp.Path, ".orchestrators", "r1", "asks", "20261030T101000Z-1f3ab");
        var disk = new PlaceRemovedAt(Disk(), DssHarness.Core.Orchestration.OrchestratorLayout.StepUserFileName, AgentRunner.ResultFileName);

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System)
            .RunAsync(Step(temp) with { RecordDirectory = asks }, events: null, TestContext.Current.CancellationToken);

        Assert.NotNull(disk.First);
        Assert.Equal((AgentRunStatus.Failed, disk.First.Message), (result.Status, result.Error));
        Assert.False(File.Exists(Path.Combine(asks, AgentRunner.ResultFileName)));
    }

    /// <summary>
    /// A file system on which a whole write of a file by one of <paramref name="names"/> meets its place removed, as one
    /// beneath a place held made once does once it is gone.
    /// </summary>
    /// <param name="inner">The file system everything else is done on.</param>
    /// <param name="names">The names of the files whose writes meet it.</param>
    private sealed class PlaceRemovedAt(IFileSystem inner, params string[] names) : PassThroughFileSystem(inner)
    {
        /// <summary>The first removal a write met; null until one did.</summary>
        public PlaceRemovedException? First { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (names.Contains(Path.GetFileName(path), StringComparer.Ordinal))
            {
                var removed = new PlaceRemovedException(Path.GetDirectoryName(path)!, Path.GetDirectoryName(path)!);
                First ??= removed;
                throw removed;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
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
        var steps = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1").AgentStepsDirectory("a7");

        Assert.Empty(Directory.Exists(steps) ? Directory.EnumerateFileSystemEntries(steps) : []);
    }

    /// <summary>
    /// A client that throws leaves a record that says it failed - the run's last line and <c>result.json</c> alike - and
    /// its failure is raised once both are written; where a listener failed too, the listener's failure is raised beside
    /// the run's own, which comes first - neither dropped for the other.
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

        var raised = await Assert.ThrowsAsync<AggregateException>(
            () => Runner(client).RunAsync(Step(temp), failing, TestContext.Current.CancellationToken));

        // The client's failure first, the listener's beside it: neither dropped for the other.
        Assert.Equal(["the client failed", "the sink broke"], raised.InnerExceptions.Select(inner => inner.Message));
        Assert.Equal((typeof(HarnessException), typeof(InvalidOperationException)), (raised.InnerExceptions[0].GetType(), raised.InnerExceptions[1].GetType()));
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
            () => Runner(client).RunAsync(Step(temp), events: null, stop.Token).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Equal(["runStarted", "messageSent", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal($$"""{"kind":"runFinished","status":"Cancelled","error":"{{AgentRunner.StoppedError}}"}""", WithoutWhenAndWhere(Lines(temp)[^1]));
        Assert.Equal(AgentRunStatus.Cancelled, ReadResult(temp).Status);
    }

    /// <summary>
    /// A hard stop the client raised together with a failure met on its way out - a full disk - ends the run cancelled, read
    /// as what it began as, the failure said after the stop's own words in the result - never failed in the words of the type
    /// the two were raised as. Red where the run reads the stop by the raised type (AgentRunner.Thrown).
    /// </summary>
    [Fact]
    public async Task AHardStopRaisedBesideAFailure_EndsTheRunCancelled_TheFailureSaidAfterIt()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));
                await stop.CancelAsync();
                throw KnownCauses.BesideFailure(new OperationCanceledException(token), new IOException("There is not enough space on the disk."));
            },
        };

        var raised = await Assert.ThrowsAnyAsync<Exception>(
            () => Runner(client).RunAsync(Step(temp), events: null, stop.Token).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.True(KnownCauses.Stopped(raised));
        Assert.Equal(
            (AgentRunStatus.Cancelled, $"{AgentRunner.StoppedError} Then, met beside it: There is not enough space on the disk."),
            (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// A hard stop whose client's work left something it made and could not take away - a leg tool's copy - ends the run
    /// cancelled saying what the stop left after the stop's own words, in the record's last line and in <c>result.json</c>
    /// alike, and raises the stop as it came after them: what a stop left is never dropped with it.
    /// </summary>
    [Fact]
    public async Task AHardStopThatLeftSomething_EndsTheRunCancelled_SayingWhatItLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));
                await stop.CancelAsync();
                throw new StoppedLeavingException(Left, token);
            },
        };

        var raised = await Assert.ThrowsAsync<StoppedLeavingException>(
            () => Runner(client).RunAsync(Step(temp), events: null, stop.Token).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        const string Said = $"The run was stopped before it ended. Then, met beside it: {Left}.";
        var recorded = ReadResult(temp);

        Assert.Equal(Left, raised.Said);
        Assert.Equal(["runStarted", "messageSent", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal(("Cancelled", Said), (JsonNode.Parse(Lines(temp)[^1])!["status"]!.GetValue<string>(), JsonNode.Parse(Lines(temp)[^1])!["error"]!.GetValue<string>()));
        Assert.Equal((AgentRunStatus.Cancelled, Said, Left), (recorded.Status, recorded.Error, recorded.StopLeft));
    }

    /// <summary>
    /// A client whose throw is no stop of its own but carries one that left something - a defect met letting a set-up go
    /// beside a stop that left a part-made copy, whichever of the two the throw began as, raised together as the defect they
    /// are - ends the run failed, whether the hard stop was asked or not, its result written and reading back: what the stop
    /// left kept apart and said once, after the words of the end it began as and what was met beside it, never twice in the
    /// throw's own words; and the throw raised as it came, never a refusal of the runner's own to write the result in its
    /// place.
    /// </summary>
    /// <param name="hardStop">Whether the run's hard stop was asked as the client threw.</param>
    /// <param name="stopFirst">Whether the throw began as the stop, the defect met after it; else as the defect.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AClientsThrowCarryingAStopThatLeftSomething_IsRecordedSayingItOnce_AndRaisedAsItCame(bool hardStop, bool stopFirst)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // A stop is one only where its own token was cancelled (KnownCauses.Stop): where the run's hard stop is not asked,
        // the stop that left something is another's - the step's time limit - cancelled before it was raised.
        var leaving = new StoppedLeavingException(Left, hardStop ? stop.Token : new CancellationToken(canceled: true));
        var defect = new InvalidOperationException("the set-up's tell broke");
        var thrown = stopFirst ? KnownCauses.BesideFailure(leaving, defect) : KnownCauses.BesideFailure(defect, leaving);
        var client = new FakeClient
        {
            Script = async (_, events, _) =>
            {
                await events.EmitAsync(new MessageSent("begun", AgentMessageKind.FirstPrompt));

                if (hardStop)
                {
                    await stop.CancelAsync();
                }

                throw thrown;
            },
        };

        var raised = await Assert.ThrowsAsync<AggregateException>(
            () => Runner(client).RunAsync(Step(temp), events: null, stop.Token).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        var said = $"{(stopFirst ? "The run was stopped before it ended. Then, met beside it: " : string.Empty)}Unexpected InvalidOperationException: the set-up's tell broke. Then, met beside it: {Left}.";
        var recorded = ReadResult(temp);

        Assert.Same(thrown, raised);
        Assert.Equal((AgentRunStatus.Failed, said, Left, null), (recorded.Status, recorded.Error, recorded.StopLeft, recorded.Problem()));
        Assert.Equal(["runStarted", "messageSent", "runFinished"], Lines(temp).Select(LineKind));
        Assert.Equal(("Failed", said), (JsonNode.Parse(Lines(temp)[^1])!["status"]!.GetValue<string>(), JsonNode.Parse(Lines(temp)[^1])!["error"]!.GetValue<string>()));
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
                    gate.Task.Wait(TestBound.Hang.Span);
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

        await listener.Holding.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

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
        var record = new CallbackSink(_ => gate.Task.Wait(TestBound.Hang.Span));
        var pump = new AgentEventPump(record, TimeProvider.System, stop.Token);

        var taken = 0;
        var producing = Task.Run(
            async () =>
            {
                for (var count = 0; count < AgentEventPump.Capacity + 10; count++)
                {
                    await pump.EmitAsync(new Notice("n"));
                    Interlocked.Increment(ref taken);
                }
            },
            TestContext.Current.CancellationToken);

        await TestWaits.UntilAsync(() => Volatile.Read(ref taken) > AgentEventPump.Capacity, TestContext.Current.CancellationToken, seen: () => $"{Volatile.Read(ref taken)} events were taken");

        Assert.False(producing.IsCompleted, "every event was taken while the sinks were held");
        Assert.Equal(AgentEventPump.Capacity + 1, Volatile.Read(ref taken));

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => producing.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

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
    /// A listener that refuses an event - the run's own count, refusing a turn whose dollars pass the largest number a cost is
    /// counted in - stops the run at once, as a lost record does: the client is stopped through the token it was handed,
    /// the result says the run failed for the refusal, and the refusal, code 12, is raised once the result is written -
    /// never a run that goes on spending turns nothing counts. Red where a listener's refusal is only kept for after the
    /// run (AgentEventPump.HandAsync): the client is never stopped, and the run never ends.
    /// </summary>
    [Fact]
    public async Task AListenerThatRefusesATurn_StopsTheRunAtOnce_AndItsRefusalIsRaised()
    {
        const string Refusal = "what the agent's run spent is past the largest number a cost is counted in, at the prices of providers 'anthropic', model 'claude-opus-5-5': priceOutput; nothing of it was charged: give the model prices a cost can be counted at";
        using var temp = new TempDirectory();
        var spend = new DssHarness.Core.Orchestration.Flow.AgentRunSpend(AgentRunSpendTests.Anthropic(priceOutput: 7e28), "claude-opus-5-5");
        var turn = new AgentUsage(InputTokens: 0, OutputTokens: 1_000_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var stopped = false;
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new UsageReported(turn, turn));
                await events.EmitAsync(new UsageReported(turn, turn));

                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    stopped = true;
                    throw;
                }

                throw new InvalidOperationException("never reached");
            },
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => Runner(client).RunAsync(Step(temp), spend, TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.ConfigInvalid, Refusal), (refused.ExitCode, refused.Message));
        Assert.True(stopped);

        // The turn before it was counted, the refused one never.
        Assert.Equal((7e28, 1_000_000L, 1), (spend.Dollars.Counted, spend.Tokens, spend.Turns.Count));
        Assert.Equal(
            (AgentRunStatus.Failed, $"A turn of the run was refused as it was counted, so the run was stopped: {Refusal}."),
            (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// A listener that refuses a turn and a callback on the stop that refusal raised that throws are both raised once the
    /// result is written, the refusal first - neither dropped for the other - read together as several things met together
    /// are (KnownCauses.BesideFailure): the callback's a defect, raised as the defect it is. Red where only the first of them
    /// is kept (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task AListenersRefusalAndACallbackOnItsStopThatThrows_AreBothRaised_TheRefusalFirst()
    {
        const string Refusal = "what the agent's run spent is past the largest number a cost is counted in, at the prices of providers 'anthropic', model 'claude-opus-5-5': priceOutput; nothing of it was charged: give the model prices a cost can be counted at";
        using var temp = new TempDirectory();
        var spend = new DssHarness.Core.Orchestration.Flow.AgentRunSpend(AgentRunSpendTests.Anthropic(priceOutput: 7e28), "claude-opus-5-5");
        var turn = new AgentUsage(InputTokens: 0, OutputTokens: 1_000_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var broke = new InvalidOperationException("the callback broke");
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                token.Register(() => throw broke);
                await events.EmitAsync(new UsageReported(turn, turn));
                await events.EmitAsync(new UsageReported(turn, turn));
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("never reached");
            },
        };

        var raised = await Assert.ThrowsAsync<AggregateException>(
            () => Runner(client).RunAsync(Step(temp), spend, TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        // The token's own cancel gathers what its callbacks threw: the callback's failure is the one it gathered.
        var each = raised.Flatten().InnerExceptions;
        Assert.Equal(2, each.Count);
        var refused = Assert.IsType<HarnessException>(each[0]);
        Assert.Equal((HarnessExit.ConfigInvalid, Refusal), (refused.ExitCode, refused.Message));
        Assert.Same(broke, each[1]);
        Assert.True(KnownCauses.MeaningAmong(raised).Defect);
        Assert.Equal(
            (AgentRunStatus.Failed, $"A turn of the run was refused as it was counted, so the run was stopped: {Refusal}."),
            (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// A client that throws while a listener failed raises both, in that order, the client's first - neither dropped for the
    /// other - read together as several things met together are (KnownCauses.BesideFailure): a defect among them raised as
    /// the defect it is. Red where only the client's own is raised (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task AClientThatThrowsWhileAListenerFailed_RaisesBoth_TheClientsFirst()
    {
        using var temp = new TempDirectory();
        var sink = new InvalidOperationException("the sink broke");
        var own = new IOException("the client broke");
        var failing = new CallbackSink(
            @event =>
            {
                if (@event is AssistantMessage)
                {
                    throw sink;
                }
            });
        var client = new FakeClient
        {
            Script = async (_, events, _) =>
            {
                await Scripted(events);
                throw own;
            },
        };

        var raised = await Assert.ThrowsAsync<AggregateException>(
            () => Runner(client).RunAsync(Step(temp), failing, TestContext.Current.CancellationToken));

        Assert.Equal<Exception>([own, sink], raised.InnerExceptions);
        Assert.True(KnownCauses.MeaningAmong(raised).Defect);
    }

    /// <summary>
    /// A run that answered, whose listener's failure is raised once it ended, tells what it came to before that failure is
    /// raised, as a run that raised itself does: whoever keeps its turns keeps that one too. Red where only the client's own
    /// raise tells it (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task ARunThatAnsweredWhoseListenerFailed_TellsWhatItCameTo_BeforeTheListenersFailureIsRaised()
    {
        using var temp = new TempDirectory();
        var failing = new CallbackSink(
            @event =>
            {
                if (@event is AssistantMessage)
                {
                    throw new InvalidOperationException("the sink broke");
                }
            });
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };
        AgentRunResult? told = null;

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Runner(client).RunAsync(Step(temp) with { Raised = ended => told = ended }, failing, TestContext.Current.CancellationToken));

        Assert.Equal("the sink broke", failed.Message);
        Assert.NotNull(told);
        Assert.Equal((AgentRunStatus.Completed, "work done", 1), (told.Status, told.FinalText, told.Turns));
        Assert.Equal(["model-x"], told.Served.Select(served => served.Model));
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
                await TestWaits.UntilAsync(() => Lines(temp).Count == 2, TestContext.Current.CancellationToken);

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
            .WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {FullDiskFileSystem.Why}";

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(error, result.Error);
        Assert.Equal(["runStarted", "messageSent"], Lines(temp).Select(LineKind));
        Assert.Equal(new RunFinished(AgentRunStatus.Failed, error) { At = seen[^1].At, Seq = 4 }, seen[^1]);
        Assert.Equal(AgentRunStatus.Failed, ReadResult(temp).Status);
        Assert.Equal(error, ReadResult(temp).Error);
    }

    /// <summary>
    /// Where the step's record cannot be written and the client's stop - the one the record's loss asked - left something
    /// it made and could not take away, the run fails naming the record's loss and then what the stop left, in the result
    /// it answers, its end and <c>result.json</c> alike, and keeps it apart (<see cref="AgentRunResult.StopLeft"/>): never
    /// the record's loss alone, nor the stop raised as the run's own.
    /// </summary>
    [Fact]
    public async Task WhereTheRecordCannotBeWritten_AndTheClientsStopLeftSomething_TheResultSaysBoth()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var disk = new FullDiskFileSystem(Disk());
        var seen = new List<AgentEvent>();
        var client = new FakeClient
        {
            Script = async (_, events, token) =>
            {
                await events.EmitAsync(new MessageSent("one", AgentMessageKind.FirstPrompt));
                await TestWaits.UntilAsync(() => Lines(temp).Count == 2, TestContext.Current.CancellationToken);

                // The record has every line so far; the next is the one the full disk refuses.
                disk.Full = true;
                await events.EmitAsync(new AssistantMessage("two", []));

                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException stopped)
                {
                    throw new StoppedLeavingException(Left, token, stopped);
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
            .WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {FullDiskFileSystem.Why} Then, met beside it: {Left}.";

        Assert.Equal((AgentRunStatus.Failed, error, Left), (result.Status, result.Error, result.StopLeft));
        Assert.Equal(new RunFinished(AgentRunStatus.Failed, error) { At = seen[^1].At, Seq = 4 }, seen[^1]);
        Assert.Equal((AgentRunStatus.Failed, error, Left), (ReadResult(temp).Status, ReadResult(temp).Error, ReadResult(temp).StopLeft));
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

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {SlowToFail.Why}.";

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

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {WillNotClose.Unwritten}.";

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

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be closed whole, so its last lines may not be on the disk: {WillNotClose.Unclosed}.";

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
                .WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Equal(["the callback broke"], raised.InnerExceptions.Select(inner => inner.Message));
        Assert.Equal(["runStarted", "messageSent"], Lines(temp).Select(LineKind));
        Assert.Equal(AgentRunStatus.Failed, ReadResult(temp).Status);
        Assert.Equal(
            $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {SlowToFail.Why}.",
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
    /// for appending - its id (<c>stream.id</c>) put beside it first, where the stream is new - and the first user message
    /// (<c>user.md</c>, before the client is taken) and <c>result.json</c> (after the stream's last line) each put in place
    /// in one step, so one that is there was written whole.
    /// </summary>
    [Fact]
    public async Task TheRecordsAreWritten_ThroughTheFileSystemTheRunnerWasGiven()
    {
        using var temp = new TempDirectory();
        var disk = new RecordingDisk(Disk());
        var client = new FakeClient { Script = async (_, events, _) => await Scripted(events) };

        await new AgentRunner([client], disk, Elevation.User, TimeProvider.System).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        Assert.Equal([StreamFile(temp)], disk.Appended);
        Assert.Equal([Path.Combine(StepDirectory(temp), StoredStream.LogIdFileName), UserMdFile(temp), ResultFile(temp)], disk.Written);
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
                await gate.Task.WaitAsync(TestBound.Hang);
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
                Assert.True(await reading.MoveNextAsync().AsTask().WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));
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
                await gate.Task.WaitAsync(TestBound.Hang);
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

            await TestWaits.UntilAsync(() => File.Exists(ResultFile(temp)), TestContext.Current.CancellationToken);
            await TestWaits.UntilAsync(() => ReadResult(temp).Status == AgentRunStatus.Failed, TestContext.Current.CancellationToken);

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
    /// Nothing else is written there but the stream's claim, and no model is named as one a launch stood on, for none was
    /// begun: the run ends on the model it was asked for. Red where the walk names the entry it could not start as the
    /// last launch's model (AgentRunner, LastModel).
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
        Assert.Equal((null, "model-x"), (result.LastModel, result.EndedOn));

        // The lists the plan says are always filled are, even here.
        Assert.Empty(result.Files);
        Assert.Empty(result.Served);
        Assert.Empty(result.Assumptions);

        // The stream's writer leaves its claim beside it, as every writer of an appended record does, and the stream's id,
        // which it wrote before it made the stream.
        Assert.Equal(
            [AgentRunner.ResultFileName, StoredStream.LogIdFileName, StoredStream.FileName, StoredStream.FileName + PhysicalAppendFile.ClaimSuffix],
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
              "written": [],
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
        const string Remedy = "set GNUPGHOME to a whole path on a drive or a share whose names Windows keeps as they are spelt before this tool starts, or unset it";
        var unplaced = new DssHarness.Core.Agents.Isolation.UnplacedPlace(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg\secring.gpg", Why, Remedy);
        var step = Step(temp) with { Ground = PolicyGrounds.Of(WorkDirectory(temp), [], [WorkDirectory(temp)], [], [], [], credentialPlaces: [unplaced]) };

        var result = await Runner(client).RunAsync(step, events: null, TestContext.Current.CancellationToken);

        var said = $"The step's agent was not started: {Why}; {Remedy}.";
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, said), (result.Status, result.NotStartedBecause, result.Error));
        Assert.Null(client.Run);
        Assert.Equal((AgentRunStatus.NotStarted, said), (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// A step whose launch's isolation can hide a place from nothing - one whose spellings cannot all be told - is never
    /// begun, though its ground places every one: no action could be kept from it. No client is taken, and the record says
    /// why, naming the place, and what to do.
    /// </summary>
    [Fact]
    public async Task AStepWhoseIsolationCannotHideAPlace_IsNeverStarted()
    {
        using var temp = new TempDirectory();
        var client = new FakeClient();
        var unplaced = new DssHarness.Core.Agents.Isolation.UnplacedPlace(
            @"H:\gh",
            @"the short name of '\\fs\users$\u', on the way to the hidden place 'H:\gh', cannot be told: this account may not list the folder holding it",
            DssHarness.Core.Agents.Isolation.PlaceSpellings.Remedy);
        var step = Step(temp) with
        {
            Isolation = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", null, unplaced.Why, unplaced.Remedy) { Unplaced = unplaced },
        };

        var result = await Runner(client).RunAsync(step, events: null, TestContext.Current.CancellationToken);

        var said = $"The step's agent was not started: {unplaced.Why}; {unplaced.Remedy}.";
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, said), (result.Status, result.NotStartedBecause, result.Error));
        Assert.Null(client.Run);
        Assert.Equal((AgentRunStatus.NotStarted, said), (ReadResult(temp).Status, ReadResult(temp).Error));
    }

    /// <summary>
    /// Whether the policy's directory is the one the agent starts in is asked as the file system there compares names,
    /// whatever the machine's own rule: the directory spelt in another case, asked by a name it holds, is the same where that
    /// volume finds a name in any case - the step is begun - and another where it tells cases apart - never begun.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePolicysDirectory_IsTheAgentsAsItsVolumeComparesNames(bool folds)
    {
        using var temp = new TempDirectory();
        var starts = WorkDirectory(temp);
        Directory.CreateDirectory(starts);
        File.WriteAllText(Path.Combine(starts, "held.txt"), string.Empty);
        var otherCase = PathCase.OtherCase(starts)!;
        var client = new FakeClient();
        var step = Step(temp) with { Ground = PolicyGrounds.Of(otherCase, [], [starts], [], [], []) };

        var result = await new AgentRunner([client], new CaseOf(Disk(), starts, folds), Elevation.User, TimeProvider.System)
            .RunAsync(step, events: null, TestContext.Current.CancellationToken);

        if (folds)
        {
            Assert.True(result.Status != AgentRunStatus.NotStarted, result.Error);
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
    /// A result failed bare for what it would keep still says what a stop of its work left, after why it failed: what a
    /// stop left is never dropped with the result that carried it.
    /// </summary>
    [Fact]
    public async Task AResultWhoseKeptPartsDoNotHoldTogether_FailsTheRunBare_SayingWhatItsStopLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var client = new FakeClient
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Cancelled, Turns: -1, Error: $"cut. Then, met beside it: {Left}.") { StopLeft = Left }),
        };

        var result = await Runner(client).RunAsync(Step(temp), events: null, TestContext.Current.CancellationToken);

        const string Said = $"Client 'fake' answered a result that does not hold together: its turns is -1, and a count is never below naught. Then, met beside it: {Left}.";

        foreach (var bare in new[] { result, ReadResult(temp) })
        {
            Assert.Equal((AgentRunStatus.Failed, Said, Left, 0), (bare.Status, bare.Error, bare.StopLeft, bare.Turns));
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

        var error = $"The step's stored stream '{StreamFile(temp)}' could not be written, so the run was stopped: {SlowToFail.Why}.";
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
            (new(AgentRunStatus.Completed) { StopLeft = "y" }, "it holds what a stop of its work left, and its error says it not"),
            (new(AgentRunStatus.Cancelled, Error: "x") { StopLeft = "y" }, "it holds what a stop of its work left, and its error says it not"),
            (new(AgentRunStatus.Cancelled, Error: "x. Then, met beside it: y.") { StopLeft = "y" }, null),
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
            (new(AgentRunStatus.Completed) { Written = ["a.txt", null!] }, "it names a file it wrote as null"),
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

        // What a stop left stays said after the error a failure puts in place of the run's own, once.
        var stopped = new AgentRunResult(AgentRunStatus.Cancelled, Error: "x. Then, met beside it: y.") { StopLeft = "y" }.FailedFor("lost");
        Assert.Equal((AgentRunStatus.Failed, "lost. Then, met beside it: y.", "y", null), (stopped.Status, stopped.Error, stopped.StopLeft, stopped.Problem()));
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
                    gate.Task.Wait(TestBound.Hang.Span);
                }

                seen.Add(@event.Seq);
            });

        var pump = new AgentEventPump(slow, TimeProvider.System, TestContext.Current.CancellationToken);

        var posted = AgentEventPump.Capacity + 100;

        var taken = 0;
        var producing = Task.Run(
            async () =>
            {
                for (var count = 0; count < posted; count++)
                {
                    await pump.EmitAsync(new Notice(count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    Interlocked.Increment(ref taken);
                }
            },
            TestContext.Current.CancellationToken);

        // The sinks hold the first event, so the producer fills the channel and waits: it cannot finish while the
        // gate is closed.
        await TestWaits.UntilAsync(() => Volatile.Read(ref taken) > AgentEventPump.Capacity, TestContext.Current.CancellationToken, seen: () => $"{Volatile.Read(ref taken)} events were taken");

        Assert.False(producing.IsCompleted, "every event was taken while the sinks were held");
        Assert.Equal(AgentEventPump.Capacity + 1, Volatile.Read(ref taken));

        gate.SetResult();

        await producing.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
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
        => DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1").AgentStepDirectory("a7", "s1");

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

        public AgentClientCapabilities Capabilities { get; init; } = new(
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

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Written.Add(path);
            base.WriteAtomic(path, write, cancellationToken);
        }
    }
}
