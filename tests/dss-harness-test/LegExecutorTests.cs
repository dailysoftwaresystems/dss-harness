using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>
/// Legs are isolated from one another, so a command runs every selected leg at once and waits for
/// all of them. What that must never do is lose a leg: not to a cap on parallelism, not to a shared
/// build directory, not to an exception, and not to an interrupted run.
/// </summary>
public sealed class LegExecutorTests
{
    [Fact]
    public async Task EverySelectedLeg_Runs_AndIsReportedInSelectionOrder()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var ran = new List<string>();

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("win-msvc-release"), Leg("wsl-clang-asan"), Leg("mac-clang-release")],
                RunLeg = (leg, _) =>
                {
                    lock (ran)
                    {
                        ran.Add(leg.Name);
                    }

                    return Task.FromResult<LegEntry?>(Passed(leg));
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, ran.Count);
        Assert.Equal(["win-msvc-release", "wsl-clang-asan", "mac-clang-release"], execution.Entries.Select(entry => entry.Leg));
        Assert.Empty(execution.Unfinished);
        Assert.False(execution.Cancelled);
        Assert.Equal(3, ledger.Entries.Count);
    }

    /// <summary>
    /// A run another machine dispatched here leaves that machine what it says for itself - that the legs are starting,
    /// where each starts, and each one's verdict - since it relays every line said here. What only this machine can say
    /// about a leg is said still, and the leg is recorded all the same.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunAnotherMachineDispatched_LeavesItTheLinesItSaysItself(bool dispatched)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "clean", dispatched);

        await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("linux-arm64-debug")],
                RunLeg = (leg, _) =>
                {
                    ledger.Transition(leg.Name, "removing its build directory");
                    return Task.FromResult<LegEntry?>(Passed(leg));
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        var said = factory.StandardOutput.ToString() + factory.StandardError.ToString();

        Assert.Contains("clean: linux-arm64-debug: removing its build directory", said, StringComparison.Ordinal);

        // One leg is woven with nothing: its own starting line says it alone.
        Assert.DoesNotContain("starting 1 leg(s)", said, StringComparison.Ordinal);
        Assert.Equal(
            [!dispatched, !dispatched],
            new[] { "clean: linux-arm64-debug: starting on local", "clean: linux-arm64-debug: passed" }
                .Select(line => said.Contains(line, StringComparison.Ordinal)));
        Assert.Equal("linux-arm64-debug", Assert.Single(ledger.Entries).Leg);
    }

    [Fact]
    public async Task MaxParallelLegs_CapsHowManyRunAtOnce()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var gate = new Gate(participants: 2);

        // Four legs and a cap of two. The gate releases as soon as two are inside, so the run only
        // finishes if two really do run together, and the peak says whether a third joined them.
        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("one"), Leg("two"), Leg("three"), Leg("four")],
                MaxParallelLegs = 2,
                RunLeg = async (leg, token) =>
                {
                    await gate.ArriveAsync(token);
                    return Passed(leg);
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(4, execution.Entries.Count);
        Assert.Equal(2, gate.Peak);
    }

    /// <summary>
    /// The cap is per machine, so two machines run their own legs at the same time. Measured by
    /// holding every leg until one from each machine is inside: that only ever happens if the two
    /// machines really do proceed independently, so a cap applied across the run would hang here
    /// rather than merely report a different number.
    /// </summary>
    [Fact]
    public async Task MaxParallelLegs_CapsEachMachineSeparately_SoOtherMachinesKeepRunning()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var gate = new Gate(participants: 2);
        var peaks = new MachinePeaks();

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs =
                [
                    Leg("win", "machine:local"),
                    Leg("wsl", "machine:local"),
                    Leg("vps-one", "ssh:vps-a"),
                    Leg("vps-two", "ssh:vps-a"),
                ],
                MaxParallelLegs = 1,
                RunLeg = async (leg, token) =>
                {
                    using (peaks.Enter(leg.MachineKey))
                    {
                        await gate.ArriveAsync(token);
                    }

                    return Passed(leg);
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(4, execution.Entries.Count);

        // One at a time on each machine, and both machines at once: the gate needed two.
        Assert.Equal(1, peaks.Peak("machine:local"));
        Assert.Equal(1, peaks.Peak("ssh:vps-a"));
        Assert.Equal(2, gate.Peak);
    }

    /// <summary>
    /// The overall ceiling applies on top of the per-machine cap, so a wide fleet cannot start
    /// everything at once just because each machine is under its own limit.
    /// </summary>
    [Fact]
    public async Task MaxParallelLegsTotal_CapsTheWholeRun_AcrossMachines()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var gate = new Gate(participants: 2);

        // Four machines, each well under its own cap of two, but a ceiling of two overall. The gate
        // releases at two, so the run finishes only if two ran together, and the peak says whether a
        // third joined them.
        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs =
                [
                    Leg("a", "ssh:a"),
                    Leg("b", "ssh:b"),
                    Leg("c", "ssh:c"),
                    Leg("d", "ssh:d"),
                ],
                MaxParallelLegs = 2,
                MaxParallelLegsTotal = 2,
                RunLeg = async (leg, token) =>
                {
                    await gate.ArriveAsync(token);
                    return Passed(leg);
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(4, execution.Entries.Count);
        Assert.Equal(2, gate.Peak);
    }

    /// <summary>
    /// A leg that says nothing about where it runs is counted as sharing one machine with every
    /// other such leg, so the cap still binds. The opposite guess would remove it silently.
    /// </summary>
    [Fact]
    public async Task LegsWithNoMachine_ShareOneMachine_SoTheCapStillBinds()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var gate = new Gate(participants: 2);
        var peaks = new MachinePeaks();

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("one"), Leg("two"), Leg("three"), Leg("four")],
                MaxParallelLegs = 2,
                RunLeg = async (leg, token) =>
                {
                    using (peaks.Enter("all"))
                    {
                        await gate.ArriveAsync(token);
                    }

                    return Passed(leg);
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(4, execution.Entries.Count);
        Assert.Equal(2, peaks.Peak("all"));
    }

    [Fact]
    public async Task WithNoCap_EveryLegStartsAtOnce()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var gate = new Gate(participants: 4);

        // Nothing is released until all four are inside, so this run finishes only if all four ran
        // together. A cap left unset must start every selected leg immediately.
        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("one"), Leg("two"), Leg("three"), Leg("four")],
                MaxParallelLegs = null,
                RunLeg = async (leg, token) =>
                {
                    await gate.ArriveAsync(token);
                    return Passed(leg);
                },
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(4, execution.Entries.Count);
        Assert.Equal(4, gate.Peak);
    }

    [Fact]
    public async Task TwoLegsResolvingToOneBuildDirectory_AreRefusedBeforeEitherStarts()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var started = 0;

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs =
                [
                    Leg("win-msvc-release") with { BuildDirectory = "/repo/build/x86_64-msvc-release" },
                    Leg("win-msvc-release-again") with { BuildDirectory = "/repo/build/x86_64-msvc-release" },
                ],
                RunLeg = (leg, _) =>
                {
                    Interlocked.Increment(ref started);
                    return Task.FromResult<LegEntry?>(Passed(leg));
                },
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("win-msvc-release", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, started);
        Assert.Empty(ledger.Entries);
    }

    /// <summary>
    /// Legs that resolve to one build directory are said as a list, with the word their count reads - both and neither of
    /// two, all and no of three - so the refusal never says neither of three legs.
    /// </summary>
    [Theory]
    [InlineData(2, "Selected legs share a build directory, so neither result would describe its own leg: a and b both build in '{0}'")]
    [InlineData(3, "Selected legs share a build directory, so no result would describe its own leg: a, b and c all build in '{0}'")]
    public async Task LegsResolvingToOneBuildDirectory_AreSaidByTheirCount(int count, string expected)
    {
        var factory = new HarnessFactory();
        var directory = Path.Combine(Path.GetTempPath(), "build", "shared");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [.. new[] { "a", "b", "c" }.Take(count).Select(name => Leg(name) with { BuildDirectory = directory })],
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(Passed(leg)),
            },
            new LegLedger(factory.Output, "test"),
            TestContext.Current.CancellationToken));

        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, expected, directory), refusal.Message);
    }

    [Fact]
    public async Task TheSameBuildDirectoryOnTwoHosts_IsNotACollision()
    {
        // Two hosts commonly keep their copy at the same path, and one variant on two machines is
        // exactly the "run this suite on both" case the tool exists for. Comparing paths alone
        // would refuse it as a collision that does not exist.
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs =
                [
                    Leg("vps-release") with { BuildDirectory = "/home/dev/repo/build/x86_64-gcc-release", TreeKey = "ssh vps /home/dev/repo" },
                    Leg("mac-release") with { BuildDirectory = "/home/dev/repo/build/x86_64-gcc-release", TreeKey = "ssh mac /home/dev/repo" },
                ],
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, execution.Entries.Count);
    }

    [Fact]
    public async Task ATreeIsSyncedOnce_HoweverManyLegsShareIt()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var synced = new List<string>();

        await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs =
                [
                    Leg("msvc") with { TreeKey = "local:/repo" },
                    Leg("gcc") with { TreeKey = "local:/repo" },
                    Leg("wsl") with { TreeKey = "wsl Ubuntu:/home/repo" },
                ],
                SyncTree = (tree, _) =>
                {
                    lock (synced)
                    {
                        synced.Add(tree);
                    }

                    return Task.CompletedTask;
                },
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        // If each leg synced, their copies would race over the same files.
        Assert.Equal(2, synced.Count);
        Assert.Equal(["local:/repo", "wsl Ubuntu:/home/repo"], synced.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A leg's sync is said naming the tree and its host as a reader names them, never by its key, whose parts a
    /// NUL joins: a consumer found one in the progress line of every leg on a host, which made grep call the log binary.
    /// </summary>
    [Fact]
    public async Task ALegsSync_IsSaidNamingItsTree_NeverByItsKey()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("wsl") with { TreeKey = CompositeKey.Of("wsl Ubuntu", "~/src/repo"), Tree = "'~/src/repo' on wsl Ubuntu" }],
                SyncTree = (_, _) => Task.CompletedTask,
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var said = factory.StandardOutput.ToString() + factory.StandardError;

        Assert.Contains("wsl: sync of '~/src/repo' on wsl Ubuntu", said, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', said);
    }

    /// <summary>
    /// A copy of a leg's tree refused for what stood in its way (<see cref="Core.Sync.SyncRefusals.Unmade"/>) ends the run in
    /// its own code, 13, that refusal raised whole: no leg of it is run, and none is reported failed, for a leg's failure is
    /// its wrapped command's alone. Red where such a copy left its legs failed (20).
    /// </summary>
    [Fact]
    public async Task ACopyRefusedForWhatStoodInItsWay_EndsTheRun_NeverALegsFailure()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var refusal = Core.Sync.SyncRefusals.Unmade("'/repo/.git' is a link, which a sync never goes through. Remove what is there, then run again.");
        var ran = new List<string>();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("wsl") with { TreeKey = "wsl Ubuntu:/repo" }],
                SyncTree = (_, _) => Task.FromException(refusal),
                RunLeg = (leg, _) =>
                {
                    ran.Add(leg.Name);
                    return Task.FromResult<LegEntry?>(Passed(leg));
                },
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Same(refusal, raised);
        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Empty(ran);
    }

    [Fact]
    public async Task ALegThatReachesNoVerdict_IsPoisonedRatherThanDropped()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("silent"), Leg("honest")],
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(leg.Name == "silent" ? null : Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var silent = execution.Entries.Single(entry => entry.Leg == "silent");

        Assert.Equal(LegVerdict.Poisoned, silent.Verdict);
        Assert.Contains("silent", silent.Detail, StringComparison.Ordinal);
        Assert.Equal(LegVerdict.Passed, execution.Entries.Single(entry => entry.Leg == "honest").Verdict);
    }

    [Fact]
    public async Task ARefusedLeg_KeepsWhatTheRefusalMeant()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("vps-arm64-gcc-rel"), Leg("local")],
                RunLeg = (leg, _) => leg.Name == "local"
                    ? Task.FromResult<LegEntry?>(Passed(leg))
                    : throw new HarnessException(HarnessExit.HostUnavailable, "ssh vps: ssh could not connect"),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var unavailable = execution.Entries.Single(entry => entry.Leg == "vps-arm64-gcc-rel");

        // A switched-off machine is not a defect in the harness, and reporting it as poisoned would
        // send the reader looking for one.
        Assert.Equal(LegVerdict.SkippedUnavailable, unavailable.Verdict);
        Assert.Contains("ssh could not connect", unavailable.Detail, StringComparison.Ordinal);
        Assert.False(Verdicts.IsFailure(unavailable.Verdict));
    }

    /// <summary>
    /// A leg whose work was ended by a refusal of the run after it had reached verdicts worth keeping answers with its
    /// line and the refusal: the line is recorded first, as the leg's, and then the refusal ends the run as one raised
    /// from a leg's work does. What the ledger holds of the leg says nothing of the refusal, which is the run's.
    /// </summary>
    [Fact]
    public async Task ALegEndedByARefusalOfTheRun_HasItsLineRecorded_BeforeTheRefusalEndsTheRun()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var refusal = new HarnessException(HarnessExit.Refused, "the record of this machine's slots could not be read");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("swept"), Leg("fine")],
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(leg.Name == "swept"
                    ? Passed(leg) with { Verdict = LegVerdict.Stopped, Detail = "3 arm(s): 2 passed, 1 stopped", EndsTheRun = refusal }
                    : Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Same(refusal, raised);
        Assert.Equal(
            [("fine", LegVerdict.Passed, null), ("swept", LegVerdict.Stopped, null)],
            ledger.Entries.OrderBy(entry => entry.Leg, StringComparer.Ordinal).Select(entry => (entry.Leg, entry.Verdict, entry.EndsTheRun)));
        Assert.Equal("3 arm(s): 2 passed, 1 stopped", ledger.Entries.Single(entry => entry.Leg == "swept").Detail);
    }

    /// <summary>
    /// Every end the legs end the run with is said, once each, in the order the legs were selected: two legs' ends of other
    /// words both, in the code of the first - a refusal of the run; the end two legs of one host met alike once, the two named
    /// together where the first met it; and the one two legs were given by the sync they shared once, as it came. Red where the
    /// legs are awaited together alone - the second cause is said by nothing - or a host's one cause is said once per leg.
    /// </summary>
    [Fact]
    public async Task EveryEndTheLegsEndTheRunWith_IsSaidOnce_InTheOrderTheLegsWereSelected()
    {
        var factory = new HarnessFactory();
        var sync = new HarnessException(HarnessExit.Refused, "the copy could not be placed");
        var ends = new Dictionary<string, HarnessException>(StringComparer.Ordinal)
        {
            ["pi"] = Of("pi", HarnessExit.Refused, "the lock there does not read", "pi"),
            ["mac"] = Of("mac", HarnessExit.ConfigInvalid, "its copy holds no configuration", "mac"),
            ["again"] = Of("pi", HarnessExit.Refused, "the lock there does not read", "again"),
            ["other"] = Of("pi", HarnessExit.Refused, "a place there could not be told", "other"),
            ["one"] = sync,
            ["two"] = sync,
        };

        static HarnessException Of(string host, int code, string words, string leg)
            => KnownCauses.EndOfAHostsRun(new HostsEnd(HostId.Ssh(host).ToString(), "clean", code, words, [leg]))!;

        Task<HarnessException> RaisedAsync(params string[] names) => Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [.. names.Select(name => Leg(name))],
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(Passed(leg) with { Verdict = LegVerdict.Stopped, EndsTheRun = ends[leg.Name] }),
            },
            new LegLedger(factory.Output, "clean"),
            TestContext.Current.CancellationToken));

        var each = await RaisedAsync("pi", "mac", "again", "other");
        var alike = await RaisedAsync("pi", "again");

        Assert.Equal(
            (HarnessExit.Refused, "ssh pi refused 'clean' for legs 'pi' and 'again': the lock there does not read. "
                + "Then, met beside it: ssh mac refused 'clean' for leg 'mac': its copy holds no configuration. "
                + "Then, met beside it: ssh pi refused 'clean' for leg 'other': a place there could not be told."),
            (each.ExitCode, each.Message));
        Assert.Equal((HarnessExit.Refused, "ssh pi refused 'clean' for legs 'pi' and 'again': the lock there does not read"), (alike.ExitCode, alike.Message));
        Assert.Same(ends["pi"], await RaisedAsync("pi"));
        Assert.Same(sync, await RaisedAsync("one", "two"));
    }

    /// <summary>
    /// The end one host met alike for legs started there another number of times each is said once, every leg named, and the
    /// starts that failed before it said of the legs they were for: together where they said the same, apart where they did
    /// not, and of no leg started once. Red where a leg's restarts are part of what tells its end from another's, or are said
    /// of every leg named.
    /// </summary>
    [Fact]
    public void TheEndOneHostMetForLegsStartedAgain_IsSaidOnce_WithTheStartsOfEachLeg()
    {
        var once = HostRestarts.None.Then("one");
        var twice = once.Then("two");

        Exception Ended(string leg, HostRestarts starts)
        {
            var end = KnownCauses.EndOfAHostsRun(new HostsEnd("ssh pi", "clean", HarnessExit.Refused, "the lock there does not read", [leg]))!;

            return starts.On(end) ?? end;
        }

        var raised = Assert.IsType<HarnessException>(KnownCauses.EndsOfTheRun(
            [Ended("a", once), Ended("b", HostRestarts.None), Ended("c", twice), Ended("d", once)]));

        Assert.Equal(
            (HarnessExit.Refused, "ssh pi refused 'clean' for legs 'a', 'b', 'c' and 'd': the lock there does not read "
                + "(legs 'a' and 'd' retried once: one; leg 'c' retried twice: one; two)"),
            (raised.ExitCode, raised.Message));
        Assert.Equal("ssh pi refused 'clean' for leg 'c': the lock there does not read (retried twice: one; two)", Ended("c", twice).Message);

        // One group alone retried, beside a leg that was not, names its legs: never said as if every leg was retried.
        var alone = Assert.IsType<HarnessException>(KnownCauses.EndsOfTheRun([Ended("a", once), Ended("b", HostRestarts.None)]));

        Assert.Equal("ssh pi refused 'clean' for legs 'a' and 'b': the lock there does not read (leg 'a' retried once: one)", alone.Message);
    }

    /// <summary>
    /// A run stopped while its legs met refusals of the run ends as the stop, whichever leg was selected first: the stop once,
    /// though two legs' own ends each hold it too, then each refusal, the one a host met beside its stop there saying so - and
    /// the legs left without a line, the two a refusal ended and the one nothing had answered for, are named and kept. Red
    /// where the first refusal ends the stopped run in its own code, or is raised before the legs left are named, and where
    /// the stop is said again for the second leg that holds it.
    /// </summary>
    [Fact]
    public async Task AStopMetBesideRefusals_EndsTheRunAsTheStop_SaysEachRefusal_AndNamesTheLegsLeft()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "clean");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var there = new HostsEnd("ssh pi", "clean", HarnessExit.FileFailed, "the lock file there could not be read", ["pi"], Stopped: true);
        var working = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("pi"), Leg("here"), Leg("beside"), Leg("endless")],
                RunLeg = async (leg, token) =>
                {
                    // Stopped once every leg works: one the stop met before it began would raise nothing of its own.
                    if (Interlocked.Increment(ref working) == 4)
                    {
                        await stop.CancelAsync();
                        stopped.SetResult();
                    }

                    await stopped.Task;

                    return leg.Name switch
                    {
                        "pi" => Passed(leg) with { Verdict = LegVerdict.Stopped, EndsTheRun = KnownCauses.EndOfAHostsRun(there) },
                        "here" => throw KnownCauses.Together(
                            [new OperationCanceledException(token), new HarnessException(HarnessExit.Refused, "a place here could not be told")]),
                        "beside" => throw KnownCauses.Together(
                            [new OperationCanceledException(token), new HarnessException(HarnessExit.Refused, "a lock here does not read")]),
                        _ => throw new OperationCanceledException(token),
                    };
                },
            },
            ledger,
            stop.Token));

        Assert.Equal(
            (HarnessExit.Cancelled, "Interrupted before completion. Then, met beside it: a place here could not be told. "
                + "Then, met beside it: a lock here does not read. "
                + "Then, met beside it: ssh pi ended 'clean' for leg 'pi', as it was stopped there: the lock file there could not be read."),
            (raised.ExitCode, raised.Message));
        Assert.Equal(["pi"], ledger.Entries.Select(entry => entry.Leg));
        Assert.Equal(["here", "beside", "endless"], ledger.Unfinished);
        Assert.Contains("The run was interrupted; 3 leg(s) reached no verdict: here, beside, endless", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run stopped while one leg met a refusal of the run, and no leg's own end is the stop, ends as the stop all the same.
    /// Red where the executor raises the refusal alone: the stopped run ends in the refusal's code, the stop said by nothing.
    /// </summary>
    [Fact]
    public async Task AStopThatNoLegRaised_BesideARefusal_StillEndsTheRun()
    {
        var factory = new HarnessFactory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("only")],
                RunLeg = async (_, _) =>
                {
                    await stop.CancelAsync();
                    throw new HarnessException(HarnessExit.Refused, "the lock here does not read");
                },
            },
            new LegLedger(factory.Output, "clean"),
            stop.Token));

        Assert.Equal(
            (HarnessExit.Cancelled, "Interrupted before completion. Then, met beside it: the lock here does not read."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A leg whose work met a path whose destination could not be told refuses the run, naming the place the walk could not
    /// see past: the harness could not run there, which is neither the leg failing nor a defect - never poisoned, and no
    /// verdict of the leg's that says otherwise. The refusal carries the place itself (HarnessException.Untold), raised for
    /// the bare path by the one owner of a refusal of the run (KnownCauses.RefusalOfTheRun), so whoever reads the run's end
    /// finds the place, never only its words. Red where the refusal made for a bare untold path leaves the place out.
    /// </summary>
    [Fact]
    public async Task ALegThatMetAnUntoldPath_RefusesTheRun_NamingThePlace_NeverPoisoned()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/tree/.legs/locked/x", "/tree/.legs/locked", "is a directory this process may not look in");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("locked")],
                RunLeg = (_, _) => throw untold,
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Equal(
            "Where '/tree/.legs/locked/x' leads cannot be told past '/tree/.legs/locked', which is a directory this process may not look in: "
                + "a name past it may be a link that leads anywhere, so nothing was done through that path; let this user look there, or use "
                + "a path that does not pass it.",
            raised.Message);
        Assert.Same(untold, raised.InnerException);
        Assert.Same(untold, raised.Untold);
        Assert.DoesNotContain(ledger.Entries, entry => entry.Verdict == LegVerdict.Poisoned);
    }

    /// <summary>
    /// An end a leg's work raised that what it means refuses the run (KnownCauses.Meaning) - a configuration that does not
    /// load, a place held made once that was removed - is that refusal of the run, as a command it ended would be: the run
    /// ends in its code, 12 or 13, in its own words, the end kept as its cause, and no line recorded for one fact that is the
    /// same for every leg - never poisoned, read by the type it was raised as. Red where the one owner of a refusal of the
    /// run (KnownCauses.RefusalOfTheRun) reads only the types raised as refusals.
    /// </summary>
    [Theory]
    [InlineData("config")]
    [InlineData("removed")]
    public async Task AnEndWhoseMeaningRefusesTheRun_RefusesItInThatCode_NeverPoisoned(string end)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        Exception ending = end == "config"
            ? new DssHarness.Core.Configuration.ConfigException("config.json: 'defaults.maxParallelLegs' must be a number.")
            : new PlaceRemovedException("/runs/r1/asks/s1", "/runs/r1/asks/s1/work", new DirectoryNotFoundException("gone"));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) => throw ending,
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (end == "config" ? HarnessExit.ConfigInvalid : HarnessExit.Refused, ending.Message),
            (raised.ExitCode, raised.Message));
        Assert.Same(ending, raised.InnerException);
        Assert.Empty(ledger.Entries);
    }

    /// <summary>
    /// A leg's end kept beside a place the walk could not see past, met as its set-ups were let go
    /// (KnownCauses.BesideFailure), reads as that end alone, by its own type - a program that would not start failed, never
    /// skipped-tool-missing; a heavy program given no slot not-admitted, and a phase's output unread or inputs unwatched
    /// unmeasured, never poisoned - the place said after its words; its line is recorded, and then the place refuses the
    /// run (13). Red where the verdict is read from the type the two were raised together as, or where the place no longer
    /// refuses the run (KnownCauses.KeptBeside, Verdicts.ForFailure, LegExecutor, LegEntry.WithRefusalMet).
    /// </summary>
    [Theory]
    [InlineData("start", "failed")]
    [InlineData("slot", "not-admitted")]
    [InlineData("unread", "unmeasured")]
    [InlineData("unwatched", "unmeasured")]
    [InlineData("failed", "failed")]
    public async Task ALegsEndKeptBesideAPlaceMetLettingItGo_ReadsAsThatEndAlone_ThenThePlaceRefusesTheRun(string end, string verdict)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        Exception ending = end switch
        {
            "start" => new DssHarness.Core.Processes.ProgramStartException("build/bench", "'build/bench' could not be started: Exec format error"),
            "slot" => new ProcessSlotRefusedException("native", "build", "not admitted after 1 minute(s)"),
            "unread" => new PhaseOutputUnreadException("build.log", "it was written again since"),
            "unwatched" => InputsUnwatchedException.BySystem(new IOException("the system's limit on watches was reached")),
            _ => new HarnessException(HarnessExit.CommandFailed, "the leg's own end."),
        };

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) => throw KnownCauses.BesideFailure(ending, untold),
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(untold).Message), (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);

        var line = Assert.Single(ledger.Entries);

        Assert.Equal(
            (verdict, KnownCauses.Then(ending.Message, KnownCauses.Refusal(untold).Message), (HarnessException?)null),
            (Verdicts.Describe(line.Verdict).Display, line.Detail, line.EndsTheRun));
    }

    /// <summary>
    /// A refusal of the run a leg's work raised, kept beside a place met as its set-ups were let go, ends the run in the
    /// refusal's own code - a configuration's 12, never the place's 13 - its words first and the place's after them, the
    /// place carried, and no line recorded, as a refusal of the run alone ends it (KnownCauses.MeaningAmong,
    /// KnownCauses.RefusalBegun). Red where the place's code replaces the refusal's.
    /// </summary>
    [Fact]
    public async Task ARefusalOfTheRunKeptBesideAPlaceMetLettingItGo_EndsTheRunInItsOwnCode_ThePlaceSaidAfterIt()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var refused = new HarnessException(HarnessExit.ConfigInvalid, "the leg's runner names no program.");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) => throw KnownCauses.BesideFailure(refused, untold),
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, KnownCauses.Then(refused.Message, KnownCauses.Refusal(untold).Message)),
            (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);
        Assert.Empty(ledger.Entries);
    }

    /// <summary>
    /// A leg's end kept beside a place met as its set-ups were let go, and that kept beside a defect met after it - each
    /// level an end kept beside what was met - is the defect among them, as the one reader of several things met together
    /// reads them (KnownCauses.MeaningAmong): recorded poisoned, its first end's own type and words first and each thing met
    /// said after them in the order met, every line kept, and the run ends 70 by it - never the verdict its first end comes
    /// to alone, nor refused by the place beside the defect. Red where the line is read from its first end alone
    /// (Verdicts.ForFailure), or the place refuses the run over the defect (LegEntry.WithRefusalMet).
    /// </summary>
    [Theory]
    [InlineData("start")]
    [InlineData("slot")]
    [InlineData("unread")]
    [InlineData("unwatched")]
    [InlineData("failed")]
    public async Task ALegsEndKeptBesideAPlaceThenADefect_IsRecordedPoisoned_AndTheRunEnds70_SayingEach(string end)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var defect = new InvalidOperationException("the holds' record was disposed.");
        Exception ending = end switch
        {
            "start" => new DssHarness.Core.Processes.ProgramStartException("build/bench", "'build/bench' could not be started: Exec format error"),
            "slot" => new ProcessSlotRefusedException("native", "build", "not admitted after 1 minute(s)"),
            "unread" => new PhaseOutputUnreadException("build.log", "it was written again since"),
            "unwatched" => InputsUnwatchedException.BySystem(new IOException("the system's limit on watches was reached")),
            _ => new HarnessException(HarnessExit.CommandFailed, "the leg's own end."),
        };

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) => throw KnownCauses.BesideFailure(KnownCauses.BesideFailure(ending, untold), defect),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var line = Assert.Single(ledger.Entries);

        Assert.Equal((LegVerdict.Poisoned, (HarnessException?)null), (line.Verdict, line.EndsTheRun));
        Assert.StartsWith(
            $"{KnownCauses.Then(KnownCauses.Then($"{ending.GetType().Name}: {ending.Message}", KnownCauses.Refusal(untold).Message), KnownCauses.Meaning(defect).Message)} (this process held ",
            line.Detail,
            StringComparison.Ordinal);
        Assert.Equal(HarnessExit.InternalError, ledger.Build(0).ExitCodeGiven(execution.Cancelled, execution.Unfinished));
    }

    /// <summary>
    /// A leg stopped as its set-ups were let go, where letting them go met a place the walk could not see past, reaches no
    /// verdict: the stop ends the run as a stop does (130), the place said after its words - never a poisoned line read from
    /// the type the two were raised together as (LegExecutor, KnownCauses.KeptBeside).
    /// </summary>
    [Fact]
    public async Task ALegsStopKeptBesideAPlaceMetLettingItGo_EndsTheRunAsAStop()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        using var stop = new CancellationTokenSource();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) =>
                {
                    stop.Cancel();
                    throw KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), untold);
                },
            },
            ledger,
            stop.Token));

        Assert.Equal(
            (HarnessExit.Cancelled, KnownCauses.Then("Interrupted before completion.", KnownCauses.Refusal(untold).Message)),
            (raised.ExitCode, raised.Message));
        Assert.Empty(ledger.Entries);
    }

    /// <summary>
    /// A leg stopped, where letting it go met one thing and then another, is still a stop: the end each kept end keeps is
    /// read back to the first (KnownCauses.FirstEnd), so the run ends as a stop does (130), each thing met said after the
    /// stop's words in the order met - never a poisoned line read from the stop's words kept beside the first thing met.
    /// </summary>
    [Fact]
    public async Task ALegsStopKeptBesideOneThingMetThenAnother_EndsTheRunAsAStop()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var start = new DssHarness.Core.Processes.ProgramStartException("compose", "'compose' could not be started: No such file or directory");
        using var stop = new CancellationTokenSource();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) =>
                {
                    stop.Cancel();
                    throw KnownCauses.BesideFailure(KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), start), untold);
                },
            },
            ledger,
            stop.Token));

        Assert.Equal(
            (HarnessExit.Cancelled, KnownCauses.Then(KnownCauses.Then("Interrupted before completion.", start.Message), KnownCauses.Refusal(untold).Message)),
            (raised.ExitCode, raised.Message));
        Assert.Empty(ledger.Entries);
    }

    /// <summary>
    /// A leg stopped beside a place met letting it go, the two said in other words - a host's restarts said on what ended it
    /// (HostRestarts.On) - is still a stop: read through those words back to the first end (KnownCauses.FirstEnd), so the
    /// run ends as a stop does (130) in them - never a poisoned line read from a refusal in the stop's code. Red where the
    /// first end is read through ends kept beside what was met alone.
    /// </summary>
    [Fact]
    public async Task ALegsStopBesideAPlace_SaidInAHostsRestartsWords_EndsTheRunAsAStop()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var restarts = HostRestarts.None.Then("the host's DssHarness exited 70");
        using var stop = new CancellationTokenSource();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) =>
                {
                    stop.Cancel();
                    throw restarts.On(KnownCauses.Beside(new OperationCanceledException(stop.Token), untold))!;
                },
            },
            ledger,
            stop.Token));

        Assert.Equal(
            (HarnessExit.Cancelled, $"{KnownCauses.Then("Interrupted before completion.", KnownCauses.Refusal(untold).Message)} (retried once: the host's DssHarness exited 70)"),
            (raised.ExitCode, raised.Message));
        Assert.Empty(ledger.Entries);
    }

    /// <summary>
    /// A leg stopped, where letting it go met a defect, is recorded poisoned - the stop's own type and words, the defect said
    /// after them - and the run ends stopped with every other leg's line: never the two raised on together as a defect, which
    /// the run's own reading cannot read, so its report and every line were lost to an exit 70 (LegExecutor, Verdicts.Unnamed).
    /// </summary>
    [Fact]
    public async Task ALegsStopKeptBesideADefectMetLettingItGo_IsRecordedPoisoned_AndTheRunEndsStopped()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        using var stop = new CancellationTokenSource();

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native"), Leg("other")],
                RunLeg = (leg, _) =>
                {
                    if (leg.Name == "other")
                    {
                        return Task.FromResult<LegEntry?>(Passed(leg));
                    }

                    stop.Cancel();
                    throw KnownCauses.BesideFailure(new OperationCanceledException("the run was stopped.", stop.Token), new InvalidOperationException("the holds' record was disposed."));
                },
            },
            ledger,
            stop.Token);

        var native = ledger.Entries.Single(entry => entry.Leg == "native");

        Assert.True(execution.Cancelled);
        Assert.Equal(LegVerdict.Passed, ledger.Entries.Single(entry => entry.Leg == "other").Verdict);
        Assert.Equal((LegVerdict.Poisoned, (HarnessException?)null), (native.Verdict, native.EndsTheRun));
        Assert.StartsWith(
            "OperationCanceledException: the run was stopped. Then, met beside it: Unexpected InvalidOperationException: the holds' record was disposed. (this process held ",
            native.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose work a refusal of the run ended - its configuration refused, or a place the walk could not see past - where
    /// letting it go met a defect, is recorded poisoned, the refusal's own type and words first and the defect after them,
    /// every other leg's line kept; and the run ends 70 by that line, the refusal said on it - a defect is never hidden behind
    /// a refusal or a place (KnownCauses.MeaningAmong). Never the two raised on together as a defect past the run's own
    /// reading, nor the run refused over the defect (LegExecutor, LegEntry.WithRefusalMet, Verdicts.ForFailure).
    /// </summary>
    [Theory]
    [InlineData("config")]
    [InlineData("place")]
    public async Task ARefusalOfTheRunKeptBesideADefectMetLettingItGo_IsRecordedPoisoned_AndTheRunEnds70(string end)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var defect = new InvalidOperationException("the holds' record was disposed.");
        Exception ending = end == "config" ? new HarnessException(HarnessExit.ConfigInvalid, "the leg's runner names no program.") : untold;

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native"), Leg("other")],
                RunLeg = (leg, _) => leg.Name == "other" ? Task.FromResult<LegEntry?>(Passed(leg)) : throw KnownCauses.BesideFailure(ending, defect),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var native = ledger.Entries.Single(entry => entry.Leg == "native");
        var said = end == "config"
            ? "HarnessException: the leg's runner names no program. Then, met beside it: Unexpected InvalidOperationException: the holds' record was disposed. (this process held "
            : $"UntoldPathException: {untold.Message} Then, met beside it: Unexpected InvalidOperationException: the holds' record was disposed. (this process held ";

        Assert.Equal(LegVerdict.Passed, ledger.Entries.Single(entry => entry.Leg == "other").Verdict);
        Assert.Equal((LegVerdict.Poisoned, (HarnessException?)null), (native.Verdict, native.EndsTheRun));
        Assert.StartsWith(said, native.Detail, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.InternalError, ledger.Build(0).ExitCodeGiven(execution.Cancelled, execution.Unfinished));
    }

    /// <summary>
    /// A leg's defect beside a place the walk could not see past - its work's defect kept beside a place met letting it go, or,
    /// as its set-ups raise what letting them go met, the place a down command's ask met first and the defect another's met
    /// after it (LegSetUps.AroundAsync) - reaches no verdict: it is recorded poisoned by its first end's own type and words, the
    /// other said after them - never the type the two were raised together as - and the run ends 70 by that line, the place
    /// said on it, for a defect is never hidden behind a place (KnownCauses.MeaningAmong). Red where the place refuses the run
    /// over the defect (LegExecutor, Verdicts.Unnamed, LegEntry.WithRefusalMet).
    /// </summary>
    [Theory]
    [InlineData("work")]
    [InlineData("letting go")]
    public async Task ALegsDefectBesideAPlace_IsRecordedPoisonedSayingBoth_AndTheRunEnds70(string met)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var defect = new InvalidOperationException("the phase runner was disposed.");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) => throw (met == "work" ? KnownCauses.BesideFailure(defect, untold) : KnownCauses.Together([untold, defect])),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var line = Assert.Single(ledger.Entries);
        var said = met == "work"
            ? $"InvalidOperationException: the phase runner was disposed. Then, met beside it: {KnownCauses.Refusal(untold).Message} (this process held "
            : $"UntoldPathException: {untold.Message} Then, met beside it: Unexpected InvalidOperationException: the phase runner was disposed. (this process held ";

        Assert.Equal((LegVerdict.Poisoned, (HarnessException?)null), (line.Verdict, line.EndsTheRun));
        Assert.StartsWith(said, line.Detail, StringComparison.Ordinal);
        Assert.False(execution.Cancelled);
        Assert.Equal(HarnessExit.InternalError, ledger.Build(0).ExitCodeGiven(execution.Cancelled, execution.Unfinished));
    }

    /// <summary>
    /// A defect kept beside a place met letting its leg go, and that kept again beside a second defect met letting more go,
    /// is recorded poisoned by the first defect's own type and words, each thing met after it said in the order it was met -
    /// each end it keeps read so in turn, never the type any two were raised together as - and the run ends 70 by it, never
    /// refused by the place (Verdicts.Unnamed, LegEntry.WithRefusalMet). Red where the end kept is read one level down alone:
    /// the line said by the type the first two were raised together as.
    /// </summary>
    [Fact]
    public async Task ALegsDefectKeptBesideAPlaceThenADefect_IsRecordedPoisonedByTheFirstDefect_EachMetSaidInTurn()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var then = new InvalidOperationException("the holds' record was disposed.");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("native")],
                RunLeg = (_, _) => throw KnownCauses.BesideFailure(KnownCauses.BesideFailure(new InvalidOperationException("the phase runner was disposed."), untold), then),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var line = Assert.Single(ledger.Entries);

        Assert.Equal(HarnessExit.InternalError, ledger.Build(0).ExitCodeGiven(execution.Cancelled, execution.Unfinished));
        Assert.Equal((LegVerdict.Poisoned, (HarnessException?)null), (line.Verdict, line.EndsTheRun));
        Assert.StartsWith(
            $"InvalidOperationException: the phase runner was disposed. Then, met beside it: {KnownCauses.Refusal(untold).Message} Then, met beside it: "
                + "Unexpected InvalidOperationException: the holds' record was disposed. (this process held ",
            line.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg's line kept beside what letting its leg go met ends the run once recorded where that refuses the run - after any
    /// refusal the line ends the run with already, said beside it, its code kept and the place carried - and is as it was
    /// where what was met refuses no run, or holds a defect beside the place: a defect is never hidden behind a place
    /// (KnownCauses.MeaningAmong). Red where the line's own refusal is dropped for the place, a failure that refuses nothing is
    /// made one, or a place is lifted out of a defect (LegEntry.WithRefusalMet).
    /// </summary>
    [Fact]
    public void ALinesRefusalMetBeside_IsSaidAfterTheRefusalItEndsTheRunWithAlready()
    {
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var own = new HarnessException(HarnessExit.Refused, "the run's own refusal.");
        var line = new LegEntry { Leg = "native", Verdict = LegVerdict.Stopped, Detail = "3 arm(s): 2 passed, 1 stopped", EndsTheRun = own };

        var both = line.WithRefusalMet(untold).EndsTheRun;
        var keptBesideADefect = line.WithRefusalMet(KnownCauses.BesideFailure(new InvalidOperationException("the holds' record was disposed."), untold)).EndsTheRun;
        var alone = (line with { EndsTheRun = null }).WithRefusalMet(untold).EndsTheRun;
        var unrefusing = line.WithRefusalMet(new HarnessException(HarnessExit.CommandFailed, "a failure that refuses no run."));

        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Then(own.Message, KnownCauses.Refusal(untold).Message), untold),
            (both?.ExitCode, both?.Message, both?.Untold));

        // A place raised together with a defect refuses nothing: the defect is read by the line, never hidden behind the place.
        Assert.Same(own, keptBesideADefect);
        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(untold).Message), (alone?.ExitCode, alone?.Message));
        Assert.Equal(line, unrefusing);
        Assert.Same(own, unrefusing.EndsTheRun);
    }

    [Fact]
    public async Task ALegThatThrows_IsPoisoned_AndTheOthersStillReport()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("broken"), Leg("fine")],
                RunLeg = (leg, _) => leg.Name == "broken"
                    ? throw new InvalidOperationException("the build directory vanished")
                    : Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var broken = execution.Entries.Single(entry => entry.Leg == "broken");

        Assert.Equal(LegVerdict.Poisoned, broken.Verdict);
        Assert.Contains("the build directory vanished", broken.Detail, StringComparison.Ordinal);
        Assert.Equal(LegVerdict.Passed, execution.Entries.Single(entry => entry.Leg == "fine").Verdict);
    }

    /// <summary>
    /// A leg the harness ran out of memory in is file-failed, one another exception ended poisoned; each says how much memory this process held as it gave the leg up, and how much of that
    /// was its managed heap: an OutOfMemoryException reads the same for one object too large to make as for a machine with
    /// nothing left, and only what the process held tells the two apart. A leg whose own work reached no verdict, which is
    /// no exception, says nothing of it.
    /// </summary>
    [Fact]
    public async Task ALegAnExceptionEnded_SaysHowMuchMemoryThisProcessHeld()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("flooded"), Leg("silent"), Leg("broken")],
                RunLeg = (leg, _) => leg.Name == "flooded"
                    ? throw new OutOfMemoryException("Insufficient memory to continue the execution of the program.")
                    : leg.Name == "broken" ? throw new InvalidOperationException("a defect")
                    : Task.FromResult<LegEntry?>(null),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var flooded = execution.Entries.Single(entry => entry.Leg == "flooded");

        var broken = execution.Entries.Single(entry => entry.Leg == "broken");

        Assert.Equal((LegVerdict.FileFailed, LegVerdict.Poisoned), (flooded.Verdict, broken.Verdict));
        Assert.Matches(@"^InvalidOperationException: a defect \(this process held ", broken.Detail);
        Assert.Matches(
            @"^the harness ran out of memory: .*, then run again\. "
            + @"\(this process held [0-9.]+ (bytes|KiB|MiB|GiB|TiB) as it gave the leg up, [0-9.]+ (bytes|KiB|MiB|GiB|TiB) of it its managed heap\)$",
            flooded.Detail);
        Assert.DoesNotContain("this process held", execution.Entries.Single(entry => entry.Leg == "silent").Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A program that will not start once a leg is running is not the harness breaking: recorded as
    /// poisoned, a macOS host's missing cmake read as exit 70, and the whole run with it. Nor is it a
    /// skip. The survey turned away, before anything started, every leg whose host lacked a program it
    /// knew the leg would start; what still will not start is one it could not know about - a file the
    /// build was to make, a binary for another processor - and a leg that cannot start its own program
    /// has failed, whichever way the system refused it.
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("refused")]
    public async Task ALegWhoseProgramWouldNotStart_HasFailed_NeverSkippedNorPoisoned(string how)
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        DssHarness.Core.Processes.ProgramStartException failure = how == "missing"
            ? new DssHarness.Core.Processes.ExecutableNotFoundException("build/bench")
            : new DssHarness.Core.Processes.ProgramStartException("build/bench", "'build/bench' could not be started: Exec format error");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("mac"), Leg("fine")],
                RunLeg = (leg, _) => leg.Name == "mac"
                    ? throw failure
                    : Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var mac = execution.Entries.Single(entry => entry.Leg == "mac");

        Assert.Equal(LegVerdict.Failed, mac.Verdict);
        Assert.Equal(failure.Message, mac.Detail);
        Assert.Contains("build/bench", mac.Detail, StringComparison.Ordinal);
        Assert.Equal(LegVerdict.Passed, execution.Entries.Single(entry => entry.Leg == "fine").Verdict);
    }

    /// <summary>
    /// A leg whose work needed what a phase printed, and could not read it back from its log, is unmeasured, saying
    /// which log and why: nothing was decided on what was left of it, and it is no defect of this tool's. The other
    /// legs still report.
    /// </summary>
    [Fact]
    public async Task ALegWhoseOutputCouldNotBeReadBack_IsUnmeasured_NeverPoisoned()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("unread"), Leg("fine")],
                RunLeg = (leg, _) => leg.Name == "unread"
                    ? throw new PhaseOutputUnreadException("build.log", "it was written again since")
                    : Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var unread = execution.Entries.Single(entry => entry.Leg == "unread");

        Assert.Equal((LegVerdict.Unmeasured, PhaseOutputTests.Unread.Said), (unread.Verdict, unread.Detail));
        Assert.Equal(LegVerdict.Passed, execution.Entries.Single(entry => entry.Leg == "fine").Verdict);
    }

    /// <summary>
    /// A leg whose inputs could not be watched is unmeasured, saying that none of its work was run and why: it is no
    /// defect of this tool's, and nothing about the code. The other legs still report.
    /// </summary>
    [Fact]
    public async Task ALegWhoseInputsCouldNotBeWatched_IsUnmeasured_NeverPoisoned()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var execution = await Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("unwatched"), Leg("fine")],
                RunLeg = (leg, _) => leg.Name == "unwatched"
                    ? throw InputsUnwatchedException.BySystem(new IOException(ScriptedWatchKind.SystemsWords))
                    : Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken);

        var unwatched = execution.Entries.Single(entry => entry.Leg == "unwatched");

        Assert.Equal((LegVerdict.Unmeasured, ScriptedWatchKind.Refused), (unwatched.Verdict, unwatched.Detail));
        Assert.Equal(LegVerdict.Passed, execution.Entries.Single(entry => entry.Leg == "fine").Verdict);
    }

    [Fact]
    public async Task AnInterruptedRun_ReportsWhatWasLeft()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var quickDone = new TaskCompletionSource();

        var run = Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("quick"), Leg("endless")],
                RunLeg = async (leg, token) =>
                {
                    if (leg.Name == "quick")
                    {
                        quickDone.TrySetResult();
                        return Passed(leg);
                    }

                    await Task.Delay(Timeout.Infinite, token);
                    return Passed(leg);
                },
            },
            ledger,
            cancellation.Token);

        await quickDone.Task;
        await cancellation.CancelAsync();

        var execution = await run;

        Assert.True(execution.Cancelled);
        Assert.Equal(["endless"], execution.Unfinished);
        Assert.Equal(["quick"], execution.Entries.Select(entry => entry.Leg));
        Assert.Contains("reached no verdict", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose work answers with its line as the run is interrupted - a sweep saying the arms it had judged, and the
    /// rest stopped - has that line: it is none of the legs left without a verdict, and the run still ends as interrupted.
    /// </summary>
    [Fact]
    public async Task ALegAnsweringAsTheRunIsInterrupted_HasItsLine()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sweeping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [Leg("swept"), Leg("endless")],
                RunLeg = async (leg, token) =>
                {
                    if (leg.Name == "endless")
                    {
                        await Task.Delay(Timeout.Infinite, token);
                    }

                    sweeping.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                    return Passed(leg) with { Verdict = LegVerdict.Stopped, Detail = "2 arm(s): 1 stopped, 1 passed" };
                },
            },
            ledger,
            cancellation.Token);

        await sweeping.Task;
        await cancellation.CancelAsync();

        var execution = await run;

        Assert.True(execution.Cancelled);
        Assert.Equal(["endless"], execution.Unfinished);
        Assert.Equal([("swept", LegVerdict.Stopped, "2 arm(s): 1 stopped, 1 passed")], ledger.Entries.Select(entry => (entry.Leg, entry.Verdict, entry.Detail)));
        Assert.Equal(HarnessExit.Cancelled, ledger.Build(0).ExitCodeGiven(execution.Cancelled, execution.Unfinished));
    }

    [Fact]
    public async Task SelectingNothing_IsRefused()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Executor(factory).RunAsync(
            new LegExecutionRequest
            {
                Legs = [],
                RunLeg = (leg, _) => Task.FromResult<LegEntry?>(Passed(leg)),
            },
            ledger,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
    }

    private static LegExecutor Executor(HarnessFactory factory) => new(factory.Platform, factory.Output);

    private static LegPlan Leg(string name) => new()
    {
        Name = name,
        BuildDirectory = Path.Combine(Path.GetTempPath(), "build", name),
    };

    private static LegPlan Leg(string name, string machine) => Leg(name) with { MachineKey = machine };

    private static LegEntry Passed(LegPlan leg) => new()
    {
        Leg = leg.Name,
        Verdict = LegVerdict.Passed,
        Duration = TimeSpan.FromSeconds(1),
        Emulated = leg.Emulated,
    };

    /// <summary>
    /// Records, per machine, how many of its legs were ever running at one moment.
    /// </summary>
    /// <remarks>
    /// Counted around the whole of a leg's work rather than at one instant, so a cap that is not
    /// applied is caught however the threads happen to interleave: the count only falls when a leg
    /// actually finishes.
    /// </remarks>
    private sealed class MachinePeaks
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, int> _inside = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _peak = new(StringComparer.Ordinal);

        public int Peak(string machine)
        {
            lock (_gate)
            {
                return _peak.TryGetValue(machine, out var peak) ? peak : 0;
            }
        }

        public IDisposable Enter(string machine)
        {
            lock (_gate)
            {
                var inside = _inside.TryGetValue(machine, out var current) ? current + 1 : 1;
                _inside[machine] = inside;

                if (inside > (_peak.TryGetValue(machine, out var peak) ? peak : 0))
                {
                    _peak[machine] = inside;
                }
            }

            return new Exit(this, machine);
        }

        private sealed class Exit(MachinePeaks peaks, string machine) : IDisposable
        {
            public void Dispose()
            {
                lock (peaks._gate)
                {
                    peaks._inside[machine]--;
                }
            }
        }
    }

    /// <summary>
    /// Holds each leg until <paramref name="participants"/> of them are inside at once, and records
    /// how many were ever inside together. A cap that is not applied shows up as a larger peak; a
    /// cap that is too tight shows up as a run that never finishes.
    /// </summary>
    private sealed class Gate(int participants)
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inside;
        private int _peak;

        /// <summary>The most legs that were inside at one moment.</summary>
        public int Peak => Volatile.Read(ref _peak);

        public async Task ArriveAsync(CancellationToken cancellationToken)
        {
            var inside = Interlocked.Increment(ref _inside);

            for (var peak = Volatile.Read(ref _peak); inside > peak; peak = Volatile.Read(ref _peak))
            {
                Interlocked.CompareExchange(ref _peak, inside, peak);
            }

            if (inside >= participants)
            {
                _released.TrySetResult();
            }

            try
            {
                await _released.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _inside);
            }
        }
    }
}
