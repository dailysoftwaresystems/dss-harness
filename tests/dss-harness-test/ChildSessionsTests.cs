using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DssHarness.Tests;

/// <summary>
/// The sessions contained children of an orchestrator's steps lead, and the process groups of what its machine steps' legs
/// start: each recorded in its step's directory on Linux and macOS while it runs - a group while anything is left in it -
/// by the process runner through the tool's own records, and ended by the next command over the orchestrator once the
/// process that started it has gone.
/// </summary>
public sealed class ChildSessionsTests
{
    /// <summary>The longest any run here is let take: a bound on a hang, never a measure of one.</summary>
    private static readonly TestBound LongBound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A contained child on Linux and macOS is recorded in its step's directory before it is said to have started - its
    /// session, its start, its program and the process that started it - and the record is taken back once its session
    /// is ended: at its own end, and at a stop alike.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AContainedChild_IsRecordedInItsStep_UntilItsSessionIsEnded(bool stopped)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a contained child there is held in a job that ends with its starter, and nothing is recorded, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var step = temp.Combine("steps", "s1");
        var children = OrchestratorLayout.ChildrenDirectory(step);
        string[] atStart = [];
        var text = string.Empty;
        var leader = 0;
        string? started = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var run = ContainingRunner().RunAsync(
            Sleeper(stopped ? "300000" : "1500") with
            {
                Contained = true,
                SessionRecord = harness.ChildSessions.For(step),
                OnStarted = () =>
                {
                    atStart = [.. Directory.GetFiles(children).Order(StringComparer.Ordinal)];
                    text = File.ReadAllText(Assert.Single(atStart, file => file.EndsWith(OrchestratorLayout.ChildExtension, StringComparison.Ordinal)));
                },
                OnOutputLine = line =>
                {
                    if (LearnedProcess.In(line, "pid=") is { } id)
                    {
                        leader = id.Id;
                        started = harness.Identity.StampOf(id.Id);

                        if (stopped)
                        {
                            stop.Cancel();
                        }
                    }
                },
            },
            stop.Token);

        var raised = await Record.ExceptionAsync(() => run.WaitAsync(LongBound, Token));

        if (stopped)
        {
            Assert.IsType<ProcessStoppedException>(raised);
        }
        else
        {
            Assert.Null(raised);
            Assert.Equal(0, (await run).ExitCode);
        }

        // Its owner's system is in the file beside it, never in it: an earlier build reads the record strictly.
        var placed = OrchestratorLayout.ChildFile(step, leader);
        Assert.Equal([placed, DssHarness.Core.Execution.RecordedSystems.FileOf(placed)], atStart);
        Assert.NotNull(started);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.True(
            JsonNode.DeepEquals(
                new JsonObject
                {
                    ["session"] = leader,
                    ["started"] = started,
                    ["program"] = TestHost.AssemblyProgram,
                    ["owner"] = new JsonObject
                    {
                        ["machine"] = Environment.MachineName,
                        ["processId"] = Environment.ProcessId,
                        ["stamp"] = harness.Identity.Current,
                    },
                },
                JsonNode.Parse(text)),
            text);
        Assert.Empty(Directory.GetFiles(children));
    }

    /// <summary>
    /// The runner records a child's session, or its group, only where it would outlive the process that started it - on
    /// Linux and macOS, before the child is said to have started, and taken back after: a contained child's session, and
    /// the group of a child apart from the terminal, which its request names a record for. Never one on Windows, whose
    /// job ends with its starter.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter(bool contained)
    {
        var heard = new List<string>();
        var leader = 0;

        var result = await ContainingRunner().RunAsync(
            Sleeper("200") with
            {
                Contained = contained,
                ApartFromTerminal = !contained,
                SessionRecord = new Heard(heard),
                OnStarted = () => heard.Add("started"),
                OnOutputLine = line => leader = LearnedProcess.In(line, "pid=")?.Id ?? leader,
            },
            Token).WaitAsync(LongBound, Token);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            OperatingSystem.IsWindows() ? ["started"] : [$"placed {leader} {TestHost.AssemblyProgram} group={!contained} started=True", "started", "ended"],
            heard);
    }

    /// <summary>
    /// What is started under a process scope - as a machine step's legs start - is apart from the terminal on Linux and
    /// macOS, leading a process group of its own within its starter's session, and a bound child of it - each phase - is
    /// recorded through the scope as a group before it is said to have started, the record taken back after; on Windows
    /// the job the process holds binds a bound child and nothing is recorded. Outside a scope a child is recorded nowhere, and on
    /// Linux and macOS starts in its starter's group, as any other child.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ABoundChildUnderAProcessScope_IsApartFromTheTerminalAndRecordedAsAGroup(bool scoped, bool bound)
    {
        var heard = new List<string>();
        var ids = string.Empty;
        var request = TestHost.ChildRequest("print-ids") with
        {
            FileName = TestHost.AssemblyProgram,
            Arguments = [],
            Bound = bound,
            OnStarted = () => heard.Add("started"),
            OnOutputLine = line => ids = line,
        };
        Task<ProcessResult> run;

        using (scoped ? ProcessScope.Enter(new ProcessScope(() => new Heard(heard))) : null)
        {
            run = ContainingRunner().RunAsync(request, Token);
        }

        Assert.Null(ProcessScope.Current);

        var result = await run.WaitAsync(LongBound, Token);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(98, result.ExitCode);
            Assert.Equal(["started"], heard);
            return;
        }

        Assert.Equal(0, result.ExitCode);

        var said = ids.Split(' ').Select(word => word.Split('=')).ToDictionary(pair => pair[0], pair => int.Parse(pair[1], CultureInfo.InvariantCulture));

        Assert.Equal(TestChild.SessionOf(0), said["sid"]);

        if (scoped)
        {
            Assert.Equal(said["pid"], said["pgid"]);
            Assert.Equal(bound ? [$"placed {said["pid"]} {TestHost.AssemblyProgram} group=True started=True", "started", "ended"] : ["started"], heard);
        }
        else
        {
            Assert.Equal(TestChild.GroupOf(0), said["pgid"]);
            Assert.Equal(["started"], heard);
        }
    }

    /// <summary>
    /// A bound child under a process scope that is stopped is ended by its tree first, at once - which reaches what moved to
    /// a group of its own while still the child's, as a test under <c>timeout</c> does, holding the child's output, and
    /// kills it where it stands, never asking it to end and waiting - and the run ends, nothing left holding what it reads.
    /// </summary>
    [Fact]
    public async Task AScopedChildStopped_IsEndedWithWhatOfItsTreeLeftItsGroup()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a bound child there is held in the job the process holds, which ends what it holds with the process.");

        var heard = new List<string>();
        var held = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var temp = new TempDirectory();
        var asked = temp.Combine("asked.txt");
        Task<ProcessResult> run;
        var holder = LearnedProcess.None;

        using (ProcessScope.Enter(new ProcessScope(() => new Heard(heard))))
        {
            run = ContainingRunner().RunAsync(
                TestHost.ChildRequest("spawn-holder", "sleep", "300000", "own-group-note-term-and-sleep", asked, "300000") with
                {
                    Bound = true,
                    OnOutputLine = line => _ = LearnedProcess.In(line, "holder=") is { } id && held.TrySetResult(id),
                },
                stop.Token);
        }

        try
        {
            holder = await TestHost.SaidAsync(held.Task, run, LongBound.Span, Token);

            await stop.CancelAsync();

            // Reached by the child's tree, walked while the child stood - its group, ended after, never holds it - and
            // killed there, never asked first: a holder asked to end and waited for would have said so.
            Assert.IsType<ProcessStoppedException>(await Record.ExceptionAsync(() => run.WaitAsync(LongBound, Token)));
            Assert.True(holder.AwaitGone(), $"the holder {holder}, in a group of its own under the stopped child, outlived the stop");
            Assert.False(File.Exists(asked), $"the holder {holder} was asked to end and waited for, rather than killed with the child's tree");
            Assert.Equal("ended", heard[^1]);
        }
        finally
        {
            await stop.CancelAsync();
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A bound child under a process scope that is stopped is ended with its group, at once, as well as its tree: what its
    /// tree handed on - no one's child, still in the group - goes with it, and its record is taken back.
    /// </summary>
    [Fact]
    public async Task AScopedChildStopped_IsEndedWithWhatItsTreeHandedOnInItsGroup()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a bound child there is held in the job the process holds, which ends what it holds with the process.");

        var heard = new List<string>();
        var orphan = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<ProcessResult> run;
        var handedOn = LearnedProcess.None;

        using (ProcessScope.Enter(new ProcessScope(() => new Heard(heard))))
        {
            run = ContainingRunner().RunAsync(
                TestHost.ChildRequest("spawn-orphan-and-sleep", "300000") with
                {
                    Bound = true,
                    OnOutputLine = line => _ = LearnedProcess.In(line, "orphan=") is { } id && orphan.TrySetResult(id),
                },
                stop.Token);
        }

        try
        {
            handedOn = await TestHost.SaidAsync(orphan.Task, run, LongBound.Span, Token);
            Assert.True(handedOn.Running, $"the process {handedOn} the child's tree handed on had ended before the stop");

            await stop.CancelAsync();

            Assert.IsType<ProcessStoppedException>(await Record.ExceptionAsync(() => run.WaitAsync(LongBound, Token)));
            Assert.True(handedOn.AwaitGone(), $"the process {handedOn} the stopped child's tree handed on, in its group, outlived the stop");
            Assert.Equal("ended", heard[^1]);
        }
        finally
        {
            await stop.CancelAsync();
            handedOn.TryEnding();
        }
    }

    /// <summary>
    /// A bound child under a process scope that ends on its own, leaving a process in its group - a server its test left -
    /// keeps its record: what it left lives on while the process that started it does, as a bound child's leftovers do,
    /// and once that process has ended the next command over the orchestrator ends it, its leader long gone, and says so
    /// as a process group.
    /// </summary>
    [Fact]
    public async Task WhatAScopedChildLeftInItsGroup_IsEndedByTheNextCommandOnceItsStarterHasEnded()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a bound child there is held in the job the process holds, which ends what it left with the process, and nothing is recorded.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = Started(kit, "s1");
        var said = new TaskCompletionSource<(LearnedProcess Owner, LearnedProcess Orphan)>(TaskCreationOptions.RunContinuationsAsynchronously);
        (LearnedProcess Owner, LearnedProcess Orphan) ids = default;

        try
        {
            var running = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram).RunAsync(
                TestHost.ChildRequest("scoped-recorded-and-wait", CliRunner.CliProgram, step, "spawn-orphan", "300000") with
                {
                    Timeout = LongBound.Span,
                    OnOutputLine = line =>
                    {
                        var words = line.Split(' ').Select(word => word.Split('=')).ToDictionary(pair => pair[0], pair => int.Parse(pair[1], CultureInfo.InvariantCulture));
                        said.TrySetResult((LearnedProcess.Of(words["owner"]), LearnedProcess.Of(words["orphan"])));
                    },
                },
                Token);

            ids = await TestHost.SaidAsync(said.Task, running, LongBound.Span, Token);
            var owner = await running.WaitAsync(LongBound, Token);

            Assert.True(owner.ExitCode == 0, $"the owner ended {owner.ExitCode}: {owner.StandardError}");
            Assert.True(ids.Orphan.Running, $"what the scoped child left, {ids.Orphan}, ended with it");

            var record = Assert.Single(Directory.GetFiles(OrchestratorLayout.ChildrenDirectory(step), $"*{OrchestratorLayout.ChildExtension}"));
            var leader = JsonNode.Parse(File.ReadAllText(record))!["session"]!.GetValue<int>();

            var listed = await ListAsync(kit);

            Assert.Equal(HarnessExit.Success, listed.Completion.ExitCode);
            Assert.True(ids.Orphan.AwaitGone(), $"what the scoped child left in its group, {ids.Orphan}, outlived the command that found it");
            Assert.False(File.Exists(record), $"the record of the ended group is still at '{record}'");
            Assert.Contains(
                $"list-orchestrator: step 's1' of 'o1' left process group {leader} ('{TestHost.AssemblyProgram}') running, and the process that started it (pid {ids.Owner}) has gone; it was ended",
                Lines(listed.Error));
        }
        finally
        {
            ids.Orphan.TryEnding();
        }
    }

    /// <summary>
    /// A process group a leg's phase leads, ended as a sweep ends one its starter left: everything in the group, and while
    /// its leader stands what of its tree left the group - as a test under <c>timeout</c> moves itself to a group of its
    /// own - and nothing else of the session it shares with its starter.
    /// </summary>
    [Fact]
    public async Task AGroupLeftRunning_IsEndedWithWhatOfItsTreeLeftTheGroup_AndNothingElseOfItsSession()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a bound child there is held in a job, and nothing is recorded or swept.");

        var harness = new HarnessFactory();
        var heard = new List<string>();
        var held = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var bystander = Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;
        Task<ProcessResult> run;
        LearnedProcess holder = default;
        LearnedProcess leader = default;

        using (ProcessScope.Enter(new ProcessScope(() => new Heard(heard))))
        {
            run = ContainingRunner().RunAsync(
                TestHost.ChildRequest("spawn-holder", "sleep", "300000", "own-group-and-sleep", "300000") with
                {
                    Bound = true,
                    OnOutputLine = line => _ = LearnedProcess.In(line, "holder=") is { } id && held.TrySetResult(id),
                },
                Token);
        }

        try
        {
            holder = await TestHost.SaidAsync(held.Task, run, LongBound.Span, Token);
            leader = LearnedProcess.Of(int.Parse(heard[0].Split(' ')[1], CultureInfo.InvariantCulture));

            var ending = await new LeftSessions(harness.Platform, harness.ProcessTable).EndAsync(leader.Id, group: true).WaitAsync(LongBound, Token);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.True(leader.AwaitGone(), $"the group's leader {leader} outlived its end");
            Assert.True(holder.AwaitGone(), $"the holder {holder}, in a group of its own under the leader, outlived the group's end");
            Assert.False(bystander.HasExited, "a process of the starter's own session was ended with the group");

            await Record.ExceptionAsync(() => run.WaitAsync(LongBound, Token));
        }
        finally
        {
            holder.TryEnding();
            leader.TryEnding();
            bystander.Kill();
        }
    }

    /// <summary>
    /// The process that started a bound child under a process scope - an engine running a machine step's leg - killed, so
    /// it never ended the child: on Linux and macOS the child's group runs on, a holder it put in a group of its own with
    /// it, and its record is left behind; the next command over the orchestrator ends the group and its tree, removes the
    /// record and says so as a process group. On Windows the job that bound the child ends it, and all it started, with
    /// the process killed, and nothing was ever recorded.
    /// </summary>
    [Fact]
    public async Task AKilledProcessesScopedChild_IsEndedWithItOrByTheNextCommandOverItsOrchestrator()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = Started(kit, "s1");
        var ids = new TaskCompletionSource<(LearnedProcess Owner, LearnedProcess Holder)>(TaskCreationOptions.RunContinuationsAsynchronously);
        (LearnedProcess Owner, LearnedProcess Holder) said = default;
        LearnedProcess child = default;

        try
        {
            var owner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram).RunAsync(
                TestHost.ChildRequest(
                    "scoped-recorded-and-wait",
                    CliRunner.CliProgram,
                    step,
                    "spawn-holder",
                    "sleep",
                    "300000",
                    OperatingSystem.IsWindows() ? "sleep" : "own-group-and-sleep",
                    "300000") with
                {
                    Timeout = LongBound.Span,
                    OnOutputLine = line =>
                    {
                        var words = line.Split(' ').Select(word => word.Split('=')).ToDictionary(pair => pair[0], pair => int.Parse(pair[1], CultureInfo.InvariantCulture));
                        ids.TrySetResult((LearnedProcess.Of(words["owner"]), LearnedProcess.Of(words["holder"])));
                    },
                },
                Token);

            said = await TestHost.SaidAsync(ids.Task, owner, LongBound.Span, Token);

            if (!OperatingSystem.IsWindows())
            {
                child = LearnedProcess.Of(JsonNode.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(OrchestratorLayout.ChildrenDirectory(step), $"*{OrchestratorLayout.ChildExtension}"))))!["session"]!.GetValue<int>());
            }

            // Killed alone, as a crash or a kill -9 ends it.
            using (var killed = Process.GetProcessById(said.Owner.Id))
            {
                killed.Kill(entireProcessTree: false);
            }

            await owner.WaitAsync(LongBound, Token);

            if (OperatingSystem.IsWindows())
            {
                Assert.True(said.Holder.AwaitGone(), $"the bound child's holder {said.Holder} outlived the process whose job held it");
                Assert.False(Directory.Exists(OrchestratorLayout.ChildrenDirectory(step)), "a child bound by a job was recorded");
                return;
            }

            var record = OrchestratorLayout.ChildFile(step, child.Id);

            Assert.True(child.Running, $"the scoped child {child} ended with the process that started it");
            Assert.True(said.Holder.Running, $"the scoped child's holder {said.Holder} ended with the process that started it");
            Assert.True(
                JsonNode.DeepEquals(JsonValue.Create(true), JsonNode.Parse(File.ReadAllText(record))!["group"]),
                $"the record at '{record}' does not name a group");

            var listed = await ListAsync(kit);

            Assert.Equal(HarnessExit.Success, listed.Completion.ExitCode);
            Assert.True(child.AwaitGone(), $"the scoped child {child} outlived the command that found it left");
            Assert.True(said.Holder.AwaitGone(), $"the holder {said.Holder}, in a group of its own under the scoped child, outlived the command that found it left");
            Assert.False(File.Exists(record), $"the record of the ended group is still at '{record}'");
            Assert.Contains(
                $"list-orchestrator: step 's1' of 'o1' left process group {child} ('{TestHost.AssemblyProgram}') running, and the process that started it (pid {said.Owner}) has gone; it was ended",
                Lines(listed.Error));
            Assert.True(
                JsonNode.DeepEquals(new JsonArray(Ended(null, "s1", child.Id, said.Owner.Id, group: true)), listed.Document[EndedChildSessions.Member]),
                listed.Output);
        }
        finally
        {
            said.Holder.TryEnding();
            child.TryEnding();
            said.Owner.TryEnding();
        }
    }

    /// <summary>
    /// A bound child whose group cannot be recorded, whose stop cannot hold it still - the system refusing it, as it does
    /// a process of another user's - is still ended with its group, and its start fails saying what its stop could not
    /// end beside why it was not recorded: what a stop could not end is never dropped.
    /// </summary>
    [Fact]
    public async Task ABoundChildWhoseGroupCannotBeRecorded_SaysWhatItsStopCouldNotEnd()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        var refusing = new Refusing();
        Task<ProcessResult> run;

        using (ProcessScope.Enter(new ProcessScope(() => refusing)))
        {
            run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = new RefusedHold(refusing) }.RunAsync(
                Sleeper("300000") with { Bound = true },
                Token);
        }

        var raised = await Assert.ThrowsAsync<ProgramStartException>(() => run.WaitAsync(LongBound, Token));

        try
        {
            Assert.Equal(
                $"'{TestHost.AssemblyProgram}' could not be started: its process group could not be recorded: the disk is full; "
                    + $"not every process of the tree of pid {refusing.Leader} could be ended: pid {refusing.Leader} could not be ended: {new Win32Exception(RefusedHold.NotPermitted).Message.TrimEnd('.')}",
                raised.Message);
            Assert.True(refusing.Leader.AwaitGone(), $"the child {refusing.Leader}, whose group was never recorded, was left running");
        }
        finally
        {
            refusing.Leader.TryEnding();
        }
    }

    /// <summary>
    /// A contained child whose session cannot be recorded is not run - nor a bound one under a process scope whose group
    /// cannot be: it is ended, never said to have started, and its start fails saying why - a child no record names is one
    /// a killed tool would leave running unseen.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AContainedChildWhoseSessionCannotBeRecorded_IsAStartThatFailed(bool contained)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        var refusing = new Refusing();
        var started = false;
        Task<ProcessResult> run;

        using (contained ? null : ProcessScope.Enter(new ProcessScope(() => refusing)))
        {
            run = ContainingRunner().RunAsync(
                Sleeper("300000") with { Contained = contained, Bound = !contained, SessionRecord = contained ? refusing : null, OnStarted = () => started = true },
                Token);
        }

        var raised = await Assert.ThrowsAsync<ProgramStartException>(() => run.WaitAsync(LongBound, Token));

        try
        {
            Assert.Equal(TestHost.AssemblyProgram, raised.FileName);
            Assert.Equal($"'{TestHost.AssemblyProgram}' could not be started: its {(contained ? "session" : "process group")} could not be recorded: the disk is full", raised.Message);
            Assert.False(started, "a child whose session was not recorded was said to have started");
            Assert.True(refusing.Leader.Id > 0, "the record was never asked for");
            Assert.True(refusing.Leader.AwaitGone(), $"the child {refusing.Leader}, whose session was never recorded, was left running");
        }
        finally
        {
            refusing.Leader.TryEnding();
        }
    }

    /// <summary>
    /// A child whose record cannot be written, nor its owner's system beside it taken back, is ended as one whose record
    /// cannot be written is: a start that failed, saying why it was not recorded, which file was left, and what the child's
    /// stop could not end. Red where the two failures are raised as several, which came out raw as no start that failed, what
    /// the stop could not end dropped.
    /// </summary>
    [Fact]
    public async Task AChildWhoseRecordCannotBeWritten_NorItsSystemTakenBack_IsAStartThatFailed_SayingBoth()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        using var temp = new TempDirectory();
        var record = temp.Combine("session.json");
        var beside = RecordedSystems.FileOf(record);
        var files = new ReleasedRecordsTests.BesideKept(new HarnessFactory().FileSystem, beside, new IOException("Another program holds the file."));
        var refusing = new Refusing(() => Assert.ThrowsAny<Exception>(() => RecordedSystems.Write(
            files,
            record,
            [new ChildSessionOwner("pc", 1, "stamp") { System = "system" }],
            () => throw new IOException("There is not enough space on the disk."),
            CancellationToken.None)));

        Task<ProcessResult> run;

        using (ProcessScope.Enter(new ProcessScope(() => refusing)))
        {
            run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = new RefusedHold(refusing) }.RunAsync(
                Sleeper("300000") with { Bound = true },
                Token);
        }

        var raised = await Assert.ThrowsAsync<ProgramStartException>(() => run.WaitAsync(LongBound, Token));

        try
        {
            Assert.Equal(
                $"'{TestHost.AssemblyProgram}' could not be started: its process group could not be recorded: There is not enough space on the disk. "
                    + $"Then, met beside it: '{beside}', written to stand beside '{record}', could not be removed: Another program holds the file; "
                    + $"not every process of the tree of pid {refusing.Leader} could be ended: pid {refusing.Leader} could not be ended: {new Win32Exception(RefusedHold.NotPermitted).Message.TrimEnd('.')}",
                raised.Message);
            Assert.True(refusing.Leader.AwaitGone(), $"the child {refusing.Leader}, whose session was never recorded, was left running");
        }
        finally
        {
            refusing.Leader.TryEnding();
        }
    }

    /// <summary>
    /// A child whose record a defect keeps from being written is not left running either: it is ended, and the defect is
    /// raised as it is, never taken for a start that failed.
    /// </summary>
    [Fact]
    public async Task AChildWhoseRecordADefectRefuses_IsEnded_AndTheDefectRaised()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        var refusing = new Refusing(() => new InvalidOperationException("a defect of the record's"));
        var started = false;

        var run = ContainingRunner().RunAsync(
            Sleeper("300000") with { Contained = true, SessionRecord = refusing, OnStarted = () => started = true },
            Token);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(LongBound, Token));

        try
        {
            Assert.Equal("a defect of the record's", raised.Message);
            Assert.False(started, "a child whose session was not recorded was said to have started");
            Assert.True(refusing.Leader.AwaitGone(), $"the child {refusing.Leader}, whose session a defect left unrecorded, was left running");
        }
        finally
        {
            refusing.Leader.TryEnding();
        }
    }

    /// <summary>
    /// A child whose record meets a place the harness cannot look into is not left running either: it is ended, and the
    /// place is raised as it came - the command ending 13 naming it - never taken for a start that failed.
    /// </summary>
    [Fact]
    public async Task AChildWhoseRecordMeetsAnUntoldPlace_IsEnded_AndThePlaceRaised()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        var untold = new UntoldPathException("/state/locked/sessions/1.json", "/state/locked", "is a directory this process may not look in");
        var refusing = new Refusing(() => untold);
        var started = false;

        var run = ContainingRunner().RunAsync(
            Sleeper("300000") with { Contained = true, SessionRecord = refusing, OnStarted = () => started = true },
            Token);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => run.WaitAsync(LongBound, Token));

        try
        {
            Assert.Same(untold, raised);
            Assert.Equal((HarnessExit.Refused, false), (KnownCauses.Meaning(raised).ExitCode, KnownCauses.Meaning(raised).Defect));
            Assert.False(started, "a child whose session was not recorded was said to have started");
            Assert.True(refusing.Leader.AwaitGone(), $"the child {refusing.Leader}, whose session an untold place left unrecorded, was left running");
        }
        finally
        {
            refusing.Leader.TryEnding();
        }
    }

    /// <summary>
    /// A child whose record meets a place the harness cannot look into, or a defect, and whose stop could not end all it was
    /// to, is raised with both: the place or the defect first, what the stop left after it, the place still refusing the
    /// run and the defect still a defect. Red where what the stop could not end is dropped: a process left running was
    /// said nowhere.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChildWhoseRecordMeetsAnUntoldPlaceOrADefect_SaysWhatItsStopCouldNotEnd(bool place)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        Exception fault = place
            ? new UntoldPathException("/state/locked/sessions/1.json", "/state/locked", "is a directory this process may not look in")
            : new InvalidOperationException("a defect of the record's");
        var refusing = new Refusing(() => fault);
        Task<ProcessResult> run;

        using (ProcessScope.Enter(new ProcessScope(() => refusing)))
        {
            run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = new RefusedHold(refusing) }.RunAsync(
                Sleeper("300000") with { Bound = true },
                Token);
        }

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => run.WaitAsync(LongBound, Token));

        try
        {
            var meaning = KnownCauses.MeaningAmong(raised);

            Assert.Equal(
                $"{KnownCauses.Meaning(fault).Message} Then, met beside it: not every process of the tree of pid {refusing.Leader} could be ended: "
                    + $"pid {refusing.Leader} could not be ended: {new Win32Exception(RefusedHold.NotPermitted).Message.TrimEnd('.')}.",
                meaning.Message);
            Assert.Equal((place ? HarnessExit.Refused : HarnessExit.InternalError, !place), (meaning.ExitCode, meaning.Defect));
            Assert.Same(place ? fault : null, meaning.Untold);
            Assert.True(refusing.Leader.AwaitGone(), $"the child {refusing.Leader}, whose group was never recorded, was left running");
        }
        finally
        {
            refusing.Leader.TryEnding();
        }
    }

    /// <summary>
    /// A contained child's record is given the start its step said of itself before it became the program, which is the
    /// child's own: the record never has to read it of a child that may already have ended.
    /// </summary>
    [Fact]
    public async Task AContainedChildsRecord_IsGivenTheStartItsStepSaid_WhichIsTheChildsOwn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing is recorded there, which AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds.");

        var capturing = new Capturing();
        var said = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var run = ContainingRunner().RunAsync(
            Sleeper("300000") with { Contained = true, SessionRecord = capturing, OnOutputLine = line => _ = LearnedProcess.In(line, "pid=") is { } id && said.TrySetResult(id) },
            stop.Token);

        try
        {
            var leader = await TestHost.SaidAsync(said.Task, run, LongBound.Span, Token);

            Assert.Equal(leader.Id, capturing.Leader);
            Assert.NotNull(capturing.Started);
            Assert.Equal(new ProcessIdentity(new HostPlatform()).StampOf(leader.Id), capturing.Started);
        }
        finally
        {
            await stop.CancelAsync();
            await Record.ExceptionAsync(() => run);
        }
    }

    /// <summary>
    /// A record is written under the start the step that placed its leader said - which the program it became keeps - so
    /// a leader that has already ended, leaving what it started in its group, is recorded all the same.
    /// </summary>
    [Fact]
    public async Task ARecord_IsWrittenUnderTheStartItsStepSaid_HoweverSoonItsLeaderEnded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");

        kit.Harness.ChildSessions.For(step).Placed(NoProcess, "the-step's-own-start", TestHost.AssemblyProgram, group: true);

        var record = JsonNode.Parse(File.ReadAllText(OrchestratorLayout.ChildFile(step, NoProcess)))!;

        Assert.Equal(
            (NoProcess, "the-step's-own-start", true, TestHost.AssemblyProgram, Environment.ProcessId),
            (record["session"]!.GetValue<int>(), record["started"]!.GetValue<string>(), record["group"]!.GetValue<bool>(), record["program"]!.GetValue<string>(), record["owner"]!["processId"]!.GetValue<int>()));
    }

    /// <summary>
    /// A record whose leader's start nothing said and nothing can read - the leader gone - is never written, and never
    /// dropped unsaid: the writer raises why, which the runner makes a start that failed, the child ended.
    /// </summary>
    [Fact]
    public async Task ARecordWhoseLeadersStartCannotBeRead_IsNeverWritten_AndSaysWhy()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");

        var raised = Assert.Throws<IOException>(() => kit.Harness.ChildSessions.For(step).Placed(NoProcess, started: null, TestHost.AssemblyProgram, group: true));

        Assert.Equal($"the start of process {NoProcess}, which leads it, could not be read, so nothing could tell it from a later process given its id", raised.Message);
        Assert.False(File.Exists(OrchestratorLayout.ChildFile(step, NoProcess)));
    }

    /// <summary>A record that would not read back is never written: refused as the defect it is, as every record writer refuses one.</summary>
    [Fact]
    public async Task ARecordThatWouldNotReadBack_IsNeverWritten()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");

        var raised = Assert.Throws<InvalidOperationException>(() => kit.Harness.ChildSessions.For(step).Placed(0, "a-start", TestHost.AssemblyProgram, group: false));

        Assert.Equal($"Refusing to write '{OrchestratorLayout.ChildFile(step, 0)}', which would not read back: its session is 0, and a session is a process's id.", raised.Message);
        Assert.False(File.Exists(OrchestratorLayout.ChildFile(step, 0)));
    }

    /// <summary>
    /// The process that started a contained child, killed - so it never ended the child's session - leaves the session
    /// running and its record behind; the next command over the orchestrator ends the session first, removes the record,
    /// and says so in its lines and in its document.
    /// </summary>
    [Fact]
    public async Task AKilledProcessesContainedChild_IsEndedByTheNextCommandOverItsOrchestrator()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a contained child there is held in a job, which ends it with the process killed, and nothing is recorded.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = Started(kit, "s1");
        var ids = new TaskCompletionSource<(LearnedProcess Owner, LearnedProcess Contained)>(TaskCreationOptions.RunContinuationsAsynchronously);
        (LearnedProcess Owner, LearnedProcess Contained) said = default;

        try
        {
            var owner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram).RunAsync(
                TestHost.ChildRequest("contain-recorded-and-wait", CliRunner.CliProgram, step, "300000") with
                {
                    Timeout = LongBound.Span,
                    OnOutputLine = line =>
                    {
                        var words = line.Split(' ').Select(word => word.Split('=')).ToDictionary(pair => pair[0], pair => int.Parse(pair[1], CultureInfo.InvariantCulture));
                        ids.TrySetResult((LearnedProcess.Of(words["owner"]), LearnedProcess.Of(words["child"])));
                    },
                },
                Token);

            said = await TestHost.SaidAsync(ids.Task, owner, LongBound.Span, Token);
            var record = OrchestratorLayout.ChildFile(step, said.Contained.Id);

            Assert.True(File.Exists(record), $"no record of session {said.Contained} at '{record}'");

            // Killed alone, as a crash or a kill -9 ends it: nothing of it ends the session it started.
            using (var killed = Process.GetProcessById(said.Owner.Id))
            {
                killed.Kill(entireProcessTree: false);
            }

            await owner.WaitAsync(LongBound, Token);
            Assert.True(said.Contained.Running, $"the contained child {said.Contained} ended with the process that started it");

            var listed = await ListAsync(kit);

            Assert.Equal(HarnessExit.Success, listed.Completion.ExitCode);
            Assert.True(said.Contained.AwaitGone(), $"the contained child {said.Contained} outlived the command that found it left");
            Assert.False(File.Exists(record), $"the record of the ended session is still at '{record}'");
            Assert.Contains(
                $"list-orchestrator: step 's1' of 'o1' left session {said.Contained} ('{TestHost.AssemblyProgram}') running, and the process that started it (pid {said.Owner}) has gone; it was ended",
                Lines(listed.Error));
            Assert.True(
                JsonNode.DeepEquals(new JsonArray(Ended(null, "s1", said.Contained.Id, said.Owner.Id)), listed.Document[EndedChildSessions.Member]),
                listed.Output);
        }
        finally
        {
            said.Contained.TryEnding();
            said.Owner.TryEnding();
        }
    }

    /// <summary>
    /// An agent verb's document says each session its sweep ended, as <c>ended</c> - a fold that writes, once every refusal
    /// it gives has passed, ending a session its agent's step left and naming the step with its agent, by its whole spelling
    /// made from the links its record and its group's keep - and is otherwise the document it answers with when there is
    /// nothing to end: a dry fold and a refresh refused over an agent the orchestrator does not have write nothing, so they
    /// sweep nothing - each says what it said with no session left, no <c>ended</c> and no line, the session left running.
    /// Red where a step of a group is named by its key or its own name alone (ChildSessions.StepOf), or where a dry or a
    /// refused agent verb sweeps (AgentService.Swept before its refusals or its dry run).
    /// </summary>
    [Fact]
    public async Task AnAgentVerbsDocument_SaysWhatFindingItsAgentEnded_AndOtherwiseWhatItAlwaysSaid()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a contained child there is held in a job, and nothing is recorded.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("a1");
        OrchestrationKit.Write(worktree, "new.txt", "new\n");

        var foldBefore = (await FoldAsync(kit, "a1")).Document;
        var stoppedBefore = (await RefreshAsync(kit, "nobody")).Document;

        var (folded, foldLeader) = await LeftAsync(kit, Started(kit, "s2", "a1", keyed: true, group: "g"));

        var dry = await FoldAsync(kit, "a1");
        var refused = await RefreshAsync(kit, "nobody");

        // Neither wrote anything, so neither swept: each says what it said with nothing left, and the session still runs.
        Assert.True(JsonNode.DeepEquals(foldBefore, dry.Document), $"{foldBefore.ToJsonString()}\n{dry.Document.ToJsonString()}");
        Assert.True(JsonNode.DeepEquals(stoppedBefore, refused.Document), $"{stoppedBefore.ToJsonString()}\n{refused.Document.ToJsonString()}");
        Assert.False(foldBefore.ContainsKey(EndedChildSessions.Member));
        Assert.False(stoppedBefore.ContainsKey(EndedChildSessions.Member));
        Assert.DoesNotContain([.. Lines(dry.Error), .. Lines(refused.Error)], line => line.Contains(foldLeader.ToString(), StringComparison.Ordinal));
        Assert.False(folded.IsCompleted);

        var foldAnswer = await FoldAsync(kit, "a1", apply: true);

        Assert.True(JsonNode.DeepEquals(new JsonArray(Ended("a1", "g.s2", foldLeader.Id, Environment.ProcessId)), foldAnswer.Document[EndedChildSessions.Member]), foldAnswer.Document.ToJsonString());
        Assert.Contains(
            $"fold-agent: step 'g.s2' of agent 'a1' of 'o1' left session {foldLeader} ('{TestHost.AssemblyProgram}') running, and the process that started it (pid {Environment.ProcessId}) has gone; it was ended",
            Lines(foldAnswer.Error));

        // Ended by the fold's sweep, its run hears its end.
        await folded.WaitAsync(LongBound, Token);
    }

    /// <summary>
    /// A step of a group whose own record stands in itself, and one of a group whose record stands in a record that stands
    /// in it - as damaged records could leave them - are named by the sweep by their keys: the climb up their links ends at
    /// the link that does not make its key, and never goes round, its work held well below the bound a climb round the
    /// cycle passes at once; a step of a group whose record reads is spelt as before.
    /// </summary>
    [Fact]
    public async Task AStepOfAGroupWhoseRecordStandsInItself_OrInOneThatStandsInIt_IsNamedByItsKey_ByAClimbThatEnds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = new FlowInstanceTree(keyed: true);
        var (self, cycled, other, whole) = (tree.Member(null, "g", 1), tree.Member(null, "h", 1), tree.Member(null, "j", 1), tree.Member(null, "k", 1));
        var (underSelf, underCycle, underWhole) = (tree.Member(self, "s", 1), tree.Member(cycled, "t", 1), tree.Member(whole, "u", 1));

        _ = Linked(kit, self, self, "g", group: true);
        _ = Linked(kit, cycled, other, "h", group: true);
        _ = Linked(kit, other, cycled, "j", group: true);
        _ = Linked(kit, whole, null, "k", group: true);
        string[] steps = [Linked(kit, underSelf, self, "s", group: false), Linked(kit, underCycle, cycled, "t", group: false), Linked(kit, underWhole, whole, "u", group: false)];

        string[] named = [];
        _ = Work.Counted(() => named = [.. steps.Select(step => kit.Harness.ChildSessions.StepOf(kit.Layout, step))], most: 1_000_000);

        Assert.Equal([underSelf, underCycle, "k.u"], named);
    }

    /// <summary>
    /// The step <paramref name="instance"/> in the run's own steps, its record keeping the link <paramref name="parent"/>
    /// and <paramref name="mark"/> as given, whether they make its key or not, a group's where <paramref name="group"/>: its directory.
    /// </summary>
    private static string Linked(OrchestrationKit kit, string instance, string? parent, string mark, bool group)
    {
        var step = kit.Layout.StepDirectory(instance);

        Directory.CreateDirectory(step);
        kit.Harness.OrchestrationStore.WriteStepRecord(
            Path.Combine(step, OrchestratorLayout.StepRecordFileName),
            new FlowStepRecord(instance, mark, group, nameof(FlowInstanceState.Running), 1, 1, [], []) { Parent = parent, Mark = mark });
        return step;
    }

    /// <summary>
    /// A command that stops after its sweep ended a session - here delete-agent of an agent that only reads, whose tree's
    /// removal, after its sweep, throws - answers in its own document, as a deletion its removal stopped: its --apply said,
    /// nobody holding a copy, its lines, each once (red where the record they begin with is said again after them,
    /// AgentService.DeleteReadingAsync's NotDeleted), and <c>ended</c> whole: what it ended is said on every exit, not only
    /// where the command went through.
    /// </summary>
    [Fact]
    public async Task ACommandThatStopsAfterItsSweepEndedASession_SaysWhatItEndedInItsStoppedDocument()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a contained child there is held in a job, and nothing is recorded.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var (left, leader) = await LeftAsync(kit, Started(kit, "s1", "a9"));
        var real = kit.Harness.WorktreeService;
        var failing = Substitute.For<IWorktreeService>();

        failing.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        failing.CopiesHeldAsync(Arg.Any<string>(), Arg.Any<DssHarness.Core.Repository.HarnessLayout>(), Arg.Any<string>(), Arg.Any<RunId?>(), Arg.Any<CancellationToken>())
            .Returns(call => real.CopiesHeldAsync(call.ArgAt<string>(0), call.ArgAt<DssHarness.Core.Repository.HarnessLayout>(1), call.ArgAt<string>(2), call.ArgAt<RunId?>(3), call.ArgAt<CancellationToken>(4)));
        failing.DeleteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<Action?>(), Arg.Any<RemovalRecords?>(), Arg.Any<RunId?>(), Arg.Any<CancellationToken>())
            .Returns<Task<WorktreeOutcome>>(call =>
            {
                // Every check of the removal passed: the sweep is taken, and then the removal fails.
                call.ArgAt<Action?>(6)?.Invoke();
                throw DssHarness.Core.Git.GitFailure.Of("git would not remove the worktree.");
            });

        var deleted = await DeleteAsync(kit, "rd", services => services.AddSingleton(failing));

        var expected = JsonNode.Parse(OrchestrationReports.Stopped(
            HarnessExit.FileFailed,
            "Agent 'rd' of 'o1' is not deleted yet: git would not remove the worktree. Deal with what is named, then run "
                + $"{OrchestrationReports.DeleteAgentLine("o1", "rd")} again."))!.AsObject();
        expected["applied"] = true;
        expected["heldNow"] = new JsonArray();
        expected["lines"] = new JsonArray(
            $"record {kit.Layout.AgentRecordFile("rd")}",
            "no Claude session is recorded for it - an agent that only reads records none - so no transcript is looked for",
            "--discard-uncommitted keeps an agent's changes out of its fold, and nothing of an agent that only reads is ever folded",
            $"log {kit.Layout.LogFile("rd")}");
        expected[EndedChildSessions.Member] = new JsonArray(Ended("a9", "s1", leader.Id, Environment.ProcessId));

        Assert.Equal(HarnessExit.FileFailed, deleted.Completion.ExitCode);
        Assert.True(JsonNode.DeepEquals(expected, deleted.Document), deleted.Output);
        Assert.Equal(
            [.. expected.Select(member => member.Key)],
            deleted.Document.Select(member => member.Key));
        Assert.True(leader.AwaitGone(), $"the session {leader} the sweep found left outlived it");

        await left.WaitAsync(LongBound, Token);
    }

    /// <summary>A session whose owner still runs is its owner's to end: the sweep leaves it, and its record, as they are.</summary>
    [Fact]
    public async Task ASessionWhoseOwnerRuns_IsLeftAsItIs()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var (sleeper, leader) = await SleeperAsync(stop.Token);

        try
        {
            kit.Harness.ChildSessions.For(step).Placed(leader.Id, started: null, TestHost.AssemblyProgram, group: false);
            var record = OrchestratorLayout.ChildFile(step, leader.Id);
            var written = File.ReadAllText(record);

            var listed = await ListAsync(kit);

            Assert.Equal(HarnessExit.Success, listed.Completion.ExitCode);
            Assert.Equal(written, File.ReadAllText(record));
            Assert.True(leader.Running, $"the session {leader}, whose owner runs, was ended");
            Assert.False(listed.Document.ContainsKey(EndedChildSessions.Member), listed.Output);
            Assert.DoesNotContain("left session", listed.Error, StringComparison.Ordinal);
            Assert.DoesNotContain(ChildSessions.RecordKind, listed.Error, StringComparison.Ordinal);
        }
        finally
        {
            await stop.CancelAsync();
            await Record.ExceptionAsync(() => sleeper);
        }
    }

    /// <summary>
    /// A session whose owner has gone, recorded with a start its id's process now does not have, is led by another
    /// process given that id: nothing is ended, and the record, which names nothing any more, goes.
    /// </summary>
    [Fact]
    public async Task ASessionWhoseLeadersIdWasGivenToAnotherProcess_EndsNothing_AndItsRecordGoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var (sleeper, leader) = await SleeperAsync(stop.Token);

        try
        {
            Writer(kit, laterStart: true).For(step).Placed(leader.Id, started: null, TestHost.AssemblyProgram, group: false);
            var record = OrchestratorLayout.ChildFile(step, leader.Id);

            var listed = await ListAsync(kit);

            Assert.Equal(HarnessExit.Success, listed.Completion.ExitCode);
            Assert.False(File.Exists(record), $"the record naming a session nothing leads any more is still at '{record}'");
            Assert.True(leader.Running, $"the process {leader}, given the recorded leader's id, was ended");
            Assert.False(listed.Document.ContainsKey(EndedChildSessions.Member), listed.Output);
            Assert.DoesNotContain("left session", listed.Error, StringComparison.Ordinal);
            Assert.DoesNotContain(ChildSessions.RecordKind, listed.Error, StringComparison.Ordinal);
        }
        finally
        {
            await stop.CancelAsync();
            await Record.ExceptionAsync(() => sleeper);
        }
    }

    /// <summary>
    /// A group whose owner and leader have both gone, with nothing left in it, ends nothing: its record, which names nothing
    /// any more, goes, and nothing is said of it.
    /// </summary>
    [Fact]
    public async Task AGroupWithNothingLeftInIt_EndsNothing_AndItsRecordGoes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing there ends a recorded group: a record found is said and left, which ARecordFoundOnWindows_IsSaidAndLeft holds.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        using var ended = Process.Start(TestHost.StartOf(TestHost.ChildRequest("exit", "0")))!;

        ended.WaitForExit();

        var record = OrchestratorLayout.ChildFile(step, ended.Id);

        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(record, new JsonObject
        {
            ["session"] = ended.Id,
            ["group"] = true,
            ["started"] = "a-start-it-had",
            ["program"] = TestHost.AssemblyProgram,
            ["owner"] = new JsonObject { ["machine"] = Environment.MachineName, ["processId"] = ended.Id, ["stamp"] = "a-start-it-had" },
        }.ToJsonString() + "\n");

        var listed = await ListAsync(kit);

        Assert.Equal(HarnessExit.Success, listed.Completion.ExitCode);
        Assert.False(File.Exists(record), $"the record naming a group nothing is left in is still at '{record}'");
        Assert.False(listed.Document.ContainsKey(EndedChildSessions.Member), listed.Output);
        Assert.DoesNotContain("left process group", listed.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A command over an orchestrator run from inside a session its sweep would end - a step's own script in the session
    /// a contained child of a killed engine leads - never ends it: nothing in it is signalled, the refusal is said, and the
    /// record is kept for a command run from outside it to end. Run where it would act on itself: the sweep runs in a
    /// child the session's leader starts (<see cref="SweepFromInside"/>), every process the test's own, bounded, and ended
    /// on every path.
    /// </summary>
    [Fact]
    public async Task ASessionHoldingTheSweepingCommand_IsSaidAndLeft_WithItsRecord()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing there ends a recorded session: a record found is said and left, which ARecordFoundOnWindows_IsSaidAndLeft holds.");

        using var temp = new TempDirectory();
        var directory = temp.Combine("o1");
        var (lines, leader, caller) = await ContainExecTests.FromInsideAsync(TestHost.ChildRequest("lead-then", "session", "spawn-holder", "outlive", "300000", "sweep-own-leader", directory));
        var record = OrchestratorLayout.ChildFile(new OrchestratorLayout("o1", directory).StepDirectory("s1"), leader);

        Assert.Equal(
            [
                "after=0",
                $"caller={caller}",
                "ended=0",
                $"held={record}:{leader}:{caller}",
                $"holder={caller}",
                "kept=True",
                $"said={HeldHereWarning(SweepCommand, record, leader, caller.Id)}",
            ],
            lines);
    }

    /// <summary>The command a sweep from inside a session names.</summary>
    private const string SweepCommand = "list-orchestrator";

    /// <summary>
    /// What <paramref name="command"/> warns of the record at <paramref name="record"/> of the session <paramref name="leader"/>
    /// leads, swept from inside it by <paramref name="caller"/>: kept, nothing in it signalled, for a command run from
    /// outside it to end.
    /// </summary>
    internal static string HeldHereWarning(string command, string record, int leader, int caller)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{command}: WARN - '{record}' is {ChildSessions.RecordKind}, and the contained child's session ({leader}) holds this very process (pid {caller}), in it or in its leader's tree, and no process ends what it runs in: nothing in it was signalled. It was left as it is, for a command run from outside it to end.");

    /// <summary>
    /// The child's side of <see cref="ASessionHoldingTheSweepingCommand_IsSaidAndLeft_WithItsRecord"/>: records the session
    /// the process that started it leads in step <c>s1</c> of the orchestrator <c>o1</c> at <c>arguments[0]</c>, as a
    /// process that has gone since left it, sweeps that orchestrator from inside the session, and writes its own id as
    /// <c>caller</c>, each line the sweep said as <c>said</c>, whether the record is still there as <c>kept</c>, how many
    /// sessions the sweep ended as <c>ended</c>, and what it answered it kept because it holds this process as <c>held</c>.
    /// </summary>
    internal static int SweepFromInside(TextWriter output, string[] arguments)
    {
        if (OperatingSystem.IsWindows())
        {
            return 98;
        }

        output.Write($"caller={Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}\n");

        var said = new StringWriter();
        var orchestrator = new OrchestratorLayout("o1", arguments[0]);
        var record = RecordParentsSession(orchestrator);
        var swept = LeftBehind(said).SweepAsync(orchestrator, SweepCommand).GetAwaiter().GetResult();

        foreach (var line in Lines(said).Where(line => line.Length > 0))
        {
            output.Write($"said={line}\n");
        }

        output.Write($"kept={File.Exists(record)}\n");
        output.Write($"ended={swept.Ended.Count.ToString(CultureInfo.InvariantCulture)}\n");
        output.Write($"held={string.Join(",", swept.HeldHere.Select(held => $"{held.Record}:{held.Session.ToString(CultureInfo.InvariantCulture)}:{held.Process.ToString(CultureInfo.InvariantCulture)}"))}\n");
        return 0;
    }

    /// <summary>
    /// A sweep that kept a record holding this very process refuses its command saying what it changed first: nothing,
    /// where no sweep of its operation ended anything or removed a record; else each session or group ended and each record
    /// removed - a session a gone owner left, ended, its record removed, and a record of one holding nothing any more,
    /// removed - an earlier sweep's of the same command as its own, for the refusal changes nothing past that: the last of
    /// these ended and removed nothing itself. Red where a refusal says nothing was changed after a sweep ended a session and
    /// removed records (ChildSweep.Refusal), or reads its own sweep alone.
    /// </summary>
    [Fact]
    public void ASweepsRefusal_SaysWhatItsSweepChangedFirst_ElseThatNothingWas()
    {
        var held = new HeldChildSession("held.json", 42, Group: false, Process: 42);
        var ended = new EndedChildSession("o1", Agent: null, "s1", 41, "p", 7, Unreached: null);
        var group = ended with { Session = 43, Group = true };
        const string Refused = "Orchestrator 'o1' was not deleted: 'held.json' records session 42, which holds this very process (pid 42), and it would go. Run delete-orchestrator from outside it.";

        string? Said(ChildSweep sweep) => sweep.Refusal("Orchestrator 'o1' was not deleted", "it would go", "delete-orchestrator");

        // A sweep keeping the record held, the last of an operation whose sweeps ended and removed these.
        ChildSweep Last(EndedChildSession[] own, EndedChildSession[] all, params string[] removed)
        {
            var operation = new EndedChildSessions();

            Array.ForEach(all, operation.Add);
            Array.ForEach(removed, operation.Removing);

            return new ChildSweep(own, [held], operation);
        }

        Assert.Null(Said(ChildSweep.None));
        Assert.Equal(
            [
                $"{Refused} Nothing was changed.",
                $"{Refused} Nothing was changed but what its sweep did first: it removed the record 'a.json'.",
                $"{Refused} Nothing was changed but what its sweep did first: it ended session 41, process group 43 and removed the records 'a.json', 'b.json'.",
                $"{Refused} Nothing was changed but what its sweep did first: it ended session 41.",
                $"{Refused} Nothing was changed but what its sweep did first: it ended session 41 and removed the record 'a.json'.",
            ],
            new[]
            {
                Said(Last([], [])),
                Said(Last([], [], "a.json")),
                Said(Last([ended, group], [ended, group], "a.json", "b.json")),
                Said(Last([ended], [ended])),
                Said(Last([], [ended], "a.json")),
            });
    }

    /// <summary>
    /// A deletion of the orchestrator run from inside a session its sweep kept - a step's own script in the session a
    /// contained child of a killed engine leads - is refused (13), naming the record and saying to run it from outside:
    /// nothing is deleted, so the record is there for a command run from outside the session to end what it names - and its
    /// one sweep, right before the removal, warns of the record once - a first deletion, and the finish of one whose mark
    /// is down (<paramref name="marked"/>), which sweeps right before its removal as a first deletion does. Run where it
    /// would act on itself: the deletion runs in a child the session's leader starts (<see cref="DeleteFromInside"/>), every
    /// process the test's own, bounded, and ended on every path. Red where the finish by its mark removes the run unswept
    /// (OrchestratorService.DeleteAsync).
    /// </summary>
    /// <param name="marked">Whether the deletion finishes one whose mark is down.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletionFromInsideASessionItsSweepKept_IsRefused_TheRecordAndTheOrchestratorKept(bool marked)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing there ends a recorded session: a record found is said and left, which ARecordFoundOnWindows_IsSaidAndLeft holds.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var (lines, leader, caller) = await ContainExecTests.FromInsideAsync(TestHost.ChildRequest("lead-then", "session", "spawn-holder", "outlive", "300000", "delete-own-orchestrator", kit.Main, marked ? "marked" : "first"));
        var record = OrchestratorLayout.ChildFile(kit.Layout.StepDirectory("s1"), leader);

        Assert.Equal(
            [
                "after=0",
                $"caller={caller}",
                $"exit={HarnessExit.Refused}",
                $"holder={caller}",
                "kept=True",
                "orchestrator=True",
                $"said=Orchestrator '{OrchestrationKit.Orchestrator}' was not deleted: '{record}' records session {leader}, which holds this very process (pid {caller}), "
                    + $"and its record would go with the orchestrator, leaving what it holds running with nothing left to end it. Run {OrchestratorService.DeleteCommand} "
                    + "from outside it. Nothing was changed.",
                $"warned={HeldHereWarning(OrchestratorService.DeleteCommand, record, leader, caller.Id)}",
            ],
            lines);
        Assert.True(File.Exists(record), $"the record the deletion was refused over went: '{record}'");
    }

    /// <summary>
    /// The child's side of <see cref="ADeletionFromInsideASessionItsSweepKept_IsRefused_TheRecordAndTheOrchestratorKept"/>:
    /// records the session the process that started it leads in step <c>s1</c> of the orchestrator of the main tree at
    /// <c>arguments[0]</c>, as a process that has gone since left it - its deletion's mark put down first where
    /// <c>arguments[1]</c> is <c>marked</c> - deletes that orchestrator with its evidence from
    /// inside the session as the command line would, and writes its own id as <c>caller</c>, how the deletion ended as
    /// <c>exit</c> and <c>said</c>, whether the record and the orchestrator are still there as <c>kept</c> and
    /// <c>orchestrator</c>, and each line the command said of the record as <c>warned</c>.
    /// </summary>
    internal static int DeleteFromInside(TextWriter output, string[] arguments)
    {
        if (OperatingSystem.IsWindows())
        {
            return 98;
        }

        output.Write($"caller={Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}\n");

        var main = arguments[0];
        var orchestrator = OrchestratorLayout.Of(new Core.Repository.HarnessLayout(main, main), OrchestrationKit.Orchestrator);
        var record = RecordParentsSession(orchestrator);
        var harness = new HarnessFactory();

        if (string.Equals(arguments[1], "marked", StringComparison.Ordinal))
        {
            harness.OrchestrationStore.MarkDeleting(orchestrator, harness.OrchestrationStore.ReadOrchestrator(orchestrator)!, deleteEvidence: true);
        }

        var deleted = harness.OrchestratorService.DeleteAsync(main, OrchestrationKit.Orchestrator, deleteEvidence: true).GetAwaiter().GetResult();

        output.Write($"exit={deleted.ExitCode}\n");
        output.Write($"said={deleted.Message}\n");
        output.Write($"kept={File.Exists(record)}\n");
        output.Write($"orchestrator={Directory.Exists(orchestrator.Directory)}\n");
        WriteWarned(output, harness.StandardError, record);
        return 0;
    }

    /// <summary>Writes each line <paramref name="said"/> holds that names the record at <paramref name="record"/>, as <c>warned</c>: what a child's command said of it.</summary>
    internal static void WriteWarned(TextWriter output, StringWriter said, string record)
    {
        foreach (var line in Lines(said).Where(line => line.Contains($"'{record}'", StringComparison.Ordinal)))
        {
            output.Write($"warned={line}\n");
        }
    }

    /// <summary>
    /// Records the session the process that started this one leads in step <c>s1</c> of <paramref name="orchestrator"/>: as
    /// a process that has gone since left it - its owner this process under a start it does not have - the record a killed
    /// engine leaves of a step's contained child; or, where <paramref name="owner"/> names one, as that process placed it,
    /// the record a live engine keeps. For a test run inside that child's session; Linux's and macOS's.
    /// </summary>
    /// <param name="orchestrator">The orchestrator whose step records it.</param>
    /// <param name="owner">The process that placed it, by its id and its start; <see langword="null"/> for one that has gone.</param>
    /// <returns>The record's path.</returns>
    internal static string RecordParentsSession(OrchestratorLayout orchestrator, (int Id, string Stamp)? owner = null)
    {
        var leader = TestChild.ParentId() ?? throw new InvalidOperationException("this process's parent could not be read");
        var step = orchestrator.StepDirectory("s1");
        var identity = new ProcessIdentity(new HostPlatform());
        IProcessIdentity placer = owner is { } placed ? new PlacedBy(identity, placed.Id, placed.Stamp) : new Gone(identity, laterStart: false);

        Records(placer, TextWriter.Null).For(step).Placed(leader, started: null, TestHost.AssemblyProgram, group: false);
        return OrchestratorLayout.ChildFile(step, leader);
    }

    /// <summary>
    /// The machine's records of a step's children, as a process that has gone wrote them (<see cref="Gone"/>), its lines
    /// written to <paramref name="said"/>: what a child of a test reads and writes them by.
    /// </summary>
    private static ChildSessions LeftBehind(TextWriter said) => Records(new Gone(new ProcessIdentity(new HostPlatform()), laterStart: false), said);

    /// <summary>The machine's records of a step's children, as <paramref name="identity"/> writes and reads them, its lines written to <paramref name="said"/>.</summary>
    private static ChildSessions Records(IProcessIdentity identity, TextWriter said)
    {
        var platform = new HostPlatform();
        var permissions = FilePermissionsFactory.Create();

        return new ChildSessions(
            new Core.FileSystem.PhysicalFileSystem(permissions),
            identity,
            new LeftSessions(platform, ProcessTableFactory.Create(platform, new ProcessRunner(platform, permissions))),
            new ConsoleHarnessOutput(TextWriter.Null, said, verbose: false),
            new EndedChildSessions());
    }

    /// <summary>
    /// This process's identity, but for the process it says it is: <paramref name="id"/> under <paramref name="stamp"/> -
    /// the owner a record that process placed names.
    /// </summary>
    private sealed class PlacedBy(IProcessIdentity real, int id, string stamp) : IProcessIdentity
    {
        public int CurrentId => id;

        public string CurrentMachine => real.CurrentMachine;

        public string CurrentSystem => real.CurrentSystem;

        public string? Current => stamp;

        public bool IsAlive(int processId, string? stamp) => real.IsAlive(processId, stamp);

        public string? StampOf(int processId) => real.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => real.IsSame(processId, stamp);
    }

    /// <summary>What a sweep ended is counted by kind in one line - the sessions, then the process groups - naming only the kinds it ended.</summary>
    [Fact]
    public void WhatASweepEnded_IsCountedByKind()
    {
        static EndedChildSession Of(bool group) => new("o1", null, "s1", 7, "p", 1, null, group);

        Assert.Equal("1 process group(s)", EndedChildSessions.Counted([Of(group: true)]));
        Assert.Equal("1 session(s)", EndedChildSessions.Counted([Of(group: false)]));
        Assert.Equal("2 session(s), 1 process group(s)", EndedChildSessions.Counted([Of(group: true), Of(group: false), Of(group: false)]));
    }

    /// <summary>
    /// Every command that works an orchestrator sweeps its records once every refusal it gives has passed, its own name on
    /// what the sweep says: here a record that does not read as one, which is said and left as it is, since no process is
    /// ended on a record not understood - and said once: each command sweeps once, right before its first write - an agent
    /// command's too, seeding an agent and deleting one among them - or, listing, once every run it lists is read. A
    /// deletion of the orchestrator without --delete-evidence is refused over such a record before it sweeps
    /// (ADeletionOverARecordItsSweepLeaves_IsRefusedNamingIt_UnlessItsEvidenceGoesWithIt).
    /// </summary>
    [Theory]
    [InlineData(OrchestratorService.CreateCommand)]
    [InlineData(OrchestratorService.ListCommand)]
    [InlineData(DeleteWithEvidence)]
    [InlineData(AgentService.CreateCommand)]
    [InlineData(AgentService.SeedCommand)]
    [InlineData(AgentService.DeleteCommand)]
    public async Task EveryCommandOverAnOrchestrator_SweepsItsRecords_OnceItsRefusalsHavePassed(string command)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        var record = OrchestratorLayout.ChildFile(step, 7);

        // The agent a seed or a deletion works on is made before the record is written: its own making sweeps.
        if (command is AgentService.SeedCommand or AgentService.DeleteCommand)
        {
            _ = await kit.CreateAgentAsync("a1");
        }

        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(record, """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""");

        var outcome = command switch
        {
            OrchestratorService.CreateCommand => await kit.Harness.OrchestratorService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "model-a", null, null, Token),
            OrchestratorService.ListCommand => await kit.Harness.OrchestratorService.ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: false, Token),
            DeleteWithEvidence => await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: true, Token),
            AgentService.CreateCommand => await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", "model-b", empty: false, session: null, Token),
            AgentService.SeedCommand => await kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", empty: true, force: false, Token),
            AgentService.DeleteCommand => await kit.Harness.AgentService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), apply: true, discardUncommitted: true, Token),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Not a command over an orchestrator."),
        };

        var named = command == DeleteWithEvidence ? OrchestratorService.DeleteCommand : command;
        var warning = $"{named}: WARN - '{record}' is the record of a step's child's session or process group, and does not read as one: "
            + "its session is 0, and a session is a process's id. It was left as it is, and nothing it names was ended.";

        Assert.Equal([warning], Lines(kit.Harness.StandardError).Where(line => line.Contains($"'{record}'", StringComparison.Ordinal)));
        Assert.True(named == OrchestratorService.DeleteCommand ? outcome.Succeeded && !File.Exists(record) : File.Exists(record), OrchestrationKit.Describe(outcome));
    }

    /// <summary>
    /// Every agent verb that passes every refusal it gives and writes sweeps once, right before its first write, its own
    /// name on what the sweep says: here a record that does not read as one, said once and left as it is - create-agent of
    /// an agent that only reads and run again with another session; refresh-agent and rebase-agent with --apply, and a
    /// refresh a step of a run told; fold-agent with --apply; the bringing of a reading agent's tree, which its log names
    /// as a reason step's; and delete-agent of an agent that only reads, with its tree and with none, of a closed agent and
    /// of a live one whose worktree is gone. Red where any of them leaves its sweep out (AgentService.Swept).
    /// </summary>
    /// <param name="verb">The verb and the way it writes.</param>
    [Theory]
    [InlineData("create, reading")]
    [InlineData("create, another session")]
    [InlineData("refresh")]
    [InlineData("refresh, told by a step")]
    [InlineData("rebase")]
    [InlineData("fold")]
    [InlineData("ready")]
    [InlineData("delete, reading")]
    [InlineData("delete, reading, its tree gone")]
    [InlineData("delete, closed")]
    [InlineData("delete, its worktree gone")]
    public async Task EveryAgentVerbThatWrites_SweepsOnce_RightBeforeItsFirstWrite(string verb)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var agents = kit.Harness.AgentService;
        var step = kit.Layout.StepDirectory("s1");
        var record = OrchestratorLayout.ChildFile(step, 7);

        // What the verb works on is made before the record is written: making an agent sweeps.
        switch (verb)
        {
            case "create, another session" or "refresh" or "refresh, told by a step" or "rebase" or "fold":
                var worktree = await kit.CreateAgentAsync("a1");

                if (verb == "fold")
                {
                    OrchestrationKit.Write(worktree, "b.txt", "two\nagent edit\n");
                }
                else if (verb != "create, another session")
                {
                    OrchestrationKit.Write(kit.Main, "docs/x.md", "x\nmoved\n");
                }

                if (verb == "rebase")
                {
                    await kit.Harness.CommitAllAsync(kit.Main, "moved", Token);
                }

                break;

            case "ready" or "delete, reading":
                await kit.CreateReadingAgentAsync("a1");
                break;

            case "delete, reading, its tree gone":
                await kit.CreateReadingAgentAsync("a1");
                await GoneAsync();
                break;

            case "delete, closed":
                _ = await kit.CreateAgentAsync("a1");
                kit.Harness.OrchestrationStore.WriteAgent(kit.Layout, kit.Record("a1") with
                {
                    State = AgentStates.Closed,
                    Abandoned = false,
                    Closing = new AgentClosing { At = DateTimeOffset.UtcNow, Evidence = string.Empty, Stamp = "1:1", Held = [] },
                });
                var removed = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a1", force: false, deleteEvidence: true, discardUncommitted: true, cancellationToken: Token);
                Assert.True(removed.Succeeded, removed.Outcome.Message);
                break;

            case "delete, its worktree gone":
                _ = await kit.CreateAgentAsync("a1");
                await GoneAsync();
                break;
        }

        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(record, """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""");

        var outcome = verb switch
        {
            "create, reading" => (await agents.CreateAsync(new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "a1", "model-b", Empty: false, Session: null, ReadsOnly: true), Token)).Outcome,
            "create, another session" => await agents.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", "model-b", empty: false, session: "another", Token),
            "refresh" => await agents.RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", RefreshRequest.Under("docs"), apply: true, Token),
            "refresh, told by a step" => (await agents.RefreshAsync(
                new RefreshAgentRequest(kit.Main, OrchestrationKit.Orchestrator, "a1", RefreshRequest.Under("docs"), Apply: true) { Told = new AgentOwnTold("s1", [], OrchestrationKit.Spelt) },
                Token)).Outcome,
            "rebase" => await agents.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new RebaseRequest(), apply: true, Token),
            "fold" => await agents.FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), apply: true, Token),
            "ready" => (await agents.ReadyAsync(new AgentReadyRequest(kit.Main, OrchestrationKit.Orchestrator, "a1"), Token)).Outcome,
            "delete, its worktree gone" => await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), apply: true, discardUncommitted: true, Token),
            _ => await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), apply: true, discardUncommitted: false, Token),
        };

        var named = verb switch
        {
            "create, reading" or "create, another session" => AgentService.CreateCommand,
            "refresh" or "refresh, told by a step" => AgentService.RefreshCommand,
            "rebase" => AgentService.RebaseCommand,
            "fold" => AgentService.FoldCommand,
            "ready" => AgentService.ReadyLine,
            _ => AgentService.DeleteCommand,
        };
        var warning = $"{named}: WARN - '{record}' is the record of a step's child's session or process group, and does not read as one: "
            + "its session is 0, and a session is a process's id. It was left as it is, and nothing it names was ended.";

        Assert.True(outcome.Succeeded, OrchestrationKit.Describe(outcome));
        Assert.Equal([warning], Lines(kit.Harness.StandardError).Where(line => line.Contains($"'{record}'", StringComparison.Ordinal)));
        Assert.True(File.Exists(record));

        // The tree goes by hand, as one deleted outside the tool: forced, for it is a live agent's.
        async Task GoneAsync()
        {
            var gone = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/a1", force: true, deleteEvidence: true, cancellationToken: Token);
            Assert.True(gone.Succeeded, gone.Outcome.Message);
        }
    }

    /// <summary>
    /// Every agent command sweeps by the one entry order - once every refusal it gives has passed, right before its first
    /// write - so a refused one ends nothing and removes no record, as its "Nothing was changed." says: create-agent at its
    /// limit, run again for another model, and over a name too long for a worktree's; each agent command over an agent the
    /// orchestrator does not have; and delete-agent of an agent that only reads whose tree delete-worktree keeps - here for
    /// a commit made in it that nothing else holds - which ends in delete-worktree's own refusal (13), its words first and
    /// the tree still there after them, the agent live (AgentService.StoppedBy). The step's
    /// record a sweep would have said and left is neither said nor touched. Red where an agent command sweeps as it begins
    /// (AgentService.OrchestratorAsync), or before a refusal of its own - the tree's removal before delete-worktree's checks
    /// (WorktreeService.DeleteAsync's taking).
    /// </summary>
    /// <param name="refusing">The command and what refuses it.</param>
    [Theory]
    [InlineData("create, at its limit")]
    [InlineData("create, another model")]
    [InlineData("create, a name too long")]
    [InlineData(AgentService.SeedCommand)]
    [InlineData(AgentService.RefreshCommand)]
    [InlineData(AgentService.RebaseCommand)]
    [InlineData(AgentService.FoldCommand)]
    [InlineData(AgentService.DeleteCommand)]
    [InlineData("delete, a reading agent's tree kept")]
    public async Task AnAgentCommandRefused_SweepsNothing_AsItsNothingWasChangedSays(string refusing)
    {
        using var temp = new TempDirectory();
        var settings = new WorktreeSettings
        {
            Root = OrchestrationKit.Settings.Root,
            PathBudgetReserve = OrchestrationKit.Settings.PathBudgetReserve,
            PathBudgetMargin = OrchestrationKit.Settings.PathBudgetMargin,
            EvidenceRoots = OrchestrationKit.Settings.EvidenceRoots,
            MaxNameLength = 8,
        };
        var kit = await OrchestrationKit.PrepareAsync(temp, parallel: 1, settings: settings);
        var step = kit.Layout.StepDirectory("s1");
        var record = OrchestratorLayout.ChildFile(step, 7);
        var agents = kit.Harness.AgentService;
        const string TooLong = "toolongname";
        const string kept = """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""";

        // The agent the refusal is over is made before the record is written: its own making sweeps.
        if (refusing is "create, at its limit" or "create, another model")
        {
            _ = await kit.CreateAgentAsync("a1");
        }
        else if (refusing == "delete, a reading agent's tree kept")
        {
            await kit.CreateReadingAgentAsync("a1");
            await kit.GitAsync(kit.Worktree("a1"), "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
        }

        // What delete-worktree itself answers of the reading agent's tree, in its own words, asked before the deletion.
        var own = refusing == "delete, a reading agent's tree kept"
            ? (await kit.Harness.WorktreeService.MeasureDeletionAsync(kit.Main, "o1/a1", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))
            : null;

        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(record, kept);

        var outcome = refusing switch
        {
            "create, at its limit" => await agents.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "a2", "model-b", empty: false, session: null, Token),
            "create, another model" => await agents.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", "model-z", empty: false, session: null, Token),
            "create, a name too long" => await agents.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, TooLong, "model-b", empty: false, session: null, Token),
            AgentService.SeedCommand => await agents.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "nobody", empty: false, force: false, Token),
            AgentService.RefreshCommand => await agents.RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, "nobody", new RefreshRequest(), apply: true, Token),
            AgentService.RebaseCommand => await agents.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "nobody", new RebaseRequest(), apply: true, Token),
            AgentService.FoldCommand => await agents.FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "nobody", new FoldAllowances(), apply: true, Token),
            AgentService.DeleteCommand => await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "nobody", new FoldAllowances(), apply: true, discardUncommitted: true, Token),
            "delete, a reading agent's tree kept" => await agents.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), apply: true, discardUncommitted: false, Token),
            _ => throw new ArgumentOutOfRangeException(nameof(refusing), refusing, "Not a refusal of an agent command."),
        };

        Assert.Equal(
            refusing switch
            {
                "create, at its limit" => (HarnessExit.Refused,
                    $"Orchestrator 'o1' already has {ReportText.Counted(1, "open agent")}, its limit: a1. Delete one with {OrchestrationReports.DeleteAgentLine("o1", "<agent>")}, "
                    + $"or raise the limit with {OrchestrationReports.Line(OrchestratorService.CreateCommand, "o1", "--model", "model-a", "--parallel", "<n>")}. Nothing was created."),
                "create, another model" => (HarnessExit.Refused,
                    $"Agent 'a1' of 'o1' exists, created for model 'model-b'. Run again, create-agent records only a session (--session); "
                    + $"{OrchestrationReports.Line(AgentService.SeedCommand, "o1", "a1")} seeds it again. Nothing was changed."),
                "create, a name too long" => (HarnessExit.UsageError,
                    $"'{TooLong}' is {TooLong.Length} characters; the limit is 8, which worktrees.maxNameLength in config.json sets. Without it, a name is held to the path "
                    + $"budget alone, which keeps every build path under the Windows {HostPlatform.WindowsMaxPath} character limit."),
                "delete, a reading agent's tree kept" => (HarnessExit.Refused,
                    $"Agent 'a1' of 'o1' is not deleted yet: {WorktreeService.DeleteCommand} did not finish: {own?.Message.TrimEnd('.')}; its tree '{kit.Worktree("a1")}' is still there. "
                    + $"Deal with what is named, then run {OrchestrationReports.DeleteAgentLine("o1", "a1")} again."),
                _ => (HarnessExit.Refused, "Orchestrator 'o1' has no agent named 'nobody'."),
            },
            (outcome.ExitCode, outcome.Message));
        Assert.DoesNotContain(Lines(kit.Harness.StandardError), line => line.Contains($"'{record}'", StringComparison.Ordinal));
        Assert.Equal(kept, File.ReadAllText(record));

        // Refused, the reading agent is left as it was: live, its tree there.
        if (refusing == "delete, a reading agent's tree kept")
        {
            Assert.StartsWith("Worktree 'o1/a1' was not deleted, because 1 commit", own!.Message, StringComparison.Ordinal);
            Assert.Equal((AgentStates.Live, true), (kit.Record("a1").State, Directory.Exists(kit.Worktree("a1"))));
        }
    }

    /// <summary>A deletion of an orchestrator with its evidence, as a theory names it beside the other commands.</summary>
    private const string DeleteWithEvidence = OrchestratorService.DeleteCommand + " --delete-evidence";

    /// <summary>
    /// delete-orchestrator, create-orchestrator and list-orchestrator of every run sweep only once the reads that can fail or
    /// refuse them have passed - the record's, the mark's of a deletion begun - so a refusal there changes nothing, as its
    /// "Nothing was changed." says: over a record that does not read beside a mark, each ends in the record's own code
    /// (13), and the sweep never ran - the step's record it would have said and left is neither said nor touched. Red where
    /// the sweep runs before those reads (OrchestratorService.DeleteAsync, CreateAsync, ListAsync), which acts on the run
    /// before the command refuses it.
    /// </summary>
    /// <param name="command">The command.</param>
    [Theory]
    [InlineData(OrchestratorService.DeleteCommand)]
    [InlineData(OrchestratorService.CreateCommand)]
    [InlineData(OrchestratorService.ListCommand)]
    public async Task ACommandRefusedAtItsRecordBesideAMark_SweepsNothing_AsItsNothingWasChangedSays(string command)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        var record = OrchestratorLayout.ChildFile(step, 7);
        const string kept = """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""";

        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(record, kept);
        kit.Harness.OrchestrationStore.MarkDeleting(kit.Layout, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        File.WriteAllText(kit.Layout.RecordFile, File.ReadAllText(kit.Layout.RecordFile).Replace("\"kind\": \"orchestrator\"", "\"kind\": \"other\"", StringComparison.Ordinal));
        var orchestratorRecord = File.ReadAllText(kit.Layout.RecordFile);

        if (command == OrchestratorService.ListCommand)
        {
            // A listing of every run names the one it cannot read, and sweeps nothing of it.
            var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, name: null, false, false, json: false, Token);

            Assert.Equal(HarnessExit.Refused, listed.ExitCode);
            Assert.Contains(" Nothing was changed. Next: ", Assert.Single(listed.Details!), StringComparison.Ordinal);
        }
        else
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => command == OrchestratorService.DeleteCommand
                ? kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token)
                : kit.Harness.OrchestratorService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "model-a", null, null, Token));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.EndsWith(" Nothing was changed.", refused.Message, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Lines(kit.Harness.StandardError), line => line.Contains($"'{record}'", StringComparison.Ordinal));
        Assert.Equal(kept, File.ReadAllText(record));
        Assert.Equal(orchestratorRecord, File.ReadAllText(kit.Layout.RecordFile));
        Assert.True(File.Exists(kit.Layout.DeletionMarkFile));
    }

    /// <summary>
    /// A run whose steps hold only the records of the sessions and groups their children led keeps no step file
    /// --delete-evidence guards: the sweep reads those records, never evidence. delete-orchestrator deletes it without the
    /// flag, and its line counts no step file - here over a record whose owner, this process, runs, which its sweep leaves
    /// to it and which is not kept. Red where a step's children/ is counted among the files the run keeps
    /// (OrchestratorService.StepFiles).
    /// </summary>
    [Fact]
    public async Task ARunWhoseStepsHoldOnlyChildRecords_IsDeletedWithoutDeleteEvidence_CountingNoStepFile()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("a1");
        var step = Path.Combine(kit.Layout.AgentStepsDirectory("a1"), "_s1");

        kit.Harness.ChildSessions.For(step).Placed(NoProcess, "its start", TestHost.AssemblyProgram, group: true);

        var outcome = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        Assert.True(outcome.Succeeded, OrchestrationKit.Describe(outcome));
        Assert.DoesNotContain(outcome.Details ?? [], line => line.Contains("step file", StringComparison.Ordinal));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A record of a step's child its sweep would leave as it is - one that does not read as one, one whose owner is another
    /// machine's, and on Windows, which ends no session or group, one whose owner here has gone - is read without acting
    /// before any session is ended: without --delete-evidence the deletion is refused (13) naming it with what leaves it,
    /// nothing said, ended or removed - the run, its record and the record kept; with the flag it goes with the run, and the
    /// line names it. Elsewhere a record whose owner here has gone is ended by the sweep, and the run goes without the flag.
    /// Red where delete-orchestrator deletes such a record without the flag (OrchestratorService.DeleteAsync,
    /// ChildSessions.Leaving), or sweeps before it refuses.
    /// </summary>
    /// <param name="kind">What leaves the record.</param>
    [Theory]
    [InlineData("unreadable")]
    [InlineData("another machine")]
    [InlineData("its owner here gone")]
    public async Task ADeletionOverARecordItsSweepLeaves_IsRefusedNamingIt_UnlessItsEvidenceGoesWithIt(string kind)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        var service = kit.Harness.OrchestratorService;
        var record = OrchestratorLayout.ChildFile(step, kind == "its owner here gone" ? NoProcess : 7);

        if (kind == "its owner here gone")
        {
            Writer(kit, laterStart: false).For(step).Placed(NoProcess, "its start", TestHost.AssemblyProgram, group: false);
        }
        else
        {
            Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
            File.WriteAllText(record, kind == "unreadable"
                ? """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }"""
                : """{ "session": 7, "started": "1", "program": "p", "owner": { "machine": "another", "processId": 1 } }""");
        }

        var written = File.ReadAllText(record);
        var orchestratorRecord = File.ReadAllText(kit.Layout.RecordFile);
        var refused = await service.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        // Elsewhere than Windows a session whose owner here has gone is the sweep's to end: nothing is kept.
        if (kind == "its owner here gone" && !OperatingSystem.IsWindows())
        {
            Assert.True(refused.Succeeded, OrchestrationKit.Describe(refused));
            Assert.False(Directory.Exists(kit.Layout.Directory));
            return;
        }

        var why = kind switch
        {
            "unreadable" => "does not read as one: its session is 0, and a session is a process's id",
            "another machine" => "names its owner as pid 1 on another machine, which cannot be asked from here whether it still runs",
            _ => $"names what its owner, gone since, left running, and session {NoProcess.ToString(CultureInfo.InvariantCulture)} cannot be ended on Windows, whose bound and contained "
                + "children are held in a job that ends them with the process that held it, so none is ever left running for a sweep to end",
        };

        Assert.Equal(
            (HarnessExit.Refused, $"Orchestrator 'o1' was not deleted, because its steps keep {ReportText.Counted(1, "record")} of a step's child's session or process group that its sweep leaves untouched: "
                + $"'{record}' {why}. Pass --delete-evidence to delete each with the orchestrator. Nothing was changed."),
            (refused.ExitCode, refused.Message));
        Assert.DoesNotContain(Lines(kit.Harness.StandardError), line => line.Contains($"'{record}'", StringComparison.Ordinal));
        Assert.Equal((written, orchestratorRecord, false), (File.ReadAllText(record), File.ReadAllText(kit.Layout.RecordFile), File.Exists(kit.Layout.DeletionMarkFile)));

        var deleted = await service.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains($"and {ReportText.Counted(1, "record")} of a step's child's session or process group its sweep left untouched: '{record}'", deleted.Details ?? []);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// The one entry order of a command that sweeps: every refusal it gives is returned before its sweep, so a refused one
    /// ends nothing and removes no record, as its "Nothing was changed." says - create-orchestrator over a name being
    /// deleted, one that must be new, another model and a directory under the worktrees root holding files; list-orchestrator
    /// of a run being deleted by name; delete-orchestrator over an open agent, kept evidence and its graph in use. The step's
    /// record a sweep would have said and left is neither said nor touched. Red where any of them sweeps before it refuses
    /// (OrchestratorService.CreateAsync, ListAsync, DeleteAsync).
    /// </summary>
    /// <param name="refusing">The command and what refuses it.</param>
    [Theory]
    [InlineData("create, being deleted")]
    [InlineData("create, must be new")]
    [InlineData("create, another model")]
    [InlineData("create, worktrees directory")]
    [InlineData("list, being deleted")]
    [InlineData("delete, open agent")]
    [InlineData("delete, kept evidence")]
    [InlineData("delete, graph in use")]
    public async Task ACommandRefusedAfterItsRecord_SweepsNothing_AsItsNothingWasChangedSays(string refusing)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var other = OrchestratorLayout.Of(new Core.Repository.HarnessLayout(kit.Main, kit.Main), "o2");
        var step = (refusing == "create, worktrees directory" ? other : kit.Layout).StepDirectory("s1");
        var record = OrchestratorLayout.ChildFile(step, 7);
        const string kept = """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""";

        // What a deletion is refused over is made before the step's record is written: making an agent sweeps, as every
        // agent command does right before its first write, and would say the record before the deletion is asked.
        if (refusing == "delete, open agent")
        {
            _ = await kit.CreateAgentAsync("a1");
        }
        else if (refusing == "delete, kept evidence")
        {
            await kit.CreateReadingAgentAsync("a1");
            var evidence = Path.Combine(kit.Layout.EvidenceDirectory("a1"), "k");

            Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, "e.txt"), "kept");
        }

        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(record, kept);

        var (outcome, expected) = refusing switch
        {
            "create, being deleted" => await BeingDeletedAsync(() => kit.Harness.OrchestratorService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "model-a", null, null, Token), " Nothing was changed."),
            "create, must be new" => (
                (await ((IOrchestratorService)kit.Harness.OrchestratorService).CreateAsync(new OrchestratorCreateRequest(kit.Main, OrchestrationKit.Orchestrator, "model-a", Parallel: null, Session: null, MustBeNew: true), Token)).Outcome,
                $"run 'o1' exists - '{kit.Layout.RecordFile}' is its record; --run names a new run, and resume-orchestrator o1 goes on with that one. Nothing was changed."),
            "create, another model" => (
                await kit.Harness.OrchestratorService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "model-z", null, null, Token),
                "Orchestrator 'o1' was created for model 'model-a', not 'model-z'. Run again with --model model-a, which changes only its limit and its session. Nothing was changed."),
            "create, worktrees directory" => await GroupHeldAsync(),
            "list, being deleted" => await BeingDeletedAsync(() => kit.Harness.OrchestratorService.ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: false, Token), string.Empty),
            "delete, open agent" => await OpenAgentAsync(),
            "delete, kept evidence" => await KeptEvidenceAsync(),
            "delete, graph in use" => await GraphReadAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(refusing), refusing, "Not a refusal of a command that sweeps."),
        };

        Assert.Equal((HarnessExit.Refused, expected), (outcome.ExitCode, outcome.Message));
        Assert.DoesNotContain(Lines(kit.Harness.StandardError), line => line.Contains($"'{record}'", StringComparison.Ordinal));
        Assert.Equal(kept, File.ReadAllText(record));

        async Task<(CommandOutcome, string)> BeingDeletedAsync(Func<Task<CommandOutcome>> command, string then)
        {
            store.MarkDeleting(kit.Layout, store.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
            return (await command(), OrchestrationReports.BeingDeleted("o1") + then);
        }

        async Task<(CommandOutcome, string)> GroupHeldAsync()
        {
            var group = WorktreeAddress.Plain("o2").PathUnder(Path.Combine(kit.Main, OrchestrationKit.Settings.Root));

            Directory.CreateDirectory(group);
            File.WriteAllText(Path.Combine(group, "notes.txt"), "kept");

            return (
                await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", "model-a", null, null, Token),
                $"'{group}' is a directory holding files no orchestrator made, and an orchestrator's agents' worktrees are made there: "
                    + "delete it, or name the orchestrator otherwise. Nothing was created.");
        }

        async Task<(CommandOutcome, string)> OpenAgentAsync()
        {
            return (
                await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token),
                $"Orchestrator 'o1' was not deleted: its agent(s) 'a1' are not deleted yet. Delete each with {OrchestrationReports.DeleteAgentLine("o1", "<agent>")}. Nothing was changed.");
        }

        async Task<(CommandOutcome, string)> KeptEvidenceAsync()
        {
            return (
                await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token),
                $"Orchestrator 'o1' was not deleted, because it keeps {ReportText.Listed([ReportText.Counted(1, "evidence file"), ReportText.Counted(0, "transcript file")], "and")} "
                    + "of its agents 'a1'. Copy out what you need, or pass --delete-evidence to delete them with it. Nothing was changed.");
        }

        async Task<(CommandOutcome, string)> GraphReadAsync()
        {
            using var reading = store.BeginGraphSyncs(kit.Layout);

            return (
                await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token),
                $"Orchestrator 'o1' was not deleted: another command reads its codebase graph in '{kit.Layout.GraphDirectory}'. Run this again once that has ended. Nothing was changed.");
        }
    }

    /// <summary>
    /// list-orchestrator sweeps only once every run it lists is read whole - its record, its state, its owner, its agents,
    /// their worktrees, its questions and its updates - so a run one of those reads refuses has nothing ended and no
    /// record removed, as its "Nothing was changed." says: a run whose state does not read refuses the listing by its name
    /// (13), is named with why by a listing of every run, and the step's record a sweep would have said and left is neither said nor touched. Red where the
    /// listing sweeps before it reads each run's state (OrchestratorService.ListAsync).
    /// </summary>
    /// <param name="byName">Whether the run is listed by its name, rather than with every run.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AListingOverAStateThatDoesNotRead_SweepsNothing_AsItsNothingWasChangedSays(bool byName)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var record = OrchestratorLayout.ChildFile(kit.Layout.StepDirectory("s1"), 7);
        const string kept = """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""";

        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, kept);
        File.WriteAllText(kit.Layout.FlowFile, "{ not a state");

        var why = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)).Message;

        if (byName)
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.Harness.OrchestratorService.ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: false, Token));
            Assert.Equal((HarnessExit.Refused, why), (refused.ExitCode, refused.Message));
        }
        else
        {
            var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, null, false, false, json: false, Token);
            Assert.Equal(HarnessExit.Refused, listed.ExitCode);
            Assert.StartsWith($"o1  unreadable: {why} Next: ", Assert.Single(listed.Details!), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Lines(kit.Harness.StandardError), line => line.Contains($"'{record}'", StringComparison.Ordinal));
        Assert.Equal(kept, File.ReadAllText(record));
    }

    /// <summary>
    /// list-orchestrator over every run sweeps only the runs it lists, once each is read and looked at: one being deleted is
    /// passed over and never swept - its step's record neither said nor touched - while a run that stands has its record
    /// said, in the listing's name. Red where the listing sweeps every run before it reads them (OrchestratorService.ListAsync).
    /// </summary>
    [Fact]
    public async Task AListingOfEveryRun_SweepsOnlyTheRunsItLists()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var other = OrchestratorLayout.Of(new Core.Repository.HarnessLayout(kit.Main, kit.Main), "o2");
        const string kept = """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""";

        var created = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", "model-a", null, null, Token);
        Assert.True(created.Succeeded, OrchestrationKit.Describe(created));

        var going = OrchestratorLayout.ChildFile(kit.Layout.StepDirectory("s1"), 7);
        var standing = OrchestratorLayout.ChildFile(other.StepDirectory("s1"), 7);

        foreach (var record in new[] { going, standing })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(record)!);
            File.WriteAllText(record, kept);
        }

        store.MarkDeleting(kit.Layout, store.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, name: null, false, false, json: false, Token);
        var warning = $"{OrchestratorService.ListCommand}: WARN - '{standing}' is the record of a step's child's session or process group, and does not read as one: "
            + "its session is 0, and a session is a process's id. It was left as it is, and nothing it names was ended.";

        Assert.True(listed.Succeeded, OrchestrationKit.Describe(listed));
        Assert.Equal([warning], Lines(kit.Harness.StandardError).Where(line => line.Contains("WARN - ", StringComparison.Ordinal)));
        Assert.Equal((kept, kept), (File.ReadAllText(going), File.ReadAllText(standing)));
    }

    /// <summary>
    /// A record delete-orchestrator's sweep cannot remove is said to go with the orchestrator's directory when the deletion
    /// removes it - never left for "the next command over" a run the deletion takes away - and it does go with it; a
    /// sweep by any other command over the same record still says the next command over the run removes it. The record is
    /// one whose leader's id another process has been given since its starter went, so nothing is ended or signalled on
    /// any system. Red where the deletion sweeps by the plain sweep (OrchestratorService.DeleteAsync's Swept,
    /// ChildSessions.SweepDeletingAsync).
    /// </summary>
    [Fact]
    public async Task ARecordTheDeletionsSweepCannotRemove_IsSaidToGoWithTheDirectory_NeverLeftForANextCommand()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        var identity = new ProcessIdentity(new HostPlatform());

        // Its leader's id is this process's, under a start this process never had: given to another since it ended.
        Records(new Gone(identity, laterStart: false), TextWriter.Null).For(step).Placed(Environment.ProcessId, started: "a start", TestHost.AssemblyProgram, group: false);
        var record = OrchestratorLayout.ChildFile(step, Environment.ProcessId);
        var harness = kit.Harness;
        ChildSessions Unremoving(TextWriter said) => new(
            new Unremovable(harness.FileSystem),
            harness.Identity,
            new LeftSessions(harness.Platform, new WithheldTable()),
            new ConsoleHarnessOutput(said, said, verbose: false),
            new EndedChildSessions());
        var listed = new StringWriter();

        _ = await Unremoving(listed).SweepAsync(kit.Layout, SweepCommand).WaitAsync(LongBound, Token);

        var deleting = new StringWriter();
        var deleted = await new OrchestratorService(harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.Platform, harness.Output, harness.WorktreeService, harness.HostCopies, harness.OrchestrationStore, harness.OrchestrationLog, Unremoving(deleting), harness.Identity, TimeProvider.System)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(
            [$"{SweepCommand}: WARN - '{record}', {ChildSessions.RecordKind}, could not be removed: {Unremovable.Why}. The next command over '{OrchestrationKit.Orchestrator}' removes it."],
            Lines(listed).Where(line => line.Length > 0));
        Assert.Equal(
            [
                $"{OrchestratorService.DeleteCommand}: WARN - '{record}', {ChildSessions.RecordKind}, could not be removed: {Unremovable.Why}. It goes with the directory of "
                    + $"'{OrchestrationKit.Orchestrator}' when {OrchestratorService.DeleteCommand} removes it.",
            ],
            Lines(deleting).Where(line => line.Length > 0));
        Assert.False(Directory.Exists(kit.Layout.Directory), $"the orchestrator's directory is still at '{kit.Layout.Directory}'");
    }

    /// <summary>
    /// A record delete-orchestrator's sweep cannot remove is said as what holds however the deletion then ends: where its
    /// mark cannot be written, or its removal stops part way, the deletion ends incomplete (21) and the line still holds -
    /// the record goes with the directory when the deletion, run again, removes it; where the same sweep keeps a record
    /// because its session holds this very process, the deletion is refused (13), the run stands, and the record is said to
    /// wait for the next command over the run, the directory kept - but over a deletion begun before, its mark down, which
    /// every other command refuses as being deleted before it sweeps, the record is said to go with the directory when the
    /// deletion, run again from outside, removes it - and the refusal says what the sweep did first: the session of the
    /// record it could not remove, ended. The record that cannot be removed is one whose leader's
    /// id another process has been given since its starter went - or, beside the held one, a leader that is no process - so
    /// nothing is signalled; the held one is Linux's and macOS's, where a sweep ends sessions. Red where the deletion's
    /// sweep says the record goes with a directory the deletion is refused over (ChildSessions.SweepAsync, Unremoved.Of), or
    /// says the directory is removed next whatever the removal then meets, or waits for a next command over a run whose mark
    /// is down (ChildSessions.SweepDeletingAsync).
    /// </summary>
    /// <param name="end">How the deletion ends: its mark unwritten, its removal stopped, or refused over a record held here - first, or over its mark down.</param>
    [Theory]
    [InlineData("unmarked")]
    [InlineData("stopped")]
    [InlineData("held")]
    [InlineData("held over its mark")]
    public async Task ARecordTheDeletionsSweepCannotRemove_IsSaidAsWhatHolds_HoweverTheDeletionThenEnds(string end)
    {
        Assert.SkipWhen(end.StartsWith("held", StringComparison.Ordinal) && OperatingSystem.IsWindows(), "nothing there ends a recorded session, so no sweep keeps one that holds this process: ADeletionFromInsideASessionItsSweepKept_IsRefused_TheRecordAndTheOrchestratorKept is the others'.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        var harness = kit.Harness;
        var here = Environment.ProcessId;
        var heldHere = end.StartsWith("held", StringComparison.Ordinal);
        var leader = heldHere ? NoProcess : here;

        // Its leader's id this process's under a start it never had - given to another since - or, beside the record held
        // here, which takes this process's id, a leader that is no process at all.
        Records(new Gone(new ProcessIdentity(new HostPlatform()), laterStart: false), TextWriter.Null).For(step).Placed(leader, started: "a start", TestHost.AssemblyProgram, group: false);
        var record = OrchestratorLayout.ChildFile(step, leader);
        var held = OrchestratorLayout.ChildFile(step, here);

        if (heldHere)
        {
            // The session this very process is in, its leader this process as it started, left by a process of a step that has
            // gone: the sweep would end it, and keeps it.
            File.WriteAllText(held, new JsonObject
            {
                ["session"] = here,
                ["started"] = harness.Identity.StampOf(here),
                ["program"] = "p",
                ["owner"] = new JsonObject { ["machine"] = harness.Identity.CurrentMachine, ["processId"] = NoProcess - 1 },
            }.ToJsonString());
        }

        if (end == "held over its mark")
        {
            harness.OrchestrationStore.MarkDeleting(kit.Layout, harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        }

        Core.FileSystem.IFileSystem files = end switch
        {
            "unmarked" => new OrchestratorServiceTests.UnwritableMark(harness.FileSystem, kit.Layout.DeletionMarkFile),
            "stopped" => new UndeletableFile(harness.FileSystem, kit.Layout.RecordFile),
            _ => harness.FileSystem,
        };
        var deleting = new StringWriter();
        var sessions = new ChildSessions(new Unremovable(harness.FileSystem), harness.Identity, new LeftSessions(harness.Platform, new WithheldTable()), new ConsoleHarnessOutput(deleting, deleting, verbose: false), new EndedChildSessions());

        var outcome = await new OrchestratorService(harness.ContextLoader, harness.GitClient, files, harness.Platform, harness.Output, harness.WorktreeService, harness.HostCopies, new OrchestrationStore(files, harness.Output), harness.OrchestrationLog, sessions, harness.Identity, TimeProvider.System)
            .DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: false, Token);

        var finishing = $"Its record is kept, so 'dssharness {OrchestratorService.DeleteCommand} {OrchestrationKit.Orchestrator}' run again finishes it.";
        Assert.Equal(
            end switch
            {
                "unmarked" => (HarnessExit.Incomplete, $"Orchestrator '{OrchestrationKit.Orchestrator}' is not deleted yet: {OrchestratorServiceTests.UnwritableMark.Why} {finishing}"),
                "stopped" => (HarnessExit.Incomplete, $"Orchestrator '{OrchestrationKit.Orchestrator}' is not deleted yet: Access to the path is denied. {finishing}"),
                _ => (HarnessExit.Refused, $"Orchestrator '{OrchestrationKit.Orchestrator}' was not deleted: '{held}' records session {here}, which holds this very process (pid {here}), "
                    + $"and its record would go with the orchestrator, leaving what it holds running with nothing left to end it. Run {OrchestratorService.DeleteCommand} "
                    + $"from outside it. Nothing was changed but what its sweep did first: it ended session {NoProcess}."),
            },
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                $"{OrchestratorService.DeleteCommand}: WARN - '{record}', {ChildSessions.RecordKind}, could not be removed: {Unremovable.Why}. "
                    + (end == "held"
                        ? $"The next command over '{OrchestrationKit.Orchestrator}' removes it."
                        : $"It goes with the directory of '{OrchestrationKit.Orchestrator}' when {OrchestratorService.DeleteCommand} removes it."),
            ],
            Lines(deleting).Where(line => line.Contains($"'{record}'", StringComparison.Ordinal)));

        // The run stands, its record kept: the record the sweep could not remove is there for the next command over it -
        // the deletion run again among them - but where the removal took the step's directory before it stopped.
        Assert.True(File.Exists(kit.Layout.RecordFile), $"the run's record went: '{kit.Layout.RecordFile}'");
        Assert.Equal(end != "stopped", File.Exists(record));
    }

    /// <summary>
    /// A sweep answers each record it removed - here a session's a gone owner left, ended - so a refusal after it says what
    /// it changed (ChildSweep.Refusal); a second sweep of the operation, the record gone, removes nothing more and answers
    /// the first's still, so a refusal after it says what the command changed. Linux's and macOS's, where a sweep
    /// ends sessions; nothing is signalled, the session the record names being no process's. Red where a sweep answers no
    /// record it removed (ChildSessions.SweepAsync).
    /// </summary>
    [Fact]
    public async Task ARecordASweepRemoves_IsAnsweredAsRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing there ends a recorded session: a record found is said and left, which ARecordFoundOnWindows_IsSaidAndLeft holds.");

        using var temp = new TempDirectory();
        var orchestrator = new OrchestratorLayout("o1", temp.Combine("o1"));
        var step = orchestrator.StepDirectory("s1");
        var platform = new HostPlatform();
        var identity = new ProcessIdentity(platform);

        Records(new Gone(identity, laterStart: false), TextWriter.Null).For(step).Placed(NoProcess, started: "a start", TestHost.AssemblyProgram, group: false);

        var left = OrchestratorLayout.ChildFile(step, NoProcess);
        var sessions = new ChildSessions(
            new Core.FileSystem.PhysicalFileSystem(FilePermissionsFactory.Create()),
            identity,
            new LeftSessions(platform, new WithheldTable()),
            new ConsoleHarnessOutput(TextWriter.Null, TextWriter.Null, verbose: false),
            new EndedChildSessions());

        var first = await sessions.SweepAsync(orchestrator, SweepCommand).WaitAsync(LongBound, Token);
        var second = await sessions.SweepAsync(orchestrator, SweepCommand).WaitAsync(LongBound, Token);

        Assert.Equal([left], first.Operation.Removed);
        Assert.Equal(NoProcess, Assert.Single(first.Ended).Session);
        Assert.Empty(second.Ended);
        Assert.Equal([left], second.Operation.Removed);
        Assert.Equal(NoProcess, Assert.Single(second.Operation.All).Session);
        Assert.False(File.Exists(left), $"the record the sweep removed is there: '{left}'");
    }

    /// <summary>
    /// A record made inside an isolation, whose owner has gone, is a sweep's from outside: its leader, running still, is ended by the id it has here, never by the one the record names, and
    /// its record removed; one whose leader has gone too names nothing that is left, and is removed with nothing ended. From inside another isolation both are left.
    /// </summary>
    [Fact]
    public async Task ARecordMadeInsideAnIsolation_IsSweptFromOutside_ByTheIdItsLeaderHasHere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing there records or ends a session.");

        using var temp = new TempDirectory();
        var orchestrator = new OrchestratorLayout("o1", temp.Combine("o1"));
        var platform = new HostPlatform();
        var (run, leader) = await SleeperAsync(Token);
        ProcessIdentity Seen(string? own, params int[] here) => new(platform, view: new ProcessIdentityTests.View(own, here));
        var inside = new PlacedBy(Seen("7"), NoProcess, "a start");
        var running = orchestrator.StepDirectory("s1");
        var gone = orchestrator.StepDirectory("s2");

        Records(inside, TextWriter.Null).For(running).Placed(2, started: Seen(null).StampOf(leader.Id), TestHost.AssemblyProgram, group: false);
        Records(inside, TextWriter.Null).For(gone).Placed(3, started: "a start", TestHost.AssemblyProgram, group: false);

        Assert.Empty((await Records(Seen("8"), TextWriter.Null).SweepAsync(orchestrator, SweepCommand).WaitAsync(LongBound, Token)).Ended);
        Assert.True(File.Exists(OrchestratorLayout.ChildFile(gone, 3)));

        var swept = await Records(Seen(null, leader.Id), TextWriter.Null).SweepAsync(orchestrator, SweepCommand).WaitAsync(LongBound, Token);

        Assert.Equal(leader.Id, Assert.Single(swept.Ended).Session);
        Assert.False(File.Exists(OrchestratorLayout.ChildFile(running, 2)));
        Assert.False(File.Exists(OrchestratorLayout.ChildFile(gone, 3)));
        _ = await Record.ExceptionAsync(() => run.WaitAsync(LongBound, Token));
    }

    /// <summary>
    /// A command may sweep more than once - an answer handed to a live engine, and again at the claim of the session it
    /// becomes where that engine left the answer untaken - and says
    /// each thing its sweeps say of a record once: two sweeps of one operation over records each finds as before - one whose
    /// session's end could not read the process table, so its group was taken as ended and what it started outside the
    /// group was not reached, and whose record could not be removed; and one that does not read as one - say each line once
    /// and keep the end once for the documents, while each sweep answers what it ended itself. Windows ends nothing a record
    /// names: there the first is said once, as a record that system never writes. Nothing is signalled anywhere: the session
    /// the record names is no process's, and the table that would name its members is never read.
    /// </summary>
    [Fact]
    public async Task TwoSweepsOfOneOperation_SayEachLineOfARecordOnce_AndKeepItsEndOnce()
    {
        using var temp = new TempDirectory();
        var orchestrator = new OrchestratorLayout("o1", temp.Combine("o1"));
        var step = orchestrator.StepDirectory("s1");
        var platform = new HostPlatform();
        var identity = new ProcessIdentity(platform);

        Records(new Gone(identity, laterStart: false), TextWriter.Null).For(step).Placed(NoProcess, started: "a start", TestHost.AssemblyProgram, group: false);

        var left = OrchestratorLayout.ChildFile(step, NoProcess);
        var unread = OrchestratorLayout.ChildFile(step, 7);

        File.WriteAllText(unread, """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""");

        var said = new StringWriter();
        var ended = new EndedChildSessions();
        var sessions = new ChildSessions(
            new Unremovable(new Core.FileSystem.PhysicalFileSystem(FilePermissionsFactory.Create())),
            identity,
            new LeftSessions(platform, new WithheldTable()),
            new ConsoleHarnessOutput(said, said, verbose: false),
            ended);

        var first = await sessions.SweepAsync(orchestrator, SweepCommand).WaitAsync(LongBound, Token);
        var second = await sessions.SweepAsync(orchestrator, SweepCommand).WaitAsync(LongBound, Token);
        var unreadLine = $"{SweepCommand}: WARN - '{unread}' is {ChildSessions.RecordKind}, and does not read as one: its session is 0, and a session is a process's id. "
            + "It was left as it is, and nothing it names was ended.";

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(
                [
                    $"{SweepCommand}: WARN - '{left}' is {ChildSessions.RecordKind}, which this system never writes: session {NoProcess} cannot be ended on Windows, "
                        + "whose bound and contained children are held in a job that ends them with the process that held it, so none is ever left running for a sweep to end. It was left as it is.",
                    unreadLine,
                ],
                Lines(said).Where(line => line.Length > 0));
            Assert.Empty(ended.All);
            Assert.Empty(first.Ended);
            Assert.Empty(second.Ended);
        }
        else
        {
            // The step keeps no record of its own here, so it is named by where it is kept (ChildSessions.StepOf).
            var session = new EndedChildSession(
                "o1",
                null,
                step,
                NoProcess,
                TestHost.AssemblyProgram,
                Environment.ProcessId,
                "the process table could not be read to end the contained child's session (the table is withheld): its group had already ended, and what it started outside the group was not reached",
                Group: false);

            // A record that could not be removed is said once the sweep has swept every record: what becomes of it hangs on
            // whether the sweep keeps one that holds this very process (ChildSessions.Unremoved).
            Assert.Equal(
                [
                    $"{SweepCommand}: {ChildSessions.Line(session)}",
                    unreadLine,
                    $"{SweepCommand}: WARN - '{left}', {ChildSessions.RecordKind}, could not be removed: {Unremovable.Why}. The next command over 'o1' removes it.",
                ],
                Lines(said).Where(line => line.Length > 0));
            Assert.Equal([session], ended.All);
            Assert.Equal([session], first.Ended);
            Assert.Equal([session], second.Ended);
        }

        Assert.True(File.Exists(left), $"the record that could not be removed went: '{left}'");
        Assert.True(File.Exists(unread), $"the record that does not read went: '{unread}'");
    }

    /// <summary>The disk, but for a step's child's record, which it refuses to remove - as one held open, or under a directory this user may not write, is.</summary>
    internal sealed class Unremovable(Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Why a record is not removed.</summary>
        public const string Why = "the record is held open";

        public override void DeleteFile(string path)
        {
            if (path.EndsWith(OrchestratorLayout.ChildExtension, StringComparison.Ordinal))
            {
                throw new IOException(Why);
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>A process table that cannot be read - as one whose reader could not be started - so a session's end reads no member of it, and signals none.</summary>
    internal sealed class WithheldTable : IProcessTable
    {
        public Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromException<ProcessTableReading>(new IOException("the table is withheld"));
    }

    /// <summary>
    /// A record a killed process's sweep finds on Windows - never written there, whose bound and contained children end
    /// with their starter - names a session or a process group nothing there can end: said as what it names, and left as
    /// it is.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordFoundOnWindows_IsSaidAndLeft(bool group)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a record is written, and its session ended, on Linux and macOS, which the tests above hold.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var step = kit.Layout.StepDirectory("s1");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var (sleeper, leader) = await SleeperAsync(stop.Token);

        try
        {
            Writer(kit, laterStart: false).For(step).Placed(leader.Id, started: null, TestHost.AssemblyProgram, group);
            var record = OrchestratorLayout.ChildFile(step, leader.Id);

            var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: false, Token);

            Assert.True(listed.Succeeded, OrchestrationKit.Describe(listed));
            Assert.True(File.Exists(record));
            Assert.True(leader.Running);
            Assert.Contains(
                $"list-orchestrator: WARN - '{record}' is the record of a step's child's session or process group, which this system never writes: {(group ? "process group" : "session")} {leader} cannot be ended on Windows, "
                + "whose bound and contained children are held in a job that ends them with the process that held it, so none is ever left running for a sweep to end. It was left as it is.",
                Lines(kit.Harness.StandardError));
        }
        finally
        {
            await stop.CancelAsync();
            await Record.ExceptionAsync(() => sleeper);
        }
    }

    /// <summary>A process id no process of this machine has.</summary>
    internal const int NoProcess = int.MaxValue - 3;

    /// <summary>The runner that starts contained children through the tool the build makes.</summary>
    private static ProcessRunner ContainingRunner()
        => new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);

    /// <summary>
    /// What a Windows job says its members took at once is theirs together, and not its largest member's alone. Red where the
    /// peak of one process is read for the job's.
    /// </summary>
    [Fact]
    public async Task ThePeakOfAWindowsJob_IsItsMembersTogether_NotItsLargestAlone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the jobs of Windows.");

        // A runtime of its own is megabytes: what is less has not begun yet.
        const long Least = 1 << 20;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var mine = new ChildrenTake();

        // A second handle to the one job of that name.
        using var job = Containment.CountingJob(mine.Job()!);
        Task<ProcessResult>[] runs;

        using (ChildrenTake.Enter(mine))
        {
            runs =
            [
                ContainingRunner().RunAsync(Sleeper("300000") with { Bound = true }, stop.Token),
                ContainingRunner().RunAsync(Sleeper("300000") with { Bound = true }, stop.Token),
            ];
        }

        try
        {
            await TestWaits.UntilAsync(() => Held().Count(bytes => bytes >= Least) >= 2, Token, Task.WhenAny(runs).Unwrap(), () => $"held {string.Join(", ", Held())}");

            var held = Held();
            var peak = Containment.PeakOf(job);

            Assert.True(peak >= held.Sum() / 10 * 9, $"a peak of {peak} bytes, of members that hold {string.Join(", ", held)}");
        }
        finally
        {
            await stop.CancelAsync();
            _ = await Record.ExceptionAsync(() => Task.WhenAll(runs));
        }

        IReadOnlyList<long> Held() => [.. Containment.Members(job).Select(id =>
        {
            try
            {
                using var process = Process.GetProcessById(id);
                return process.PrivateMemorySize64;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // Ended since it was listed: it holds nothing.
                return 0L;
            }
        })];
    }

    /// <summary>
    /// What the children an operation starts take is counted while they run, on every system, and kept once they have gone;
    /// what another operation counts holds none of it.
    /// </summary>
    [Fact]
    public async Task WhatAnOperationsChildrenTake_IsCounted_AndNeverAnothers()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var mine = new ChildrenTake();
        using var others = new ChildrenTake();
        Task<ProcessResult> run;

        Assert.Null(mine.Peak());

        using (ChildrenTake.Enter(others))
        using (ChildrenTake.Enter(mine))
        {
            run = ContainingRunner().RunAsync(Sleeper("300000") with { Bound = true }, stop.Token);
        }

        // A runtime of its own is megabytes, whichever way the system counts it.
        const long Least = 1 << 20;

        try
        {
            await TestWaits.UntilAsync(() => mine.Peak() is >= Least, Token, run, () => $"counted {mine.Peak()} bytes");
        }
        finally
        {
            await stop.CancelAsync();
            _ = await Record.ExceptionAsync(() => run);
        }

        Assert.True(mine.Peak() >= Least);
        Assert.Null(others.Peak());
    }

    /// <summary>
    /// What the children an operation starts take is told as it grows, once it rests, and as the counting ends, the most of all then, on every system - and this process can
    /// read what one holds.
    /// </summary>
    [Fact]
    public async Task WhatAnOperationsChildrenTake_IsTold_AsItGrows_Rests_AndEnds()
    {
        Assert.Null(ChildrenTake.Unread());

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var told = new System.Collections.Concurrent.ConcurrentQueue<MemoryNote>();
        Task<ProcessResult> run;

        using (new ToldMemory(TimeSpan.FromSeconds(1), (_, text) => told.Enqueue(MemoryNote.Read(text)!)))
        {
            run = ContainingRunner().RunAsync(Sleeper("300000") with { Bound = true }, stop.Token);

            try
            {
                await TestWaits.UntilAsync(() => told.Any(note => note.Rests), Token, run, () => $"told {string.Join(", ", told)}");
            }
            finally
            {
                await stop.CancelAsync();
                _ = await Record.ExceptionAsync(() => run);
            }
        }

        var all = told.ToList();
        Assert.False(all[0].Rests || all[0].Ended);
        Assert.True(all[^1].Ended && all[^1].Took >= 1 << 20, $"told {string.Join(", ", all)}");
        Assert.Equal(all.Max(note => note.Took), all[^1].Took);
        Assert.Single(all, note => note.Ended);
    }

    /// <summary>A child that says its id and sleeps for <paramref name="milliseconds"/>, named by the whole path of its program.</summary>
    private static ProcessRequest Sleeper(string milliseconds)
        => TestHost.ChildRequest("say-pid-and-sleep", milliseconds) with { FileName = TestHost.AssemblyProgram, Arguments = [milliseconds] };

    /// <summary>A sleeper started contained, as a step's would be, its run and its id once it said it; stopped by <paramref name="stop"/>.</summary>
    private static async Task<(Task<ProcessResult> Run, LearnedProcess Leader)> SleeperAsync(CancellationToken stop)
    {
        var said = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = ContainingRunner().RunAsync(
            Sleeper("300000") with { Contained = true, OnOutputLine = line => _ = LearnedProcess.In(line, "pid=") is { } id && said.TrySetResult(id) },
            stop);

        return (run, await TestHost.SaidAsync(said.Task, run, LongBound.Span, Token));
    }

    /// <summary>
    /// The directory step <paramref name="name"/> of o1 - a step of the top, or of the group <paramref name="group"/> of
    /// it, the run's or <paramref name="agent"/>'s - is kept in, with its own record there as the run writes it as the step
    /// starts, and the group's in the run's own steps: under its key and linked in its record - the key it stands in and
    /// its own mark - where it is <paramref name="keyed"/>, as a run this build begins keeps it, and under its dotted id
    /// otherwise, as an earlier release's run does. A sweep names the step it ends a child of by those records, never by
    /// its directory's name.
    /// </summary>
    private static string Started(OrchestrationKit kit, string name, string? agent = null, bool keyed = false, string? group = null)
    {
        var tree = new FlowInstanceTree(keyed: true);
        string? parent = null;

        if (group is not null)
        {
            parent = tree.Member(null, group, 1);
            var held = kit.Layout.StepDirectory(parent);
            Directory.CreateDirectory(held);
            kit.Harness.OrchestrationStore.WriteStepRecord(
                Path.Combine(held, OrchestratorLayout.StepRecordFileName),
                new FlowStepRecord(parent, group, true, nameof(FlowInstanceState.Running), 1, 1, [], []) { Mark = group });
        }

        var instance = keyed ? tree.Member(parent, name, 1) : name;
        var step = agent is null ? kit.Layout.StepDirectory(instance) : kit.Layout.AgentStepDirectory(agent, instance);
        var record = new FlowStepRecord(instance, name, false, nameof(FlowInstanceState.Running), 1, 1, [], []) { Agent = agent };

        Directory.CreateDirectory(step);
        kit.Harness.OrchestrationStore.WriteStepRecord(
            Path.Combine(step, OrchestratorLayout.StepRecordFileName),
            keyed ? record with { Parent = parent, Mark = name } : record);
        return step;
    }

    /// <summary>
    /// A contained child started here whose record names an owner that has gone, as a killed process leaves one, in
    /// <paramref name="step"/>: its run, which ends once the sweep ends it, and its id.
    /// </summary>
    private static async Task<(Task Run, LearnedProcess Leader)> LeftAsync(OrchestrationKit kit, string step)
    {
        var (run, leader) = await SleeperAsync(Token);

        Writer(kit, laterStart: false).For(step).Placed(leader.Id, started: null, TestHost.AssemblyProgram, group: false);

        return (Record.ExceptionAsync(() => run).AsTask(), leader);
    }

    /// <summary>
    /// Records written by a process that has gone: this process's id under a start it does not have - and, where
    /// <paramref name="laterStart"/>, each leader recorded under a start its process does not have either, as if its id
    /// had been given to another since.
    /// </summary>
    private static ChildSessions Writer(OrchestrationKit kit, bool laterStart)
        => new(kit.Harness.FileSystem, new Gone(kit.Harness.Identity, laterStart), new LeftSessions(kit.Harness.Platform, kit.Harness.ProcessTable), kit.Harness.Output, new EndedChildSessions());

    /// <summary>list-orchestrator --json over orchestrator o1, as the command line runs it, over the services <paramref name="replace"/> leaves.</summary>
    private static Task<Answer> ListAsync(OrchestrationKit kit, Action<IServiceCollection>? replace = null)
        => CommandAsync(
            kit,
            OrchestratorService.ListCommand,
            (_, exitCode, summary) => OrchestrationReports.ListStopped(exitCode, summary),
            services => services.GetRequiredService<IOrchestratorService>().ListAsync(kit.Main, OrchestrationKit.Orchestrator, false, false, json: true, Token),
            replace);

    /// <summary>fold-agent --json of <paramref name="agent"/> - its dry run unless <paramref name="apply"/> - as the command line runs it.</summary>
    private static Task<Answer> FoldAsync(OrchestrationKit kit, string agent, bool apply = false)
        => CommandAsync(
            kit,
            AgentService.FoldCommand,
            (_, exitCode, summary) => OrchestrationReports.Stopped(exitCode, summary),
            services => services.GetRequiredService<IAgentService>().FoldAsync(kit.Main, OrchestrationKit.Orchestrator, agent, new FoldAllowances(), apply, Token, json: true));

    /// <summary>delete-agent --apply --json of <paramref name="agent"/>, as the command line runs it, over the services <paramref name="replace"/> leaves.</summary>
    private static Task<Answer> DeleteAsync(OrchestrationKit kit, string agent, Action<IServiceCollection>? replace = null)
        => CommandAsync(
            kit,
            AgentService.DeleteCommand,
            (_, exitCode, summary) => OrchestrationReports.Stopped(exitCode, summary),
            services => services.GetRequiredService<IAgentService>().DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, agent, new FoldAllowances(), apply: true, discardUncommitted: true, Token, json: true),
            replace);

    /// <summary>refresh-agent --json's dry run of <paramref name="agent"/>, as the command line runs it.</summary>
    private static Task<Answer> RefreshAsync(OrchestrationKit kit, string agent)
        => CommandAsync(
            kit,
            AgentService.RefreshCommand,
            (_, exitCode, summary) => OrchestrationReports.Stopped(exitCode, summary),
            services => services.GetRequiredService<IAgentService>().RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, agent, new RefreshRequest(), apply: false, Token, json: true));

    /// <summary>
    /// One operation asked for its document, run as the command line runs one - its session over the tool's own services,
    /// one set per operation, in the main checkout - writing to buffers of its own: what it answered, its lines, and how it
    /// ended.
    /// </summary>
    /// <param name="kit">The repository.</param>
    /// <param name="command">The command's name.</param>
    /// <param name="stopped">The stopped form of its document, as the command line registers it.</param>
    /// <param name="body">What the command does, over the operation's services.</param>
    /// <param name="replace">Puts a service in the place of the tool's own, for a command made to meet what it would not.</param>
    private static async Task<Answer> CommandAsync(
        OrchestrationKit kit,
        string command,
        Func<SessionContext, int, string, string> stopped,
        Func<IServiceProvider, Task<CommandOutcome>> body,
        Action<IServiceCollection>? replace = null)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new DssHarnessHost((options, operation) =>
        {
            var services = TestRegistrations.Of(options, operation, output: _ => new ConsoleHarnessOutput(output, error, verbose: false, home: null));
            replace?.Invoke(services);
            return services.BuildServiceProvider();
        });

        var session = host.Begin(
            new SessionOptions { Command = command, Directory = kit.Main, Prompting = false, Document = DocumentKind.Own },
            new SessionFrontEnd(Stopped: stopped));

        await using (session)
        {
            var completion = await session.RunAsync((scope, _) => body(scope.Services), Token);
            return new Answer(completion, output.ToString(), error.ToString());
        }
    }

    /// <summary>A session or a group ended, as a document's <c>ended</c> names it, of orchestrator o1, with nothing it could not reach.</summary>
    private static JsonObject Ended(string? agent, string step, int session, int owner, bool group = false)
        => new()
        {
            ["orchestrator"] = OrchestrationKit.Orchestrator,
            ["agent"] = agent,
            ["step"] = step,
            ["session"] = session,
            ["group"] = group,
            ["program"] = TestHost.AssemblyProgram,
            ["owner"] = owner,
            ["unreached"] = null,
        };

    /// <summary>What an output wrote, line by line.</summary>
    internal static string[] Lines(StringWriter written) => Lines(written.ToString());

    /// <summary>What a stream held, line by line.</summary>
    private static string[] Lines(string written)
        => written.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    /// <summary>What one operation answered: how it ended, its standard output - the document alone - and its standard error.</summary>
    private sealed record Answer(CommandCompletion Completion, string Output, string Error)
    {
        /// <summary>The document, the whole of its standard output.</summary>
        public JsonObject Document => JsonNode.Parse(Output)!.AsObject();
    }

    /// <summary>A record that says, in order, what the runner asked of it.</summary>
    private sealed class Heard(List<string> heard) : IContainedSessionRecord
    {
        public void Placed(int leader, string? started, string program, bool group) => heard.Add($"placed {leader} {program} group={group} started={started is { Length: > 0 }}");

        public void Ended() => heard.Add("ended");
    }

    /// <summary>A record that keeps what the runner gave it: the leader and its start.</summary>
    private sealed class Capturing : IContainedSessionRecord
    {
        public volatile string? Started;

        public int Leader { get; private set; }

        public void Placed(int leader, string? started, string program, bool group)
        {
            Leader = leader;
            Started = started;
        }

        public void Ended()
        {
        }
    }

    /// <summary>A record that cannot be written - as a full disk refuses it, unless told otherwise - keeping the leader it was asked to name.</summary>
    /// <summary>
    /// How a stop ends what it ends, as the machine does - but for the leader a refusing record learned, whose hold the
    /// system refuses as it does a process of another user's: what a stop cannot end, which no process of the test's own
    /// user can be made to be.
    /// </summary>
    private sealed class RefusedHold(Refusing record) : ProcessEnds
    {
        /// <summary>EPERM: what the system answers a signal to a process of another user's.</summary>
        public const int NotPermitted = 1;

        public override int Hold(int id) => id == record.Leader.Id ? NotPermitted : base.Hold(id);
    }

    private sealed class Refusing(Func<Exception>? fault = null) : IContainedSessionRecord
    {
        public LearnedProcess Leader { get; private set; }

        public void Placed(int leader, string? started, string program, bool group)
        {
            Leader = LearnedProcess.Of(leader);
            throw fault?.Invoke() ?? new IOException("the disk is full.");
        }

        public void Ended() => throw new InvalidOperationException("a record never written was taken back");
    }

    /// <summary>
    /// This process as one that has gone would have recorded itself - its id under a start it does not have - and, where
    /// <paramref name="laterStart"/>, every other process under a start it does not have either.
    /// </summary>
    private sealed class Gone(IProcessIdentity real, bool laterStart) : IProcessIdentity
    {
        public int CurrentId => real.CurrentId;

        public string CurrentMachine => real.CurrentMachine;

        public string CurrentSystem => real.CurrentSystem;

        public string? Current => "a-start-no-process-had";

        public bool IsAlive(int processId, string? stamp) => real.IsAlive(processId, stamp);

        public string? StampOf(int processId) => laterStart ? "a-later-start" : real.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => real.IsSame(processId, stamp);
    }
}
