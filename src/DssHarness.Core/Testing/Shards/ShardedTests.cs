using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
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

    /// <summary>Asks the leg's machine to take one shard (<see cref="LegWork.AdmitUnit"/>).</summary>
    public required Func<UnitAdmission, CancellationToken, Task<Admission?>> Admit { get; init; }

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
}

/// <summary>
/// Runs one leg's tests in shards, over the leg's one build: the units its runner lists are dealt (<see cref="ShardDealer"/>),
/// each shard is a process of its own - more than one, in turn, where one could not be given all its units - and what each
/// reported is held to what it was dealt. A shard that passed is one whose processes all did and whose reports hold every
/// test it was dealt, so a runner that ended early, or chose fewer tests than it was given, is never green.
/// </summary>
/// <remarks>
/// <para>
/// The shards run beside each other, as many as the run and the machine let: each first takes its turn within the run, then
/// a slot of the machine's process class (<see cref="DispatchClassName.Process"/>) - which it holds only while its
/// processes work, and gives back however they end - and asks for nothing more while it holds it. Its leg holds its heavy
/// slot meanwhile, and nothing that holds a process slot ever waits for one of those.
/// </para>
/// <para>
/// A unit that must run alone (<see cref="TestUnit.Alone"/>) - which its runner keeps within one process, and cannot across
/// several - runs once every shard's other units have ended: one process at a time, still of the shard it was dealt to.
/// </para>
/// </remarks>
/// <param name="phases">Starts each process, and the runner's listing.</param>
/// <param name="fileSystem">Keeps what each is given, and reads its reports.</param>
internal sealed class ShardedTests(PhaseRunner phases, IFileSystem fileSystem)
{
    /// <summary>Where a shard's whole list of units not reported is, as its detail says it after <c>all in</c>.</summary>
    private const string WholeList = "the shard's unreported, in the ledger and --json";

    /// <summary>What the listing's results directory, and its phase's name after the tests', are called.</summary>
    internal const string Listing = "list";

    private readonly PhaseRunner _phases = phases;
    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>The strategy that serves <paramref name="tests"/>, refused where none does, or where they cannot be split as their command runs them.</summary>
    /// <param name="strategies">The strategies there are.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="tests">Its tests.</param>
    /// <exception cref="HarnessException">No strategy serves them, or they cannot be split.</exception>
    public static ITestShardStrategy StrategyFor(IReadOnlyList<ITestShardStrategy> strategies, string leg, SplitTests tests)
    {
        var strategy = strategies.SingleOrDefault(candidate => candidate.Matches(tests))
            ?? throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{leg}' runs its tests with '{tests.Invocation.Runner}', whose tests no shard strategy of this build can split, so nothing was run. "
                + $"Shards are for {string.Join(", ", strategies.Select(served => served.Runner).Order(StringComparer.Ordinal))}: "
                + $"run its tests without {ShardSplit.ShardsOption}.");

        return strategy.Problem(tests) is { } problem
            ? throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{leg}' cannot run its tests in shards, so nothing was run: {problem}. Change its test settings, or run its tests without {ShardSplit.ShardsOption}.")
            : strategy;
    }

    /// <summary>Runs <paramref name="leg"/>'s tests in shards, and answers what each came to, in order.</summary>
    /// <param name="leg">The leg's tests.</param>
    /// <param name="cancellationToken">Stops every shard, whose slots are given back.</param>
    /// <exception cref="HarnessException">
    /// The tests could not be listed, the leg's command chose none, none are the shard's that was asked for alone, or the
    /// runner cannot be given a shard's: no test was run. Or the machine's queue could not be read.
    /// </exception>
    public async Task<(LegShards Fact, IReadOnlyList<ShardRan> Shards)> RunAsync(ShardedLeg leg, CancellationToken cancellationToken)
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
        var shards = listing is null ? SplitByTheRunner(leg.Split) : Deal(leg, listing);
        var cores = Math.Max(1, leg.Cores / Math.Min(shards.Count, leg.Turns?.Most ?? shards.Count));

        // Every shard's processes are made ready before any starts, and before any slot is asked for, which is held for
        // what runs and nothing else: a choice the runner cannot be given is refused with no test run.
        var running = new List<Running>();

        foreach (var shard in shards)
        {
            var next = Next(leg, shard, cores);

            running.Add(shard.Units is { } units
                ? new Running(shard, Given(units.Where(unit => !Alone(unit)), next), Given(units.Where(Alone), next))
                : new Running(shard, [leg.Strategy.Split(tests, shard.Index, shard.Count, next())], []));
        }

        // The only shard run here has no other to wait for, and its runner keeps its own units apart.
        bool Alone(TestUnit unit) => unit.Alone && shards.Count > 1;

        IReadOnlyList<ShardRun> Given(IEnumerable<TestUnit> chosen, Func<ShardRun> next)
            => chosen.ToList() is { Count: > 0 } units ? leg.Strategy.Give(tests, listing!, units, next) : [];

        leg.Progress($"runs its tests in {new LegShards(leg.Split.Shards, leg.Split.Shard, listing?.Units.Count, [.. shards.Select(shard => shard.Fact(0, LegVerdict.Passed))]).Describe()}");

        await BesideEachOtherAsync(leg, running, cancellationToken).ConfigureAwait(false);

        // What must run alone, once nothing else of the leg's tests does: one process at a time.
        foreach (var shard in running)
        {
            await ShardAsync(leg, shard, shard.Alone, cancellationToken).ConfigureAwait(false);
        }

        var seconds = new Dictionary<string, double>(StringComparer.Ordinal);

        // Where every shard runs, one of their processes must show that a test ran, as the leg's whole run must.
        var shown = leg.Split.Shard is not null || running.Any(shard => shard.Ran.Any(process => process.Phase.Witnessed == true));
        var ran = running.Select(shard => Ended(leg, shard, shown, seconds)).ToList();

        leg.Costs?.Keep(leg.Leg, seconds);

        return (new LegShards(leg.Split.Shards, leg.Split.Shard, listing?.Units.Count, [.. ran.Select(shard => shard.Fact)]), ran);
    }

    /// <summary>Every shard asked for, as the runner splits its own tests.</summary>
    private static IReadOnlyList<Dealt> SplitByTheRunner(ShardSplit split)
        => [.. Enumerable.Range(1, split.Shards).Where(shard => split.Shard is null || shard == split.Shard).Select(shard => new Dealt(shard, split.Shards, null))];

    /// <summary>The shards <paramref name="listing"/>'s units are dealt to, the one asked for alone where one was.</summary>
    private static IReadOnlyList<Dealt> Deal(ShardedLeg leg, TestListing listing)
    {
        if (listing.Units.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{leg.Strategy.Runner} listed no test of the leg's build that its command chooses, so no shard has any. No test was run.");
        }

        // One shard run by itself is dealt by counts alone: no other machine that runs one of them has this one's times.
        var dealt = ShardDealer.Deal(listing.Units, leg.Split.Shards, leg.Split.Shard is null ? leg.Costs?.Of(leg.Leg) : null);

        if (leg.Split.Shard is not { } only)
        {
            return [.. dealt.Select((units, at) => new Dealt(at + 1, dealt.Count, units))];
        }

        return only <= dealt.Count
            ? [new Dealt(only, leg.Split.Shards, dealt[only - 1])]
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
    private async Task BesideEachOtherAsync(ShardedLeg leg, IReadOnlyList<Running> shards, CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ExceptionDispatchInfo? first = null;

        async Task RunAsync(Running shard)
        {
            try
            {
                await ShardAsync(leg, shard, shard.Beside, stopping.Token).ConfigureAwait(false);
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
    /// Runs <paramref name="runs"/>, the shard's, one after another, under one turn of the run's and then one slot of the
    /// machine's, both given back however they end: neither is asked for where there are none, and where the machine does
    /// not take the shard, none is started.
    /// </summary>
    private async Task ShardAsync(ShardedLeg leg, Running shard, IReadOnlyList<ShardRun> runs, CancellationToken cancellationToken)
    {
        if (shard.Refusal is not null || runs.Count == 0)
        {
            return;
        }

        using var turn = leg.Turns is { } turns ? await turns.TakeAsync(cancellationToken).ConfigureAwait(false) : null;
        using var admitted = await leg.Admit(new UnitAdmission(shard.Dealt.Name) { Class = DispatchClassName.Process }, cancellationToken).ConfigureAwait(false);

        if (admitted is { Refusal: { } refusal })
        {
            shard.Refusal = refusal;
            return;
        }

        foreach (var run in runs)
        {
            var starts = leg.Starts($"{leg.Phase}.{Path.GetFileName(run.Results)}", run.Command);

            // A command of this tool one of its tests starts runs under this slot, and waits for none.
            if (admitted is not null)
            {
                starts = starts with
                {
                    Environment = new Dictionary<string, string?>(starts.Environment, StringComparer.OrdinalIgnoreCase) { [LegAdmission.ProcessSlotVariable] = admitted.Fact.Record },
                };
            }

            var phase = await _phases.RunAsync(starts, cancellationToken).ConfigureAwait(false);

            shard.Ran.Add(new Process(run, phase));
        }
    }

    /// <summary>
    /// What a shard came to: its processes' verdicts, and what it reported held to what it was dealt. A process whose
    /// reports say none of its tests ran is asked for no match of the success pattern, which only tests that ran need
    /// print, where <paramref name="shown"/> says the leg's tests are known to run without it.
    /// </summary>
    private ShardRan Ended(ShardedLeg leg, Running shard, bool shown, Dictionary<string, double> seconds)
    {
        var dealt = shard.Dealt;
        var (missing, unread) = Read(leg, shard, shown, seconds);
        var took = shard.Ran.Aggregate(TimeSpan.Zero, (sum, ran) => sum + ran.Phase.Duration);
        var reached = ReachedVerdict.WorstOf(
        [
            .. shard.Refusal is { } refusal ? new[] { ReachedVerdict.Of(LegVerdict.NotAdmitted, $"{dealt.Name}: {refusal}") } : [],
            .. shard.Ran.OrderBy(ran => ran.Phase.Stopped == PhaseStop.None).Select(ran => leg.Verdict(ran.Phase, ran.Run.Command)),
        ]);
        IReadOnlyList<string> unreported = [];

        if (dealt.Units is { } units)
        {
            unreported = missing;

            // A shard its machine did not take ran none of what it was refused over, and says so.
            if (shard.Refusal is null && Incomplete(units, unreported, unread) is { } incomplete)
            {
                reached = reached.Verdict == LegVerdict.Passed
                    ? ReachedVerdict.Of(LegVerdict.Failed, $"{leg.Phase}.{dealt.Name} exited 0: {incomplete}")
                    : ReachedVerdict.Of(Verdicts.Worst([reached.Verdict, LegVerdict.Failed]), $"{reached.Detail}; {incomplete}");
            }

            reached = reached with { Named = unreported };
        }

        List<TestProcess> processes = [.. shard.Ran.Select(ran => new TestProcess(ran.Phase, ran.Run.Results, (dealt.Index, dealt.Count), ran.NoneRan))];
        var passed = reached.Verdict == LegVerdict.Passed;
        var fact = dealt.Fact(LedgerReport.Seconds(took), reached.Verdict) with
        {
            Detail = passed ? null : reached.Detail,
            Unreported = unreported.Count == 0 ? null : unreported,
            Phase = passed ? null : ShardRan.StandingOf(processes)?.Phase,
        };

        return new ShardRan(fact, reached, processes);
    }

    /// <summary>What is wrong with what a shard reported, to follow what its processes came to; <see langword="null"/> where every test it was dealt is there.</summary>
    private static string? Incomplete(IReadOnlyList<TestUnit> units, IReadOnlyList<string> unreported, string? unread)
        => (unreported.Count, unread) switch
        {
            (0, null) => null,
            (0, _) => unread,
            _ => $"{(unread is null ? string.Empty : unread + "; ")}it did not report {unreported.Count} of the {ReportText.Counted(units.Count, "unit")} it was dealt whole: "
                + Names.Line(unreported, WholeList),
        };

    /// <summary>
    /// Reads the shard's reports: the units it was dealt that they do not hold every test of, by name, and why a report
    /// could not be read whole; what each unit they do hold took is added to <paramref name="seconds"/>, where they say it
    /// of all its tests. A test is held as often as it was listed: each of a theory's rows its runner listed under one
    /// name. Where <paramref name="shown"/> says the leg's tests are known to run, a process whose whole report names
    /// tests and says none ran is asked for no match of the success pattern.
    /// </summary>
    private (IReadOnlyList<string> Unreported, string? Unread) Read(
        ShardedLeg leg,
        Running shard,
        bool shown,
        Dictionary<string, double> seconds)
    {
        var units = shard.Dealt.Units ?? [];
        var listed = units
            .SelectMany(unit => unit.Tests.Count == 0 ? [unit.Name] : unit.Tests.Select(test => test.Name))
            .GroupBy(name => name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new Reported(group.Count()), StringComparer.Ordinal);
        string? unread = null;

        for (var at = 0; at < shard.Ran.Count; at++)
        {
            var (run, phase, _) = shard.Ran[at];
            var (named, ran) = (false, false);
            var problem = ShardReports.Read(_fileSystem, run, leg.Strategy.Reports, test =>
            {
                (named, ran) = (true, ran || test.Ran);

                if (leg.Strategy.ListedAs(test).FirstOrDefault(listed.ContainsKey) is { } name)
                {
                    listed[name].Add(test.Seconds);
                }
            });

            unread ??= problem is null ? null : $"of {leg.Phase}.{Path.GetFileName(run.Results)}, {problem}";

            if (problem is null && named && !ran)
            {
                shard.Ran[at] = new Process(run, shown && phase.Witnessed == false ? phase with { Witnessed = null } : phase, NoneRan: true);
            }
        }

        var unreported = new List<string>();

        foreach (var unit in units)
        {
            var tests = (unit.Tests.Count == 0 ? [unit.Name] : unit.Tests.Select(test => test.Name).Distinct(StringComparer.Ordinal)).Select(name => listed[name]).ToList();

            if (tests.Any(test => !test.Whole))
            {
                unreported.Add(unit.Name);
            }
            else if (unread is null && tests.All(test => test.Seconds is not null))
            {
                seconds[unit.Name] = tests.Sum(test => test.Seconds!.Value);
            }
        }

        return (unreported, unread);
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
    /// <param name="NoneRan">As <see cref="TestProcess.NoneRan"/>.</param>
    private sealed record Process(ShardRun Run, PhaseResult Phase, bool NoneRan = false);

    /// <summary>
    /// One shard as it runs: its processes that may run beside the others', those that must run alone, those that have
    /// ended, and why its machine did not take it.
    /// </summary>
    private sealed class Running(Dealt dealt, IReadOnlyList<ShardRun> beside, IReadOnlyList<ShardRun> alone)
    {
        public Dealt Dealt => dealt;

        public IReadOnlyList<ShardRun> Beside => beside;

        public IReadOnlyList<ShardRun> Alone => alone;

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
