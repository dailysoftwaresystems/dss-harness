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

    /// <summary>
    /// The test applications the leg's build made, whole, where MSBuild said them (<see cref="Build.MSBuildWitness.TestApplications"/>):
    /// what each reads beside it is read as each process is started (<see cref="DotnetTest.Started"/>). None where nothing said them.
    /// </summary>
    public IReadOnlyList<string> Applications { get; init; } = [];

    /// <summary>
    /// The variables a command's applications start with, all of them - the leg's host's and the command's own, over what
    /// the process that starts them inherits - read for an option a variable turns on (<see cref="DotnetTest.Started"/>).
    /// </summary>
    public required Func<TestCommand, IReadOnlyDictionary<string, string?>> Variables { get; init; }

    /// <summary>Whether <c>dotnet test</c> gives each of its test applications a folder of its own (<see cref="DotnetTest.LaysOutAsync"/>), so a process's run beside each other on its cores.</summary>
    public bool LaysOut { get; init; }

    /// <summary>
    /// Each test application a process of the given phase started, with what MSBuild said, as it was about to start it,
    /// that bears on how a session of it can end (<see cref="Build.MSBuildWitness.Applications"/>); <see langword="null"/>
    /// where nothing of it is read, as of a leg whose build is not witnessed.
    /// </summary>
    public Func<string, IReadOnlyDictionary<string, BuiltApplication?>?> Started { get; init; } = _ => null;

    /// <summary>The phase's own results directory, which the listing's and each process's are under.</summary>
    public required string Results { get; init; }

    /// <summary>The leg's records, which hold that and which none of its work writes (<see cref="SplitTests.Root"/>).</summary>
    public string Root
    {
        get => field ?? Path.GetDirectoryName(Results)!;
        init;
    }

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

    /// <summary>
    /// What its strategy listed of its tests before they ran, to choose among them for a work item's changes
    /// (<see cref="Affected.AffectedTests.Units"/>); <see langword="null"/> where they are listed as they are run.
    /// </summary>
    public TestListing? Listed { get; init; }

    /// <summary>
    /// The units of <see cref="Listed"/> that run - those a work item's changes chose, in the listing's order, at least one -
    /// dealt to the shards as every unit listed is otherwise; <see langword="null"/> where every unit listed runs.
    /// </summary>
    public IReadOnlyList<TestUnit>? Chosen { get; init; }

    /// <summary>
    /// The tests a run asks how each came out - a run again's red tests (<see cref="Affected.AgainAsk.Asked"/>), or tests named
    /// to run, as its listing names them (<see cref="Affected.AskedTests.Listed"/>): each report's word of each is kept
    /// (<see cref="TestsRan.Came"/>); <see langword="null"/> where nothing is asked.
    /// </summary>
    public Affected.AskedTests? Asked { get; init; }

    /// <summary>Whether how each name of its listing came out is kept (<see cref="TestsRan.Names"/>).</summary>
    public bool EachTest { get; init; }

    /// <summary>Whether its tests run under a filter given their runner as written, so a unit may have run in part.</summary>
    public bool Filtered { get; init; }
}

/// <summary>One process of a leg's tests, ended.</summary>
/// <param name="Phase">What running it produced.</param>
/// <param name="Results">Its own results directory.</param>
/// <param name="Shard">The shard it ran, of as many; <see langword="null"/> where the tests were not split.</param>
/// <param name="NoneRan">Whether its whole reports name tests and say that none of them ran: each was skipped, or disabled.</param>
/// <param name="Report">
/// The report it was given in place of what its runner prints (<see cref="ITestShardStrategy.PrintsItsSummary"/>), whose
/// failures its log does not say: read into the digest beside what the invocation declared; <see langword="null"/> for
/// any other.
/// </param>
internal sealed record TestProcess(PhaseResult Phase, string Results, (int Index, int Count)? Shard = null, bool NoneRan = false, string? Report = null);

/// <summary>A part of a leg's test run, ended: a shard of them, or the whole command its shards were held to.</summary>
/// <param name="Reached">What it came to.</param>
/// <param name="Processes">Its processes, in the order they ran.</param>
internal abstract record TestsRan(ReachedVerdict Reached, IReadOnlyList<TestProcess> Processes)
{
    /// <summary>The process that stands for it where it did not pass, as <see cref="LegShard.Phase"/> says.</summary>
    public PhaseResult? Standing => StandingOf(Processes);

    /// <summary>The process of <paramref name="processes"/> that stands for their part where it did not pass.</summary>
    /// <param name="processes">Its processes, in the order they ran.</param>
    public static PhaseResult? StandingOf(IReadOnlyList<TestProcess> processes)
        => PhaseResult.LastFailing(processes.Select(process => process.Phase)) ?? processes.LastOrDefault()?.Phase;

    /// <summary>Whether a bound stopped one of its processes: it hung, or ran past its time.</summary>
    public bool Stopped => Processes.Any(process => process.Phase.Stopped != PhaseStop.None);

    /// <summary>Every test its reports said red, in the order they named them, each with the unit that holds it and its shard.</summary>
    public IReadOnlyList<LegRedTest> Red { get; init; } = [];

    /// <summary>Why which of its tests are red is not known, or not all of it - a report could not be read whole, or it wrote none; <see langword="null"/> where every report was read whole.</summary>
    public string? RedUnread { get; init; }

    /// <summary>
    /// Why it may have failed beyond the red tests its reports name, where it failed and they name some: what its runner says
    /// of a process of it that failed (<see cref="LegRed.BeyondOfAsync"/>), or what was wrong with what it reported; <see langword="null"/>
    /// where its failure is known to be theirs alone.
    /// </summary>
    public LegRedBeyond? RedBeyond { get; init; }

    /// <summary>
    /// What its reports said of each test a run asked of (<see cref="ShardedLeg.Asked"/>), by its name: red, passed or
    /// skipped (<see cref="Affected.AgainOutcomes.Tell"/>); empty where nothing is asked, or its reports named none of them.
    /// </summary>
    public IReadOnlyDictionary<string, string> Came { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// What its reports said of each name the leg's listing gives - a unit's, and one a test is listed by - where that is asked
    /// (<see cref="ShardedLeg.EachTest"/>); <see langword="null"/> otherwise.
    /// </summary>
    public Affected.NamesCame? Names { get; init; }

    /// <summary>
    /// Every test its reports named, passed, red or skipped, each by its name with whether that report said it ran, a
    /// report's word that a file was loaded none of them: what it ran of what it was dealt, which a leg run under a filter as
    /// written keeps, and one that ran a choice - a work item's changes', or units given by name
    /// (<see cref="LegReported.Option"/>) (<see cref="LegReported.Of"/>).
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, bool>> Reported { get; init; } = [];
}

/// <summary>The leg's whole command, ended, and its shards held to what it ran.</summary>
/// <param name="Fact">What the ledger keeps of it.</param>
/// <param name="Reached">What it came to.</param>
/// <param name="Processes">Its one process; none where its machine did not take it.</param>
internal sealed record WholeRan(LegWhole Fact, ReachedVerdict Reached, IReadOnlyList<TestProcess> Processes) : TestsRan(Reached, Processes);

/// <summary>One shard, ended.</summary>
/// <param name="Fact">What the ledger keeps of it.</param>
/// <param name="Reached">What it came to.</param>
/// <param name="Processes">Its processes, in the order they ran: one, or as many as it took to hold its units.</param>
internal sealed record ShardRan(LegShard Fact, ReachedVerdict Reached, IReadOnlyList<TestProcess> Processes) : TestsRan(Reached, Processes)
{
    /// <summary>
    /// What <paramref name="reached"/>, each of a part of one leg's tests, come to together: the worst of them, but that
    /// tests that failed, or passed unwitnessed, are never hidden by others the machine did not take, or had no room to start.
    /// Those say nothing of the code, and run again later; why is said beside what did fail.
    /// </summary>
    /// <param name="reached">What each came to, at least one, in the order a tie is settled by.</param>
    public static ReachedVerdict Together(IReadOnlyList<ReachedVerdict> reached)
    {
        ArgumentNullException.ThrowIfNull(reached);

        static bool SaysNothing(ReachedVerdict part) => part.Verdict is LegVerdict.NotAdmitted or LegVerdict.Unmeasured;

        var refused = reached.Where(SaysNothing).ToList();
        var ran = reached.Where(part => !SaysNothing(part)).ToList();

        if (refused.Count == 0 || !ran.Any(part => Verdicts.IsFailure(part.Verdict)))
        {
            return ReachedVerdict.WorstOf(reached);
        }

        var worst = ReachedVerdict.WorstOf(ran);

        return worst with
        {
            Detail = $"{ReportText.Clause(worst.Detail)}; {refused[0].Detail}" + (refused.Count == 1 ? string.Empty : $" - and {ReportText.Counted(refused.Count - 1, "shard")} more {(refused.All(part => part.Verdict == LegVerdict.NotAdmitted) ? "not admitted" : "that did not run")}"),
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
/// Where no two of its runs may run at once (<see cref="TestListing.OneAtATime"/>), so does every unit, and
/// the leg's line says why, as it does where each unit is one that must run alone.
/// </para>
/// <para>
/// Where it is asked (<see cref="ShardSplit.Proves"/>), and every shard passed, the leg's whole command runs last, as one
/// more of them, and what they reported between them is held to what it did: each test as often, and as one that ran or
/// did not. That is what shows that a listing nothing else vouches for names every test.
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

    /// <summary>Where the whole list of what its whole command and its shards ran otherwise is, said so too.</summary>
    private const string WholeOtherwise = "the shards' whole, in the ledger and --json";

    /// <summary>What the whole command the shards are held to is called, as a part of the leg's run whose red is said.</summary>
    private const string WholePart = "the leg's whole command";

    /// <summary>What the listing's results directory, and its phase's name after the tests', are called.</summary>
    internal const string Listing = "list";

    /// <summary>
    /// What the results directory, and the phase's name after the tests', of a listing under filters as a person wrote them
    /// are called: where a choice is given such filters, its runner lists what they select, given them as written.
    /// </summary>
    internal const string FilterListing = "list-filter";

    /// <summary>What they are called for a listing of a leg inside an isolation, given nothing to leave out for it: what tells which of its tests that isolation keeps from running.</summary>
    internal const string UnisolatedListing = "list-unisolated";

    /// <summary>
    /// The name of a process of the leg's tests whose results go to a directory of their own, which names its log and the
    /// record in which it says what <c>dotnet test</c> ran (<see cref="Build.MSBuildWitness.TestedArgument"/>): the leg's
    /// phase, then the name of that directory - a listing's, a shard's, of the whole command's.
    /// </summary>
    /// <param name="phase">The leg's test phase.</param>
    /// <param name="results">Where the process's results go.</param>
    internal static string PhaseOf(string phase, string results) => $"{phase}.{Path.GetFileName(results)}";

    private readonly PhaseRunner _phases = phases;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly TimeProvider _time = time;
    private readonly long _made = time.GetTimestamp();

    /// <summary>How many questions its runners were asked, over every listing of this run: each is a phase of the leg's of its own.</summary>
    private int _asked;

    /// <summary>
    /// Lists <paramref name="tests"/> as <paramref name="leg"/>'s strategy reads them, into their own results directory below
    /// the phase's, which the caller made empty, and says where in the tree the leg's tests start
    /// (<see cref="TestListing.StartsIn"/>). No test is run.
    /// </summary>
    /// <param name="leg">The leg's tests.</param>
    /// <param name="tests">What is listed: the leg's tests as a command of theirs gives them.</param>
    /// <param name="why">Why they are listed, as the leg's progress says it.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">The runner could not list them: no test was run.</exception>
    internal async Task<TestListing> ListAsync(ShardedLeg leg, SplitTests tests, string why, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(tests);

        return await ListedAsync(leg, tests, why, leg.Strategy.ListAsync, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <paramref name="tests"/> listed by <paramref name="list"/>, said as the leg's progress, in their own results directory,
    /// their runner asked as the leg's tests are asked: with where in the tree they start (<see cref="TestListing.StartsIn"/>).
    /// </summary>
    private async Task<TestListing> ListedAsync(ShardedLeg leg, SplitTests tests, string why, Func<SplitTests, CancellationToken, Task<TestListing>> list, CancellationToken cancellationToken)
    {
        UnfollowedFiles.CreateDirectory(_fileSystem, tests.Root, tests.Results);
        leg.Progress($"lists its tests, {why}");

        var listing = await list(Asking(leg, tests), cancellationToken).ConfigureAwait(false);

        return listing with { StartsIn = StartsIn(tests.Tree, tests.Start) };
    }

    /// <summary>
    /// The folder of the tree <paramref name="tree"/> that <paramref name="start"/> is, from the tree's root with <c>/</c>
    /// between - empty at its root - or <see langword="null"/> where it is outside the tree.
    /// </summary>
    /// <param name="tree">The leg's tree.</param>
    /// <param name="start">Where its tests start.</param>
    internal static string? StartsIn(string tree, string start)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(start);

        var below = PathContainment.Forward(Path.GetRelativePath(tree, start));

        return below == "." ? string.Empty
            : below == ".." || below.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(below) ? null
            : below;
    }

    /// <summary><paramref name="tests"/>, asking their runner as the leg's tests are asked (<see cref="AskAsync"/>), each question numbered after every one before it.</summary>
    internal SplitTests Asking(ShardedLeg leg, SplitTests tests) => tests with { Ask = (command, token) => AskAsync(leg, command, Interlocked.Increment(ref _asked), token) };

    /// <summary>
    /// The strategy that serves <paramref name="tests"/> (<see cref="TestShardStrategies.Serving"/>), refused where none does
    /// or more than one might, saying how a way to split them is built; where they cannot be split as their command runs
    /// them; and where they are to be held to the whole command, and nothing but this build vouches for what lists them.
    /// </summary>
    /// <param name="strategies">The strategies there are.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="tests">Its tests.</param>
    /// <param name="split">How they are asked to be split.</param>
    /// <exception cref="HarnessException">No one strategy serves them, or they cannot be split, or held, as asked.</exception>
    public static ITestShardStrategy StrategyFor(IReadOnlyList<ITestShardStrategy> strategies, string leg, SplitTests tests, ShardSplit split)
    {
        ArgumentNullException.ThrowIfNull(split);

        var serving = TestShardStrategies.Serving(strategies, tests);

        if (serving is not [var strategy])
        {
            throw Refused(
                $"Leg '{leg}' runs its tests with '{tests.Invocation.Runner}', "
                + (serving.Count == 0
                    ? $"whose tests no shard strategy of this build can split, so nothing was run. Shards are for {Named(strategies)}. "
                    : $"and what it is given says that it is each of {Named(serving)}, so nothing was run. ")
                + $"{UnshardedLegs.Way(leg, split.Shards)} Or run its tests without {ShardSplit.ShardsOption}.");
        }

        if (strategy.Problem(tests) is { } problem)
        {
            throw Refused($"Leg '{leg}' cannot run its tests in shards, so nothing was run: {problem}. Change its test settings, or run its tests without {ShardSplit.ShardsOption}.");
        }

        return split.Proves && strategy.Whole(tests, new ShardRun(tests.Command, tests.Results)) is null
            ? throw Refused(
                $"Leg '{leg}' runs its tests with {strategy.Runner}, whose shards this build's own tests hold to what it runs, so nothing was run: "
                + $"{ShardSplit.ProveOption} is for an invocation that has a {ConfiguredShardStrategy.Key} form of its own.")
            : strategy;

        static HarnessException Refused(string why) => new(HarnessExit.UsageError, why);

        static string Named(IReadOnlyList<ITestShardStrategy> named) => string.Join(", ", named.Select(served => served.Runner).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Runs <paramref name="leg"/>'s tests in shards, and answers what each came to, in order; what its whole command did,
    /// where they were held to it; and how long at least one of their processes ran: the wait for a turn or a slot of a
    /// shard beside none that ran is no test's time.
    /// </summary>
    /// <param name="leg">The leg's tests.</param>
    /// <param name="cancellationToken">Stops every shard, whose slots are given back.</param>
    /// <exception cref="HarnessException">
    /// The tests could not be listed, the leg's command chose none, or none that would run, none are the shard's that was
    /// asked for alone, or the runner cannot be given a shard's: no test was run, and only this leg fails. Or the machine's
    /// queue could not be read.
    /// </exception>
    public async Task<(LegShards Fact, IReadOnlyList<ShardRan> Shards, WholeRan? Whole, TimeSpan Worked)> RunAsync(ShardedLeg leg, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(leg);

        // Listed here, unless they were listed before to choose among them: everything an earlier run of the phase left is
        // gone first - every directory under it is made new as it is needed, so what is read there after is this run's, and
        // no shard of another split stands beside its own.
        if (leg.Listed is null)
        {
            TestResults.MakeEmpty(_fileSystem, leg.Root, leg.Results);
        }

        var tests = Asking(leg, leg.Tests);
        var listing = leg.Listed ?? await ListAsync(leg, leg.Tests, "to deal them to its shards", cancellationToken).ConfigureAwait(false);
        var (shards, dealtTo) = Deal(leg, listing);
        var unitOf = UnitsOf(listing);
        var inPart = (leg.Chosen ?? []).Where(unit => unit.Part).Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        var oneAtATime = shards.Count < 2 ? null
            : listing.OneAtATime ?? (shards.All(shard => shard.Units.All(unit => unit.Alone)) ? "each of its units is marked to run with nothing beside it" : null);

        // What runs alone does so after the rest, whatever the run allows.
        var beside = Math.Max(1, shards.Count(shard => !shard.Units.All(Alone)));
        var atOnce = Math.Min(beside, leg.Turns?.Most ?? beside);
        var cores = Math.Max(1, leg.Cores / atOnce);

        // Every shard's processes are made ready before any starts, and before any slot is asked for, which is held for
        // what runs and nothing else: a choice the runner cannot be given is refused with no test run.
        var running = new List<Running>();

        foreach (var shard in shards)
        {
            var next = Next(leg, shard, cores);

            running.Add(new Running(shard, Given(shard.Units.Where(unit => !Alone(unit)), next), Given(shard.Units.Where(Alone), next)));
        }

        var made = running.SelectMany(shard => shard.Parts).SelectMany(part => part.Runs).ToList();

        foreach (var run in made)
        {
            RefuseReread(leg, run.Command);
        }

        // The only shard run here has no other to wait for, and its runner keeps its own units apart.
        bool Alone(TestUnit unit) => oneAtATime is not null || (unit.Alone && shards.Count > 1);

        Part Given(IEnumerable<TestUnit> chosen, Func<ShardRun> next)
            => chosen.ToList() is { Count: > 0 } units ? new Part(units, [.. leg.Strategy.Give(tests, listing, units, next).Select(run => Started(leg, run, cores))]) : new Part([], []);

        LegShards Fact(IEnumerable<LegShard> ran, LegWhole? whole) => FactOf(leg, listing, ran, oneAtATime, whole);

        leg.Progress($"runs its tests in {Fact(shards.Select(shard => shard.Fact(0, LegVerdict.Passed)), null).Describe()}");

        var seconds = new Dictionary<string, double>(StringComparer.Ordinal);
        var told = leg.Split.Proves ? new Dictionary<Told, int>() : null;
        IReadOnlyList<ShardRan> ran = [];
        (WholeRan Ran, Process? Process)? whole = null;

        using (var granted = await GrantedAsync(leg, atOnce, cancellationToken).ConfigureAwait(false))
        {
            // None starts where none may: each is what that machine did not take.
            running.ForEach(shard => shard.Refusal = granted?.Refusal);

            var starts = new ShardStarts(granted is { Refusal: null } ? new ShardTurns(granted.Count) : leg.Turns, leg.Admit, leg.Memory, leg.Progress);

            await BesideEachOtherAsync(leg, running, made.Count, starts, cancellationToken).ConfigureAwait(false);

            // What must run alone, once nothing else of the leg's tests does: one process at a time.
            foreach (var shard in running)
            {
                await ShardAsync(leg, shard, shard.Alone, made.Count, starts, cancellationToken).ConfigureAwait(false);
            }

            // Their whole command, while whatever lets them run still lets it. What a red shard ran shows nothing.
            if (told is not null)
            {
                ran = await EndedAllAsync().ConfigureAwait(false);
                whole = ran.All(shard => shard.Reached.Verdict == LegVerdict.Passed)
                    ? await WholeAsync(leg, listing, unitOf, ran.Count, told, starts, cancellationToken).ConfigureAwait(false)
                    : null;
            }
        }

        if (told is null)
        {
            ran = await EndedAllAsync().ConfigureAwait(false);
        }

        leg.Costs?.Keep(leg.Leg, seconds);

        IEnumerable<Process> processes = [.. running.SelectMany(shard => shard.Ran), .. whole?.Process is { } last ? [last] : Array.Empty<Process>()];

        return (Fact(ran.Select(shard => shard.Fact), whole?.Ran.Fact), ran, whole?.Ran, Worked(processes));

        // Where every shard runs, one of their processes must show that a test ran, as the leg's whole run must. The other
        // shards of one run alone run elsewhere; what a listing says would run none of its tests was refused already.
        async Task<IReadOnlyList<ShardRan>> EndedAllAsync()
        {
            var shownHere = running.Any(shard => shard.Ran.Any(process => process.Phase.Witnessed == true));
            var ended = new List<ShardRan>();

            foreach (var shard in running)
            {
                ended.Add(await EndedAsync(leg, shard, listing, unitOf, inPart, dealtTo, shownHere, seconds, told, cancellationToken).ConfigureAwait(false));
            }

            return ended;
        }
    }

    /// <summary>
    /// Refuses what cmd.exe would read again as its own, and so run or change, of what <paramref name="command"/> is given
    /// (<see cref="RunnerStart.Reread"/>): neither a listing nor a shard's process is ever started with it.
    /// </summary>
    private static void RefuseReread(ShardedLeg leg, TestCommand command) => RunnerStart.RefuseReread(command, leg.Tests.Platform, HarnessExit.CommandFailed);

    /// <summary>
    /// <paramref name="run"/> as it is started, whatever strategy gave it: a <c>dotnet test</c> on Microsoft.Testing.Platform
    /// whose test applications write xUnit v3's own report - the one a listing chose, the command's, a shard form's - runs
    /// them beside each other on <paramref name="cores"/>, each with a folder of its own, or one at a time, and another number of them at once is refused before any test runs (<see cref="DotnetTest.Started"/>).
    /// </summary>
    private static ShardRun Started(ShardedLeg leg, ShardRun run, int cores)
        => run with
        {
            Command = DotnetTest.Started(run.Command, leg.Tests.Invocation, leg.Tests.Files, leg.Tests.Start, leg.Tests.ApplicationsStart, leg.Tests.Tree, leg.Applications, leg.Variables, HarnessExit.CommandFailed, leg.LaysOut && cores > 1 ? cores : null),
        };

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

    /// <summary>
    /// The shards <paramref name="listing"/>'s units are dealt to, the one asked for alone where one was, and by the name of
    /// each test listed, the shard it was dealt to, whether that runs here or not - none for a test of a unit listed that a
    /// work item's changes did not choose.
    /// </summary>
    private static (IReadOnlyList<Dealt> Shards, Dictionary<string, string?> DealtTo) Deal(ShardedLeg leg, TestListing listing)
    {
        // What is dealt: every unit listed, or those a work item's changes chose of them.
        var units = leg.Chosen ?? listing.Units;

        if (units.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{leg.Strategy.Runner} listed no test of the leg's build that its command chooses, so no shard has any. No test was run.");
        }

        // Told here, for every shard alike: one run alone is not asked to show that a test ran, as its others may.
        if (units.All(unit => unit.RunsNone))
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{leg.Strategy.Runner} lists {ReportText.Counted(units.Sum(unit => unit.Tests.Count), "test")} of the leg's build that its "
                + "command chooses, and says it would run none of them: each is skipped or disabled, or runs only where that is asked "
                + "for. No test was run.");
        }

        var dealt = DealtUnits(leg, units);
        var every = dealt.Select((units, at) => new Dealt(at + 1, leg.Split.Shard is null ? dealt.Count : leg.Split.Shards, units)).ToList();
        var dealtTo = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var shard in every)
        {
            foreach (var name in shard.Units.SelectMany(unit => unit.Names))
            {
                dealtTo.TryAdd(name, shard.Name);
            }
        }

        // What was listed and not chosen was dealt to none: a shard that reports it ran what it was not given, and was listed.
        if (leg.Chosen is not null)
        {
            foreach (var name in listing.Units.SelectMany(unit => unit.Names))
            {
                dealtTo.TryAdd(name, null);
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
                $"shard {only} of {leg.Split.Shards} holds none of the leg's {ReportText.Counted(units.Count, "unit")}, which are dealt to "
                + $"{ReportText.Counted(dealt.Count, "shard")} at most. No test was run: give {ShardSplit.ShardsOption} {dealt.Count} or fewer.");
    }

    /// <summary>
    /// Why the one shard <paramref name="leg"/> asks for alone holds none of the units chosen of its tests
    /// (<see cref="ShardedLeg.Chosen"/>) - by a work item's changes, by the tests a call named, by the red tests it runs
    /// again - which are dealt to fewer shards than its number: that job of a matrix has none of what was chosen to run, and
    /// is not selected - how many were chosen differs from one run to the next. Where it holds some, every shard runs here,
    /// or nothing was chosen among the units listed, <see langword="null"/>.
    /// </summary>
    /// <param name="leg">The leg's tests, as chosen.</param>
    /// <param name="chose">What chose the units, as a clause after them says it: <c>the changes chose</c>.</param>
    internal static string? HoldsNone(ShardedLeg leg, string chose)
    {
        ArgumentNullException.ThrowIfNull(leg);

        if (leg.Chosen is not { } units || leg.Split.Shard is not { } only)
        {
            return null;
        }

        var dealt = DealtUnits(leg, units).Count;

        return only <= dealt
            ? null
            : $"shard {only} of {leg.Split.Shards} holds none of the {ReportText.Counted(units.Count, "unit")} {chose}, which are dealt to {ReportText.Counted(dealt, "shard")} at most";
    }

    /// <summary>
    /// The split as the line of <paramref name="leg"/>'s one shard says it, where that shard holds none of the units a work
    /// item's changes chose (<see cref="HoldsNone"/>): the shards asked for, the one asked for alone, the units listed and
    /// chosen and what they were dealt from, none run - so its job of a matrix is held to the others' listing as any is.
    /// </summary>
    /// <param name="leg">The leg's tests, as chosen among those listed (<see cref="ShardedLeg.Listed"/>).</param>
    internal static LegShards Unrun(ShardedLeg leg)
    {
        ArgumentNullException.ThrowIfNull(leg);

        return FactOf(leg, leg.Listed ?? throw new ArgumentException("A leg's choice is made of what it listed.", nameof(leg)), [], null, null);
    }

    /// <summary>
    /// The split as a leg's line says it: <paramref name="leg"/>'s shards asked for and the one asked for alone, the units
    /// <paramref name="listing"/> holds and what they were dealt from, how many a work item's changes chose, each shard
    /// <paramref name="ran"/>, why they ran one at a time and what the whole command did.
    /// </summary>
    private static LegShards FactOf(ShardedLeg leg, TestListing listing, IEnumerable<LegShard> ran, string? oneAtATime, LegWhole? whole)
        => new(leg.Split.Shards, leg.Split.Shard, listing.Units.Count, [.. ran], ShardDealer.FingerprintOf(listing.Units), oneAtATime, whole, leg.Chosen?.Count);

    /// <summary>
    /// <paramref name="units"/> dealt to <paramref name="leg"/>'s shards. One shard run by itself is dealt by counts alone: no
    /// other machine that runs one of them has this one's times.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<TestUnit>> DealtUnits(ShardedLeg leg, IReadOnlyList<TestUnit> units)
        => ShardDealer.Deal(units, leg.Split.Shards, leg.Split.Shard is null ? leg.Costs?.Of(leg.Leg) : null);

    /// <summary>Makes each process of a shard: the leg's command, with a new results directory of its own, named for the shard and then numbered.</summary>
    private Func<ShardRun> Next(ShardedLeg leg, Dealt shard, int cores)
    {
        var made = 0;

        return () =>
        {
            var results = Path.Combine(leg.Results, ++made == 1 ? shard.Name : string.Create(CultureInfo.InvariantCulture, $"{shard.Name}.{made}"));

            UnfollowedFiles.CreateDirectory(_fileSystem, leg.Root, results);

            return new ShardRun(leg.Command(results, cores), results) { Root = leg.Root, Shard = shard.Index, Shards = shard.Count };
        };
    }

    /// <summary>
    /// Runs every shard's units that may run beside the others'. The first that cannot go on - its program would not start,
    /// the run was stopped - stops the others, and is what is thrown once each has ended.
    /// </summary>
    private async Task BesideEachOtherAsync(ShardedLeg leg, IReadOnlyList<Running> shards, int dealt, ShardStarts starts, CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ExceptionDispatchInfo? first = null;

        async Task RunAsync(Running shard)
        {
            try
            {
                await ShardAsync(leg, shard, shard.Beside, dealt, starts, stopping.Token).ConfigureAwait(false);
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
    private async Task ShardAsync(ShardedLeg leg, Running shard, Part part, int dealt, ShardStarts starts, CancellationToken cancellationToken)
    {
        if (shard.Refusal is not null || shard.Unstarted is not null || part.Runs.Count == 0)
        {
            return;
        }

        using var start = await starts.StartAsync(shard.Dealt.Name, cancellationToken).ConfigureAwait(false);

        if (start.Refusal is { } refusal)
        {
            shard.Refusal = refusal;
            return;
        }

        try
        {
            foreach (var run in part.Runs)
            {
                shard.Ran.Add(await ProcessAsync(leg, run, LegTestsRun.Shard, dealt, start, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (ProgramStartException unstarted) when (unstarted.NoRoom)
        {
            // This shard's own end, as one its machine did not take: it says nothing of what the others reached, nor stops them.
            shard.Unstarted = unstarted.Message;
            return;
        }

        part.Taken = true;
    }

    /// <summary>Runs <paramref name="run"/> under <paramref name="start"/>, its phase named for its results directory (<see cref="PhaseOf"/>).</summary>
    private async Task<Process> ProcessAsync(ShardedLeg leg, ShardRun run, LegTestsRun which, int dealt, ShardStart start, CancellationToken cancellationToken)
    {
        var asked = leg.Starts(PhaseOf(leg.Phase, run.Results), run.Command) with
        {
            Tests = new PhaseTests(which, () => [.. ShardReports.FilesOf(_fileSystem, run, leg.Strategy.Reports, leg.Strategy.MergedReports)], dealt),
        };

        // A command of this tool one of its tests starts runs under this slot, and waits for none.
        if (start.Record is { } record)
        {
            asked = asked with { Environment = LegAdmission.UnderSlot(asked.Environment, record) };
        }

        var started = _time.GetElapsedTime(_made);

        return new Process(run, await _phases.RunAsync(asked, cancellationToken).ConfigureAwait(false), started);
    }

    /// <summary>
    /// Runs the leg's whole command, as one of its shards starts and on all of its cores, and holds what the
    /// <paramref name="ran"/> shards reported between them, <paramref name="shards"/>, to what it reports. It passes where
    /// they are the same, each as often and as one that ran or did not, and where there are as many shards as were asked
    /// for, or as there are tests. What it reports red is kept as a shard's is, with no shard of its own.
    /// </summary>
    private async Task<(WholeRan Ran, Process? Process)> WholeAsync(
        ShardedLeg leg,
        TestListing listing,
        IReadOnlyDictionary<string, string> unitOf,
        int ran,
        Dictionary<Told, int> shards,
        ShardStarts starts,
        CancellationToken cancellationToken)
    {
        leg.Progress("runs its whole command, to hold its shards to what it runs");

        using var start = await starts.StartAsync(LegWhole.Name, cancellationToken).ConfigureAwait(false);

        if (start.Refusal is { } refusal)
        {
            return (NotRun(LegVerdict.NotAdmitted, refusal), null);
        }

        var results = Path.Combine(leg.Results, LegWhole.Name);

        UnfollowedFiles.CreateDirectory(_fileSystem, leg.Root, results);

        var run = Started(
            leg,
            leg.Strategy.Whole(leg.Tests, new ShardRun(leg.Command(results, leg.Cores), results) { Root = leg.Root })
                ?? throw new InvalidOperationException("Shards are held to a whole command only where their strategy has one."),
            leg.Cores);

        RefuseReread(leg, run.Command);

        Process process;

        try
        {
            process = await ProcessAsync(leg, run, LegTestsRun.Again, dealt: 1, start, cancellationToken).ConfigureAwait(false);
        }
        catch (ProgramStartException unstarted) when (unstarted.NoRoom)
        {
            return (NotRun(LegVerdict.Unmeasured, unstarted.Message), null);
        }

        var whole = new Dictionary<Told, int>();
        var red = new List<LegRedTest>();
        string? unnamed = null;
        var came = new Dictionary<string, string>(StringComparer.Ordinal);
        var unread = ShardReports.Read(
            _fileSystem,
            run,
            leg.Strategy.Reports,
            new SourceFiles(_fileSystem, leg.Tests.Start),
            test =>
            {
                Add(whole, leg, listing, test);
                unnamed ??= KeepRed(red, leg, unitOf, test, shard: null);
                Affected.AgainOutcomes.Tell(came, leg.Asked, test);
            },
            leg.Strategy.MergedReports);
        var missed = More(whole, shards);
        var added = More(shards, whole);
        var tests = listing.Units.Sum(unit => unit.Tests.Count);
        var wrong = new List<string>();

        if (unread is not null)
        {
            wrong.Add(unread);
        }

        if (missed.Count > 0)
        {
            wrong.Add($"the shards did not run {ReportText.Counted(missed.Count, "test")} as it did: {Names.Line(missed, WholeOtherwise)}");
        }

        if (added.Count > 0)
        {
            wrong.Add($"the shards ran {ReportText.Counted(added.Count, "test")} as it did not: {Names.Line(added, WholeOtherwise)}");
        }

        if (ran < leg.Split.Shards && ran < tests)
        {
            wrong.Add(
                $"its {ReportText.Counted(tests, "test")} are in {ReportText.Counted(listing.Units.Count, "unit")}, which make no more than "
                + $"{ReportText.Counted(ran, "shard")} of the {leg.Split.Shards} asked for, so its list must name smaller units");
        }

        var own = leg.Verdict(process.Phase, run.Command);
        var reached = own;

        // Where its process failed and its reports name red tests, its runner says whether that failure is theirs alone - each
        // test it ran reported as its shards between them reported it, or not; and where what it reported is wrong, it failed
        // by that too.
        var beyond = await LegRed.BeyondOfAsync(WholePart, own.Verdict == LegVerdict.Failed, red.Count > 0, leg.Strategy, () => EndedAs(leg, process, unread is null && missed.Count == 0 && added.Count == 0), cancellationToken).ConfigureAwait(false)
            ?? (wrong.Count > 0 && red.Count > 0 ? new LegRedBeyond(WholePart, ReportText.Apart(wrong)) { Shown = true } : null);

        if (wrong.Count > 0)
        {
            var said = ReportText.Apart(wrong);

            reached = reached.Verdict == LegVerdict.Passed
                ? ReachedVerdict.Of(LegVerdict.Failed, $"{process.Phase.Phase} ran the leg's whole command and exited 0: {said}")
                : reached with { Detail = $"{ReportText.Clause(reached.Detail)}; {said}" };
        }

        reached = reached with { Named = [.. missed, .. added] };

        var passed = reached.Verdict == LegVerdict.Passed;
        var fact = new LegWhole(
            whole.Values.Sum(),
            LedgerReport.Seconds(process.Phase.Duration),
            Verdicts.Display(reached.Verdict),
            passed ? null : reached.Detail,
            missed.Count == 0 ? null : missed,
            added.Count == 0 ? null : added,
            passed ? null : process.Phase.Phase);

        static WholeRan NotRun(LegVerdict verdict, string why)
        {
            var none = ReachedVerdict.Of(verdict, $"{LegWhole.Name}: {why}");

            return new WholeRan(new LegWhole(0, 0, Verdicts.Display(none.Verdict), none.Detail), none, []);
        }

        return (new WholeRan(fact, reached, [new TestProcess(process.Phase, results)]) { Red = red, RedUnread = unread ?? unnamed ?? LegRed.Unexplained(WholePart, reached.Verdict == LegVerdict.Failed, red.Count > 0), RedBeyond = beyond, Came = came }, process);
    }

    /// <summary>
    /// Each name a unit of <paramref name="listing"/> lists, with the unit that holds it - the first that lists it, as a
    /// shard is dealt it - so a test a report names red is told with its unit in one look, however many there are.
    /// </summary>
    internal static Dictionary<string, string> UnitsOf(TestListing listing)
    {
        var unitOf = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var unit in listing.Units)
        {
            foreach (var name in unit.Names)
            {
                unitOf.TryAdd(name, unit.Name);
            }
        }

        return unitOf;
    }

    /// <summary>
    /// Keeps <paramref name="test"/> in <paramref name="red"/> where its report says it red (<see cref="ReportedTest.Red"/>):
    /// by its name, with the unit that holds it - the first name its runner lists it by (<see cref="ITestShardStrategy.ListedAs"/>)
    /// that a unit of the listing lists - and the shard that ran it. Answers why which tests are red is not known whole where
    /// it is a failure named by no test its runner can be given, which is kept as no red test (<see cref="LegRed.Unnamed"/>);
    /// <see langword="null"/> otherwise.
    /// </summary>
    private static string? KeepRed(List<LegRedTest> red, ShardedLeg leg, IReadOnlyDictionary<string, string> unitOf, ReportedTest test, int? shard)
    {
        if (!test.Red)
        {
            return null;
        }

        if (LegRed.Unnamed(test, leg.Strategy) is { } unnamed)
        {
            return unnamed;
        }

        red.Add(LegRedTest.Of(test, UnitOf(leg.Strategy, unitOf, test)?.Unit, shard));
        return null;
    }

    /// <summary>
    /// The unit of a listing that holds <paramref name="test"/>, as a report named it, with the name it is found by there: the
    /// first name <paramref name="strategy"/> says its runner lists it by (<see cref="ITestShardStrategy.ListedAs"/>) that a
    /// unit lists, of <paramref name="unitOf"/> (<see cref="UnitsOf"/>); <see langword="null"/> where no unit lists it. The one
    /// rule a test a report named is found in a listing by - a red test as it is kept, as a run again finds it, and as a run
    /// of tests named tells how each came out (<see cref="Affected.AskedTests.Listed"/>).
    /// </summary>
    /// <param name="strategy">The strategy that serves the leg's runner.</param>
    /// <param name="unitOf">Each name the listing's units list, with the unit that holds it.</param>
    /// <param name="test">The test, as a report named it, its source named from where the leg's tests start.</param>
    internal static (string Name, string Unit)? UnitOf(ITestShardStrategy strategy, IReadOnlyDictionary<string, string> unitOf, ReportedTest test)
    {
        foreach (var name in strategy.ListedAs(test))
        {
            if (unitOf.TryGetValue(name, out var holding))
            {
                return (name, holding);
            }
        }

        return null;
    }

    /// <summary>
    /// How a test a report names is found in <paramref name="listing"/>: the first name <paramref name="strategy"/> says its
    /// runner lists it by (<see cref="ITestShardStrategy.ListedAs"/>) that the listing holds - a unit's (<see cref="UnitsOf"/>), or one its runner runs of its own accord
    /// (<see cref="TestListing.Needed"/>) - its source file named by <paramref
    /// name="sources"/>, as the listing names one; <see langword="null"/> where it holds none.
    /// </summary>
    internal static Func<ReportedTest, string?> FoundIn(TestListing listing, ITestShardStrategy strategy, SourceFiles sources)
    {
        var unitOf = UnitsOf(listing);

        return test =>
        {
            var named = test.Source is { } source ? test with { Source = sources.Name(source) } : test;
            return strategy.ListedAs(named).FirstOrDefault(name => unitOf.ContainsKey(name) || listing.Needed.Contains(name));
        };
    }

    /// <summary>Counts <paramref name="test"/> among <paramref name="told"/>, unless it is none, or one its runner runs of its own accord wherever it is needed.</summary>
    private static void Add(Dictionary<Told, int> told, ShardedLeg leg, TestListing listing, ReportedTest test)
    {
        if (!test.Loaded && !leg.Strategy.ListedAs(test).Any(listing.Needed.Contains))
        {
            var key = new Told(test.Project, test.Source, test.Full, test.Ran);

            told[key] = told.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>Each test <paramref name="some"/> holds more often than <paramref name="others"/>, by name, in order.</summary>
    private static IReadOnlyList<string> More(Dictionary<Told, int> some, Dictionary<Told, int> others)
        =>
        [
            .. some.Where(test => test.Value > others.GetValueOrDefault(test.Key))
                .Select(test => test.Key.Describe() + (others.GetValueOrDefault(test.Key) is > 0 and var times ? $" ({ReportText.Times(test.Value)}, not {ReportText.Times(times)})" : string.Empty))
                .Order(StringComparer.Ordinal),
        ];

    /// <summary>
    /// What a shard came to: its processes' verdicts, what it reported held to what it was dealt, and what of it its
    /// machine did not take (<see cref="ShardRan.Together"/>). A process whose reports say none of its tests ran is asked
    /// for no match of the success pattern, which only tests that ran need print, where the leg's tests are known to run
    /// without it: where <paramref name="shownHere"/> says another process here ran some, or where one shard is run alone.
    /// </summary>
    private async Task<ShardRan> EndedAsync(
        ShardedLeg leg,
        Running shard,
        TestListing listing,
        IReadOnlyDictionary<string, string> unitOf,
        IReadOnlySet<string> inPart,
        Dictionary<string, string?> dealtTo,
        bool shownHere,
        Dictionary<string, double> seconds,
        Dictionary<Told, int>? told,
        CancellationToken cancellationToken)
    {
        var dealt = shard.Dealt;
        var (unreported, undealt, unread, red, unnamed, outcomes, namesRed, covered, names) = Read(leg, shard, listing, unitOf, inPart, dealtTo, shownHere, seconds, told);
        var took = shard.Ran.Aggregate(TimeSpan.Zero, (sum, ran) => sum + ran.Phase.Duration);
        var came = new List<ReachedVerdict>();
        string? wrongly = null;

        if (shard.Ran.Count > 0)
        {
            var tested = ReachedVerdict.WorstOf([.. shard.Ran.OrderBy(ran => ran.Phase.Stopped == PhaseStop.None).Select(ran => leg.Verdict(ran.Phase, ran.Run.Command))]);

            // What its machine did not take of it never ran, which its refusal says: only what did is held to its reports.
            if (Wrong(shard, unreported, undealt, unread, listing.MayBeGone) is { } wrong)
            {
                wrongly = wrong;
                tested = tested.Verdict == LegVerdict.Passed
                    ? ReachedVerdict.Of(LegVerdict.Failed, $"{leg.Phase}.{dealt.Name} exited 0: {wrong}")
                    : ReachedVerdict.Of(Verdicts.Worst([tested.Verdict, LegVerdict.Failed]), $"{ReportText.Clause(tested.Detail)}; {wrong}");
            }

            came.Add(tested);
        }

        if (shard.Unstarted is { } unstarted)
        {
            came.Add(ReachedVerdict.Of(LegVerdict.Unmeasured, $"{dealt.Name}: {unstarted}"));
        }

        if (shard.Refusal is { } refusal)
        {
            came.Add(ReachedVerdict.Of(LegVerdict.NotAdmitted, $"{dealt.Name}: {refusal}"));
        }

        var reached = ShardRan.Together(came) with { Named = [.. unreported, .. undealt.Select(test => test.Describe())] };
        List<TestProcess> processes = [.. shard.Ran.Select(ran => new TestProcess(ran.Phase, ran.Run.Results, (dealt.Index, dealt.Count), ran.NoneRan, leg.Strategy.PrintsItsSummary ? null : ran.Run.Report))];
        var passed = reached.Verdict == LegVerdict.Passed;
        var fact = dealt.Fact(LedgerReport.Seconds(took), reached.Verdict) with
        {
            Detail = passed ? null : reached.Detail,
            Unreported = unreported.Count == 0 ? null : unreported,
            Undealt = undealt.Count == 0 ? null : undealt,
            Phase = passed ? null : ShardRan.StandingOf(processes)?.Phase,
        };

        // Each process of it that failed, by its own reports, named as its results are: one that names no red test failed by
        // none of them, beside red tests another names; one that names some may have failed beyond them, unless its runner
        // says otherwise by how it ended - each test the shard was dealt reported, or not.
        var reported = unreported.Count == 0 && unread is null;
        var failed = shard.Ran
            .Select((ran, at) => (Part: Path.GetFileName(ran.Run.Results), Ran: ran, NamesRed: namesRed[at], Failed: leg.Verdict(ran.Phase, ran.Run.Command).Verdict == LegVerdict.Failed))
            .Where(ran => ran.Failed)
            .ToList();
        LegRedBeyond? beyond = null;

        foreach (var ran in failed)
        {
            if (await LegRed.BeyondOfAsync(ran.Part, ran.Failed, ran.NamesRed, leg.Strategy, () => EndedAs(leg, ran.Ran, reported), cancellationToken).ConfigureAwait(false) is { } said)
            {
                beyond = said;
                break;
            }
        }

        // A unit it was dealt and did not report whole may hold a red test no report names: which are red is then not known
        // whole, as where a report could not be read, one named a failure by no test its runner can be given, or it failed
        // though its reports - or a process's of it - name no red test.
        return new ShardRan(fact, reached, processes)
        {
            Red = red,
            Came = outcomes,
            Reported = covered,
            Names = names,
            RedUnread = unread
                ?? (unreported.Count == 0 ? null : $"{dealt.Name} did not report {ReportText.Counted(unreported.Count, "unit")} it was dealt whole: {string.Join(", ", unreported)}")
                ?? unnamed
                ?? failed.Select(ran => LegRed.Unexplained(ran.Part, ran.Failed, ran.NamesRed)).FirstOrDefault(why => why is not null)
                ?? LegRed.Unexplained(dealt.Name, reached.Verdict == LegVerdict.Failed, red.Count > 0),
            RedBeyond = beyond
                ?? (wrongly is not null && red.Count > 0 ? new LegRedBeyond(dealt.Name, wrongly) { Shown = true } : null),
        };
    }

    /// <summary>
    /// How <paramref name="process"/> of the leg's tests ended, and what it was started as: what the leg's strategy reads to
    /// say whether its failure is its red tests' alone (<see cref="LegRed.BeyondOfAsync"/>).
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="process">The process.</param>
    /// <param name="reported">Whether each test it was dealt reported an outcome.</param>
    private RedRunEnded EndedAs(ShardedLeg leg, Process process, bool reported)
        => new(process.Phase.ProgramExit, process.Phase.Output, process.Run.Command, Asking(leg, leg.Tests))
        {
            Reported = reported,
            Report = process.Run.Report,
            Reports = () => ShardReports.Of(_fileSystem, process.Run, leg.Strategy),
            Variables = leg.Variables(process.Run.Command),
            Started = leg.Started(PhaseOf(leg.Phase, process.Run.Results)),
        };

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

        return wrong.Count == 0 ? null : ReportText.Apart(wrong);
    }

    /// <summary>
    /// Reads the shard's reports: the units it was dealt that they do not hold every test of, by name; the tests they hold
    /// that it was not dealt, by name - a report's word that a file was loaded among them only where it names a unit another
    /// shard was dealt, for it is no test; and why a report could not be read whole. What each unit they do hold took is added
    /// to <paramref name="seconds"/>, where they say it of all its tests - never of a unit run in part, whose time is not the unit's. A test is held as often as it was listed - each of
    /// a theory's rows its runner listed under one name - or more often: how many a theory has when it runs is its own. Where
    /// the leg's tests are known to run, a process whose whole report names tests and says none ran is asked for no match of
    /// the success pattern; and where <paramref name="shownHere"/> says another process here ran some, it may end as its
    /// runner ends where it finds no test (<see cref="ITestShardStrategy.NoTests"/>). One shard run alone may not: the
    /// others' processes run elsewhere, and nothing here shows that any found one. Where the shards are to be held to the
    /// whole command, each test they report is counted in <paramref name="told"/>. Every test they say red is kept, by its
    /// name, with the unit of <paramref name="unitOf"/> that holds it and this shard's number, however many there are - but
    /// a failure they name by no test its runner can be given, which leaves which are red not known whole, said so
    /// (<see cref="LegRed.Unnamed"/>); of each process, in the order they ran, whether its reports named a red test; and every
    /// test they named, each once by its name - the one reader of which tests a shard's run covers.
    /// </summary>
    private (IReadOnlyList<string> Unreported, IReadOnlyList<UndealtTest> Undealt, string? Unread, IReadOnlyList<LegRedTest> Red, string? Unnamed, IReadOnlyDictionary<string, string> Came, IReadOnlyList<bool> NamesRed, IReadOnlyList<KeyValuePair<string, bool>> Reported, Affected.NamesCame? Names) Read(
        ShardedLeg leg,
        Running shard,
        TestListing listing,
        IReadOnlyDictionary<string, string> unitOf,
        IReadOnlySet<string> inPart,
        Dictionary<string, string?> dealtTo,
        bool shownHere,
        Dictionary<string, double> seconds,
        Dictionary<Told, int>? told)
    {
        var shown = shownHere || leg.Split.Shard is not null;
        var sources = new SourceFiles(_fileSystem, leg.Tests.Start);
        var units = shard.Dealt.Units;
        var undealt = new SortedDictionary<string, UndealtTest>(StringComparer.Ordinal);
        var listed = units
            .SelectMany(unit => unit.Tests.Count == 0 ? [unit.Name] : unit.Tests.Select(test => test.Name))
            .GroupBy(name => name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new Reported(group.Count()), StringComparer.Ordinal);
        string? unread = null;
        var red = new List<LegRedTest>();
        string? unnamed = null;
        var came = new Dictionary<string, string>(StringComparer.Ordinal);
        var namesRed = new List<bool>();
        var reported = new List<KeyValuePair<string, bool>>();
        var names = leg.EachTest ? new Affected.NamesCame(leg.Strategy, unitOf, leg.Filtered, inPart) : null;

        for (var at = 0; at < shard.Ran.Count; at++)
        {
            var process = shard.Ran[at];
            var (run, phase) = (process.Run, process.Phase);
            var (named, ran) = (false, false);
            var redBefore = red.Count;
            var problem = ShardReports.Read(_fileSystem, run, leg.Strategy.Reports, sources, test =>
            {
                (named, ran) = (true, ran || test.Ran);
                unnamed ??= KeepRed(red, leg, unitOf, test, shard.Dealt.Index);
                Affected.AgainOutcomes.Tell(came, leg.Asked, test);
                names?.Tell(test);

                if (!test.Loaded)
                {
                    reported.Add(new(test.Full, test.Ran || test.Red));
                }

                if (told is not null)
                {
                    Add(told, leg, listing, test);
                }

                if (leg.Strategy.ListedAs(test).Any(listing.Needed.Contains))
                {
                    return;
                }

                if (leg.Strategy.ListedAs(test).FirstOrDefault(listed.ContainsKey) is { } name)
                {
                    listed[name].Add(test.Seconds);
                }
                else if (leg.Strategy.ListedAs(test).FirstOrDefault(dealtTo.ContainsKey) is { } other)
                {
                    undealt[other] = dealtTo[other] is { } to ? new UndealtTest(other, to) : new UndealtTest(other) { Unchosen = true };
                }
                else if (!test.Loaded)
                {
                    // A report's word that a file was loaded is no test: where it names no unit of the listing - a form's
                    // units being what its list says - it was dealt nothing and holds nothing to be dealt.
                    undealt[test.Full] = new UndealtTest(test.Full);
                }
            }, leg.Strategy.MergedReports);

            namesRed.Add(red.Count > redBefore);

            if (problem is null && named)
            {
                // One none of whose tests ran need print nothing the pattern matches where a test is shown to run; and where
                // what the pattern would be matched on went to the run's report, which was read whole, that report - every
                // test it was dealt in it - stands for what its console would have said, a test of it ran or none did.
                if (phase.Witnessed == false && (!leg.Strategy.PrintsItsSummary || (!ran && shown)))
                {
                    phase = phase with { Witnessed = null };
                }

                if (!ran && shownHere && phase.ProgramExit is { } ended && ended == leg.Strategy.NoTests)
                {
                    phase = phase with { ExitCode = 0 };
                }

                shard.Ran[at] = process with { Phase = phase, NoneRan = !ran };
            }

            problem ??= leg.Strategy.Otherwise(leg.Tests, listing, run);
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
            else if (unread is null && !unit.Part && tests.All(test => test.Seconds is not null))
            {
                seconds[unit.Name] = tests.Sum(test => test.Seconds!.Value);
            }
        }

        return (unreported, [.. undealt.Values], unread, red, unnamed, came, namesRed, reported, names);
    }

    /// <summary>
    /// Answers a question a strategy asks its runner: run as the leg's tests run - in their environment, inside what isolates
    /// them, and stopped where it goes quiet as long as they may - its whole output kept, and its log among the run's own.
    /// </summary>
    private Task<ShardAnswer> AskAsync(ShardedLeg leg, TestCommand command, int number, CancellationToken cancellationToken)
    {
        RefuseReread(leg, command);

        return AnswerAsync(string.Create(CultureInfo.InvariantCulture, $"{leg.Phase}.{Listing}{(number == 1 ? string.Empty : $".{number}")}"), leg.Starts, command, "listed the leg's tests", cancellationToken);
    }

    /// <summary>Answers a question of the leg's runner, run as its tests run (<see cref="ShardedLeg.Starts"/>), under a phase of its own.</summary>
    /// <param name="phase">The phase's name.</param>
    /// <param name="starts">A phase of the name given that starts the command given, as the leg's tests start.</param>
    /// <param name="command">The question.</param>
    /// <param name="doing">What it did where it was stopped, to end <c>as it</c>.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal async Task<ShardAnswer> AnswerAsync(string phase, Func<string, TestCommand, PhaseRequest> starts, TestCommand command, string doing, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var error = new StringBuilder();
        var asked = starts(phase, command) with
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
            : throw new HarnessException(HarnessExit.CommandFailed, $"{ended.Verdict().Detail}, as it {doing}. No test was run.");

        // Each stream's lines come on a thread of their own, and never more than one at once of either.
        static void Keep(StringBuilder stream, string line) => stream.Append(line).Append('\n');
    }

    /// <summary>A test as two runs of the same tests are held to each other by it: which it is, and whether it ran.</summary>
    /// <param name="Project">The one of its runner's projects it ran in, where its report says one.</param>
    /// <param name="Source">The source file that holds it, where its report says one.</param>
    /// <param name="Full">Its class and its name.</param>
    /// <param name="Ran">Whether it ran.</param>
    private readonly record struct Told(string? Project, string? Source, string Full, bool Ran)
    {
        /// <summary>It as a line names it: its project, its source and its name, those it has, and that it was not run where it was not.</summary>
        public string Describe()
            => string.Join(" > ", new[] { Project, Source, Full }.Where(part => !string.IsNullOrEmpty(part))) + (Ran ? string.Empty : " (reported, not run)");
    }

    /// <summary>One shard, as it was dealt.</summary>
    /// <param name="Index">Which it is, from one.</param>
    /// <param name="Count">How many the units were dealt to - as many as were asked for, where this one alone is run.</param>
    /// <param name="Units">Its units.</param>
    private sealed record Dealt(int Index, int Count, IReadOnlyList<TestUnit> Units)
    {
        public string Name { get; } = LegShard.NameOf(Index, Count);

        public LegShard Fact(double seconds, LegVerdict verdict)
            => new(Index, Count, Units.Count, Units.Sum(unit => unit.Tests.Count) is > 0 and var tests ? tests : null, seconds, Verdicts.Display(verdict));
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

        /// <summary>Why the system had no room to start a process of it; <see langword="null"/> where it had.</summary>
        public string? Unstarted { get; set; }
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
