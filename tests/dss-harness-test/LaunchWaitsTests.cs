using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// A git the tool would not run since the work of another process's launch may write there: whose it is, and that a step of a run
/// waits for it to end where a command typed by hand ends on it (<see cref="LaunchHold"/>).
/// </summary>
public sealed class LaunchWaitsTests
{
    private const string OneStep = "name: flow\nsteps:\n  - name: checks\n    type: orient\n";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A git refused where another process's launch writes says whose that is - its run, its process and since when - and carries
    /// that until the process ends; where this process's own launch writes there too the refusal is this one's, which no wait ends, and carries none.
    /// Red where the refusal says no more than that some agent's work writes there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGitRefusedForAnotherProcesssLaunch_SaysWhose_AndHoldsNoLongerThanThatRuns(bool oursToo)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 11, 12 };
        var file = temp.Combine("account", GitWorkRecords.FileName);
        var place = Directory.CreateDirectory(temp.Combine("written")).FullName;
        GitWorkRecords Of(int id) => new(harness.FileSystem, new GitMirrorTests.Launching(id, running), file, clock: new ManualClock());
        var (ours, theirs) = (Of(11), Of(12));
        theirs.Works("run r2");
        theirs.Record([], [place]);

        if (oursToo)
        {
            ours.Record([], [place]);
        }

        var output = Substitute.For<IHarnessOutput>();
        var git = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, fileSystem: harness.FileSystem, pins: new GitDirectoryPins(ours));
        var said = await git.RunAsync(place, ["status"], cancellationToken: Token);

        Assert.True(said.NotAsked);
        output.Received(1).Warn("git", said.StandardError);

        if (oursToo)
        {
            Assert.Null(said.HeldBy);
            Assert.DoesNotContain("run r2", said.StandardError, StringComparison.Ordinal);
            return;
        }

        var hold = Assert.IsType<LaunchHold>(said.HeldBy);
        Assert.Equal($"run r2 (pid 12), since {new ManualClock().GetUtcNow():u}", hold.Said);
        Assert.EndsWith($" - so while the work of {hold.Said} may write there, and no longer than it runs", said.StandardError, StringComparison.Ordinal);
        Assert.Same(hold, LaunchHold.Of(new HarnessException(HarnessExit.Refused, "no copy", GitFailure.Of("refused", met: said))));
        Assert.Same(hold, GitFailure.Answer("refused", met: said).GitHeldBy);

        Assert.True(hold.Lives);
        _ = running.Remove(12);
        Assert.False(hold.Lives);
        Assert.False((await git.RunAsync(place, ["status"], cancellationToken: Token)).NotAsked);
    }

    /// <summary>
    /// A process that ends takes its own record out, and the one a killed process left, and no other's; one that wrote none leaves the
    /// file as it is, and one that cannot be read stays byte for byte. Red where the record of a run that was stopped stays, or what is told of it.
    /// </summary>
    [Fact]
    public void AProcessThatEnds_TakesItsRecordOut_AndTheDeadOnes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 11, 12, 13 };
        var file = temp.Combine("account", GitWorkRecords.FileName);
        var told = temp.Combine("account", GitWorkRecords.LaunchesName);

        GitWorkRecords Of(int id) => new(harness.FileSystem, new GitMirrorTests.Launching(id, running), file, clock: new ManualClock());

        GitWorkRecords[] each = [Of(11), Of(12), Of(13)];
        Assert.All(each, records => records.Record([], [temp.Combine("written")]));
        _ = running.Remove(12);

        each[0].Leave();
        Assert.Equal([13], Kept(file, "records"));
        Assert.Equal([13], Kept(told, "launches"));

        var stands = File.ReadAllBytes(file);
        Of(14).Leave();
        Assert.Equal(stands, File.ReadAllBytes(file));

        // A place on the way that cannot be told as the file is written keeps it there, and never takes the place of the command's own end.
        var untold = new GitWorkRecords(new UntoldAsItWrites(harness.FileSystem), new GitMirrorTests.Launching(13, running), file);
        Assert.IsType<UntoldPathException>(untold.Leave());
        Assert.Equal(stands, File.ReadAllBytes(file));

        File.WriteAllText(file, """{"records":[{"ofANewerBuild":true}]}""");
        each[2].Leave();
        Assert.Equal("""{"records":[{"ofANewerBuild":true}]}""", File.ReadAllText(file));

        static int[] Kept(string path, string of) => [.. JsonNode.Parse(File.ReadAllText(path))![of]!.AsArray().Select(record => record!["processId"]!.GetValue<int>())];
    }

    /// <summary>
    /// 0.8.4 beside this version, on one account: it reads whole the record of a launch of this one that also waits, and this one reads its, so each
    /// one's gits know what the other's launches pin and write; what this version tells besides stands in a file 0.8.4 does not open. A launch of
    /// 0.8.4's holds a place by its process alone, nothing said of what it does or since when. Red where a key 0.8.4 does not know is in the file.
    /// </summary>
    [Fact]
    public void TheVersionBeforeAndThisOne_EachReadWhatTheOthersLaunchesPinAndWrite()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 11, 12 };
        var file = temp.Combine("account", GitWorkRecords.FileName);
        var (ours, theirs) = (temp.Combine("ours"), temp.Combine("theirs"));
        var identity = new GitMirrorTests.Launching(12, running);
        var records = new GitWorkRecords(harness.FileSystem, new GitMirrorTests.Launching(11, running), file, clock: new ManualClock());
        var pin = new GitWorkPin(ours, Path.Combine(ours, ".git"), Path.Combine(ours, ".git"), WritesGit: true, [new(temp.Combine("hidden"), Directory: true)], [ours], "a mark");

        records.Works("run r1");
        records.Record([temp.Combine("sealed")], [ours], [pin]);

        // Its record beside this one's, as 0.8.4 writes it: every record it read, and its own.
        var read = JsonStateFile.Read<RecordsOf084>(harness.FileSystem, file)!;
        var seen = Assert.Single(read.Records);
        Assert.Equal((11, true), (seen.ProcessId, seen.NamesGit));
        Assert.Equal([temp.Combine("sealed")], seen.Sealed);
        Assert.Equal([ours], seen.Writes!);
        Assert.Equal((ours, "a mark", true), (seen.Pins![0].Tree, seen.Pins[0].Mark, seen.Pins[0].WritesGit));
        JsonStateFile.Write(harness.FileSystem, file, new RecordsOf084([seen, new(identity.CurrentMachine, 12, identity.Current, [], [theirs], identity.CurrentSystem) { NamesGit = true, Pins = [new(theirs, Path.Combine(theirs, ".git"), Path.Combine(theirs, ".git"), false, [])] }]), Token);

        Assert.Equal([[ours], [theirs]], records.Writes());
        Assert.Equal(theirs, Assert.Single(records.Pinned()).Tree);
        var hold = records.HoldOf([theirs])!;
        Assert.Equal("a dssharness command (pid 12)", hold.Said);

        Assert.Null(hold.Wait());
        records.Record([], [ours]);
        Assert.Equal([12, 11], JsonStateFile.Read<RecordsOf084>(harness.FileSystem, file)!.Records.Select(record => record.ProcessId));

        // Ended by a kill: its record names nobody who runs, and goes at the next launch.
        _ = running.Remove(12);
        Assert.False(hold.Lives);
        Assert.Empty(records.Pinned());
        records.Record([], [ours]);
        Assert.Equal([11], JsonStateFile.Read<RecordsOf084>(harness.FileSystem, file)!.Records.Select(record => record.ProcessId));
    }

    /// <summary>
    /// What a later version tells of a launch besides is passed over, so its launch is named and its wait read; where nothing of it reads, no
    /// git is refused for that and no launch, the file is left as it is, and no process waits, for one it would wait for might wait for it.
    /// </summary>
    [Fact]
    public void WhatALaterVersionTellsOfItsLaunches_IsPassedOver_AndWhatDoesNotReadStopsAWaitAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 11, 12 };
        var file = temp.Combine("account", GitWorkRecords.FileName);
        var told = temp.Combine("account", GitWorkRecords.LaunchesName);
        var theirs = temp.Combine("theirs");
        GitWorkRecords[] each = [.. new[] { 11, 12 }.Select(id => new GitWorkRecords(harness.FileSystem, new GitMirrorTests.Launching(id, running), file, clock: new ManualClock()))];
        each[1].Works("run r2");
        each[1].Record([], [theirs]);

        var later = JsonNode.Parse(File.ReadAllText(told))!;
        later["ofALaterVersion"] = 1;
        later["launches"]![0]!["ofALaterVersion"] = new JsonObject { ["any"] = true };
        File.WriteAllText(told, later.ToJsonString());

        Assert.Equal($"run r2 (pid 12), since {new ManualClock().GetUtcNow():u}", each[0].HoldOf([theirs])!.Said);

        File.WriteAllText(told, "{");
        each[0].Record([], [temp.Combine("ours")]);
        Assert.Equal([[theirs], [temp.Combine("ours")]], each[0].Writes());

        var hold = each[0].HoldOf([theirs])!;
        Assert.Equal("a dssharness command (pid 12)", hold.Said);
        var why = hold.Wait();
        Assert.StartsWith($"whether one of them waits for this one cannot be told. The record of what each process that launches work does and waits for '{told}' could not be read: ", why, StringComparison.Ordinal);
        Assert.EndsWith(GitWorkRecords.RemoveLaunches, why, StringComparison.Ordinal);
        each[0].Leave();
        Assert.Equal("{", File.ReadAllText(told));
        Assert.Equal([[theirs]], each[0].Writes());
    }

    /// <summary>The file of records as 0.8.4 reads and writes it, every key of it and no other.</summary>
    private sealed record RecordsOf084(IReadOnlyList<RecordOf084> Records);

    private sealed record RecordOf084(string Machine, int ProcessId, string? ProcessStamp, IReadOnlyList<string> Sealed, IReadOnlyList<string>? Writes = null, string? System = null)
    {
        public bool NamesGit { get; init; }

        public IReadOnlyList<PinOf084>? Pins { get; init; }
    }

    private sealed record PinOf084(string Tree, string GitDirectory, string CommonDirectory, bool WritesGit, IReadOnlyList<PlaceOf084> Hidden, IReadOnlyList<string>? Written = null, string? Mark = null);

    private sealed record PlaceOf084(string Path, bool Directory);

    /// <summary>
    /// Of processes that would each wait for the next, round, the last is told that one it waits for waits for it in its turn, and records no
    /// wait; once a wait is taken back it may. Red where each waits, and none ever ends.
    /// </summary>
    [Fact]
    public void ProcessesThatWouldWaitForOneAnother_Round_NeverDo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 11, 12, 13 };
        var file = temp.Combine("account", GitWorkRecords.FileName);
        GitWorkRecords[] each = [.. new[] { 11, 12, 13 }.Select(id => new GitWorkRecords(harness.FileSystem, new GitMirrorTests.Launching(id, running), file, clock: new ManualClock()))];

        foreach (var (records, at) in each.Select((records, at) => (records, at)))
        {
            records.Works($"run r{at + 1}");
            records.Record([], [temp.Combine($"of{at}")]);
        }

        LaunchHold Next(int at) => each[at].HoldOf([temp.Combine($"of{(at + 1) % 3}")])!;
        var first = Next(0);

        Assert.StartsWith("run r2 (pid 12)", first.Said, StringComparison.Ordinal);
        Assert.Null(first.Wait());
        Assert.Null(Next(1).Wait());
        Assert.Equal($"run r2 (pid 12), since {new ManualClock().GetUtcNow():u} waits in its turn for this one to end, so neither would ever go on", Next(2).Wait());

        first.WaitsNoMore();
        Assert.Null(Next(2).Wait());
    }

    /// <summary>
    /// A step whose git was not run for another process's launch is paused, saying whose, looks once a second, and runs again
    /// by itself once that has ended, the session standing though nothing of it runs. Red where the step fails, or the session ends asking.
    /// </summary>
    [Fact]
    public async Task AStepRefusedForAnotherProcesssLaunch_IsPaused_AndGoesOnByItselfOnceThatHasEnded()
    {
        var (looks, attempts, waiting) = (0, 0, new List<bool>());
        var hold = new LaunchHold("run r2 (pid 12)", () => ++looks < 4, waits =>
        {
            waiting.Add(waits);
            return null;
        });
        var clock = new JumpingClock();
        var coordinator = Coordinator(() => ++attempts == 1 ? Refused(hold) : FlowStepResult.Ended(passed: true, HarnessExit.Success), clock);

        _ = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((FlowInstanceState.Done, 2), (coordinator.Instances["checks"].State, attempts));
        Assert.Equal([true, false], waiting);
        Assert.Equal(4, looks);
        Assert.All(clock.Waits, wait => Assert.Equal(Waits.LooksAgainEvery, wait));
        var asked = Assert.Single(coordinator.Questions);
        Assert.Equal((FlowQuestions.LaunchElsewhere, "retry fail abort"), (asked.Kind, string.Join(' ', asked.Options)));
        Assert.Equal("'checks' waits for run r2 (pid 12): git was refused. The run goes on by itself once that has ended.", asked.Problem);
        Assert.Equal(("retry", FlowQuestions.ByTheRun), (asked.Given[^1].Answer, asked.Given[^1].By));
    }

    /// <summary>
    /// A step that may not wait - the other waits for this run in its turn - fails at its first attempt, in the refusal's code and
    /// words with why it does not wait; and one a person answers <c>fail</c> ends in that code too.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepThatMayNotWait_OrIsAnsweredFail_FailsInTheRefusalsCode(bool round)
    {
        FlowCoordinator? coordinator = null;
        Task<FlowWeighed>? given = null;
        var hold = new LaunchHold(
            "run r2 (pid 12)",
            () =>
            {
                // A person's answer beside a session goes to it, once.
                given ??= coordinator!.OfferAnswerAsync(Assert.Single(coordinator.Questions).Id, "fail");
                return true;
            },
            waits => waits && round ? "run r2 waits in its turn for this one to end" : null);
        var attempts = 0;
        coordinator = Coordinator(() =>
        {
            attempts++;
            return Refused(hold);
        }, new JumpingClock());

        _ = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        var step = coordinator.Instances["checks"];
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.FileFailed, 1), (step.State, step.Exit, attempts));
        Assert.Contains(round ? "it does not wait for that: run r2 waits in its turn for this one to end" : "waits for run r2 (pid 12)", step.Error, StringComparison.Ordinal);
    }

    private static FlowStepResult Refused(LaunchHold hold)
        => FlowStepResult.Raised(GitFailure.Of("git was refused", met: new GitCommandResult(128, string.Empty, "git was refused", TimedOut: false) { NotAsked = true, HeldBy = hold }));

    private static FlowCoordinator Coordinator(Func<FlowStepResult> answers, TimeProvider clock)
    {
        var runner = Substitute.For<IFlowStepRunner>();
        runner.RunAsync(Arg.Any<FlowStepRun>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(answers()));

        return TestAdvice.Coordinator(WorkflowFileParser.Parse("flow.yml", OneStep), runner, Substitute.For<IFlowRunnerFacts>(), clock);
    }

    /// <summary>A file system that cannot tell where a file leads as it writes one.</summary>
    private sealed class UntoldAsItWrites(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken) => throw new UntoldPathException(path, path, UntoldPast.Why);
    }
}
