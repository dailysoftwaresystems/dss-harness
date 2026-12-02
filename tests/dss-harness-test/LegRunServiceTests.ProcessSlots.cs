using System.Text.Json;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

public sealed partial class LegRunServiceTests
{
    /// <summary>
    /// A heavy leg in a WSL distribution is sent told to ask this machine for one of its process slots for each heavy program
    /// it runs - and, its tests not split, for no shards - and this machine holds one, named for the program, from the ask
    /// until the leg's process there says the program has ended; nothing of it is held once the leg has ended.
    /// </summary>
    [Fact]
    public async Task AWslLegsHeavyProgram_HoldsOneOfThisMachinesProcessSlots_UntilItEnds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        HostAgentRequest? sent = null;
        ShardsLet? let = null;
        IReadOnlyList<string>? before = null;
        IReadOnlyList<string>? during = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8 });

        IReadOnlyList<string> Held() => [.. AdmissionKit.Read(processes).Select(entry => entry.Leg)];

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);

                (sent, before) = (host.Request, Held());

                // Asked only where it was told to ask: one told nothing has no answer to wait for.
                if (host.Request.AsksForSlots)
                {
                    host.Say(new ShardsNote("build", 1, AskingHost.Agent, "build").Write());
                    (_, let) = await host.AnswerAsync(token);
                    during = Held();
                    host.Ended("build");
                }
            }));

        Assert.Equal((HarnessExit.Success, true, false), (outcome.ExitCode, sent!.AsksForSlots, sent.AsksForShards));
        Assert.Empty(before!);
        Assert.Equal(new ShardsLet(1), let);
        Assert.Equal(["remote/build"], during!);
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// A leg run in a WSL distribution for the machine it runs on asks that machine, where it was told to, for one of its
    /// process slots for a heavy program it is about to run - one slot, by the program's name, at once where the program
    /// does not wait for one (a set-up's down line) - and waits for the answer; once what it was answered is disposed it
    /// says the program has ended; refused, it is given the refusal, and has said so already. Told nothing, it asks
    /// nothing, and its own machine takes nothing for it.
    /// </summary>
    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, "not admitted after 1h0m00s waiting for one of this machine's 1 process slot(s)", true)]
    [InlineData(true, null, false)]
    [InlineData(true, "not admitted without a wait for one of this machine's 1 process slot(s)", false)]
    [InlineData(false, null, true)]
    public async Task AWslLegsHeavyProgram_AsksTheMachineItRunsOn_WhereItIsTold(bool told, string? refused, bool waits)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var notes = new StringWriter();
        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "nonce", AsksForSlots = told }));
        var asking = new HostAsks(origin, new HostNotes(origin, new ConsoleHarnessOutput(new StringWriter(), notes, verbose: false)), harness.Identity, TimeProvider.System);
        var config = OneLeg(harness);
        ShardsNote[]? asked = null;
        ShardsNote[]? held = null;
        ShardsNote[]? after = null;
        (bool Waited, bool? Admitted, string? Refusal)? slot = null;

        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };

        ShardsNote[] Noted()
        {
            var read = new List<ShardsNote>();
            var lines = new HostAgentLines("nonce", (kind, text) => read.Add(kind == ShardsNote.Kind ? ShardsNote.Read(text)! : throw new InvalidOperationException(kind)));

            Assert.All(notes.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.False(lines.Error(line.TrimEnd('\r'))));
            return [.. read];
        }

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Wsl("Ubuntu")) { Workload = Heavy },
            origin: origin,
            asks: asking,
            workAsync: async (work, stopped) =>
            {
                var taking = work.AdmitUnit(UnitAdmission.HeavyProgram("build", waits), stopped);

                asked = Noted();
                var waited = !taking.IsCompleted;

                // An ask still waiting that no note asks would be answered by nobody: the leg ends here, and the test says
                // why below, rather than wait for ever.
                if (waited && asked.Length == 0)
                {
                    return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Failed };
                }

                foreach (var noted in asked)
                {
                    origin.Dispatched!.Answers.Take(noted.Ask, (refused is null ? new ShardsLet(1) : new ShardsLet(Refused: refused)).Write());
                }

                using (var taken = await taking)
                {
                    slot = (waited, taken?.Fact.Admitted, taken?.Refusal);
                    held = Noted();
                }

                after = Noted();
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        if (!told)
        {
            Assert.Empty(asked!);
            Assert.Equal((false, (bool?)null, (string?)null), slot!.Value);
            Assert.Empty(after!);
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            return;
        }

        var ask = Assert.Single(asked!);

        Assert.Equal(new ShardsNote(ask.Ask, 1, new HostProcess(harness.Identity.CurrentId, harness.Identity.Current), "build", waits ? null : true), ask);
        Assert.Equal((true, (bool?)(refused is null), refused), slot!.Value);
        ShardsNote[] whileHeld = refused is null ? [ask] : [ask, new ShardsNote(ask.Ask)];

        Assert.Equal(whileHeld, held!);
        Assert.Equal([ask, new ShardsNote(ask.Ask)], after!);
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
    }

    /// <summary>
    /// A heavy program of a WSL leg that does not wait for a slot - a set-up's down line - is answered by this machine's first
    /// look: refused at once, every process slot held, never held back for one.
    /// </summary>
    [Fact]
    public async Task AWslLegsProgramThatDoesNotWait_IsAnsweredAtOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var waits = 0;
        ShardsLet? let = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 1 });

        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "other/s1of1", slots: 1));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            admission: AdmissionKit.Admission(harness, AdmissionRecord(temp), new ScriptedGauge(10), new ManualClock(), onWait: () => waits++),
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);

                host.Say(new ShardsNote("down", 1, AskingHost.Agent, "set-up a down", AtOnce: true).Write());
                (_, let) = await host.AnswerAsync(token);
                host.Ended("down");
            }));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith("not admitted without a wait for one of this machine's 1 process slot(s), held by ", let!.Refused, StringComparison.Ordinal);
        Assert.Equal(0, waits);
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A heavy program's process slot its leg's work takes without a wait is said nowhere on the leg's line - one for each
    /// phase would crowd it - while a unit of the work that says its admission, asked the same way, still says it.
    /// </summary>
    [Fact]
    public async Task AHeavyProgramsSlotTakenWithoutAWait_IsNotSaidOnItsLegsLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = Heavy },
            workAsync: async (work, stopped) =>
            {
                (await work.AdmitUnit(UnitAdmission.HeavyProgram("compile"), stopped))?.Dispose();
                (await work.AdmitUnit(new UnitAdmission("listing") { Class = DispatchClassName.Process }, stopped))?.Dispose();
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains("native: listing: admitted at once", said, StringComparison.Ordinal);
        Assert.DoesNotContain("native: compile: admitted", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up's line whose program builds or runs tests holds one of its machine's process slots for exactly its run,
    /// asked as every unit of the leg's work is, under the line's phase; one whose program does neither asks for none.
    /// </summary>
    [Fact]
    public async Task ASetUpsHeavyLine_HoldsAProcessSlotForItsRun_ALightOneNone()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            HeavySetUp(harness, "dotnet build"),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([("dotnet build", "native/set-up a up"), ("dotnet --info", string.Empty)], seen.Seen);
        Assert.Equal([("a", "brought-up", "brought-down")], SetUpFacts(outcome));
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// A set-up's up line its machine gives no process slot in the time its rule allows never starts: the leg is not
    /// admitted, saying which line and why, its work never run, and nothing of the set-up is brought down.
    /// </summary>
    [Fact]
    public async Task ASetUpsHeavyUpLineGivenNoSlot_LeavesItsLegNotAdmitted_NothingStarted()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Empty);
        var ran = false;

        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "other/s1of1", slots: 1));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            HeavySetUp(harness, "dotnet build", new AdmissionSettings { HeavyLegs = 1, Processes = 1, MaxWaitMinutes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            work: leg =>
            {
                ran = true;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal("not-admitted", leg.GetProperty("verdict").GetString());
        Assert.StartsWith("set-up 'a' did not come up: 'dotnet build' was not let start: not admitted after ", detail, StringComparison.Ordinal);
        Assert.Contains("waiting for one of this machine's 1 process slot(s), held by ", detail, StringComparison.Ordinal);
        Assert.False(ran);
        Assert.Empty(seen.Seen);
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A leg stopped while its set-up's up line waits for a process slot brought nothing up: no line of it starts - its
    /// down line least of all - its hold is let go, and the slot it waited for stays its holder's.
    /// </summary>
    [Fact]
    public async Task ALegStoppedWhileItsUpLineWaitsForASlot_BringsNothingDown()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Empty);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "other/s1of1", slots: 1));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            HeavySetUp(harness, "dotnet build", new AdmissionSettings { HeavyLegs = 1, Processes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            admission: AdmissionKit.Admission(harness, AdmissionRecord(temp), new ScriptedGauge(10), new ManualClock(), onWait: stop.Cancel),
            setUps: setUps,
            cancellationToken: stop.Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Empty(seen.Seen);
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A set-up's down line whose program builds or runs tests never waits for a process slot, nor is refused one: it takes
    /// one free at once, or - every one held - runs without, its leg's line saying so; and once its run is stopping it asks
    /// for none, for what it would ask may have gone with the run (a WSL leg's dispatcher), and runs without one all the same
    /// - to its end, the run's stop never ending it, so the set-up comes down.
    /// </summary>
    [Theory]
    [InlineData("free")]
    [InlineData("held")]
    [InlineData("stopping")]
    public async Task ASetUpsHeavyDownLine_NeverWaits_NorIsRefused(string slots)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));
        var waits = 0;

        if (slots == "held")
        {
            AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "other/s1of1", slots: 1));
        }

        var outcome = await OutcomeAsync(
            temp,
            harness,
            HeavySetUp(harness, "dotnet --info", new AdmissionSettings { HeavyLegs = 1, Processes = 1 }, down: "dotnet build"),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"]) { Workload = SetUpWorkload("a") with { SetUp = true } },
            work: leg =>
            {
                if (slots == "stopping")
                {
                    stop.Cancel();
                }

                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            admission: AdmissionKit.Admission(harness, AdmissionRecord(temp), new ScriptedGauge(10), new ManualClock(), onWait: () => waits++),
            setUps: SetUpsFor(harness, state, phases: seen).SetUps,
            cancellationToken: stop.Token);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();
        const string Without = "native: set-up 'a' down line 'dotnet build' runs without one of this machine's process slots: ";

        Assert.Equal(slots == "stopping" ? HarnessExit.Cancelled : HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(0, waits);
        Assert.DoesNotContain("did not come down", said, StringComparison.Ordinal);
        Assert.Equal(
            [("dotnet --info", slots == "held" ? "other/s1of1" : string.Empty), ("dotnet build", slots switch { "free" => "native/set-up a down", "held" => "other/s1of1", _ => string.Empty })],
            seen.Seen);

        switch (slots)
        {
            case "free":
                Assert.DoesNotContain(Without, said, StringComparison.Ordinal);
                break;
            case "held":
                Assert.Contains($"{Without}not admitted without a wait for one of this machine's 1 process slot(s), held by ", said, StringComparison.Ordinal);
                break;
            default:
                Assert.Contains($"{Without}its run is stopping, and nothing is asked once it is", said, StringComparison.Ordinal);
                break;
        }
    }

    /// <summary>
    /// A set-up's line that runs this tool beside a program that builds or runs tests fails its leg before any set-up is
    /// held or comes up, naming both: the one is never run in a slot, the other only in one.
    /// </summary>
    [Fact]
    public async Task ASetUpLineRunningThisToolBesideAHeavyProgram_FailsItsLeg_BeforeAnySetUpIsHeld()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var ran = false;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            HeavySetUp(harness, "sh -c \"dssharness help && dotnet build\""),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            work: leg =>
            {
                ran = true;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal(
            ("failed", "set-up 'a' up line 'sh -c \"dssharness help && dotnet build\"' runs 'dssharness', which takes its own slots and is never run "
                + "in one, beside 'dotnet', which runs in one of this machine's process slots: run each as a line of its own; nothing of the leg was run"),
            (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        Assert.False(ran);
        Assert.Empty(seen.Seen);
        Assert.Empty(SetUpFacts(outcome));
    }

    /// <summary>
    /// The leg on this machine, whose run names the set-up <c>a</c>: brought up by <paramref name="up"/> and down by
    /// <paramref name="down"/>, dotnet and sh declared, the machine's admission <paramref name="local"/>.
    /// </summary>
    private static HarnessConfig HeavySetUp(HarnessFactory harness, string up, AdmissionSettings? local = null, string down = "dotnet --info") => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
        Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = local } },
        Tools = { new ToolConfig { Name = "dotnet" }, new ToolConfig { Name = "sh" } },
        SetUp = { ["a"] = new SetUpConfig { Up = up, Down = down } },
    };

    /// <summary>
    /// A process runner that starts nothing: each program it is asked to start is seen - its words as one line, and who held
    /// the machine's process slots as it would have started - and passes.
    /// </summary>
    private sealed class ProgramsSeen(Func<string> holders) : IProcessRunner
    {
        private readonly List<(string Program, string Holders)> _seen = [];

        /// <summary>Each program asked to start, in order.</summary>
        public IReadOnlyList<(string Program, string Holders)> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            lock (_seen)
            {
                _seen.Add(($"{CommandAnalysis.Name(request.FileName)} {string.Join(' ', request.Arguments)}", holders()));
            }

            // As a real runner ends it: a program whose stop has come is stopped at once.
            return cancellationToken.IsCancellationRequested
                ? Task.FromCanceled<ProcessResult>(cancellationToken)
                : Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }
}
