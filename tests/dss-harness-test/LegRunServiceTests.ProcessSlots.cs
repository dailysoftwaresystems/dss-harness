using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.SetUps;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Waiting;
using NSubstitute;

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
    /// does not wait for one (a set-up's down command), saying why the program is heavy where it says - and waits for the
    /// answer; once what it was answered is disposed it says the program has ended; refused, it is given the refusal, and
    /// has said so already. Told nothing, it asks nothing, and its own machine takes nothing for it. Red where the ask
    /// drops why (LegRunService's ask of the machine it runs on, ShardsNote.AskAsync).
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
                var taking = work.AdmitUnit(UnitAdmission.HeavyProgram("build", waits, why: "'npm' is heavy by its name"), stopped);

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

        Assert.Equal(new ShardsNote(ask.Ask, 1, new HostProcess(harness.Identity.CurrentId, harness.Identity.Current), "build", waits ? null : true, "'npm' is heavy by its name"), ask);
        Assert.Equal((true, (bool?)(refused is null), refused), slot!.Value);
        ShardsNote[] whileHeld = refused is null ? [ask] : [ask, new ShardsNote(ask.Ask)];

        Assert.Equal(whileHeld, held!);
        Assert.Equal([ask, new ShardsNote(ask.Ask)], after!);
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
    }

    /// <summary>
    /// A heavy leg in a WSL distribution is sent told to tell this machine what it takes of its memory, and at rest after how long; what it tells is in this machine's record of its
    /// start as it runs, and kept for its next run as it ends. One in a distribution that cannot read its memory is told nothing of it, and its line says why. Red where the note
    /// reaches nobody, or the distribution is asked for what it cannot tell.
    /// </summary>
    /// <param name="unread">Why the distribution cannot read it; null where it can.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("the memory of its processes could not be read")]
    public async Task WhatAWslLegTakes_IsHeardOfItsDistribution(string? unread)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var token = TestContext.Current.CancellationToken;
        HostAgentRequest? sent = null;
        string? starts = null;
        var (config, _) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1 });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            new RecordingInspector(host => new HostReport
            {
                Host = host,
                Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
                Processor = "x86_64",
                Session = host.Kind == HostKind.Local ? null : Session(host),
                MemoryUnread = host.Kind == HostKind.Local ? null : unread,
            }),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);
                sent = host.Request;

                host.Say("no note", MemoryNote.Kind);
                host.Say(new MemoryNote(123456789).Write(), MemoryNote.Kind);
                starts = await File.ReadAllTextAsync(MachineDispatchQueue.StartsPathFor(record), token);
                host.Say(new MemoryNote(223456789, Ended: true).Write(), MemoryNote.Kind);
            }));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(unread is null ? AdmissionSettings.DefaultSettleLeastSeconds : null, sent!.MemoryRestSeconds);
        Assert.Equal(unread is null, starts!.Contains("123456789", StringComparison.Ordinal));

        var peaks = MachineDispatchQueue.PeaksPathFor(record);
        var kept = Directory.Exists(peaks) ? Directory.GetFiles(peaks) : [];
        Assert.Equal(unread is null ? 1 : 0, kept.Length);
        Assert.All(kept, file => Assert.Contains("223456789", File.ReadAllText(file), StringComparison.Ordinal));
        Assert.Equal(unread is not null, $"{harness.StandardOutput}{harness.StandardError}".Contains($"is not counted, so a leg after it waits for its start to show: {unread}", StringComparison.Ordinal) && unread is not null);
    }

    /// <summary>
    /// In a WSL distribution, a leg told to tell what it takes of the memory of the machine it runs on is counted while its work runs, and its last word told as that ends; one told
    /// nothing is counted for nobody.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWslLegsMemory_IsToldTheMachineItRunsOn_WhereItIsAsked(bool told)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var notes = new StringWriter();
        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "nonce", MemoryRestSeconds = told ? 15 : null }));
        var asking = new HostAsks(origin, new HostNotes(origin, new ConsoleHarnessOutput(new StringWriter(), notes, verbose: false)), harness.Identity, TimeProvider.System);
        var config = OneLeg(harness);
        bool? counted = null;

        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Wsl("Ubuntu")) { Workload = Heavy },
            origin: origin,
            asks: asking,
            ran: _ => counted = ChildrenTake.Current is not null);

        var read = new List<MemoryNote?>();
        var lines = new HostAgentLines("nonce", (kind, text) => read.Add(kind == MemoryNote.Kind ? MemoryNote.Read(text) : throw new InvalidOperationException(kind)));
        Assert.All(notes.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.False(lines.Error(line.TrimEnd('\r'))));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(told, counted);
        Assert.Equal(told ? [new MemoryNote(0, Ended: true)] : [], read);
    }

    /// <summary>
    /// A heavy program of a WSL leg that does not wait for a slot - a set-up's down command - is answered by this machine's first
    /// look: refused at once, every process slot held, never held back for one; the refusal ends with why the program is
    /// heavy, as its ask says. Red where this machine's ask drops why (LegRunService's ask, AdmissionRequest.Why).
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

                host.Say(new ShardsNote("down", 1, AskingHost.Agent, "set-up a down", AtOnce: true, Why: "'npm' is heavy by its name").Write());
                (_, let) = await host.AnswerAsync(token);
                host.Ended("down");
            }));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith("not admitted without a wait for one of this machine's 1 process slot(s), held by ", let!.Refused, StringComparison.Ordinal);
        Assert.EndsWith("; 'npm' is heavy by its name", let.Refused, StringComparison.Ordinal);
        Assert.Equal(0, waits);
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A place the walk could not see past, met as this machine holds the slot a WSL leg's process asks for - its slot records
    /// leading past one - is answered to that process as the place, never as a refusal, and never raised here in the place of
    /// the line the process comes to, which is kept; one whose answer reaches nobody - the process asked no more as it was met -
    /// is kept here, the leg's line recorded beside it and the run then refused naming it. Red where the place is answered as a
    /// refusal and raised here in the line's place (DispatchedShards.ServeAsync, ShardsLet.Untold), or where one whose answer
    /// reaches nobody is lost (DispatchedShards.Unheard, LegEntry.WithRefusalMet in LegRunService).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWslLegsAskMeetingAnUntoldPlaceHere_IsAnsweredAsThePlace_ItsLineKept(bool heard)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8 });
        var loader = new RepositoryMeetingAPlace(HostDoubles.Loader(config, temp.Path, temp.Path), untold, asItStops: !heard);
        ShardsLet? let = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);

                // From here on, the slot this machine holds for the leg's program meets the place: at once where its answer
                // reaches the process, else only as the process says it asks no more.
                loader.Meets = true;
                host.Say(new ShardsNote("build", 1, AskingHost.Agent, "build").Write());

                if (heard)
                {
                    (_, let) = await host.AnswerAsync(token);
                }
                else
                {
                    host.Ended("build");
                    await loader.Met.WaitAsync(TestBound.Hang, token);
                }

                loader.Meets = false;
                host.Ended("build");
            }),
            loader: loader);

        if (heard)
        {
            Assert.Equal((HarnessExit.Success, new ShardsLet(Untold: UntoldPlace.Of(untold))), (outcome.ExitCode, let));
            return;
        }

        Assert.Null(let);
        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains(KnownCauses.Refusal(untold).Message, outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A place this machine met for an ask of a WSL leg's process whose answer reached nobody - the process asked no more as it
    /// was met - is said beside whatever else ends the leg dispatched, never dropped for it: a failure another ask of the leg
    /// met holding what it asked for - this machine's settings file stopped reading - ends the run in its own code (12), as a
    /// refusal of the run a place is met beside keeps it (KnownCauses.BesideFailure), the failure's words first and the
    /// place said after them (DispatchedShards.ThrowIfFailed); and a stop of the run as the leg's run there ends stops it, what
    /// the asks met said after the stop's words, the failure, where there was one, then the place (DispatchedShards.Beside,
    /// read by LegRunService on the leg's run's every way out). The stopped run's document says the refusal apart from the stop
    /// too, in the code it would have ended the run in by itself, and the legs the stop left without a line are named beneath the
    /// text's lines and in the document alike: the other leg still at work, and the dispatched one where a failure ended it. Red
    /// where the other end alone ends the run, the place or the failure said nowhere, where the refusal ends the stopped run in
    /// its own code, and where the text or the document leaves out the legs left.
    /// </summary>
    [Theory]
    [InlineData("ask")]
    [InlineData("stop")]
    [InlineData("both")]
    public async Task APlaceWhoseAnswerReachedNobody_IsSaidBesideWhateverElseEndsTheDispatchedLeg(string other)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var failure = new HarnessException(HarnessExit.ConfigInvalid, "this machine's settings file could not be read.");
        var stops = other != "ask";

        // A stopped run has a leg of this machine's beside the dispatched one, at work until the stop ends it.
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = stops ? 2 : 1, Processes = 8 }, alsoHere: stops);
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loader = new RepositoryMeetingAPlace(HostDoubles.Loader(config, temp.Path, temp.Path), untold, asItStops: true);
        LegRunResult? reached = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);

                if (stops)
                {
                    await working.Task.WaitAsync(TestBound.Hang, token);
                }

                // The first ask meets the place only as the process says it asks no more: its answer reaches nobody.
                loader.Meets = true;
                host.Say(new ShardsNote("build", 1, AskingHost.Agent, "build").Write());
                host.Ended("build");
                await loader.Met.WaitAsync(TestBound.Hang, token);
                loader.Meets = false;

                if (other == "stop")
                {
                    // Then the run is stopped as the leg's run there ends.
                    await stop.CancelAsync();
                    return;
                }

                // Then another ask meets a failure holding what it asks for.
                loader.Fails = failure;
                host.Say(new ShardsNote("test", 1, AskingHost.Agent, "test").Write());
                _ = await host.AnswerAsync(token);
                loader.Fails = null;
                host.Ended("test");

                if (other == "both")
                {
                    await stop.CancelAsync();
                }
            }),
            workAsync: async (_, stopped) =>
            {
                working.SetResult();
                await Task.Delay(Timeout.Infinite, stopped);
                throw new InvalidOperationException("the leg here went on past the stop");
            },
            loader: loader,
            cancellationToken: stop.Token,
            reached: result => reached = result);

        Assert.Equal(other == "ask" ? failure.ExitCode : HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Contains(
            other == "stop" ? KnownCauses.Refusal(untold).Message : KnownCauses.Then(failure.Message, KnownCauses.Refusal(untold).Message),
            outcome.Message,
            StringComparison.Ordinal);
        Assert.Equal(
            other switch { "ask" => null, "stop" => HarnessExit.Refused, _ => (int?)failure.ExitCode },
            LedgerDocument.Read(Assert.Single(outcome.Data))!.MetBesideTheStop?.ExitCode);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        string[] left = other switch { "ask" => [], "stop" => ["native"], _ => ["remote", "native"] };

        Assert.Equal(left, document.RootElement.GetProperty("unfinished").EnumerateArray().Select(leg => leg.GetString()));
        Assert.Equal(
            stops ? [$"left unfinished: {string.Join(", ", left)}"] : [],
            reached!.Details.Where(line => line.StartsWith("left unfinished", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A leg run in a WSL distribution for the machine it runs on, answered by that machine a place the walk could not see past
    /// for an ask of its - a heavy program's slot, or how many of its shards may run - meets it as its own ask would: kept with
    /// the leg's slot asks, so its set-up's heavy down command asks that machine nothing after it and runs without a slot, said
    /// naming the place, and the run ends refused naming it. Red where the answer's place is read as a refusal or not raised
    /// (ShardsLet.Read, ShardsNote.AskAsync), or where the shards' grant is asked apart from the leg's one keeper of the place
    /// (UnansweredSlots.GrantShards in LegRunService): the down command asks again.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWslLegAnsweredAPlace_MeetsItAsItsOwnAskWould_NoDownLineAskingAfterIt(bool shards)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Run,
            Nonce = "nonce",
            AsksForSlots = true,
            AsksForShards = true,
            ShardsAtOnce = 3,
        }));
        var dispatcher = new PlaceAtEachAsk(origin, untold);
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        CommandOutcome outcome;

        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };

        using (var notes = new EventHarnessOutput(dispatcher, OperationId.New()))
        {
            outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, ["native"], Here: HostId.Wsl("Ubuntu"))
                {
                    Workload = SetUpWorkload("a") with { SetUp = true },
                    Split = shards ? new ShardSplit(4) : null,
                },
                origin: origin,
                asks: new HostAsks(origin, new HostNotes(origin, notes), harness.Identity, TimeProvider.System),
                workAsync: async (work, stopped) =>
                {
                    if (shards)
                    {
                        (await work.GrantShards!(2, stopped)).Dispose();
                    }
                    else
                    {
                        (await work.AdmitUnit(UnitAdmission.HeavyProgram("compile"), stopped))?.Dispose();
                    }

                    return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
                },
                setUps: SetUpsFor(harness, state, phases: seen).SetUps);
        }

        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains(KnownCauses.Refusal(untold).Message, outcome.Message, StringComparison.Ordinal);
        Assert.Equal([shards ? 2 : 1], dispatcher.Asked.Select(ask => ask.Shards));
        Assert.Equal(["dotnet --info", "dotnet build"], seen.Seen.Select(each => each.Program));
        Assert.Contains(
            $"set-up 'a' down command [\"dotnet\", \"build\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}",
            said,
            StringComparison.Ordinal);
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
    /// A set-up's command whose program builds or runs tests holds one of its machine's process slots for exactly its run,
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
            HeavySetUp(harness, SetUpLine.Of("dotnet", "build")),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([("dotnet build", "native/set-up a up"), ("dotnet --info", string.Empty)], seen.Seen);
        Assert.Equal([("a", "brought-up", "brought-down")], SetUpFacts(outcome));
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// A set-up's command whose own env assigns a variable that chooses what runs and hands code (GIT_SSH_COMMAND naming
    /// ssh) holds one of its machine's process slots for its run, its program heavy by its name; one whose own env hands
    /// none (naming plink) asks for none, and the leg's environment is the machine's, never read so. Red where the command's
    /// own env is passed over, or the leg's read as its own (LegSetUps.Place, CommandPlace.Assigned).
    /// </summary>
    [Fact]
    public async Task ASetUpsLineGivenAVariableThatHandsCode_HoldsAProcessSlot()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));

        static SetUpLine Line(string verb, string ssh) => SetUpLine.Everywhere(SetUpSequence.InOrder(
            [new SetUpCommand { Command = ["git", verb], Env = { ["GIT_SSH_COMMAND"] = ssh } }]));

        var config = HeavySetUp(harness, Line("fetch", "ssh -i key"), down: Line("status", "plink"));

        config.Tools.Add(new ToolConfig { Name = "git" });
        config.Hosts.Local!.Env["GIT_EXTERNAL_DIFF"] = "bash -c x";

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([("git fetch", "native/set-up a up"), ("git status", string.Empty)], seen.Seen);
        Assert.Equal([("a", "brought-up", "brought-down")], SetUpFacts(outcome));
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// A set-up's command is read for what it runs in the environment the runner it starts by gives its process
    /// (LegSetUps.Sees, IProcessRunner.Sees): a pnpm run whose own env sets pnpm's check off, its process inheriting the
    /// check's other variable set to install, runs the project's install first, whose postinstall builds - so it holds one of
    /// its machine's process slots for its run - where the system tells the two names apart; where it takes them for one, the
    /// line's own value is what its process holds, and none is asked for. One whose process inherits the check set to warn,
    /// its own env saying nothing of it, installs nothing on any system, and asks for none. Red where the line is read in the
    /// environment it is given alone, or as another start than its runner's would give it (LegSetUps.Place).
    /// </summary>
    /// <param name="own">What the line's own env sets pnpm's check to, or <see langword="null"/>.</param>
    /// <param name="inherited">What its process inherits the check's other variable set to.</param>
    [Theory]
    [InlineData("false", "install")]
    [InlineData(null, "warn")]
    public async Task ASetUpsLine_IsReadInTheEnvironmentItsRunnerGivesIt(string? own, string inherited)
    {
        var installs = own is not null && EnvironmentVariables.NamesOnNamed(new HostPlatform().PlatformKey) == StringComparison.Ordinal;
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));
        var config = HeavySetUp(harness, SetUpLine.Everywhere(SetUpSequence.InOrder(
            [new SetUpCommand { Command = ["pnpm", "run", "up"], Env = own is null ? new() : new() { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = own } }])));

        config.Tools.Add(new ToolConfig { Name = "pnpm" });
        temp.WriteFile("package.json", """{ "scripts": { "up": "echo up", "postinstall": "dotnet build" } }""");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state, phases: new Inheriting(seen, "pnpm_config_verify_deps_before_run", inherited)).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([("pnpm run up", installs ? "native/set-up a up" : string.Empty), ("dotnet --info", string.Empty)], seen.Seen);
        Assert.Equal([("a", "brought-up", "brought-down")], SetUpFacts(outcome));
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// A set-up's up command its machine gives no process slot in the time its rule allows never starts: the leg is not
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
            HeavySetUp(harness, SetUpLine.Of("dotnet", "build"), new AdmissionSettings { HeavyLegs = 1, Processes = 1, MaxWaitMinutes = 1 }),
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
        Assert.StartsWith("set-up 'a' did not come up: [\"dotnet\", \"build\"] was not let start: not admitted after ", detail, StringComparison.Ordinal);
        Assert.Contains("waiting for one of this machine's 1 process slot(s), held by ", detail, StringComparison.Ordinal);
        Assert.False(ran);
        Assert.Empty(seen.Seen);
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A set-up's up command heavy by its package manager's name, for its project's package.json is there but does not read,
    /// says why after its slot's wait on its leg's line, and its leg's --json detail, not admitted, ends with it: the file,
    /// and what its parse said. Red where why is not carried from the reading to the slot asked (HeavyCommands.SlotOf,
    /// LegRunService's ask) or not said (LegAdmission).
    /// </summary>
    [Fact]
    public async Task ASetUpsUpLineHeavyForAProjectFileThatDoesNotRead_SaysWhyAsItWaits_AndAsItIsRefused()
    {
        const string Text = """{ "scripts": """;
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var sink = new RecordingSink();
        var parse = Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode(Text)).Message.TrimEnd('.');
        var why = $"'npm' is heavy by its name, for '{Path.Combine(temp.Path, "package.json")}' is there but does not read: {parse}";
        CommandOutcome outcome;

        temp.WriteFile("package.json", Text);
        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "other/s1of1", slots: 1));

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            outcome = await OutcomeAsync(
                temp,
                harness,
                HeavySetUp(harness, SetUpLine.Of("npm", "test"), new AdmissionSettings { HeavyLegs = 1, Processes = 1, MaxWaitMinutes = 1 }),
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
                setUps: SetUpsFor(harness, state, phases: new ProgramsSeen(() => string.Empty)).SetUps,
                output: output);
        }

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("not-admitted", leg.GetProperty("verdict").GetString());
        Assert.EndsWith($"; {why}", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Contains(
            sink.Seen.OfType<LegProgressed>().Where(@event => @event.Leg == "native").Select(@event => @event.Message),
            message => message.StartsWith("set-up a up: waits for one of this machine's 1 process slot(s)", StringComparison.Ordinal)
                && message.EndsWith($"; {why}", StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg stopped while its set-up's up command waits for a process slot brought nothing up: no line of it starts - its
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
            HeavySetUp(harness, SetUpLine.Of("dotnet", "build"), new AdmissionSettings { HeavyLegs = 1, Processes = 1 }),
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
    /// A place the walk could not see past, met bringing one set-up down - its second down command's slot asked where the
    /// machine's records lead past one - never leaves another up: that set-up is said not brought down as any other cause of
    /// a command's is said - the command it stopped, naming the place, the one before it having run and the one after it not
    /// run - every other still comes down, its heavy down command run without asking those records again, saying so, and the
    /// place is answered once all are let go, the leg's line kept and the run then refused naming it (LegSetUps' RunAsync and
    /// LetGoAsync, UnansweredSlots, LegEntry.WithRefusalMet). Red where the place ends the letting go part way, where the record
    /// says only the place, where the other set-up's down command asks the records again and stays up, or where the place is
    /// lost or raised in the line's place.
    /// </summary>
    [Fact]
    public async Task ADownLineMeetingAnUntoldPlace_LeavesNoOtherSetUpUp()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var progress = new List<string>();
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Of("dotnet", "--info"),
            Down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--list-sdks")])),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            progress.Add,
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }),
            new UnansweredSlots((unit, _) => unit.Waits ? Task.FromResult<Admission?>(null) : throw untold),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(untold).Message, untold),
            (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"[\"dotnet\", \"build\"] could not run: where {untold.Leads}; [\"dotnet\", \"--list-sdks\"] was not run"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version", "dotnet build"], seen.Seen.Select(each => each.Program));
        Assert.Contains(
            $"set-up 'a' down command [\"dotnet\", \"build\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}",
            progress);
    }

    /// <summary>
    /// A place the walk could not see past, met as a leg's set-ups are let go while the leg's own end was already ending it,
    /// never hides that end: the leg ends in its own words, the place said beside them and carried, refused (13) as a place
    /// among what was raised together makes it (KnownCauses.BesideFailure, KnownCauses.MeaningAmong), the end kept as it was
    /// raised. Red where the place is raised in the end's place (LegSetUps.AroundAsync).
    /// </summary>
    [Fact]
    public async Task ADownLineMeetingAnUntoldPlace_AsTheLegEnds_KeepsTheLegsOwnEnd()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var ending = new HarnessException(HarnessExit.CommandFailed, "the leg's own end.");
        var leg = NativeLeg(harness, config, temp);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => SetUpsFor(harness, state, phases: new ProgramsSeen(() => string.Empty)).SetUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            _ => { },
            _ => throw ending,
            new UnansweredSlots((unit, _) => unit.Waits ? Task.FromResult<Admission?>(null) : throw untold),
            null,
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"the leg's own end. Then, met beside it: {KnownCauses.Refusal(untold).Message}"),
            (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);
        Assert.Equal(new KnownCauses.EndBeside(ending, untold), KnownCauses.KeptBeside(raised));
    }

    /// <summary>
    /// A place the walk could not see past, met as a leg's set-ups are let go after the leg came to a line of its own - its
    /// work's own verdict - never loses that line: the line is the leg's, as it came, and the place ends the run once it is
    /// recorded (LegEntry.EndsTheRun), refused naming it. Red where the place is raised in the line's place
    /// (LegSetUps.AroundAsync, LegEntry.WithRefusalMet).
    /// </summary>
    [Fact]
    public async Task ADownLineMeetingAnUntoldPlace_AfterTheLegsOwnLine_KeepsThatLine()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var line = new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Detail = "the leg's own verdict" };
        var leg = NativeLeg(harness, config, temp);

        var entry = await SetUpsFor(harness, state, phases: new ProgramsSeen(() => string.Empty)).SetUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            _ => { },
            _ => Task.FromResult(line),
            new UnansweredSlots((unit, _) => unit.Waits ? Task.FromResult<Admission?>(null) : throw untold),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Failed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(untold).Message, untold),
            (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold));
    }

    /// <summary>
    /// A set-up that did not come up - its up command not started, or not let start for want of a process slot - leaves
    /// the leg the line it came to, and a place the walk could not see past met bringing the set-up before it down never
    /// loses that line: the line is the leg's, its verdict and words as they came, and the place ends the run once it is
    /// recorded, refused naming it (LegSetUps.AroundAsync, LegEntry.WithRefusalMet). Red where the place is raised in the
    /// line's place, or lost.
    /// </summary>
    [Theory]
    [InlineData("failed")]
    [InlineData("not-admitted")]
    public async Task ADownLineMeetingAnUntoldPlace_AfterASetUpThatDidNotComeUp_KeepsThatSetUpsLine(string came)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var refused = new ProcessSlotRefusedException("native", "set-up b up", "not admitted after 1 minute(s)");
        var seen = new ProgramsSeen(
            () => string.Empty,
            program => program == "dotnet test" ? throw new ProgramStartException("dotnet", "the program was not found.") : (ProcessResult?)null);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "test"), Down = SetUpLine.Of("dotnet", "--info") };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }),
            new UnansweredSlots((unit, _) => unit.Waits
                ? came == "not-admitted" ? throw refused : Task.FromResult<Admission?>(null)
                : throw untold),
            null,
            TestContext.Current.CancellationToken);
        var why = came == "not-admitted"
            ? "[\"dotnet\", \"test\"] was not let start: not admitted after 1 minute(s)"
            : "[\"dotnet\", \"test\"] could not start: the program was not found.";
        IReadOnlyList<string> started = came == "not-admitted" ? ["dotnet --info"] : ["dotnet --info", "dotnet test"];

        Assert.Equal(
            (came == "not-admitted" ? LegVerdict.NotAdmitted : LegVerdict.Failed, $"set-up 'b' did not come up: {why}"),
            (entry.Verdict, entry.Detail));
        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(untold).Message, untold),
            (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold));
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.Failed, $"[\"dotnet\", \"build\"] could not run: where {untold.Leads}"),
                ("b", SetUpFact.Failed, null, why),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(started, seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// A failure no command of a set-up handles, met bringing it down - its down command's run raising what nothing reads as
    /// a cause - never leaves another set-up up, nor any hold held: that set-up is said not brought down, what kept it
    /// from being let go said in its record and on the leg's line, its hold still let go; every other set-up still comes
    /// down; and, a defect of this tool's, it is raised as it came once every one is, in the place of the line the leg
    /// came to, for a defect is never hidden behind a line that passed (LegSetUps.LetGoAsync, LegSetUps.AroundAsync). Red
    /// where the failure ends the letting go part way - the set-up before it left up and held - or is dropped for the leg's line.
    /// </summary>
    [Fact]
    public async Task ADownLineMeetingAFailureNothingHandles_LeavesNoOtherSetUpUp_NorAnyHold_AndIsRaisedOnceAllAreLetGo()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var defect = new InvalidOperationException("the phase's log was disposed.");
        var seen = new ProgramsSeen(() => string.Empty, program => program == "dotnet --version" ? throw defect : (ProcessResult?)null);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();
        var progress = new List<string>();
        var said = KnownCauses.Meaning(defect).Message.TrimEnd('.');

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Of("dotnet", "--info"),
            Down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--list-sdks")])),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            progress.Add,
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken));

        Assert.Same(defect, raised);
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"it could not be let go: {said}"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version", "dotnet --info"], seen.Seen.Select(each => each.Program));
        Assert.Contains($"set-up 'b' could not be let go: {said}; what it brought up may still run - {SetUpFact.Remedy("b", null)}", progress);
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// A failure no command of a set-up handles, met bringing it down while the leg's own end was already ending it, never
    /// hides that end nor leaves another set-up up: every set-up is still let go, and the end is kept as it was raised, what
    /// was met beside it (KnownCauses.BesideFailure), for the leg's verdict to be read from that end alone. Red where the
    /// failure ends the letting go part way, or is raised in the end's place.
    /// </summary>
    [Fact]
    public async Task ADownLineMeetingAFailureNothingHandles_AsTheLegEnds_KeepsTheLegsOwnEnd_EverySetUpLetGo()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var defect = new InvalidOperationException("the phase's log was disposed.");
        var ending = new HarnessException(HarnessExit.CommandFailed, "the leg's own end.");
        var seen = new ProgramsSeen(() => string.Empty, program => program == "dotnet --version" ? throw defect : (ProcessResult?)null);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "--version") };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            _ => { },
            _ => throw ending,
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken));

        Assert.Equal(new KnownCauses.EndBeside(ending, defect), KnownCauses.KeptBeside(raised));
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version", "dotnet --info"], seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// The place an up command met and what letting the set-ups go met are two facts, each said: b's second up command
    /// meeting a place ends the leg, and what is met as its set-ups are let go - a failure of a's down command nothing
    /// handles, a second place b's hold leads past, a line that cannot be told - is kept beside that place, which is kept as
    /// it was raised; where letting them go met nothing, the place is raised as it came (LegSetUps.AroundAsync,
    /// LegSetUps.RunAsync). Red where the up command's place is kept again as what letting go met: the first of the two
    /// places the letting go answers, so whatever else it met is lost.
    /// </summary>
    [Theory]
    [InlineData("a's down command")]
    [InlineData("b's hold")]
    [InlineData("a line")]
    [InlineData("nothing")]
    public async Task WhatLettingGoMet_IsSaidBesideThePlaceAnUpCommandMet(string met)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = state.Combine("setups.json");
        var place = new UntoldPathException(state.Combine("program"), state.Path, UntoldPast.Why);
        var second = new UntoldPathException(record, state.Path, UntoldPast.Why);
        var defect = new InvalidOperationException("the phase's log was disposed.");
        var unwritable = new IOException("There is not enough space on the disk.");
        var files = new RecordUntold(harness.FileSystem, record, second);
        var seen = new ProgramsSeen(() => string.Empty, program =>
        {
            switch (program)
            {
                case "dotnet --list-sdks":
                    throw place;
                case "dotnet --info" when met == "a's down command":
                    throw defect;
                case "dotnet --version" when met == "b's hold":
                    files.Arm();
                    break;
            }

            return null;
        });
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--list-runtimes"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--list-runtimes"), SetUpCommand.Of("dotnet", "--list-sdks")])),
            Down = SetUpLine.Of("dotnet", "--version"),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen, holdsFiles: files);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                if (met == "a line" && line == "bringing set-up 'a' down")
                {
                    throw unwritable;
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken));
        Exception? beside = met switch
        {
            "a's down command" => defect,
            "b's hold" => second,
            "a line" => unwritable,
            _ => null,
        };

        if (beside is null)
        {
            Assert.Same(place, raised);
        }
        else
        {
            Assert.Equal(new KnownCauses.EndBeside(place, beside), KnownCauses.KeptBeside(raised));
        }

        Assert.Equal(
            [("a", SetUpFact.BroughtUp, met == "a's down command" ? SetUpFact.Failed : SetUpFact.BroughtDown), ("b", SetUpFact.Failed, SetUpFact.BroughtDown)],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down)));
        Assert.StartsWith($"[\"dotnet\", \"--list-sdks\"] could not run: where {place.Leads}", facts[1].Detail, StringComparison.Ordinal);
        Assert.Equal(
            ["dotnet --list-runtimes", "dotnet --list-runtimes", "dotnet --list-sdks", "dotnet --version", "dotnet --info"],
            seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// What letting a leg's set-ups go met is answered with its first place before any other failure, whichever was met
    /// first: set-up b, let go first, saying a line the leg's output will not take, and set-up a after it a place the walk
    /// could not see past - its heavy down command's slot asked where the machine's records lead past one - leave the leg's
    /// line as it came and end the run refused naming the place, each set-up's record saying what it met
    /// (LegSetUps.LettingGo.Keep, LettingGo.Ended). Red where the first thing met is answered: the place lost, and the run
    /// not refused.
    /// </summary>
    [Fact]
    public async Task APlaceMetLettingGo_IsAnsweredBeforeAFailureMetBeforeIt_TheLegsLineKept()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "--version") };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                if (line == "bringing set-up 'b' down")
                {
                    throw unwritable;
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((unit, _) => unit.Waits ? Task.FromResult<Admission?>(null) : throw untold),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(untold).Message, untold),
            (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold));
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.Failed, $"[\"dotnet\", \"build\"] could not run: where {untold.Leads}"),
                (
                    "b",
                    SetUpFact.BroughtUp,
                    SetUpFact.BroughtDown,
                    "a line its letting go said could not be told: 'bringing set-up 'b' down' (There is not enough space on the disk)"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version"], seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// A place the walk could not see past, met letting go of a set-up's hold - the holds' record read past one - never ends
    /// the letting go part way: that set-up, brought down, says in its record what kept its hold from being let go, every
    /// other set-up still comes down and every hold is let go. And of two places met so, the first is answered first -
    /// set-up b's, let go first, before the one set-up a's heavy down command met after it, said beside it - the leg's line
    /// kept and the run refused naming the first (LegSetUps.LetGoAsync, LettingGo.Keep, BringingDown.Met). Red where the
    /// hold's failure ends the letting go, set-up a left up and held, or where the later place is answered first, or lost.
    /// </summary>
    [Fact]
    public async Task APlaceMetLettingGoOfAHold_LeavesNoOtherSetUpUp_AndTheFirstPlaceIsAnswered()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = state.Combine("setups.json");
        var first = new UntoldPathException(record, state.Path, UntoldPast.Why);
        var second = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var files = new RecordUntold(harness.FileSystem, record, first);
        var seen = new ProgramsSeen(() => string.Empty, program =>
        {
            // Set-up b's down command run: the next look at the holds' record - letting go of b's hold - meets the place.
            if (program == "dotnet --version")
            {
                files.Arm();
            }

            return null;
        });
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var progress = new List<string>();
        var said = KnownCauses.Meaning(first).Message.TrimEnd('.');

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "--version") };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen, holdsFiles: files);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            progress.Add,
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((unit, _) => unit.Waits ? Task.FromResult<Admission?>(null) : throw second),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            (HarnessExit.Refused, $"{KnownCauses.Refusal(first).Message} Then, met beside it: {KnownCauses.Refusal(second).Message}", first),
            (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold));
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.Failed, $"[\"dotnet\", \"build\"] could not run: where {second.Leads}"),
                ("b", SetUpFact.BroughtUp, SetUpFact.BroughtDown, $"it could not be let go: {said}"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Contains($"set-up 'b' could not be let go: {said}", progress);
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version"], seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// What a leg tells the hard stop it may leave up (LeftByAHardStop), read at each program it starts: each set-up from its
    /// up command's start, or from the joining of it, until it is down or left to the other legs that use it, each with its
    /// values and the down command that brings it down - one whose down command is running still among them, and one that did
    /// not come down until the leg has let every one go; nothing before or after. Red where one is missing, or is told past
    /// its coming down.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachSetUpALegHasUp_IsToldTheHardStop_UntilItIsDownOrAnotherLegs(bool joined)
    {
        const string A = "leg 'native' may leave set-up 'a' up - 'dssharness down a', run in the tree the leg worked in, brings it down";
        const string B = "leg 'native' may leave set-up 'b' (profile=ci) up - 'dssharness down b --input profile=ci', run in the tree the leg worked in, brings it down";

        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var hardStop = new LeftByAHardStop();
        var harness = new HarnessFactory();
        var told = new List<string>();
        var seen = new ProgramsSeen(() => string.Empty, program =>
        {
            told.AddRange([$"> {program}", .. hardStop.Lines]);

            // Set-up b does not come down: it may still run, and is told until the leg has let a go as well.
            return program == "dotnet --list-sdks" ? new ProcessResult(1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) : null;
        });
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--version"), down: SetUpLine.Of("dotnet", "--info"));

        config.SetUp["b"] = new SetUpConfig
        {
            Inputs = { ["profile"] = new SetUpInput() },
            Up = SetUpLine.Of("dotnet", "{profile}"),
            Down = SetUpLine.Of("dotnet", "--list-sdks"),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        if (joined)
        {
            await holds.TakeAsync("b", new Dictionary<string, string> { ["profile"] = "ci" }, temp.Path, "r0", "other", _ => { }, TestContext.Current.CancellationToken);
            holds.Stood("b", temp.Path, "r0", "other");
        }

        Assert.Empty(hardStop.Lines);

        await setUps.AroundAsync(
            config,
            leg,
            ["a", new SetUpUse { Name = "b", With = { ["profile"] = "ci" } }],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            _ => told.AddRange(["> ended", .. hardStop.Lines]),
            _ =>
            {
                told.AddRange(["> work", .. hardStop.Lines]);
                return Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed });
            },
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);

        string[] expected = joined
            ? ["> dotnet --version", A, B, "> work", A, B, "> dotnet --info", A, "> ended"]
            : ["> dotnet --version", A, "> dotnet ci", A, B, "> work", A, B, "> dotnet --list-sdks", A, B, "> dotnet --info", A, B, "> ended", B];

        Assert.Equal(expected, told);
        Assert.Empty(hardStop.Lines);
    }

    /// <summary>
    /// A place the walk could not see past met giving back the process slot a leg's down command held - this machine's slot
    /// records leading past one from then on - is kept by the keeper of the leg's slot asks as an ask's is: the next heavy
    /// down command asks for none and runs, told where the place is, the set-up comes down, its record says what giving the
    /// slot back met, and the run is refused naming the place once (UnansweredSlots, Admission.Telling). Red where giving
    /// the slot back tells that keeper nothing: the next command asks, meets the place, and is not run, its set-up left down
    /// failed.
    /// </summary>
    [Fact]
    public async Task APlaceMetGivingADownCommandsSlotBack_KeepsTheNextHeavyDownCommandFromAsking_AndItRuns()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var place = new UntoldPathException(state.Combine("slots.process.json"), state.Path, UntoldPast.Why);
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(
            harness,
            SetUpLine.Of("dotnet", "--info"),
            down: SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "test")])));
        var facts = new List<SetUpFact>();
        var progress = new List<string>();
        var asked = 0;
        var met = 0;
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        // Each ask meets the place once giving a slot back has: the records lead past it from then on.
        var asks = new UnansweredSlots((_, _) =>
        {
            Interlocked.Increment(ref asked);

            return Volatile.Read(ref met) > 0
                ? throw place
                : Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () =>
                {
                    Interlocked.Increment(ref met);
                    throw place;
                }));
        });

        var entry = await setUps.AroundAsync(
            config,
            NativeLeg(harness, config, temp),
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            progress.Add,
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            asks,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(place).Message, place),
            (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold));
        Assert.Equal(["dotnet --info", "dotnet build", "dotnet test"], seen.Seen.Select(each => each.Program));
        Assert.Equal((1, 1), (asked, met));
        Assert.Same(place, asks.Place);
        Assert.Contains(
            $"set-up 'a' down command [\"dotnet\", \"test\"] runs without one of this machine's process slots: {UnansweredSlots.Said(place)}",
            progress);
        Assert.Equal(
            [("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown,
                $"a line its letting go said could not be told: what giving its process slot back said ({KnownCauses.Words(place).TrimEnd('.')})")],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// A set-up the leg held and never tried - the one named before it did not come up - has a record once letting it go met
    /// something: that it was not tried, its values, and what was met - a place its hold's record leads past, and the line
    /// saying so where that could not be told. Where its letting go met nothing it has none (LegSetUps.Reached,
    /// SetUpFact.NotTried). Red where what letting it go met is said in no record.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ASetUpHeldAndNeverTried_IsRecorded_OnlyWhereLettingItGoMetSomething(bool meets, bool untellable)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = state.Combine("setups.json");
        var place = new UntoldPathException(record, state.Path, UntoldPast.Why);
        var files = new RecordUntold(harness.FileSystem, record, place);
        var seen = new ProgramsSeen(() => string.Empty, program =>
        {
            // Set-up a's up command fails: the next look at the holds' record - letting go of b's hold - meets the place.
            if (program == "dotnet --version")
            {
                if (meets)
                {
                    files.Arm();
                }

                return new ProcessResult(1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
            }

            return null;
        });
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--version"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();
        var said = KnownCauses.Meaning(place).Message.TrimEnd('.');
        var line = $"set-up 'b' could not be let go: {said}";

        config.SetUp["b"] = new SetUpConfig
        {
            Inputs = { ["profile"] = new SetUpInput() },
            Up = SetUpLine.Of("dotnet", "{profile}"),
            Down = SetUpLine.Of("dotnet", "--info"),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen, holdsFiles: files);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a", new SetUpUse { Name = "b", With = { ["profile"] = "ci" } }],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            told =>
            {
                if (untellable && told == line)
                {
                    throw new IOException("There is not enough space on the disk.");
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => throw new InvalidOperationException("the leg's work ran"),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, entry.Verdict);
        Assert.Equal(meets ? place : null, entry.EndsTheRun?.Untold);
        Assert.Equal(["a", .. meets ? new[] { "b" } : []], facts.Select(fact => fact.Name));
        Assert.Equal((SetUpFact.Failed, SetUpFact.BroughtDown), (facts[0].Up, facts[0].Down));
        Assert.Empty(holds.HeldOn("a", temp.Path));

        if (meets)
        {
            var detail = $"it could not be let go: {said}{(untellable ? $"; a line its letting go said could not be told: '{line}' (There is not enough space on the disk)" : string.Empty)}";

            Assert.Equal((SetUpFact.NotTried, null, detail), (facts[1].Up, facts[1].Down, facts[1].Detail));
            Assert.Equal($"set-up 'b' (profile=ci) not tried: {detail}", facts[1].Describe());
        }
    }

    /// <summary>
    /// A line said as a leg's set-ups are let go that cannot be told - the leg's output failing - never ends the letting go
    /// part way, whichever line it is: every set-up is still let go, each down command run and each hold released, the
    /// line said, and why, in the record of the set-up being let go, and the leg's line kept as it came, for a failure that
    /// refuses nothing ends no run (LegSetUps.LettingGo, LegSetUps.LetGoAsync) - but where the line was said of a defect, which
    /// is raised once every set-up is let go, the line's failure beside it (LegSetUps.AroundAsync). Red where the line's
    /// failure leaves the set-up before it up and held, keeps a down command from running, or is said as what kept its set-up
    /// from being let go.
    /// </summary>
    [Theory]
    [InlineData("bringing set-up 'b' down")]
    [InlineData("set-up 'b' down command")]
    [InlineData("set-up 'b' did not come down")]
    [InlineData("set-up 'b' could not be let go")]
    [InlineData("leaving set-up 'b' up")]
    [InlineData("set-up 'b' was not brought down")]
    public async Task ALineOfLettingASetUpGoThatCannotBeTold_LeavesNoSetUpUp_NorAnyHold_AndKeepsTheLegsLine(string untellable)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var defect = new InvalidOperationException("the phase's log was disposed.");
        var seen = new ProgramsSeen(
            () => string.Empty,
            program => (untellable, program) switch
            {
                ("set-up 'b' did not come down", "dotnet --version") => throw new ProgramStartException("dotnet", "the program was not found."),
                ("set-up 'b' could not be let go", "dotnet --version") => throw defect,
                _ => (ProcessResult?)null,
            });
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();
        var progress = new List<string>();

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Of("dotnet", "--info"),
            Down = untellable == "set-up 'b' down command" ? SetUpLine.Of("dotnet", "build") : SetUpLine.Of("dotnet", "--version"),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        // Another leg's, which brought b up and uses it still: this leg joins it, and leaves it up for that leg.
        if (untellable == "leaving set-up 'b' up")
        {
            await holds.TakeAsync("b", new Dictionary<string, string>(), temp.Path, "other-run", "other", _ => { }, TestContext.Current.CancellationToken, new SetUpSharing(temp.Path, MachineWide: false));
            holds.Stood("b", temp.Path, "other-run", "other");
        }

        Task<LegEntry> AroundAsync() => setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                progress.Add(line);

                if (line.StartsWith(untellable, StringComparison.Ordinal))
                {
                    throw unwritable;
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ =>
            {
                // The holds' record no longer reads, so whether another leg still uses a set-up cannot be told.
                if (untellable == "set-up 'b' was not brought down")
                {
                    File.WriteAllText(state.Combine("setups.json"), "{");
                }

                return Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" });
            },
            new UnansweredSlots((unit, _) => unit.Waits
                ? Task.FromResult<Admission?>(null)
                : throw new HarnessException(HarnessExit.CommandFailed, "this machine's slot records could not be read.")),
            null,
            TestContext.Current.CancellationToken);

        if (untellable == "set-up 'b' could not be let go")
        {
            Assert.Equal<Exception>([defect, unwritable], KnownCauses.EachKept(await Assert.ThrowsAsync<AggregateException>(AroundAsync)));
        }
        else
        {
            var entry = await AroundAsync();

            Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
            Assert.Null(entry.EndsTheRun);
        }

        var untold = $"a line its letting go said could not be told: '{Assert.Single(progress, line => line.StartsWith(untellable, StringComparison.Ordinal))}' (There is not enough space on the disk)";
        var unread = untellable == "set-up 'b' was not brought down"
            ? $"whether another leg still used it could not be read: {Assert.Throws<HarnessException>(() => holds.Leave("a", temp.Path, "run", "native", _ => { })).Message}"
            : null;
        IReadOnlyList<(string, string, string?, string?)> said = untellable switch
        {
            "set-up 'b' did not come down" =>
                [
                    ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                    ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"[\"dotnet\", \"--version\"] could not start: the program was not found; {untold}"),
                ],
            "set-up 'b' could not be let go" =>
                [
                    ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                    ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"it could not be let go: {KnownCauses.Meaning(defect).Message.TrimEnd('.')}; {untold}"),
                ],
            "leaving set-up 'b' up" =>
                [
                    ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                    ("b", SetUpFact.Joined, SetUpFact.LeftUp, untold),
                ],
            "set-up 'b' was not brought down" =>
                [
                    ("a", SetUpFact.BroughtUp, SetUpFact.Failed, unread),
                    ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"{unread!.TrimEnd('.')}; {untold}"),
                ],
            _ =>
                [
                    ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                    ("b", SetUpFact.BroughtUp, SetUpFact.BroughtDown, untold),
                ],
        };
        IReadOnlyList<string> ran = untellable switch
        {
            "set-up 'b' down command" => ["dotnet --info", "dotnet --info", "dotnet build", "dotnet --info"],
            "leaving set-up 'b' up" => ["dotnet --info", "dotnet --info"],
            "set-up 'b' was not brought down" => ["dotnet --info", "dotnet --info"],
            _ => ["dotnet --info", "dotnet --info", "dotnet --version", "dotnet --info"],
        };

        Assert.Equal(said, facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(ran, seen.Seen.Select(each => each.Program));
        Assert.Single(progress, line => line.StartsWith(untellable, StringComparison.Ordinal));

        // Where the record no longer reads, no hold can be read back from it.
        if (unread is null)
        {
            IReadOnlyList<string> others = untellable == "leaving set-up 'b' up" ? ["other"] : [];

            Assert.Empty(holds.HeldOn("a", temp.Path));
            Assert.Equal(others, holds.HeldOn("b", temp.Path).Select(hold => hold.Leg));
        }
    }

    /// <summary>
    /// A line of letting a set-up go that could not be told for several failures met together - the leg's output and what
    /// kept it, both failing - is said in the set-up's record by what each is, the first first, never in the words of the
    /// defect the type they were raised together as says; the set-up still comes down, its hold let go, and the leg's line
    /// kept. Red where the record reads the type (LegSetUps.Why, KnownCauses.Words).
    /// </summary>
    [Fact]
    public async Task ALineOfLettingGoUntoldForSeveralFailures_IsSaidInTheSetUpsRecordByWhatEachIs()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var both = KnownCauses.BesideFailure(new IOException("There is not enough space on the disk."), new IOException("the console has gone"));
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();
        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                if (line == "bringing set-up 'a' down")
                {
                    throw both;
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);
        IReadOnlyList<(string, string, string?, string?)> said =
        [
            ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, "a line its letting go said could not be told: 'bringing set-up 'a' down' "
                + "(There is not enough space on the disk. Then, met beside it: the console has gone)"),
        ];

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Null(entry.EndsTheRun);
        Assert.Equal(said, facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --info"], seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// Every line of letting a set-up go that cannot be told is said in its record, in the order tried and each with why it
    /// could not be - a failure of the output's files in its own words - and what each other set-up's letting go could not
    /// tell in that one's (LegSetUps.LettingGo.Ended); and all of them, a defect among them, are raised together once every
    /// set-up is let go, in the order met (LegSetUps.AroundAsync). Red where a line after the first is dropped, or any is said
    /// without why, or without which line it is.
    /// </summary>
    [Fact]
    public async Task EveryLineOfLettingASetUpGoThatCannotBeTold_IsSaidInItsRecord_InOrder_WithWhy()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(
            () => string.Empty,
            program => program == "dotnet --version" ? new ProcessResult(1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) : null);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();
        var lost = new List<string>();
        var whys = new List<Exception>();

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "--version") };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, _) = SetUpsFor(harness, state, phases: seen);

        var raised = await Assert.ThrowsAsync<AggregateException>(() => setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                if (line.Contains(" down", StringComparison.Ordinal))
                {
                    lost.Add(line);
                    whys.Add(lost.Count == 1 ? new IOException("There is not enough space on the disk.") : new InvalidOperationException("the output was closed."));
                    throw whys[^1];
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken));

        var cause = $"[\"dotnet\", \"--version\"] exited 1; its log is '{PhaseLogs.NameFor("set-up b down")}{PhaseLogs.Extension}' among the leg's records";
        var stays = $"set-up 'b' did not come down: {cause}; what it brought up may still run - {SetUpFact.Remedy("b", null)}";

        Assert.Equal(whys, KnownCauses.EachKept(raised));
        Assert.Equal(["bringing set-up 'b' down", stays, "bringing set-up 'a' down"], lost);
        Assert.Equal(
            [
                (
                    "a",
                    SetUpFact.BroughtDown,
                    "a line its letting go said could not be told: 'bringing set-up 'a' down' (Unexpected InvalidOperationException: the output was closed)"),
                (
                    "b",
                    SetUpFact.Failed,
                    $"{cause}; lines its letting go said could not be told: 'bringing set-up 'b' down' (There is not enough space on the disk), "
                        + $"'{stays}' (Unexpected InvalidOperationException: the output was closed)"),
            ],
            facts.Select(fact => (fact.Name, fact.Down, fact.Detail)));
    }

    /// <summary>
    /// What a down command's run says beside its log that cannot be told - a line it prints, echoed where verbose, the
    /// output failing - is never the command's failure: it passes, the down command after it runs, every other set-up comes
    /// down, every hold is let go, its log keeps each line it printed, and the set-up's record says a line could not be told
    /// (PhaseRequest.Unsaid, LegSetUps.LettingGo.Unsaid). Red where the echo's failure ends the command: the set-up said not
    /// brought down, its second command never run.
    /// </summary>
    [Fact]
    public async Task ALineADownCommandPrintsThatCannotBeTold_KeepsNoDownCommandFromRunning_AndIsSaidInItsSetUpsRecord()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(new HarnessFactory(verbose: true).Output, line => line == "stopping", unwritable);
        var seen = new ProgramsSeen(() => string.Empty) { Prints = program => program == "dotnet --version" ? ["stopping", "stopped"] : [] };
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();
        var runId = RunId.New();

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Of("dotnet", "--info"),
            Down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--list-sdks")])),
        };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen, phasesOutput: output);

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            runId,
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Null(entry.EndsTheRun);
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                (
                    "b",
                    SetUpFact.BroughtUp,
                    SetUpFact.BroughtDown,
                    "a line its letting go said could not be told: line 1 of what 'set-up b down (1/2)' printed, echoed no further, each line in its log "
                        + $"'{PhaseLogs.NameFor(PhaseLogs.Numbered("set-up b down", 0, 2))}{PhaseLogs.Extension}' (There is not enough space on the disk)"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version", "dotnet --list-sdks", "dotnet --info"], seen.Seen.Select(each => each.Program));
        Assert.Equal(["stopping"], output.Untold);

        var log = await File.ReadAllLinesAsync(
            new LegRecords(temp.Combine("run"), "native").PhaseLog(PhaseLogs.NameFor(PhaseLogs.Numbered("set-up b down", 0, 2))),
            TestContext.Current.CancellationToken);

        Assert.Equal(["stopping", "stopped"], log[^3..^1]);
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// A wait deep below a down command - for a child's output to end, for another process's change of a machine-wide
    /// record - is told, while set-ups are let go, through their one keeper, never through the session's own teller: where
    /// the output fails, the wait goes on to its end, the command and the one after it run, the set-up comes down, and its
    /// record says the line that could not be told, with why (LetGoAsync's teller, LegSetUps.LettingGo.Tell). Red where the
    /// session's teller is the one told: what it raises ends the down command, and its set-up stays up.
    /// </summary>
    [Fact]
    public async Task AWaitBelowADownCommandThatCannotBeTold_KeepsNoDownCommandFromRunning_AndIsSaidInItsSetUpsRecord()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var waits = new WaitTold("the output of 'dotnet' to end", TimeSpan.Zero, null, null);
        var seen = new ProgramsSeen(() => string.Empty)
        {
            Prints = program =>
            {
                if (program == "dotnet --version")
                {
                    Waits.Told(waits);
                }

                return [];
            },
        };
        var config = HeavySetUp(
            harness,
            SetUpLine.Of("dotnet", "--info"),
            down: SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--list-sdks")])));
        var facts = new List<SetUpFact>();
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);
        LegEntry entry;

        using (Waits.TellingTo(_ => throw unwritable))
        {
            entry = await setUps.AroundAsync(
                config,
                NativeLeg(harness, config, temp),
                ["a"],
                RunId.New(),
                temp.Combine("run"),
                temp.Path,
                line => _ = line == waits.Line() ? throw unwritable : line,
                (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
                facts.AddRange,
                _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
                new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
                null,
                TestContext.Current.CancellationToken);
        }

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Equal(["dotnet --info", "dotnet --version", "dotnet --list-sdks"], seen.Seen.Select(each => each.Program));
        Assert.Equal(
            [("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, $"a line its letting go said could not be told: '{waits.Line()}' (There is not enough space on the disk)")],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// A down command whose log cannot be written - on a disk its run filled, the log not opening at all, taking no line
    /// after one, or written whole and failing as it is closed alone - runs to its end all the same, and the down command after it, its set-up brought down, every hold let go
    /// and the leg's verdict its own: the set-up's record says what each log does not hold, with why (PhaseRequest.Unsaid,
    /// LegSetUps.LettingGo.Unsaid). Red where the log's failure is the command's: neither command run, or the second left
    /// unrun after a first said not to have, and the set-up left up.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(4, false)]
    [InlineData(null, true)]
    public async Task ADownCommandWhoseLogCannotBeWritten_RunsAllTheSame_AsEachAfterItDoes(int? writes, bool unclosed)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var full = new IOException("There is not enough space on the disk.");
        var files = new UnwritableFiles(harness.FileSystem, path => Path.GetFileName(path).StartsWith(PhaseLogs.NameFor("set-up b down"), StringComparison.Ordinal) && path.EndsWith(PhaseLogs.Extension, StringComparison.Ordinal), full, writes, unclosed: unclosed);
        var seen = new ProgramsSeen(() => string.Empty) { Prints = program => program == "dotnet --version" ? ["stopping", "stopped"] : [] };
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Of("dotnet", "--info"),
            Down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--list-sdks")])),
        };

        var (setUps, holds) = SetUpsFor(harness, state, phases: seen, phasesFiles: files);

        var entry = await setUps.AroundAsync(
            config,
            NativeLeg(harness, config, temp),
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);

        string Unheld(int at, string from) => Lost(at, $"what 'set-up b down ({at}/2)' printed{from}");
        string Lost(int at, string what) => $"{what}, which its log '{PhaseLogs.NameFor(PhaseLogs.Numbered("set-up b down", at - 1, 2))}{PhaseLogs.Extension}' "
            + "does not hold (There is not enough space on the disk)";

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Null(entry.EndsTheRun);
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version", "dotnet --list-sdks", "dotnet --info"], seen.Seen.Select(each => each.Program));
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                (
                    "b",
                    SetUpFact.BroughtUp,
                    SetUpFact.BroughtDown,
                    unclosed ? $"lines its letting go said could not be told: {Lost(1, "how 'set-up b down (1/2)' ended")}, {Lost(2, "how 'set-up b down (2/2)' ended")}"
                        : writes is null ? $"lines its letting go said could not be told: {Unheld(1, string.Empty)}, {Unheld(2, string.Empty)}"
                        : $"a line its letting go said could not be told: {Unheld(1, " from its line 2 on")}"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// The line about a hold let go of for a process that ended, met as a leg lets its own go, is told as every line of the
    /// letting go is: one that cannot be told is said in the set-up's record, and whether the leg is the last to use it is
    /// answered all the same - so it comes down, and its hold is let go (SetUpHolds.Leave). Red where that line is told
    /// elsewhere or its failure is the hold's: whether another leg used the set-up is lost with it, and the set-up left up.
    /// </summary>
    [Fact]
    public async Task AReclaimedHoldsLineThatCannotBeTold_AsALegLetsItsOwnGo_KeepsNoSetUpUp()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var ended = Substitute.For<IProcessIdentity>();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--version"));
        var facts = new List<SetUpFact>();
        var tried = new List<string>();

        ended.CurrentMachine.Returns(Environment.MachineName);
        ended.CurrentId.Returns(int.MaxValue - 1);
        ended.Current.Returns("a-process-that-has-gone");
        ended.IsAlive(Arg.Any<int>(), Arg.Any<string?>()).Returns(true);

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);
        var killed = new SetUpHolds(harness.FileSystem, harness.Output, ended, harness.Platform, () => state.Combine("setups.json"));

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                if (line.StartsWith("Reclaimed ", StringComparison.Ordinal))
                {
                    tried.Add(line);
                    throw unwritable;
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            async stopping =>
            {
                // Another run's leg joins the set-up while this one works, and its process ends without a word.
                Assert.Equal(SetUpTurn.Joined, await killed.TakeAsync("a", new Dictionary<string, string>(), temp.Path, "other-run", "other", _ => { }, stopping, new SetUpSharing(temp.Path, MachineWide: false)));

                return new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" };
            },
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Null(entry.EndsTheRun);
        Assert.StartsWith("Reclaimed set-up 'a' in '", Assert.Single(tried), StringComparison.Ordinal);
        Assert.Equal(
            [("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, $"a line its letting go said could not be told: '{tried[0]}' (There is not enough space on the disk)")],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --version"], seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// The wait for a leg's set-ups to come down, told every five minutes while a down command runs, goes on to its end
    /// where its line cannot be told - the leg's output failing: the leg answers only once every set-up is let go and every
    /// hold released, its line kept as it came and the wait's line said in the record of the set-up being let go as it was
    /// told (LegSetUps.LettingGo). Red where the line's failure ends the wait, and the leg with it, while a set-up is still
    /// coming down.
    /// </summary>
    [Fact]
    public async Task TheWaitForALegsSetUpsToComeDown_WhoseLineCannotBeTold_EndsOnlyOnceEverySetUpIsLetGo()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new TimerClock([Waits.SaidEvery]);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unwritable = new IOException("There is not enough space on the disk.");
        var running = new ProgramRunning("dotnet --version", released.Task);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "--info"));
        var facts = new List<SetUpFact>();

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "--version") };

        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: running, clock: clock);

        var around = setUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            line =>
            {
                if (line.EndsWith(" for native's set-ups to come down", StringComparison.Ordinal))
                {
                    told.TrySetResult();
                    throw unwritable;
                }
            },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Detail = "the leg's own verdict" }),
            new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)),
            null,
            TestContext.Current.CancellationToken);

        // b's down command runs on past the first five minutes of the wait, whose line is then told and fails.
        await clock.WaitingAsync();
        await clock.AdvanceAsync(Waits.SaidEvery);
        await told.Task.WaitAsync(TestContext.Current.CancellationToken);
        released.SetResult();

        var entry = await around;

        Assert.Equal((LegVerdict.Passed, "the leg's own verdict"), (entry.Verdict, entry.Detail));
        Assert.Null(entry.EndsTheRun);
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                ("b", SetUpFact.BroughtUp, SetUpFact.BroughtDown, "a line its letting go said could not be told: 'has waited 5m00s for native's set-ups to come down' (There is not enough space on the disk)"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet --version", "dotnet --info"], running.Seen);
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// A set-up's command stopped is said in its set-up's record in the words a typed up or down says it in - stopped before
    /// its program started, or before it exited once it had (SetUpCauses.Stopped, the one spelling of both): an up command's
    /// stop then stops the leg, the set-up brought down only where its program had started. A down command, which runs to its
    /// end once it starts, is never kept from starting by a slot's ask its run's stop ended: it runs without a slot, told its
    /// run is stopping (UnansweredSlots.FreeSlotAsync), and the set-up is brought down. Red where a leg's set-up says a stop in
    /// words of its own (LegSetUps' RunAsync and UpAndWorkAsync), an up command's stop is said and not raised, or a down
    /// command's ask its run's stop ended keeps it from running.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ASetUpsCommandStopped_IsSaidInItsRecordAsATypedOneSaysIt(bool up, bool started)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var stopped = up ? "dotnet build" : "dotnet test";
        var facts = new List<SetUpFact>();
        var told = new List<string>();
        var seen = new ProgramsSeen(
            () => string.Empty,
            program =>
            {
                // Stopped by its run's stop once its program started, as the process runner ends it.
                if (started && program == stopped)
                {
                    stop.Cancel();
                    throw new ProcessStoppedException(stop.Token);
                }

                return null;
            });
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "build"), down: SetUpLine.Of("dotnet", "test"));
        var leg = NativeLeg(harness, config, temp);

        // Stopped before it started, as it waits for its process slot: an up command by its run's stop; a down command, which
        // waits for none, has the ask it made of the machine ended by its run's stop, which comes as it asks.
        Task<Admission?> Admit(UnitAdmission unit)
        {
            if (!started && unit.Waits == up)
            {
                stop.Cancel();
                return Task.FromCanceled<Admission?>(stop.Token);
            }

            return Task.FromResult<Admission?>(null);
        }

        Task<LegEntry> AroundAsync() => SetUpsFor(harness, state, phases: seen).SetUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            told.Add,
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }),
            new UnansweredSlots((unit, _) => Admit(unit)),
            null,
            stop.Token);

        if (up)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(AroundAsync);
        }
        else
        {
            await AroundAsync();
        }

        var said = $"[\"{stopped.Replace(" ", "\", \"", StringComparison.Ordinal)}\"] was stopped before it {(started ? "exited" : "started")}";
        string[] ran = (up, started) switch
        {
            (true, false) => [],
            _ => ["dotnet build", "dotnet test"],
        };

        Assert.Equal(
            [
                up
                    ? ("a", SetUpFact.Failed, started ? SetUpFact.BroughtDown : null, said)
                    : ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));

        if (!up)
        {
            Assert.Contains(
                "set-up 'a' down command [\"dotnet\", \"test\"] runs without one of this machine's process slots: its run is stopping, and nothing is asked once it is",
                string.Join('\n', told),
                StringComparison.Ordinal);
        }

        Assert.Equal(ran, seen.Seen.Select(each => each.Program));
    }

    /// <summary>
    /// A set-up's command whose slot's wait ended of two things is said in its set-up's record by what each is, the first
    /// first, and ends the leg as that end does: an up command's place beside a second place, or its stop beside a line giving
    /// its place back could not tell, raised as it came; a down command's place - first, or beside a failure before it -
    /// kept for the run to end refused naming it, the leg's line and the other set-up's coming down kept, and a down command's
    /// stop beside such a line refusing nothing. The system's abort of a wait is no stop: the command could not run. Red where
    /// either is read by the type the two were raised as: the place lost, or the command's cause missing from the record or
    /// the abort said as the run's stop (LegSetUps.RunAsync, SetUpCauses.Of, SetUpCauses.Reads).
    /// </summary>
    [Theory]
    [InlineData(true, "place, place")]
    [InlineData(true, "stop, line")]
    [InlineData(false, "place, place")]
    [InlineData(false, "line, place")]
    [InlineData(false, "stop, line")]
    [InlineData(false, "stop, place")]
    [InlineData(false, "abort, place")]
    public async Task ASetUpsCommandWhoseSlotsWaitEndedOfTwoThings_IsReadByWhatEachIs(bool up, string met)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var second = new UntoldPathException(state.Combine("room.json"), state.Path, UntoldPast.Why);
        var unwritable = new IOException("There is not enough space on the disk.");
        var ended = met switch
        {
            "place, place" => KnownCauses.BesideFailure(untold, second),
            "line, place" => KnownCauses.BesideFailure(unwritable, untold),
            "stop, place" => KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), untold),
            "abort, place" => KnownCauses.BesideFailure(new OperationCanceledException("the system ended the read."), untold),
            _ => KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), unwritable),
        };
        var asked = 0;

        config.SetUp["b"] = up
            ? new SetUpConfig { Up = SetUpLine.Of("dotnet", "build"), Down = SetUpLine.Of("dotnet", "--info") }
            : new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "build") };

        var leg = NativeLeg(harness, config, temp);

        // The first heavy command's ask ends so; each after it is given no slot.
        Task<Admission?> Admit()
        {
            if (asked++ > 0)
            {
                return Task.FromResult<Admission?>(null);
            }

            if (up && met == "stop, line")
            {
                stop.Cancel();
            }

            throw ended;
        }

        Task<LegEntry> AroundAsync() => SetUpsFor(harness, state, phases: seen).SetUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }),
            new UnansweredSlots((_, _) => Admit()),
            null,
            stop.Token);

        if (up)
        {
            Assert.Same(ended, await Assert.ThrowsAnyAsync<Exception>(AroundAsync));
        }
        else
        {
            var entry = await AroundAsync();

            Assert.Equal(LegVerdict.Passed, entry.Verdict);
            Assert.Same(met == "stop, line" ? null : untold, entry.EndsTheRun?.Untold);
            Assert.Equal(met == "stop, line", entry.EndsTheRun is null);
        }

        var detail = "[\"dotnet\", \"build\"] " + met switch
        {
            "place, place" => $"could not run: where {untold.Leads}. Then, met beside it: where {second.Leads}",
            "line, place" => $"could not run: There is not enough space on the disk. Then, met beside it: where {untold.Leads}",
            "stop, place" => $"was stopped before it started. Then, met beside it: where {untold.Leads}",
            "abort, place" => $"could not run: the system ended the read. Then, met beside it: where {untold.Leads}",
            _ => "was stopped before it started. Then, met beside it: There is not enough space on the disk",
        };

        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                up ? ("b", SetUpFact.Failed, null, detail) : ("b", SetUpFact.BroughtUp, SetUpFact.Failed, detail),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));

        string[] ran = up ? ["dotnet --info", "dotnet build"] : ["dotnet --info", "dotnet --info", "dotnet build"];

        Assert.Equal(ran, seen.Seen.Select(each => each.Program));
    }

    /// <summary>
    /// A set-up's command whose slot's ask meets the run's stop raised together with a defect of this tool's is no stop: it goes
    /// the way a defect alone goes there, never said in a stop's words - an up command's raised as it came, its set-up's
    /// record saying no stop, the set-up before it brought down; a down command's kept by the letting go and said in its
    /// set-up's record as what kept it from being let go, every other set-up still brought down, and then raised as it is,
    /// never left behind the leg's line (LegSetUps.AroundAsync). Red where the set-up's stop catch reads a stop beside a defect
    /// as a stop (LegSetUps.RunAsync, KnownCauses.StoppedWithoutDefect).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASetUpsCommandWhoseSlotsAskMeetsAStopBesideADefect_GoesAsTheDefectDoes(bool up)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var ended = KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), new InvalidOperationException("the slots' table is broken."));
        var asked = 0;

        config.SetUp["b"] = up
            ? new SetUpConfig { Up = SetUpLine.Of("dotnet", "build"), Down = SetUpLine.Of("dotnet", "--info") }
            : new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "build") };

        var leg = NativeLeg(harness, config, temp);

        // The first heavy command's ask meets the stop beside the defect, the run's stop come for an up command; each after it
        // is given no slot.
        Task<Admission?> Admit()
        {
            if (asked++ > 0)
            {
                return Task.FromResult<Admission?>(null);
            }

            if (up)
            {
                stop.Cancel();
            }

            throw ended;
        }

        Task<LegEntry> AroundAsync() => SetUpsFor(harness, state, phases: seen).SetUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }),
            new UnansweredSlots((_, _) => Admit()),
            null,
            stop.Token);

        Assert.Same(ended, await Assert.ThrowsAnyAsync<Exception>(AroundAsync));
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                up
                    ? ("b", SetUpFact.Failed, null, null)
                    : ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"it could not be let go: {KnownCauses.Words(ended).TrimEnd('.')}"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));

        string[] ran = up ? ["dotnet --info", "dotnet build"] : ["dotnet --info", "dotnet --info", "dotnet build"];

        Assert.Equal(ran, seen.Seen.Select(each => each.Program));
    }

    /// <summary>
    /// A leg's down command whose free slot's ask meets a defect of this tool's leaves no other set-up up: the defect is said in
    /// its set-up's record as what kept it from being let go, every other set-up is still let go - its down command run, or
    /// said with the place its own ask met - and once all are, the defect is raised as it is, beside whatever else letting them
    /// go met, a place first, ending 70 - never left behind the line the leg came to, which passed (LegSetUps.AroundAsync,
    /// KnownCauses.MeaningAmong), as a typed down whose bringing down met one ends 70 - and after the refusal of the run that
    /// line carried, a place its build's floor met beside its stop (LegEntry.EndsTheRun), never dropping it. Red where the line
    /// is answered over it, or where the defect is raised without the line's refusal.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ALegsDownCommandWhoseFreeSlotsAskMeetsADefect_LetsEverySetUpGo_ThenRaisesIt_BesideWhatElseWasMet(bool place, bool refused)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var defect = new InvalidOperationException("the slots' table is broken.");
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var floor = KnownCauses.Refusal(new UntoldPathException(state.Combine("builds"), state.Path, UntoldPast.Why));
        var asked = 0;

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "--info"), Down = SetUpLine.Of("dotnet", "build") };

        var leg = NativeLeg(harness, config, temp);

        // Let go in the reverse of the order named: b's down command's ask meets the defect, then a's meets the place, or is
        // given no slot.
        Task<Admission?> Admit() => asked++ == 0 ? throw defect : place ? throw untold : Task.FromResult<Admission?>(null);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => SetUpsFor(harness, state, phases: seen).SetUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, EndsTheRun = refused ? floor : null }),
            new UnansweredSlots((_, _) => Admit()),
            null,
            TestContext.Current.CancellationToken));

        var meaning = KnownCauses.MeaningAmong(raised);
        Exception[] met = place ? [untold, defect] : [defect];
        Exception[] each = refused ? [floor, .. met] : met;

        Assert.Equal(each, KnownCauses.EachKept(raised));
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
        Assert.Equal(
            [
                place
                    ? ("a", SetUpFact.BroughtUp, SetUpFact.Failed, $"[\"dotnet\", \"build\"] could not run: where {untold.Leads}")
                    : ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                ("b", SetUpFact.BroughtUp, SetUpFact.Failed, $"it could not be let go: {KnownCauses.Words(defect).TrimEnd('.')}"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));

        string[] ran = place ? ["dotnet --info", "dotnet --info"] : ["dotnet --info", "dotnet --info", "dotnet build"];

        Assert.Equal(ran, seen.Seen.Select(each => each.Program));
    }

    /// <summary>
    /// A place the walk could not see past, met by a set-up's up command - its slot asked where the machine's records lead
    /// past one - is said in that set-up's record as the command's cause, naming the place, never as a stop before it came
    /// up, and raised as it came for the run to end refused naming it, the set-ups let go on the way out: the one before it,
    /// up, brought down, its heavy down command run without asking those records again, saying so (UnansweredSlots). Red
    /// where the record does not say the command's cause, or where the set-up before it stays up for an ask of the same
    /// records.
    /// </summary>
    [Fact]
    public async Task AnUpLineMeetingAnUntoldPlace_IsSaidInItsSetUpsRecord()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var progress = new List<string>();
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);

        config.SetUp["b"] = new SetUpConfig { Up = SetUpLine.Of("dotnet", "build"), Down = SetUpLine.Of("dotnet", "--info") };

        var leg = NativeLeg(harness, config, temp);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => SetUpsFor(harness, state, phases: seen).SetUps.AroundAsync(
            config,
            leg,
            ["a", "b"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            progress.Add,
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict },
            facts.AddRange,
            _ => Task.FromResult(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }),
            new UnansweredSlots((unit, _) => throw untold),
            null,
            TestContext.Current.CancellationToken));

        Assert.Same(untold, raised);
        Assert.Equal(
            [
                ("a", SetUpFact.BroughtUp, SetUpFact.BroughtDown, null),
                ("b", SetUpFact.Failed, null, $"[\"dotnet\", \"build\"] could not run: where {untold.Leads}"),
            ],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet --info", "dotnet build"], seen.Seen.Select(each => each.Program));
        Assert.Contains(
            $"set-up 'a' down command [\"dotnet\", \"build\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}",
            progress);
    }

    /// <summary>
    /// A leg's up command whose program ended of itself, and whose process slot then met a place the walk could not see past
    /// as it was given back, is said in its set-up's record as a typed up says it: how it exited - and where its log is,
    /// where it failed - then what giving the slot back met; the place raised as it came, for the run to end refused naming
    /// it, and the set-up, which started, brought down (PhaseRequest.Ended, SetUpCauses.AfterItEnded). Red where the record
    /// says the command could not run, its exit unsaid.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task AnUpCommandWhoseSlotCannotBeGivenBack_IsSaidWithHowItExited(int exit)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var place = new UntoldPathException(state.Combine("slots.process.json"), state.Path, UntoldPast.Why);
        var seen = new ProgramsSeen(
            () => string.Empty,
            program => program == "dotnet build" ? new ProcessResult(exit, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) : null);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "build"));
        var facts = new List<SetUpFact>();
        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => setUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => throw new InvalidOperationException("the leg's work ran"),
            new UnansweredSlots((unit, _) => Task.FromResult<Admission?>(unit.Waits ? Admission.Lent(new AdmissionFact(true, 0), () => throw place) : null)),
            null,
            TestContext.Current.CancellationToken));

        var exited = exit == 0
            ? "exited 0"
            : $"exited 3; its log is '{PhaseLogs.NameFor("set-up a up")}{PhaseLogs.Extension}' among the leg's records";

        Assert.Same(place, raised);
        Assert.Equal(
            [("a", SetUpFact.Failed, SetUpFact.BroughtDown, $"[\"dotnet\", \"build\"] {exited}, and giving its process slot back met: where {place.Leads}")],
            facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal(["dotnet build", "dotnet --info"], seen.Seen.Select(each => each.Program));
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// A leg's up command whose program exited 0 and whose phase then could not tell a line it said beside its log - the
    /// warning of a process holding its output, the output failing - is said in its set-up's record by how it exited, then
    /// that line by what it was: never as what giving its process slot back met, whether it held one - and where giving it
    /// back failed too, that said after the line, in the order the phase raised them (SetUpCauses.AfterItEnded,
    /// UntoldLines.Of). The set-up did not come up; it started, so it is brought down. Red where a line's failure is
    /// said as the slot's.
    /// </summary>
    [Theory]
    [InlineData("--info", false)]
    [InlineData("build", false)]
    [InlineData("build", true)]
    public async Task AnUpCommandWhoseLineCannotBeToldOnceItExited_SaysThatLine_NeverItsSlot(string verb, bool slotFails)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        const string Held = "a process it left running holds its output";
        var gone = new IOException("the console has gone");
        var unwritten = new IOException("the slots' record could not be written");
        var output = new UntellableOutput(harness.Output, line => line == $"native: {Held}", gone);
        var seen = new ProgramsSeen(
            () => string.Empty,
            program => program == $"dotnet {verb}" ? new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) { OutputHeld = Held } : null);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", verb), down: SetUpLine.Of("dotnet", "--list-sdks"));
        var facts = new List<SetUpFact>();
        var leg = NativeLeg(harness, config, temp);
        var (setUps, holds) = SetUpsFor(harness, state, phases: seen, phasesOutput: output);
        var asked = 0;

        var entry = await setUps.AroundAsync(
            config,
            leg,
            ["a"],
            RunId.New(),
            temp.Combine("run"),
            temp.Path,
            _ => { },
            (verdict, detail) => new LegEntry { Leg = "native", Verdict = verdict, Detail = detail },
            facts.AddRange,
            _ => throw new InvalidOperationException("the leg's work ran"),
            new UnansweredSlots((unit, _) =>
            {
                asked += unit.Waits ? 1 : 0;

                return Task.FromResult<Admission?>(unit.Waits ? Admission.Lent(new AdmissionFact(true, 0), () => { if (slotFails) { throw unwritten; } }) : null);
            }),
            null,
            TestContext.Current.CancellationToken);

        var said = $"[\"dotnet\", \"{verb}\"] exited 0, and 'native: {Held}' could not be told: the console has gone"
            + (slotFails ? "; and giving its process slot back met: the slots' record could not be written" : string.Empty);

        Assert.Equal((LegVerdict.Failed, $"set-up 'a' did not come up: {said}"), (entry.Verdict, entry.Detail));
        Assert.Equal([("a", SetUpFact.Failed, SetUpFact.BroughtDown, said)], facts.Select(fact => (fact.Name, fact.Up, fact.Down, fact.Detail)));
        Assert.Equal([$"dotnet {verb}", "dotnet --list-sdks"], seen.Seen.Select(each => each.Program));
        Assert.Equal(verb == "build" ? 1 : 0, asked);
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// A place the walk could not see past, met by the leg's own work's slot ask - one of its phases asking where the machine's
    /// records lead past one - is the leg's asks' one place: every set-up still comes down, each heavy down command of each
    /// run without asking those records again, each said on the leg's line naming the place, and the run ends refused naming
    /// it once - never said again beside itself by a down command that asked again and met it. Red where the work's asks are
    /// not made through the leg's one keeper its set-ups are handed (LegRunService, UnansweredSlots.AdmitAsync): a down
    /// command asks, meets the place again, stays up, and the run's end says the place twice.
    /// </summary>
    [Fact]
    public async Task AWorksSlotAskMeetingAnUntoldPlace_LeavesEveryDownLineUnasked_ThePlaceSaidOnce()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var config = HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: SetUpLine.Of("dotnet", "build"));
        var meets = false;
        UntoldPathException Untold() => new(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var untold = Untold();

        config.SetUp["b"] = new SetUpConfig
        {
            Up = SetUpLine.Of("dotnet", "--info"),
            Down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "test")])),
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"]) { Workload = SetUpWorkload("a", "b") with { SetUp = true } },
            workAsync: async (work, stopped) =>
            {
                // Each ask from here on meets the place anew, as the machine's records would: a down command that asked again
                // would meet it again.
                meets = true;
                (await work.AdmitUnit(UnitAdmission.HeavyProgram("compile"), stopped))?.Dispose();
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            },
            loader: new RepositoryPastAPlace(HostDoubles.Loader(config, temp.Path, temp.Path), () => meets ? Untold() : null),
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains(KnownCauses.Refusal(untold).Message, outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("met beside it", outcome.Message, StringComparison.Ordinal);
        Assert.Equal(["dotnet --info", "dotnet --info", "dotnet build", "dotnet test", "dotnet build"], seen.Seen.Select(each => each.Program));
        Assert.Contains($"set-up 'b' down command [\"dotnet\", \"build\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}", said, StringComparison.Ordinal);
        Assert.Contains($"set-up 'b' down command [\"dotnet\", \"test\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}", said, StringComparison.Ordinal);
        Assert.Contains($"set-up 'a' down command [\"dotnet\", \"build\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A loader whose answer to which repository a tree is of meets a place the walk could not see past wherever
    /// <paramref name="untold"/> gives one - as a slot ask that charges its repository would - and is
    /// <paramref name="inner"/>'s otherwise.
    /// </summary>
    private sealed class RepositoryPastAPlace(IHarnessContextLoader inner, Func<UntoldPathException?> untold) : IHarnessContextLoader
    {
        public Task<HarnessContext> LoadAsync(string startDirectory, CancellationToken cancellationToken = default)
            => inner.LoadAsync(startDirectory, cancellationToken);

        public Task<HarnessContext> LoadAtAsync(string startDirectory, CommittedHarness? committed, CancellationToken cancellationToken = default)
            => inner.LoadAtAsync(startDirectory, committed, cancellationToken);

        public HarnessContext ForCopy(HarnessContext of, string copy) => inner.ForCopy(of, copy);

        public Task<string> RepositoryOfAsync(HarnessContext context, CancellationToken cancellationToken = default)
            => untold() is { } met ? throw met : inner.RepositoryOfAsync(context, cancellationToken);
    }

    /// <summary>
    /// A loader whose answer to which repository a tree is of meets <paramref name="untold"/> once <see cref="Meets"/> is set -
    /// as a slot ask that charges its repository would, where the machine's records lead past it - at once, or where
    /// <paramref name="asItStops"/> says, only once its asker stops waiting for it, saying it met it (<see cref="Met"/>); and is
    /// <paramref name="inner"/>'s otherwise.
    /// </summary>
    private sealed class RepositoryMeetingAPlace(IHarnessContextLoader inner, UntoldPathException untold, bool asItStops) : IHarnessContextLoader
    {
        private readonly TaskCompletionSource _met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _meets;
        private volatile Exception? _fails;

        /// <summary>A failure an answer meets instead of reading the repository, where one is set.</summary>
        public Exception? Fails
        {
            get => _fails;
            set => _fails = value;
        }

        /// <summary>Whether an answer meets the place.</summary>
        public bool Meets
        {
            get => _meets;
            set => _meets = value;
        }

        /// <summary>Completes once an answer has met the place.</summary>
        public Task Met => _met.Task;

        public Task<HarnessContext> LoadAsync(string startDirectory, CancellationToken cancellationToken = default)
            => inner.LoadAsync(startDirectory, cancellationToken);

        public Task<HarnessContext> LoadAtAsync(string startDirectory, CommittedHarness? committed, CancellationToken cancellationToken = default)
            => inner.LoadAtAsync(startDirectory, committed, cancellationToken);

        public HarnessContext ForCopy(HarnessContext of, string copy) => inner.ForCopy(of, copy);

        public async Task<string> RepositoryOfAsync(HarnessContext context, CancellationToken cancellationToken = default)
        {
            if (_fails is { } failure)
            {
                throw failure;
            }

            if (!_meets)
            {
                return await inner.RepositoryOfAsync(context, cancellationToken);
            }

            if (asItStops)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(Timeout.Infinite, cancellationToken));
            }

            _met.TrySetResult();
            throw untold;
        }
    }

    /// <summary>
    /// The machine that dispatched a WSL leg, as the leg's process there asks it by its notes: each ask for a heavy program's
    /// slot, or for how many of its shards may run, kept (<see cref="Asked"/>) and answered the place its slot records lead
    /// past, as each would meet it there.
    /// </summary>
    private sealed class PlaceAtEachAsk : IRunEvents
    {
        private readonly Lock _gate = new();
        private readonly List<ShardsNote> _asked = [];
        private readonly HostAgentLines _lines;

        /// <summary>The machine that dispatched the leg <paramref name="origin"/> says, whose records lead past <paramref name="untold"/>.</summary>
        /// <param name="origin">How the leg's process was asked for its command.</param>
        /// <param name="untold">The place.</param>
        public PlaceAtEachAsk(CommandOrigin origin, UntoldPathException untold)
        {
            var dispatched = origin.Dispatched!;

            _lines = new HostAgentLines(dispatched.Nonce!, (kind, text) =>
            {
                if (kind == ShardsNote.Kind && ShardsNote.Read(text) is { Shards: not null } ask)
                {
                    _asked.Add(ask);
                    dispatched.Answers.Take(ask.Ask, new ShardsLet(Untold: UntoldPlace.Of(untold)).Write());
                }
            });
        }

        /// <summary>Each ask, in the order it came.</summary>
        public IReadOnlyList<ShardsNote> Asked
        {
            get
            {
                lock (_gate)
                {
                    return [.. _asked];
                }
            }
        }

        public void Emit(RunEvent @event)
        {
            if (@event is PassthroughLine { IsError: true, Line: var line })
            {
                lock (_gate)
                {
                    _lines.Error(line);
                }
            }
        }
    }

    /// <summary>
    /// A set-up's down command whose program builds or runs tests never waits for a process slot, nor is refused one: it takes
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
            HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), new AdmissionSettings { HeavyLegs = 1, Processes = 1 }, down: SetUpLine.Of("dotnet", "build")),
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
        const string Without = "native: set-up 'a' down command [\"dotnet\", \"build\"] runs without one of this machine's process slots: ";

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
    /// A set-up's command that runs this tool beside a program that builds or runs tests - a project's scripts its package
    /// manager runs, one each - fails its leg before any set-up is held or comes up, naming both: the one is never run in a
    /// slot, the other only in one. So does a later command of an up list, and a down command, the commands before it never
    /// started. Red where the walk reads only a list's first command, or only the up commands (LegSetUps.Mixed).
    /// </summary>
    [Theory]
    [InlineData("up")]
    [InlineData("a later up")]
    [InlineData("down")]
    public async Task ASetUpLineRunningThisToolBesideAHeavyProgram_FailsItsLeg_BeforeAnySetUpIsHeld(string where)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new ProgramsSeen(() => string.Empty);
        var ran = false;
        temp.WriteFile("package.json", """{ "scripts": { "prebuild": "dssharness help", "build": "dotnet build" } }""");

        var mixed = SetUpLine.Of("npm", "run", "build");
        var config = where switch
        {
            "up" => HeavySetUp(harness, mixed),
            "a later up" => HeavySetUp(harness, SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("npm", "run", "build")]))),
            _ => HeavySetUp(harness, SetUpLine.Of("dotnet", "--info"), down: mixed),
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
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
            ("failed", $"set-up 'a' {(where == "down" ? "down" : "up")} command [\"npm\", \"run\", \"build\"] runs 'dssharness', which takes its own slots and is never run "
                + "in one, beside 'dotnet', which runs in one of this machine's process slots: run each as a command of its own; nothing of the leg was run"),
            (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        Assert.False(ran);
        Assert.Empty(seen.Seen);
        Assert.Empty(SetUpFacts(outcome));
    }

    /// <summary>
    /// A set-up's command that runs this tool by a project's script past a wrapper whose place or environment nobody can tell
    /// - sudo, time, pkexec - runs, in no process slot, and its leg works: what is heavy for that alone is no program beside
    /// this tool. Red where it is read as one (CommandRead.Heaviest), the leg failed.
    /// </summary>
    [Theory]
    [InlineData("sudo")]
    [InlineData("time")]
    [InlineData("pkexec")]
    public async Task ASetUpLineRunningThisToolPastAWrapperNobodyCanTell_RunsWithoutAProcessSlot(string wrapper)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var seen = new ProgramsSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));
        var config = HeavySetUp(harness, SetUpLine.Of(wrapper, "npm", "run", "legs"));

        config.Tools.Add(new ToolConfig { Name = wrapper });
        temp.WriteFile("package.json", """{ "scripts": { "legs": "dssharness test" } }""");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([($"{wrapper} npm run legs", string.Empty), ("dotnet --info", string.Empty)], seen.Seen);
        Assert.Equal([("a", "brought-up", "brought-down")], SetUpFacts(outcome));
    }

    /// <summary>The leg <c>native</c> of <paramref name="config"/>, placed on this machine with its tree at <paramref name="temp"/>.</summary>
    private static PlacedLeg NativeLeg(HarnessFactory harness, HarnessConfig config, TempDirectory temp)
    {
        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey);

        return new PlacedLeg(
            "native",
            config.Legs["native"],
            new HostReport { Host = HostId.Local, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor },
            null,
            variant,
            temp.Path,
            temp.Path,
            variant.DirectoryUnder(temp.Path),
            new LocalHostConfig(),
            Emulated: false);
    }

    /// <summary>
    /// A file system that, once armed, meets <paramref name="untold"/> at the next look at <paramref name="record"/> - the
    /// holds' record read past a place the walk could not see past, or any other failure of the look - and reads it as the
    /// system does before and after; or, armed to stay, at every look from then on, as records that have come to lead past
    /// one do.
    /// </summary>
    internal sealed class RecordUntold(IFileSystem inner, string record, Exception untold) : PassThroughFileSystem(inner)
    {
        private const int Once = 1;
        private const int Stays = 2;

        private int _armed;

        /// <summary>Makes the next look at the record meet the place; with <paramref name="stays"/>, every look from now on.</summary>
        public void Arm(bool stays = false) => Interlocked.Exchange(ref _armed, stays ? Stays : Once);

        public override PathKind KindOf(string path)
            => string.Equals(path, record, StringComparison.Ordinal) && Meets() ? throw untold : base.KindOf(path);

        private bool Meets() => Volatile.Read(ref _armed) == Stays || Interlocked.CompareExchange(ref _armed, 0, Once) == Once;
    }

    /// <summary>
    /// The leg on this machine, whose run names the set-up <c>a</c>: brought up by <paramref name="up"/> and down by
    /// <paramref name="down"/>, dotnet and npm declared, the machine's admission <paramref name="local"/>.
    /// </summary>
    private static HarnessConfig HeavySetUp(HarnessFactory harness, SetUpLine up, AdmissionSettings? local = null, SetUpLine? down = null) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
        Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = local } },
        Tools = { new ToolConfig { Name = "dotnet" }, new ToolConfig { Name = "npm" } },
        SetUp = { ["a"] = new SetUpConfig { Up = up, Down = down ?? SetUpLine.Of("dotnet", "--info") } },
    };

    /// <summary>
    /// A process runner that starts nothing: each program it is asked to start is seen, its words as one line, and passes -
    /// <paramref name="held"/> only once <paramref name="released"/> has completed, as a program that runs until then.
    /// </summary>
    private sealed class ProgramRunning(string held, Task released) : IProcessRunner
    {
        private readonly List<string> _seen = [];

        /// <summary>Each program asked to start, in order.</summary>
        public IReadOnlyList<string> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var program = $"{ProgramTable.Name(request.FileName)} {string.Join(' ', request.Arguments)}";

            lock (_seen)
            {
                _seen.Add(program);
            }

            if (program == held)
            {
                await released.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A process runner that starts nothing: each program it is asked to start is seen - its words as one line, and who held
    /// the machine's process slots as it would have started - and passes, or ends as <paramref name="answered"/> answers its
    /// words, where it answers them: with what it returns, or raising what it raises.
    /// </summary>
    private sealed class ProgramsSeen(Func<string> holders, Func<string, ProcessResult?>? answered = null) : IProcessRunner
    {
        private readonly List<(string Program, string Holders)> _seen = [];

        /// <summary>The lines each program prints as it runs, by its words as one line; none where not given.</summary>
        public Func<string, IReadOnlyList<string>>? Prints { get; init; }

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
            var program = $"{ProgramTable.Name(request.FileName)} {string.Join(' ', request.Arguments)}";

            lock (_seen)
            {
                _seen.Add((program, holders()));
            }

            foreach (var line in Prints?.Invoke(program) ?? [])
            {
                request.OnOutputLine?.Invoke(line);
            }

            // As a real runner ends it: a program whose stop has come is stopped at once.
            return cancellationToken.IsCancellationRequested
                ? Task.FromCanceled<ProcessResult>(cancellationToken)
                : Task.FromResult(answered?.Invoke(program) ?? new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
