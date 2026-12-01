using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Testing.Shards;

/// <summary>A leg's tests to run in shards, with everything its test run already decided.</summary>
internal sealed record ShardedLeg
{
    /// <summary>The leg, as the configuration names it.</summary>
    public required string Leg { get; init; }

    /// <summary>Its test phase's name, which each shard's is named after: <c>test.s1of4</c>.</summary>
    public required string Phase { get; init; }

    /// <summary>How its tests are asked to be split.</summary>
    public required ShardSplit Split { get; init; }

    /// <summary>The strategy that serves them.</summary>
    public required ITestShardStrategy Strategy { get; init; }

    /// <summary>Its tests as the strategy reads them, listed into a directory of their own.</summary>
    public required SplitTests Tests { get; init; }

    /// <summary>The phase's own results directory, which the listing's and each process's are under.</summary>
    public required string Results { get; init; }

    /// <summary>The leg's command for a process whose results go to the directory given, on as many cores as given.</summary>
    public required Func<string, int, TestCommand> Command { get; init; }

    /// <summary>How many cores the leg's tests are given together.</summary>
    public required int Cores { get; init; }

    /// <summary>A phase of the name given that starts the command given, as the leg's tests start.</summary>
    public required Func<string, TestCommand, PhaseRequest> Starts { get; init; }

    /// <summary>The verdict a phase of the leg's tests gives.</summary>
    public required Func<PhaseResult, TestCommand, ReachedVerdict> Verdict { get; init; }

    /// <summary>The turns the shards of every leg of its run take; <see langword="null"/> where any number may run at once.</summary>
    public ShardTurns? Turns { get; init; }

    /// <summary>Asks the machine that dispatched the leg how many of its shards may run at once (<see cref="LegWork.GrantShards"/>).</summary>
    public Func<int, CancellationToken, Task<ShardGrant>>? Grant { get; init; }

    /// <summary>Asks the leg's machine to take one shard (<see cref="LegWork.AdmitUnit"/>).</summary>
    public required Func<UnitAdmission, CancellationToken, Task<Admission?>> Admit { get; init; }

    /// <summary>How its machine's memory holds back a shard beside another (<see cref="LegWork.Memory"/>).</summary>
    public UnitMemory? Memory { get; init; }

    /// <summary>Says what the leg is doing now.</summary>
    public required Action<string> Progress { get; init; }

    /// <summary>What its units took before, and take now; <see langword="null"/> where nothing is kept of it.</summary>
    public TestCosts? Costs { get; init; }
}

/// <summary>One process of a leg's tests, ended.</summary>
/// <param name="Phase">What running it produced.</param>
/// <param name="Results">Its own results directory.</param>
/// <param name="Shard">The shard it ran, of as many; <see langword="null"/> where the tests were not split.</param>
/// <param name="NoneRan">Whether its whole reports name tests and say that none of them ran: each was skipped, or disabled.</param>
internal sealed record TestProcess(PhaseResult Phase, string Results, (int Index, int Count)? Shard = null, bool NoneRan = false);

/// <summary>One shard, ended.</summary>
/// <param name="Fact">What the ledger keeps of it.</param>
/// <param name="Reached">What it came to.</param>
/// <param name="Processes">Its processes, in the order they ran: one, or as many as it took to hold its units.</param>
internal sealed record ShardRan(LegShard Fact, ReachedVerdict Reached, IReadOnlyList<TestProcess> Processes)
{
    /// <summary>The process that stands for the shard where it did not pass, as <see cref="LegShard.Phase"/> says.</summary>
    public PhaseResult? Standing => StandingOf(Processes);

    /// <summary>The process of <paramref name="processes"/> that stands for their shard where it did not pass.</summary>
    /// <param name="processes">A shard's processes, in the order they ran.</param>
    public static PhaseResult? StandingOf(IReadOnlyList<TestProcess> processes)
        => PhaseResult.LastFailing(processes.Select(process => process.Phase)) ?? processes.LastOrDefault()?.Phase;

    /// <summary>Whether a bound stopped one of its processes: it hung, or ran past its time.</summary>
    public bool Stopped => Processes.Any(process => process.Phase.Stopped != PhaseStop.None);

    /// <summary>
    /// What <paramref name="reached"/>, each of a part of one leg's tests, come to together: the worst of them, but that
    /// tests that failed, or passed unwitnessed, are never hidden by others the machine did not take. Those say nothing of
    /// the code, and run again later; their refusal is said beside what did fail.
    /// </summary>
    /// <param name="reached">What each came to, at least one, in the order a tie is settled by.</param>
    public static ReachedVerdict Together(IReadOnlyList<ReachedVerdict> reached)
    {
        ArgumentNullException.ThrowIfNull(reached);

        var refused = reached.Where(part => part.Verdict == LegVerdict.NotAdmitted).ToList();
        var ran = reached.Where(part => part.Verdict != LegVerdict.NotAdmitted).ToList();

        if (refused.Count == 0 || !ran.Any(part => Verdicts.IsFailure(part.Verdict)))
        {
            return ReachedVerdict.WorstOf(reached);
        }

        var worst = ReachedVerdict.WorstOf(ran);

        return worst with
        {
            Detail = $"{worst.Detail}; {refused[0].Detail}" + (refused.Count == 1 ? string.Empty : $" - and {ReportText.Counted(refused.Count - 1, "shard")} more not admitted"),
        };
    }
}

/// <summary>
/// Runs one leg's tests in shards, over the leg's one build: the units its runner lists are dealt (<see cref="ShardDealer"/>),
/// each shard is a process of its own - more than one, in turn, where one could not be given all its units - and what each
/// reported is held to what it was dealt. A shard that passed is one whose processes all did and whose reports hold every
/// test it was dealt and no other, so a runner that ended early, or chose fewer tests than it was given, or more, is never
/// green.
/// </summary>
/// <remarks>
/// <para>
/// The shards run beside each other, as many as the memory, the run and the machine let (<see cref="ShardStarts"/>): each
/// holds its turn within the run and its slot of the machine's process class only while its processes work, gives both back
/// however they end, and asks for nothing more while it holds them. Its leg holds its heavy slot meanwhile, and nothing that
/// holds a process slot ever waits for one of those.
/// </para>
/// <para>
/// Where the machine that dispatched the leg says how many may run at once, it is asked once, as they are ready to start,
/// and told once every one of their processes has ended, however they did (<see cref="ShardGrant"/>).
/// </para>
/// <para>
/// A unit that must run alone (<see cref="TestUnit.Alone"/>) - which its runner keeps within one process, and cannot across
/// several - runs once every shard's other units have ended: one process at a time, still of the shard it was dealt to.
/// </para>
/// </remarks>
/// <param name="phases">Starts each process, and the runner's listing.</param>
/// <param name="fileSystem">Keeps what each is given, and reads its reports.</param>
/// <param name="time">Says when each process starts.</param>
internal sealed class ShardedTests(PhaseRunner phases, IFileSystem fileSystem, TimeProvider time)
{
    /// <summary>Where a shard's whole list of units not reported is, as its detail says it after <c>all in</c>.</summary>
    private const string WholeUnreported = "the shard's unreported, in the ledger and --json";

    /// <summary>Where its whole list of tests it was not dealt is, said so too.</summary>
    private const string WholeUndealt = "the shard's undealt, in the ledger and --json";

    /// <summary>What the listing's results directory, and its phase's name after the tests', are called.</summary>
    internal const string Listing = "list";

    private readonly PhaseRunner _phases = phases;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly TimeProvider _time = time;
    private readonly long _made = time.GetTimestamp();

    /// <summary>The strategy that serves <paramref name="tests"/>, refused where none does or more than one might, or where they cannot be split as their command runs them.</summary>
    /// <param name="strategies">The strategies there are.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="tests">Its tests.</param>
    /// <exception cref="HarnessException">No one strategy serves them, or they cannot be split.</exception>
    public static ITestShardStrategy StrategyFor(IReadOnlyList<ITestShardStrategy> strategies, string leg, SplitTests tests)
    {
        IReadOnlyList<ITestShardStrategy> serving = [.. strategies.Where(candidate => candidate.Matches(tests))];

        if (serving is not [var strategy])
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                serving.Count == 0
                    ? $"Leg '{leg}' runs its tests with '{tests.Invocation.Runner}', whose tests no shard strategy of this build can split, so nothing was run. "
                        + $"Shards are for {Named(strategies)}: run its tests without {ShardSplit.ShardsOption}."
                    : $"Leg '{leg}' runs its tests with '{tests.Invocation.Runner}', and what it is given says that it is each of {Named(serving)}, so nothing was run: "
                        + $"run its tests without {ShardSplit.ShardsOption}.");
        }

        return strategy.Problem(tests) is { } problem
            ? throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{leg}' cannot run its tests in shards, so nothing was run: {problem}. Change its test settings, or run its tests without {ShardSplit.ShardsOption}.")
            : strategy;

        static string Named(IReadOnlyList<ITestShardStrategy> named) => string.Join(", ", named.Select(served => served.Runner).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Runs <paramref name="leg"/>'s tests in shards, and answers what each came to, in order, and how long at least one of
    /// their processes ran: the wait for a turn or a slot of a shard beside none that ran is no test's time.
    /// </summary>
    /// <param name="leg">The leg's tests.</param>
    /// <param name="cancellationToken">Stops every shard, whose slots are given back.</param>
    /// <exception cref="HarnessException">
    /// The tests could not be listed, the leg's command chose none, or none that would run, none are the shard's that was
    /// asked for alone, or the runner cannot be given a shard's: no test was run, and only this leg fails. Or the machine's
    /// queue could not be read.
    /// </exception>
    public async Task<(LegShards Fact, IReadOnlyList<ShardRan> Shards, TimeSpan Worked)> RunAsync(ShardedLeg leg, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(leg);

        // Everything an earlier run of the phase left is gone: every directory under it is made new as it is needed, so what
        // is read there after is this run's, and no shard of another split stands beside its own.
        TestResults.MakeEmpty(_fileSystem, leg.Results);
        _fileSystem.CreateDirectory(leg.Tests.Results);

        leg.Progress("lists its tests, to deal them to its shards");

        var asked = 0;
        var tests = leg.Tests with { Ask = (command, token) => AskAsync(leg, command, ++asked, token) };
        var listing = await leg.Strategy.ListAsync(tests, cancellationToken).ConfigureAwait(false);
        var (shards, dealtTo) = listing is null ? (SplitByTheRunner(leg.Split), []) : Deal(leg, listing);
        var atOnce = Math.Min(shards.Count, leg.Turns?.Most ?? shards.Count);
        var cores = Math.Max(1, leg.Cores / atOnce);

        // Every shard's processes are made ready before any starts, and before any slot is asked for, which is held for
        // what runs and nothing else: a choice the runner cannot be given is refused with no test run.
        var running = new List<Running>();

        foreach (var shard in shards)
        {
            var next = Next(leg, shard, cores);

            running.Add(shard.Units is { } units
                ? new Running(shard, Given(units.Where(unit => !Alone(unit)), next), Given(units.Where(Alone), next))
                : new Running(shard, new Part([], [leg.Strategy.Split(tests, shard.Index, shard.Count, next())]), new Part([], [])));
        }

        foreach (var run in running.SelectMany(shard => shard.Parts).SelectMany(part => part.Runs))
        {
            RefuseReread(run.Command);
        }

        // The only shard run here has no other to wait for, and its runner keeps its own units apart.
        bool Alone(TestUnit unit) => unit.Alone && shards.Count > 1;

        Part Given(IEnumerable<TestUnit> chosen, Func<ShardRun> next)
            => chosen.ToList() is { Count: > 0 } units ? new Part(units, leg.Strategy.Give(tests, listing!, units, next)) : new Part([], []);

        LegShards Fact(IEnumerable<LegShard> ran)
            => new(leg.Split.Shards, leg.Split.Shard, listing?.Units.Count, [.. ran], listing is null ? null : ShardDealer.FingerprintOf(listing.Units));

        leg.Progress($"runs its tests in {Fact(shards.Select(shard => shard.Fact(0, LegVerdict.Passed))).Describe()}");

        using (var granted = await GrantedAsync(leg, atOnce, cancellationToken).ConfigureAwait(false))
        {
            // None starts where none may: each is what that machine did not take.
            running.ForEach(shard => shard.Refusal = granted?.Refusal);

            var starts = new ShardStarts(granted is { Refusal: null } ? new ShardTurns(granted.Count) : leg.Turns, leg.Admit, leg.Memory, leg.Progress);

            await BesideEachOtherAsync(leg, running, starts, cancellationToken).ConfigureAwait(false);

            // What must run alone, once nothing else of the leg's tests does: one process at a time.
            foreach (var shard in running)
            {
                await ShardAsync(leg, shard, shard.Alone, starts, cancellationToken).ConfigureAwait(false);
            }
        }

        var seconds = new Dictionary<string, double>(StringComparer.Ordinal);

        // Where every shard runs, one of their processes must show that a test ran, as the leg's whole run must. The other
        // shards of one run alone run elsewhere; what a listing says would run none of its tests was refused already.
        var shownHere = running.Any(shard => shard.Ran.Any(process => process.Phase.Witnessed == true));
        var ran = running.Select(shard => Ended(leg, shard, listing, dealtTo, shownHere, seconds)).ToList();

        leg.Costs?.Keep(leg.Leg, seconds);

        return (Fact(ran.Select(shard => shard.Fact)), ran, Worked(running.SelectMany(shard => shard.Ran)));
    }

    /// <summary>Refuses what cmd.exe would read again as its own, and so run or change, of a batch file's arguments: no process is ever started with it.</summary>
    private static void RefuseReread(TestCommand command)
    {
        if (BatchFiles.Is(command.Program) && BatchFiles.Reread(command.Arguments) is { } reread)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{command.Program}' is a batch file, whose arguments cmd.exe reads again, and what a shard would be given - '{reread}' - holds "
                + $"what cmd reads as its own: one of {BatchFiles.Said}. No test was run. Start the program the batch file starts instead.");
        }
    }

    /// <summary>
    /// How many of its shards the machine that dispatched <paramref name="leg"/> lets run at once, of
    /// <paramref name="atOnce"/> that could; <see langword="null"/> where it is not asked.
    /// </summary>
    private static async Task<ShardGrant?> GrantedAsync(ShardedLeg leg, int atOnce, CancellationToken cancellationToken)
    {
        if (leg.Grant is not { } grant)
        {
            return null;
        }

        leg.Progress($"asks the machine that dispatched it how many of its shards may run at once, of {atOnce.ToString(CultureInfo.InvariantCulture)} that could");

        return await grant(atOnce, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How long at least one of <paramref name="processes"/> ran, each time counted once however many did.</summary>
    private static TimeSpan Worked(IEnumerable<Process> processes)
    {
        var (worked, until) = (TimeSpan.Zero, TimeSpan.Zero);

        foreach (var process in processes.OrderBy(process => process.Started))
        {
            var ended = process.Started + process.Phase.Duration;

            if (ended > until)
            {
                worked += ended - (process.Started > until ? process.Started : until);
                until = ended;
            }
        }

        return worked;
    }

    /// <summary>Every shard asked for, as the runner splits its own tests.</summary>
    private static IReadOnlyList<Dealt> SplitByTheRunner(ShardSplit split)
        => [.. Enumerable.Range(1, split.Shards).Where(shard => split.Shard is null || shard == split.Shard).Select(shard => new Dealt(shard, split.Shards, null))];

    /// <summary>
    /// The shards <paramref name="listing"/>'s units are dealt to, the one asked for alone where one was, and by the name of
    /// each test listed, the shard it was dealt to, whether that runs here or not.
    /// </summary>
    private static (IReadOnlyList<Dealt> Shards, Dictionary<string, string> DealtTo) Deal(ShardedLeg leg, TestListing listing)
    {
        if (listing.Units.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{leg.Strategy.Runner} listed no test of the leg's build that its command chooses, so no shard has any. No test was run.");
        }

        // Told here, for every shard alike: one run alone is not asked to show that a test ran, as its others may.
        if (listing.Units.All(unit => unit.Tests.Count > 0 && unit.Tests.All(test => test.Off)))
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{leg.Strategy.Runner} lists {ReportText.Counted(listing.Units.Sum(unit => unit.Tests.Count), "test")} of the leg's build that its "
                + "command chooses, and says it would run none of them: each is skipped or disabled, or runs only where that is asked "
                + "for. No test was run.");
        }

        // One shard run by itself is dealt by counts alone: no other machine that runs one of them has this one's times.
        var dealt = ShardDealer.Deal(listing.Units, leg.Split.Shards, leg.Split.Shard is null ? leg.Costs?.Of(leg.Leg) : null);
        var every = dealt.Select((units, at) => new Dealt(at + 1, leg.Split.Shard is null ? dealt.Count : leg.Split.Shards, units)).ToList();
        var dealtTo = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var shard in every)
        {
            foreach (var name in shard.Units!.SelectMany(unit => unit.Names))
            {
                dealtTo.TryAdd(name, shard.Name);
            }
        }

        if (leg.Split.Shard is not { } only)
        {
            return (every, dealtTo);
        }

        return only <= every.Count
            ? ([every[only - 1]], dealtTo)
            : throw new HarnessException(
                HarnessExit.CommandFailed,
                $"shard {only} of {leg.Split.Shards} holds none of the leg's {ReportText.Counted(listing.Units.Count, "unit")}, which are dealt to "
                + $"{ReportText.Counted(dealt.Count, "shard")} at most. No test was run: give {ShardSplit.ShardsOption} {dealt.Count} or fewer.");
    }

    /// <summary>Makes each process of a shard: the leg's command, with a new results directory of its own, named for the shard and then numbered.</summary>
    private Func<ShardRun> Next(ShardedLeg leg, Dealt shard, int cores)
    {
        var made = 0;

        return () =>
        {
            var results = Path.Combine(leg.Results, ++made == 1 ? shard.Name : string.Create(CultureInfo.InvariantCulture, $"{shard.Name}.{made}"));

            _fileSystem.CreateDirectory(results);

            return new ShardRun(leg.Command(results, cores), results);
        };
    }

    /// <summary>
    /// Runs every shard's units that may run beside the others'. The first that cannot go on - its program would not start,
    /// the run was stopped - stops the others, and is what is thrown once each has ended.
    /// </summary>
    private async Task BesideEachOtherAsync(ShardedLeg leg, IReadOnlyList<Running> shards, ShardStarts starts, CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ExceptionDispatchInfo? first = null;

        async Task RunAsync(Running shard)
        {
            try
            {
                await ShardAsync(leg, shard, shard.Beside, starts, stopping.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (Interlocked.CompareExchange(ref first, ExceptionDispatchInfo.Capture(ex), null) is null)
                {
                    await stopping.CancelAsync().ConfigureAwait(false);
                }
            }
        }

        await Task.WhenAll(shards.Select(RunAsync)).ConfigureAwait(false);

        first?.Throw();
    }

    /// <summary>
    /// Runs <paramref name="part"/> of the shard once it may start (<see cref="ShardStarts"/>), its processes one after
    /// another, and gives back what it held however they end: where it has none, nothing is asked for, and where the machine
    /// does not take the shard, none is started.
    /// </summary>
    private async Task ShardAsync(ShardedLeg leg, Running shard, Part part, ShardStarts starts, CancellationToken cancellationToken)
    {
        if (shard.Refusal is not null || part.Runs.Count == 0)
        {
            return;
        }

        using var start = await starts.StartAsync(shard.Dealt.Name, cancellationToken).ConfigureAwait(false);

        if (start.Refusal is { } refusal)
        {
            shard.Refusal = refusal;
            return;
        }

        part.Taken = true;

        foreach (var run in part.Runs)
        {
            var asked = leg.Starts($"{leg.Phase}.{Path.GetFileName(run.Results)}", run.Command);

            // A command of this tool one of its tests starts runs under this slot, and waits for none.
            if (start.Record is { } record)
            {
                asked = asked with
                {
                    Environment = new Dictionary<string, string?>(asked.Environment, StringComparer.OrdinalIgnoreCase) { [LegAdmission.ProcessSlotVariable] = record },
                };
            }

            var started = _time.GetElapsedTime(_made);
            var phase = await _phases.RunAsync(asked, cancellationToken).ConfigureAwait(false);

            shard.Ran.Add(new Process(run, phase, started));
        }
    }

    /// <summary>
    /// What a shard came to: its processes' verdicts, what it reported held to what it was dealt, and what of it its
    /// machine did not take (<see cref="ShardRan.Together"/>). A process whose reports say none of its tests ran is asked
    /// for no match of the success pattern, which only tests that ran need print, where the leg's tests are known to run
    /// without it: where <paramref name="shownHere"/> says another process here ran some, or where one shard is run alone.
    /// </summary>
    private ShardRan Ended(
        ShardedLeg leg,
        Running shard,
        TestListing? listing,
        Dictionary<string, string> dealtTo,
        bool shownHere,
        Dictionary<string, double> seconds)
    {
        var dealt = shard.Dealt;
        var (unreported, undealt, unread) = Read(leg, shard, listing, dealtTo, shownHere, seconds);
        var took = shard.Ran.Aggregate(TimeSpan.Zero, (sum, ran) => sum + ran.Phase.Duration);
        var came = new List<ReachedVerdict>();

        if (shard.Ran.Count > 0)
        {
            var tested = ReachedVerdict.WorstOf([.. shard.Ran.OrderBy(ran => ran.Phase.Stopped == PhaseStop.None).Select(ran => leg.Verdict(ran.Phase, ran.Run.Command))]);

            // What its machine did not take of it never ran, which its refusal says: only what did is held to its reports.
            if (dealt.Units is not null && Wrong(shard, unreported, undealt, unread, listing?.MayBeGone) is { } wrong)
            {
                tested = tested.Verdict == LegVerdict.Passed
                    ? ReachedVerdict.Of(LegVerdict.Failed, $"{leg.Phase}.{dealt.Name} exited 0: {wrong}")
                    : ReachedVerdict.Of(Verdicts.Worst([tested.Verdict, LegVerdict.Failed]), $"{tested.Detail}; {wrong}");
            }

            came.Add(tested);
        }

        if (shard.Refusal is { } refusal)
        {
            came.Add(ReachedVerdict.Of(LegVerdict.NotAdmitted, $"{dealt.Name}: {refusal}"));
        }

        var reached = ShardRan.Together(came) with { Named = [.. unreported, .. undealt.Select(test => test.Describe())] };
        List<TestProcess> processes = [.. shard.Ran.Select(ran => new TestProcess(ran.Phase, ran.Run.Results, (dealt.Index, dealt.Count), ran.NoneRan))];
        var passed = reached.Verdict == LegVerdict.Passed;
        var fact = dealt.Fact(LedgerReport.Seconds(took), reached.Verdict) with
        {
            Detail = passed ? null : reached.Detail,
            Unreported = unreported.Count == 0 ? null : unreported,
            Undealt = undealt.Count == 0 ? null : undealt,
            Phase = passed ? null : ShardRan.StandingOf(processes)?.Phase,
        };

        return new ShardRan(fact, reached, processes);
    }

    /// <summary>
    /// What is wrong with what a shard reported of what its machine took of it, to follow what its processes came to;
    /// <see langword="null"/> where every test of that is there, and no other.
    /// </summary>
    private static string? Wrong(Running shard, IReadOnlyList<string> unreported, IReadOnlyList<UndealtTest> undealt, string? unread, string? mayBeGone)
    {
        var taken = shard.Parts.Where(part => part.Taken).SelectMany(part => part.Units).Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> lost = [.. unreported.Where(taken.Contains)];
        var wrong = new List<string>();

        if (unread is not null)
        {
            wrong.Add(unread);
        }

        if (lost.Count > 0)
        {
            wrong.Add(
                $"it did not report {lost.Count} of the {ReportText.Counted(taken.Count, "unit")} it was dealt whole: {Names.Line(lost, WholeUnreported)}"
                + (mayBeGone is null ? string.Empty : $" ({mayBeGone})"));
        }

        if (undealt.Count > 0)
        {
            wrong.Add($"it reported {ReportText.Counted(undealt.Count, "test")} it was not dealt: {Names.Line([.. undealt.Select(test => test.Describe())], WholeUndealt)}");
        }

        return wrong.Count == 0 ? null : string.Join("; ", wrong);
    }

    /// <summary>
    /// Reads the shard's reports: the units it was dealt that they do not hold every test of, by name; the tests they hold
    /// that it was not dealt, by name; and why a report could not be read whole. What each unit they do hold took is added
    /// to <paramref name="seconds"/>, where they say it of all its tests. A test is held as often as it was listed - each of
    /// a theory's rows its runner listed under one name - or more often: how many a theory has when it runs is its own. Where
    /// the leg's tests are known to run, a process whose whole report names tests and says none ran is asked for no match of
    /// the success pattern; and where <paramref name="shownHere"/> says another process here ran some, it may end as its
    /// runner ends where it finds no test (<see cref="ITestShardStrategy.NoTests"/>). One shard run alone may not: the
    /// others' processes run elsewhere, and nothing here shows that any found one. Of a shard its runner split itself
    /// nothing is known to hold its reports to.
    /// </summary>
    private (IReadOnlyList<string> Unreported, IReadOnlyList<UndealtTest> Undealt, string? Unread) Read(
        ShardedLeg leg,
        Running shard,
        TestListing? listing,
        Dictionary<string, string> dealtTo,
        bool shownHere,
        Dictionary<string, double> seconds)
    {
        var shown = shownHere || leg.Split.Shard is not null;
        var sources = new SourceFiles(_fileSystem, leg.Tests.Start);
        var units = shard.Dealt.Units ?? [];
        var undealt = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        var listed = units
            .SelectMany(unit => unit.Tests.Count == 0 ? [unit.Name] : unit.Tests.Select(test => test.Name))
            .GroupBy(name => name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new Reported(group.Count()), StringComparer.Ordinal);
        string? unread = null;

        for (var at = 0; at < shard.Ran.Count; at++)
        {
            var process = shard.Ran[at];
            var (run, phase) = (process.Run, process.Phase);
            var (named, ran) = (false, false);
            var problem = ShardReports.Read(_fileSystem, run, leg.Strategy.Reports, sources, test =>
            {
                (named, ran) = (true, ran || test.Ran);

                if (listing is not null && leg.Strategy.ListedAs(test).Any(listing.Needed.Contains))
                {
                    return;
                }

                if (leg.Strategy.ListedAs(test).FirstOrDefault(listed.ContainsKey) is { } name)
                {
                    listed[name].Add(test.Seconds);
                }
                else if (shard.Dealt.Units is not null)
                {
                    var other = leg.Strategy.ListedAs(test).FirstOrDefault(dealtTo.ContainsKey);

                    undealt[other ?? test.Full] = other is null ? null : dealtTo[other];
                }
            });

            if (problem is null && named && !ran)
            {
                if (shown && phase.Witnessed == false)
                {
                    phase = phase with { Witnessed = null };
                }

                if (shownHere && phase.ProgramExit is { } ended && ended == leg.Strategy.NoTests && listing is not null)
                {
                    phase = phase with { ExitCode = 0 };
                }

                shard.Ran[at] = process with { Phase = phase, NoneRan = true };
            }

            problem ??= listing is null ? null : leg.Strategy.Otherwise(leg.Tests, listing, run);
            unread ??= problem is null ? null : $"of {leg.Phase}.{Path.GetFileName(run.Results)}, {problem}";
        }

        var unreported = new List<string>();

        foreach (var unit in units)
        {
            var tests = unit.Names.Select(name => listed[name]).ToList();

            if (tests.Any(test => !test.Whole))
            {
                unreported.Add(unit.Name);
            }
            else if (unread is null && tests.All(test => test.Seconds is not null))
            {
                seconds[unit.Name] = tests.Sum(test => test.Seconds!.Value);
            }
        }

        return (unreported, [.. undealt.Select(test => new UndealtTest(test.Key, test.Value))], unread);
    }

    /// <summary>
    /// Answers a question a strategy asks its runner: run as the leg's tests run - in their environment, inside what isolates
    /// them, and stopped where it goes quiet as long as they may - its whole output kept, and its log among the run's own.
    /// </summary>
    private async Task<ShardAnswer> AskAsync(ShardedLeg leg, TestCommand command, int number, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var error = new StringBuilder();
        var asked = leg.Starts(string.Create(CultureInfo.InvariantCulture, $"{leg.Phase}.{Listing}{(number == 1 ? string.Empty : $".{number}")}"), command) with
        {
            SuccessPattern = null,
            TimingPatterns = [],
            WholeLines = true,

            // Names in any script are read as they are: on Windows a .NET application writes its listing in its console's
            // code page, with a question mark for each character that page does not hold.
            Utf8Console = true,
            OnLine = line => Keep(output, line),
            OnErrorLine = line => Keep(error, line),
        };
        var ended = await _phases.RunAsync(asked, cancellationToken).ConfigureAwait(false);

        return ended.Stopped == PhaseStop.None
            ? new ShardAnswer(ended.ExitCode, output.ToString(), error.ToString())
            : throw new HarnessException(HarnessExit.CommandFailed, $"{ended.Verdict().Detail}, as it listed the leg's tests. No test was run.");

        // Each stream's lines come on a thread of their own, and never more than one at once of either.
        static void Keep(StringBuilder stream, string line) => stream.Append(line).Append('\n');
    }

    /// <summary>One shard, as it was dealt.</summary>
    /// <param name="Index">Which it is, from one.</param>
    /// <param name="Count">How many the units were dealt to - as many as were asked for, where this one alone is run.</param>
    /// <param name="Units">Its units; <see langword="null"/> where the runner splits its own tests.</param>
    private sealed record Dealt(int Index, int Count, IReadOnlyList<TestUnit>? Units)
    {
        public string Name { get; } = LegShard.NameOf(Index, Count);

        public LegShard Fact(double seconds, LegVerdict verdict)
            => new(Index, Count, Units?.Count, Units?.Sum(unit => unit.Tests.Count) is > 0 and var tests ? tests : null, seconds, Verdicts.Display(verdict));
    }

    /// <summary>One of a shard's processes, ended.</summary>
    /// <param name="Run">What it was.</param>
    /// <param name="Phase">What running it produced.</param>
    /// <param name="Started">When it started, from when its leg's tests did.</param>
    /// <param name="NoneRan">As <see cref="TestProcess.NoneRan"/>.</param>
    private sealed record Process(ShardRun Run, PhaseResult Phase, TimeSpan Started, bool NoneRan = false);

    /// <summary>What its machine takes of a shard at once: its units, the runs that run them, and whether it did.</summary>
    private sealed class Part(IReadOnlyList<TestUnit> units, IReadOnlyList<ShardRun> runs)
    {
        public IReadOnlyList<TestUnit> Units => units;

        public IReadOnlyList<ShardRun> Runs => runs;

        public bool Taken { get; set; }
    }

    /// <summary>
    /// One shard as it runs: what of it may run beside the others, what must run alone, its processes that have ended, and
    /// why its machine did not take it.
    /// </summary>
    private sealed class Running(Dealt dealt, Part beside, Part alone)
    {
        public Dealt Dealt => dealt;

        public Part Beside => beside;

        public Part Alone => alone;

        public IEnumerable<Part> Parts => [beside, alone];

        public List<Process> Ran { get; } = [];

        public string? Refusal { get; set; }
    }

    /// <summary>How often the reports hold one listed name, of as often as it was listed, and how long they say it took.</summary>
    private sealed class Reported(int listed)
    {
        private int _held;
        private double _seconds;
        private bool _untimed;

        public bool Whole => _held >= listed;

        public double? Seconds => _untimed ? null : _seconds;

        public void Add(double? seconds)
        {
            _held++;
            _seconds += seconds ?? 0;
            _untimed |= seconds is null;
        }
    }
}
