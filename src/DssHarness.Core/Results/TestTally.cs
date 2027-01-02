using System.Globalization;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>What a test came to, as every count of tests tells them apart: whatever kept it from passing where it ran, a failure.</summary>
public enum TestOutcome
{
    /// <summary>It ran and passed.</summary>
    Passed,

    /// <summary>It did not pass: it failed, errored, timed out or crashed, or its runner could not run it.</summary>
    Failed,

    /// <summary>It was skipped, disabled, or left for a run that asks for it.</summary>
    Skipped,
}

/// <summary>A test its runner said began and has not said ended.</summary>
/// <param name="Name">The test, as the runner names it.</param>
/// <param name="Line">The line of the log that said it began, as the file numbers it.</param>
/// <param name="At">Where in the log that line begins; <see langword="null"/> where the log's reader does not say (<see cref="NumberedLine.At"/>).</param>
public sealed record StartedTest(string Name, int Line, long? At);

/// <summary>
/// The tests of a phase, counted: each count a number, or <see langword="null"/> with why under its own name in
/// <see cref="Untold"/> - never 0 for a count its runner does not print.
/// </summary>
/// <param name="Runner">The runner whose output, or whose report, told them; <see langword="null"/> where none told anything.</param>
/// <param name="Passed">How many passed.</param>
/// <param name="Failed">How many did not pass.</param>
/// <param name="Skipped">How many were skipped.</param>
/// <param name="Total">How many there are, those still to run among them.</param>
/// <param name="TotalSaid">The runner's own words for the total, where one program of its said the whole of it; none where it is the sum of several's.</param>
/// <param name="Started">The tests running now, in the order they began; none once the phase has ended, and <see langword="null"/>, untold as <c>current</c>, where the runner does not say which.</param>
/// <param name="Untold">Why each count that is not told is not, by the count's name as <see cref="Names"/> spells it.</param>
public sealed record TalliedTests(
    string? Runner,
    long? Passed,
    long? Failed,
    long? Skipped,
    long? Total,
    string? TotalSaid,
    IReadOnlyList<StartedTest>? Started,
    IReadOnlyDictionary<string, string> Untold)
{
    /// <summary>
    /// Why the tests of a phase that ended are not all of them here - a program of the runner's died, or was stopped, before
    /// it said how they ended; <see langword="null"/> where each was said, or the phase still runs. A report the phase left
    /// is then no more whole than its log.
    /// </summary>
    public string? Cut { get; init; }

    /// <summary>
    /// How many tests had ended, whatever each came to, where the runner said that and not how many of them passed;
    /// <see langword="null"/> where the counts themselves say it, or nothing does.
    /// </summary>
    public long? EndedSoFar { get; init; }

    /// <summary>These counts, whose phase was cut short for <paramref name="why"/>: how many failed, and how many there are, untold.</summary>
    /// <param name="why">Why.</param>
    public TalliedTests CutShort(string why)
        => this with
        {
            Failed = null,
            Total = null,
            TotalSaid = null,
            Untold = Reasons([.. Untold.Where(told => told.Key is not (Names.Failed or Names.Total)).Select(told => (told.Key, told.Value)), (Names.Failed, why), (Names.Total, why)]),
            Cut = why,
        };

    /// <summary>The names of the counts, as <see cref="Untold"/> and every answer that holds them spell them.</summary>
    internal static class Names
    {
        public const string Passed = "passed";
        public const string Failed = "failed";
        public const string Skipped = "skipped";
        public const string Total = "total";
        public const string Current = "current";
    }

    /// <summary>Counts none of which is told, all for <paramref name="why"/>.</summary>
    /// <param name="why">Why.</param>
    public static TalliedTests None(string why)
        => new(null, null, null, null, null, null, null, Reasons([(Names.Passed, why), (Names.Failed, why), (Names.Skipped, why), (Names.Total, why), (Names.Current, why)]));

    /// <summary>
    /// The counts of a phase that ended, from the tests its results files report - each file's own word of what each test
    /// came to (<see cref="ReportedTest.Outcome"/>) - or, where they report none, <paramref name="log"/>'s: the order a
    /// digest reads the two in (<see cref="PhaseDigest"/>).
    /// </summary>
    /// <param name="runner">What reported them.</param>
    /// <param name="reported">Each test reported, once for each result it has.</param>
    /// <param name="log">Reads the phase's log for its counts, asked only where no test was reported.</param>
    public static TalliedTests Ended(string runner, IEnumerable<ReportedTest> reported, Func<TalliedTests> log)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(reported);
        ArgumentNullException.ThrowIfNull(log);

        var counts = new long[3];

        // A file's word of a source file's loading is of no test, whatever that came to.
        foreach (var test in reported.Where(test => !test.Loaded))
        {
            counts[(int)test.Outcome]++;
        }

        var (passed, failed, skipped) = (counts[(int)TestOutcome.Passed], counts[(int)TestOutcome.Failed], counts[(int)TestOutcome.Skipped]);

        return passed + failed + skipped == 0 ? log() : new(runner, passed, failed, skipped, passed + failed + skipped, null, [], Reasons([]));
    }

    /// <summary>
    /// The counts of work done in several processes, joined: each count their sum where every one tells it, and otherwise
    /// untold for the first one's reason; the tests running now those of each, in the order the processes are given.
    /// </summary>
    /// <param name="parts">Each process's counts.</param>
    public static TalliedTests Joined(IReadOnlyList<TalliedTests> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var untold = new List<(string, string)>();

        bool Told(string name)
        {
            if (parts.FirstOrDefault(part => part.Untold.ContainsKey(name)) is { } first)
            {
                untold.Add((name, first.Untold[name]));

                return false;
            }

            return true;
        }

        long? Sum(string name, Func<TalliedTests, long?> of) => Told(name) ? parts.Sum(part => of(part)!.Value) : null;

        // Told of all of them, or of none: a part's own counts say how many of its tests ended where it gives no such word.
        var each = parts.Select(part => part.EndedSoFar ?? part.Passed + part.Failed + part.Skipped).ToList();

        return new(
            parts.Select(part => part.Runner).FirstOrDefault(runner => runner is not null),
            Sum(Names.Passed, part => part.Passed),
            Sum(Names.Failed, part => part.Failed),
            Sum(Names.Skipped, part => part.Skipped),
            Sum(Names.Total, part => part.Total),
            null,
            Told(Names.Current) ? [.. parts.SelectMany(part => part.Started!)] : null,
            Reasons(untold))
        {
            EndedSoFar = parts.Any(part => part.EndedSoFar is not null) && each.TrueForAll(ended => ended is not null) ? each.Sum() : null,
        };
    }

    /// <summary>The reasons, by the count each is of, in the order given.</summary>
    internal static IReadOnlyDictionary<string, string> Reasons(IEnumerable<(string Name, string Why)> reasons)
        => reasons.ToDictionary(reason => reason.Name, reason => reason.Why, StringComparer.Ordinal);
}

/// <summary>
/// What a test runner's console tells of its tests as they run: said by the parser that reads that console, for a count
/// it does not print is untold in these words, and never 0.
/// </summary>
/// <param name="Runner">The runner, as its counts name it.</param>
/// <param name="Outcomes">Why a test's end may go unsaid: what stands for each outcome no line of which has been read, until the console shows that it prints each test.</param>
/// <param name="Total">Why the total is not known while the tests run, where the runner has said none.</param>
/// <param name="Current">Why the test running now is not known; <see langword="null"/> where the console says which began.</param>
/// <param name="OneProgram">Whether one program's own total, said as it starts, is the whole's while no other program said one.</param>
/// <param name="Quiet">Why the test running now is not known of a console that named none as it began, where the runner has such a form; <see langword="null"/> where it has none.</param>
/// <param name="Beside">Why tests may run beside the one the console names; <see langword="null"/> where it names each that runs.</param>
/// <param name="EachFailure">Whether every test that failed is printed in every form of the console, and one that passed, or was skipped, in some alone: once all have run, none failed that is not printed, and those that passed are known only where the console prints each.</param>
internal sealed record TestTells(string Runner, string Outcomes, string Total, string? Current, bool OneProgram = false, string? Quiet = null, string? Beside = null, bool EachFailure = false);

/// <summary>
/// The one owner of the counts read from a runner's console: told by the parser that reads it (<see cref="ResultSink.Tally"/>),
/// line by line, each test that began and each that ended, what one of its programs said of its own as it ended, and a
/// total where one is said. What it holds grows with the tests open at once, never with those that ended.
/// </summary>
/// <remarks>
/// A test that began and whose end was never said ended with its program: it failed, and is one of the total. That is
/// decided here alone (<see cref="Died"/>), for a program its parser saw die and for every one the phase's end ended. What
/// such an ending leaves unknown is untold: how many tests a program that said no total had still to run, and how many
/// failed where the console does not name every test that runs - none as it starts, or one of several - for one it was
/// running is on no line. The tests are all here only where the runner said so, by one of three words of its: that they
/// are over (<see cref="AllEnded"/>), a sum of every program's (<see cref="SumsTotal"/>) that holds each it printed and
/// each it counts, or a total it announced that as many tests as it says have ended. Where every program summed its own,
/// the sums are what they came to, and never a line of the same form that a test printed, or a run of a test that was run
/// again.
/// </remarks>
internal sealed class TestTally
{
    /// <summary>
    /// Why no count is told where a line of a run - its start, its sum, a package's end - came while a test was open: the
    /// test ran the runner itself, whose lines are printed as the outer run's are, or its program died with no word of it.
    /// </summary>
    public const string OwnRun = "a test printed a run of its own, or its program died before another's began";

    // Each test that began and has not ended, with its place among those running; none for one its runner set aside.
    private readonly Dictionary<string, LinkedListNode<StartedTest>?> _open = new(StringComparer.Ordinal);
    private readonly LinkedList<StartedTest> _began = new();
    private readonly long[] _ended = new long[3];
    private readonly long[] _summed = new long[3];
    private bool _mixed;
    private bool _each;
    private long? _summedTotal;
    private bool _unsummed;
    private long _announced;
    private int _programs;
    private bool _awaited;
    private string? _said;
    private bool _over;
    private bool _named;
    private bool _cut;
    private string? _cutSaid;
    private bool _unsaid;
    private bool _short;
    private string? _doubted;
    private string? _doubtedRunning;
    private (long Ended, long Failed)? _heard;

    /// <summary>Whether anything of a test was told.</summary>
    public bool Any { get; private set; }

    /// <summary>Whether a test that began is still open.</summary>
    public bool AnyOpen => _open.Count > 0;

    /// <summary>Whether the test <paramref name="id"/> tells began and has not ended, one set aside among them.</summary>
    public bool Holds(string id) => _open.ContainsKey(id);

    /// <summary>The tests open, one set aside among them.</summary>
    public IReadOnlyCollection<string> Open => _open.Keys;

    /// <summary>A line of a run came while a test was open: no count is told from here on, for <see cref="OwnRun"/>.</summary>
    /// <returns>Whether it is the first that did.</returns>
    public bool Mixes()
    {
        var first = !_mixed;

        (Any, _mixed) = (true, true);

        return first;
    }

    /// <summary>The console shows that it prints each test as it ends: an outcome no line of which was read is 0.</summary>
    public void PrintsEach()
    {
        Any = true;
        _each = true;
    }

    /// <summary>The console shows that it names each test as it begins, though none has yet.</summary>
    public void NamesEach() => _named = true;

    /// <summary>The runner said that <paramref name="name"/> began, or goes on, at <paramref name="line"/>; one already running goes on from where it began.</summary>
    /// <param name="id">What tells it from the others running: its number, or its name.</param>
    /// <param name="name">The test, as the runner names it.</param>
    /// <param name="line">The line that said so.</param>
    public void Began(string id, string name, NumberedLine line)
    {
        Any = true;
        _named = true;
        _over = false;

        if (!_open.TryGetValue(id, out var node) || node is null)
        {
            _open[id] = _began.AddLast(new StartedTest(name, line.Number, line.At));
        }
    }

    /// <summary>The runner said that the test <paramref name="id"/> tells ended as <paramref name="outcome"/>.</summary>
    public void Ended(string id, TestOutcome outcome)
    {
        Any = true;
        _over = false;
        _unsummed = true;
        _ended[(int)outcome]++;
        Closes(id);
    }

    /// <summary>A test counted as <paramref name="outcome"/> is counted no longer: its runner runs it again, or says of it again how it ended.</summary>
    public void TakesBack(TestOutcome outcome) => _ended[(int)outcome]--;

    /// <summary>The test <paramref name="id"/> tells is open no longer, and is counted by what its runner says of all of them.</summary>
    public void Closes(string id)
    {
        if (_open.Remove(id, out var node) && node is not null)
        {
            _began.Remove(node);
        }
    }

    /// <summary>The runner set the test <paramref name="id"/> tells aside: it runs no longer until it goes on (<see cref="Began"/>), and has not ended.</summary>
    public void Waits(string id)
    {
        if (_open.TryGetValue(id, out var node) && node is not null)
        {
            _began.Remove(node);
            _open[id] = null;
        }
    }

    /// <summary>The one test the runner names as running is <paramref name="name"/>, told at <paramref name="line"/>: one it named before runs on from there.</summary>
    public void Runs(string name, NumberedLine line)
    {
        if (!_open.ContainsKey(name))
        {
            NoneRuns();
            Began(name, name, line);
        }
    }

    /// <summary>None of the tests that began is open any longer, and what they came to is counted, or doubted, already.</summary>
    public void NoneRuns()
    {
        _open.Clear();
        _began.Clear();
    }

    /// <summary>The runner said that its tests are over, all of them run: those that ended are all there are, until another begins.</summary>
    public void AllEnded()
    {
        Any = true;
        NoneRuns();
        _over = true;
        _unsummed = false;
    }

    /// <summary>The runner says, as <paramref name="said"/>, that a program of its was cut short: the tests it was running, and those it had still to run, are on no line.</summary>
    public void CutShort(string said)
    {
        Any = true;
        _cut = true;
        _cutSaid ??= said;
    }

    /// <summary>A program of the runner's, which ran beside others, printed a test and is in no sum: it said nothing as it ended.</summary>
    public void Unsummed() => _unsaid = true;

    /// <summary>A program of the runner's never ran, so how many tests it holds is on no line; none of them was running.</summary>
    public void NeverRan() => _short = true;

    /// <summary>The program that ran the tests still open ended before it said how they did: each of them failed, and how many it had still to run it never said.</summary>
    public void Died()
    {
        Any = true;
        _ended[(int)TestOutcome.Failed] += _open.Count;
        _cut = true;
        NoneRuns();
    }

    /// <summary>
    /// What the output says of its tests cannot be trusted to be all of it: how many ended is untold for
    /// <paramref name="counts"/>, and which run now for <paramref name="running"/>, each while it is given - except
    /// where the phase has ended and as many ended as its runner said there are.
    /// </summary>
    public void Doubts(string? counts, string? running) => (_doubted, _doubtedRunning) = (counts, running);

    /// <summary>The runner said its counts so far, each the whole's: they stand in place of those said before.</summary>
    public void SoFar(long passed, long failed, long skipped)
    {
        PrintsEach();
        _ended[(int)TestOutcome.Passed] = passed;
        _ended[(int)TestOutcome.Failed] = failed;
        _ended[(int)TestOutcome.Skipped] = skipped;
    }

    /// <summary>
    /// The runner said, as it went on, that <paramref name="ended"/> of its tests had ended and <paramref name="failed"/> of
    /// those failed, and not what the others came to: it stands until the runner's own sum of them.
    /// </summary>
    public void HeardSoFar(long ended, long failed)
    {
        Any = true;
        _heard = (ended, failed);
    }

    /// <summary>Another of the runner's programs began, and has not said how many tests it runs: the total is not known until it does (<see cref="Announces"/>).</summary>
    public void Awaits() => _awaited = true;

    /// <summary>One of the runner's programs said, as <paramref name="said"/>, that it runs <paramref name="total"/> tests: added to what the programs before it said.</summary>
    public void Announces(long total, string said)
    {
        Any = true;
        _awaited = false;

        // The program before it said nothing of its tests as it ended.
        _cut |= _unsummed;
        _unsaid |= _unsummed;
        _unsummed = true;
        _announced += total;
        _programs++;
        _said = said;
    }

    /// <summary>The program that last said how many tests it runs says it now as <paramref name="said"/>.</summary>
    public void Says(string said) => _said = said;

    /// <summary>One of the runner's programs said, as it ended, that <paramref name="count"/> of its tests came to <paramref name="outcome"/>.</summary>
    public void Sums(TestOutcome outcome, long count)
    {
        Any = true;
        _summed[(int)outcome] += count;
    }

    /// <summary>One of the runner's programs said, as it ended, how many tests it ran.</summary>
    public void SumsTotal(long total)
    {
        Any = true;
        _unsummed = false;
        _heard = null;
        _summedTotal = (_summedTotal ?? 0) + total;
    }

    /// <summary>
    /// How many tests have ended and how many there are while the phase runs, each null where <see cref="Told"/> tells it
    /// untold: the same counts, for a reader that asks at every line.
    /// </summary>
    /// <param name="tells">What the console this was told from says of its tests.</param>
    public (long? Done, long? Total) Running(TestTells tells)
        => _mixed ? (null, null)
            : (_doubted is null && (_each || (!tells.EachFailure && _ended[(int)TestOutcome.Passed] > 0)) ? _ended.Sum() : Heard,
                AnnouncedStands(tells) ? _announced : null);

    /// <summary>
    /// How many tests had ended by the runner's last word of it, with those of the programs it had summed by then - and never
    /// fewer than it printed one at a time; <see langword="null"/> where it said none.
    /// </summary>
    private long? Heard => _heard is { } heard ? Math.Max(heard.Ended + (_summedTotal ?? 0), _ended.Sum()) : null;

    /// <summary>Whether what the programs announced is how many tests there are while the phase runs: said by the one program the runner has.</summary>
    private bool AnnouncedStands(TestTells tells) => _programs == 1 && !_awaited && tells.OneProgram;

    /// <summary>The counts as they stand, in the words of <paramref name="tells"/> where one cannot be told.</summary>
    /// <param name="tells">What the console this was told from says of its tests.</param>
    /// <param name="ended">Whether the phase has ended: what its programs said as they ended is then the whole's, and a test still open ended with them.</param>
    /// <param name="cut">Why the phase ended before its program did by itself; <see langword="null"/> where it did not, or still runs.</param>
    public TalliedTests Told(TestTells tells, bool ended, string? cut = null)
    {
        if (_mixed)
        {
            // Its runner's own word that a program of its was cut short is still that word.
            return TalliedTests.None(OwnRun) with
            {
                Runner = tells.Runner,
                Started = ended ? [] : null,
                Untold = TalliedTests.Reasons(
                    new[] { TalliedTests.Names.Passed, TalliedTests.Names.Failed, TalliedTests.Names.Skipped, TalliedTests.Names.Total, TalliedTests.Names.Current }
                        .Where(name => !ended || name != TalliedTests.Names.Current)
                        .Select(name => (name, OwnRun))),
                Cut = ended ? _cutSaid ?? cut : null,
            };
        }

        var untold = new List<(string, string)>();
        var finished = _ended.Sum();

        // A program that printed a test and is in no sum said nothing as it ended.
        var unsummed = _summedTotal is not null && (_unsummed || _unsaid);
        var whole = cut is null && !_cut && !AnyOpen
            && (_over
                || (_summedTotal is { } sum && !unsummed && _summed.Sum() >= sum)
                || (_programs > 0 && !_awaited && finished == _announced));
        var sums = ended && whole && _summedTotal is not null && !unsummed;
        var how = _cutSaid ?? cut ?? "a program's output ends with no summary of those it ran";

        // Which tests ran as it was cut short is known where the console names each that begins: these failed (Died), and
        // no other did.
        var unnamed = whole || !ended ? null
            : tells.Current is { } never ? (AnyOpen ? null : never)
            : tells.Beside ?? (_named ? null : tells.Quiet);

        var saidFailed = _ended[(int)TestOutcome.Failed];

        if (ended && AnyOpen)
        {
            Died();
        }

        var doubted = _doubted is not null && !(ended && _programs > 0 && !_awaited && _ended.Sum() == _announced) ? _doubted : null;

        // Each test printed as it ended is counted as it was printed; one a program summed alone, as it said - whole only
        // once the phase has ended, for another program may still be running. A program's sum holds the tests it printed
        // too, so the two are never added, and it alone is told where every program said one.
        long? Count(TestOutcome outcome, string name, string? unknown)
        {
            var (printed, summed) = (_ended[(int)outcome], _summed[(int)outcome]);

            // Of a test that failed the runner's word as it went on tells as its line does.
            if (outcome == TestOutcome.Failed && unknown is null && _heard is { } heard)
            {
                return Math.Max(printed, heard.Failed + summed);
            }

            var named = !tells.EachFailure ? printed > 0 : outcome == TestOutcome.Failed && (printed > 0 || (ended && whole));

            if (unknown is null && (_each || named || (ended && _summedTotal is not null)))
            {
                return sums ? summed : Math.Max(printed, ended ? summed : 0);
            }

            untold.Add((name, unknown ?? tells.Outcomes));

            return null;
        }

        // Where the console does not print each test, those of a program that summed none are in no count.
        var lost = doubted ?? (ended && !_each && _summedTotal is not null && (unsummed || cut is not null) ? how : null);
        var passed = Count(TestOutcome.Passed, TalliedTests.Names.Passed, lost);
        var failed = Count(
            TestOutcome.Failed,
            TalliedTests.Names.Failed,
            doubted ?? (unnamed is null ? null : $"{unnamed}, and {how}{(saidFailed > 0 ? string.Create(CultureInfo.InvariantCulture, $": {saidFailed} said failed") : string.Empty)}"));
        var skipped = Count(TestOutcome.Skipped, TalliedTests.Names.Skipped, lost);

        // A program cut short may have had others after it, which said no total.
        var announced = (_programs > 0 && !_awaited && ended && whole) || AnnouncedStands(tells);

        // What ended is all there is only where its runner said it was: a program cut short names none it had still to run.
        var total = announced ? _announced
            : !ended || !whole || _short ? null
            : _summedTotal ?? (_over && _each ? passed + failed + skipped : null);

        if (total is null)
        {
            untold.Add((
                TalliedTests.Names.Total,
                (_programs > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{tells.Total}: {_announced} said so far, by {Output.ReportText.Counted(_programs, "test program")}")
                    : tells.Total)
                + (ended && (_cutSaid ?? cut) is not null ? $", and {how}" : string.Empty)));
        }

        var running = tells.Current ?? (_named ? null : tells.Quiet) ?? _doubtedRunning;

        if (running is not null && !ended)
        {
            untold.Add((TalliedTests.Names.Current, running));
        }

        return new(
            tells.Runner,
            passed,
            failed,
            skipped,
            total,
            announced && _programs == 1 ? _said : null,
            ended ? [] : running is null ? [.. _began] : null,
            TalliedTests.Reasons(untold))
        {
            Cut = ended && !whole ? how : null,
            EndedSoFar = passed is null || failed is null || skipped is null ? Heard : null,
        };
    }
}
