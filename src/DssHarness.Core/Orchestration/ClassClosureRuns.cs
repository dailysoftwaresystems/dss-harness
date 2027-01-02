using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration;

/// <summary>How a leg's runs leave a name a cell gives (<see cref="ClassClosureRuns.Read"/>).</summary>
internal enum ClassClosureTold
{
    /// <summary>No run is told to have run it.</summary>
    Unrun,

    /// <summary>Every run that named it skipped it.</summary>
    Skipped,

    /// <summary>A run passed it, and one after it that may have run it failed without saying what is red.</summary>
    Untold,

    /// <summary>The newest run of it came out red.</summary>
    Failed,

    /// <summary>The newest run of it passed.</summary>
    Passed,
}

/// <summary>What the runs of a leg say of one name a cell gives.</summary>
/// <param name="Told">How they leave it.</param>
/// <param name="Run">The run that says so; null where none does.</param>
internal sealed record ClassClosureTestRead(ClassClosureTold Told, (string Call, ClassClosureMeasured Measured)? Run);

/// <summary>
/// What ran in an item's tree - its measure calls and the run's own test steps - found by a leg and a name, whatever cell a call
/// was given, by how each name came out of each run (<see cref="ClassClosureReported"/>): the runs of the tree as it is, and
/// apart from them those of one edited since. A name is a test's or a unit's as the leg's reports or its listing give it, looked
/// up as it is written. Made once of a judgement, in steps linear in the names the runs gave and in the units they ran.
/// </summary>
internal sealed class ClassClosureRuns
{
    private readonly Dictionary<string, LegRuns> _legs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LegRuns> _old = new(StringComparer.Ordinal);
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Call, ClassClosureMeasured Measured)> _toldOld = new(StringComparer.Ordinal);

    /// <summary>The runs <paramref name="measures"/> and <paramref name="steps"/> made.</summary>
    /// <param name="measures">Every measure call of the item's stored streams, by its id; null where none are read.</param>
    /// <param name="steps">What the run's own test steps ran in the item's tree, each leg by an id of its own.</param>
    public ClassClosureRuns(IReadOnlyDictionary<string, ClassClosureMeasure>? measures, IReadOnlyList<(string Id, ClassClosureMeasured Ran)> steps)
    {
        var made = (measures ?? new Dictionary<string, ClassClosureMeasure>()).Select(measure => (Id: measure.Key, Ran: measure.Value.Measured));

        foreach (var (call, ran) in made.Concat(steps.Select(step => (step.Id, (ClassClosureMeasured?)step.Ran))))
        {
            if (ran is not { } measured)
            {
                continue;
            }

            var legs = measured.Old is null ? _legs : _old;

            if (!legs.TryGetValue(measured.Leg, out var leg))
            {
                legs[measured.Leg] = leg = new LegRuns();
            }

            leg.Add((call, measured));

            if (measured.Old is null)
            {
                _told.UnionWith(measured.Reported.Came.Keys);
                UntoldOnAny = measured.Reported.Untold is null ? UntoldOnAny : Later(UntoldOnAny, (call, measured));
                continue;
            }

            foreach (var name in measured.Reported.Came.Keys)
            {
                Work.Step();
                _toldOld[name] = Later(_toldOld.TryGetValue(name, out var last) ? last : null, (call, measured))!.Value;
            }
        }
    }

    /// <summary>What the runs on <paramref name="leg"/> of the tree as it is say of <paramref name="test"/>.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="test">The test, or the unit, as a cell names it.</param>
    public ClassClosureTestRead Read(string leg, string test) => _legs.TryGetValue(leg, out var runs) ? runs.Read(test) : LegRuns.Unrun;

    /// <summary>
    /// Whether a run of the tree as it is, on any leg, told <paramref name="test"/> passed, red or skipped, by the very names a
    /// cell is looked up by: what ran is there, whatever a source writes of its name.
    /// </summary>
    /// <param name="test">The test, or the unit, as a pin names it.</param>
    public bool Told(string test) => _told.Contains(test);

    /// <summary>The newest run of a tree edited since, on any leg, that told <paramref name="test"/> passed, red or skipped; null where none did.</summary>
    /// <param name="test">The test, or the unit, as a pin names it.</param>
    public (string Call, ClassClosureMeasured Measured)? OldOf(string test) => _toldOld.TryGetValue(test, out var run) ? run : null;

    /// <summary>The newest run of the tree as it is, of any leg, of which how each name came out is not known; null where each says it.</summary>
    public (string Call, ClassClosureMeasured Measured)? UntoldOnAny { get; }

    /// <summary>Each whole name the newest run of each leg gave that ends with <paramref name="part"/> (<see cref="EndingSo(string, string)"/>), each once.</summary>
    /// <param name="part">What a pin wrote.</param>
    public IReadOnlyList<string> EndingSo(string part) => [.. _legs.Values.SelectMany(runs => runs.EndingSo(part)).Distinct(StringComparer.Ordinal)];

    /// <summary>The run on <paramref name="leg"/> of a tree edited since that ran <paramref name="test"/>; null where none did.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="test">The test, or the unit, as a cell names it.</param>
    public (string Call, ClassClosureMeasured Measured)? OldOf(string leg, string test)
        => _old.TryGetValue(leg, out var runs) && runs.Read(test) is { Told: ClassClosureTold.Passed or ClassClosureTold.Failed or ClassClosureTold.Untold } read ? read.Run : null;

    /// <summary>
    /// Whether the newest run on <paramref name="leg"/> of each of <paramref name="tests"/> in the tree as it is passed - of every
    /// test of the leg, where none is named.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="tests">The tests; none for every test of the leg.</param>
    public bool Shows(string leg, IReadOnlyList<string> tests)
        => tests.Count == 0
            ? _legs.TryGetValue(leg, out var runs) && runs.Whole is { Measured.Result: "passed" }
            : tests.All(test => Read(leg, test).Told == ClassClosureTold.Passed);

    /// <summary>The newest run that passed or failed on <paramref name="leg"/>; null where none did.</summary>
    /// <param name="leg">The leg.</param>
    public (string Call, ClassClosureMeasured Measured)? NewestOn(string leg) => _legs.TryGetValue(leg, out var runs) ? runs.Newest : null;

    /// <summary>
    /// Each whole name the newest run on <paramref name="leg"/> gave that ends with <paramref name="part"/> where a part of a
    /// name begins - after a character no word holds - in ordinal order: what to say of a name written in part, and never one
    /// to take for it.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="part">What a cell wrote.</param>
    public IEnumerable<string> EndingSo(string leg, string part) => _legs.TryGetValue(leg, out var runs) ? runs.EndingSo(part) : [];

    /// <summary>The newest run on <paramref name="leg"/> of which how each name came out is not known; null where each says it.</summary>
    /// <param name="leg">The leg.</param>
    public (string Call, ClassClosureMeasured Measured)? UntoldOn(string leg) => _legs.TryGetValue(leg, out var runs) ? runs.Untold : null;

    /// <summary>The later of two calls, by when their records were written; of two written at one moment the one that failed, so a pass beside it never speaks for it.</summary>
    /// <param name="one">The one; null where there is none.</param>
    /// <param name="other">The other.</param>
    internal static (string Call, ClassClosureMeasured Measured)? Later((string Call, ClassClosureMeasured Measured)? one, (string Call, ClassClosureMeasured Measured) other)
        => one is not { } first ? other : Later(new Came(first, first.Measured.Result == "failed"), new Came(other, other.Measured.Result == "failed")).Run;

    private static Came Later(Came one, Came other)
        => one.Run.Measured.Written != other.Run.Measured.Written ? one.Run.Measured.Written > other.Run.Measured.Written ? one : other
            : one.Red != other.Red ? one.Red ? one : other
            : string.CompareOrdinal(one.Run.Call, other.Run.Call) <= 0 ? one : other;

    /// <summary>How a name came out of a run.</summary>
    private sealed record Came((string Call, ClassClosureMeasured Measured) Run, bool Red);

    private sealed class LegRuns
    {
        /// <summary>What a leg says of a name nothing ran.</summary>
        public static readonly ClassClosureTestRead Unrun = new(ClassClosureTold.Unrun, null);

        private readonly Dictionary<string, Came> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string Call, ClassClosureMeasured Measured)> _skipped = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string Call, ClassClosureMeasured Measured)?> _unclearAfter = new(StringComparer.Ordinal);

        // The newest run that failed without saying what is red: of any unit, of a run of every one, and of each unit.
        private (string Call, ClassClosureMeasured Measured)? _unclear;
        private (string Call, ClassClosureMeasured Measured)? _unclearWhole;
        private readonly Dictionary<string, (string Call, ClassClosureMeasured Measured)> _unclearUnit = new(StringComparer.Ordinal);
        private (string Call, ClassClosureMeasured Measured)? _allRed;

        public (string Call, ClassClosureMeasured Measured)? Newest { get; private set; }

        public (string Call, ClassClosureMeasured Measured)? Whole { get; private set; }

        public (string Call, ClassClosureMeasured Measured)? Untold { get; private set; }

        public void Add((string Call, ClassClosureMeasured Measured) run)
        {
            var reported = run.Measured.Reported;

            if (run.Measured.Result is "passed" or "failed")
            {
                Newest = Later(Newest, run);

                if (run.Measured.Whole)
                {
                    Whole = Later(Whole, run);
                }
            }

            if (reported.Untold is not null)
            {
                Untold = Later(Untold, run);
            }

            foreach (var (name, came) in reported.Came)
            {
                Work.Step();

                if (came == AgainOutcomes.Skipped)
                {
                    _skipped[name] = Later(_skipped.TryGetValue(name, out var last) ? last : null, run)!.Value;
                    continue;
                }

                var now = new Came(run, came == AgainOutcomes.Red);
                _byName[name] = _byName.TryGetValue(name, out var before) ? Later(before, now) : now;
            }

            if (reported.AllRed)
            {
                _allRed = Later(_allRed, run);
            }

            if (reported is { Failed: true, Untold: not null })
            {
                _unclear = Later(_unclear, run);

                if (reported.Units is not { } units)
                {
                    _unclearWhole = Later(_unclearWhole, run);
                    return;
                }

                foreach (var unit in units)
                {
                    Work.Step();
                    _unclearUnit[unit] = Later(_unclearUnit.TryGetValue(unit, out var last) ? last : null, run)!.Value;
                }
            }
        }

        /// <summary>The names of the newest run that end with <paramref name="part"/>, found in a step for each of its characters and each name's own.</summary>
        public IEnumerable<string> EndingSo(string part)
        {
            if (Newest is not { } newest || part.Length == 0)
            {
                return [];
            }

            return (_endings ??= new NameEndings(newest.Measured.Reported.Came.Keys)).Of(part);
        }

        private NameEndings? _endings;

        public ClassClosureTestRead Read(string name)
        {
            var came = _byName.GetValueOrDefault(name);

            // A leg that failed at its build failed every test of it, whatever one of them came to before.
            if (_allRed is { } broken && (came is null || !came.Red && Later(came, new Came(broken, Red: true)).Red))
            {
                return new(ClassClosureTold.Failed, broken);
            }

            return came is { Red: true } ? new(ClassClosureTold.Failed, came.Run)
                : came is not null ? UnclearAfter(came.Run) is { } unclear ? new(ClassClosureTold.Untold, unclear) : new(ClassClosureTold.Passed, came.Run)
                : _skipped.TryGetValue(name, out var skipped) ? new(ClassClosureTold.Skipped, skipped)
                : Unrun;
        }

        /// <summary>
        /// The newest run after <paramref name="passed"/> that failed without saying what is red and may have run what that one
        /// ran: one of every unit, or of a unit that one ran, whole or in part - which of its tests is not asked, so what is not known is not taken for passed; null where none did. Worked out once a run.
        /// </summary>
        private (string Call, ClassClosureMeasured Measured)? UnclearAfter((string Call, ClassClosureMeasured Measured) passed)
        {
            if (!_unclearAfter.TryGetValue(passed.Call, out var newest))
            {
                newest = _unclearWhole;

                foreach (var one in passed.Measured.Reported.Units is not { } units ? _unclear is { } any ? [any] : []
                    : units.Where(_unclearUnit.ContainsKey).Select(unit => _unclearUnit[unit]))
                {
                    Work.Step();
                    newest = Later(newest, one);
                }

                _unclearAfter[passed.Call] = newest;
            }

            return newest is { } last && last.Call != passed.Call && last.Measured.Written >= passed.Measured.Written ? newest : null;
        }
    }

    /// <summary>Names read from their ends, in a tree of their characters: which of them end with a text, in steps linear in the names, the text and those found.</summary>
    private sealed class NameEndings
    {
        private readonly Dictionary<(int Place, char Next), int> _next = [];

        /// <summary>Of each place, the characters that lead on from it with where each leads, and the name that begins there; null where none does.</summary>
        private readonly List<(List<(char Next, int To)> On, string? Name)> _places = [([], null)];

        public NameEndings(IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                var place = 0;

                for (var at = name.Length - 1; at >= 0; at--)
                {
                    Work.Step();

                    if (!_next.TryGetValue((place, name[at]), out var to))
                    {
                        to = _places.Count;
                        _next[(place, name[at])] = to;
                        _places.Add(([], null));
                        _places[place].On.Add((name[at], to));
                    }

                    place = to;
                }

                _places[place] = _places[place] with { Name = name };
            }
        }

        public IReadOnlyList<string> Of(string part)
        {
            var place = 0;

            for (var at = part.Length - 1; at >= 0; at--)
            {
                Work.Step();

                if (!_next.TryGetValue((place, part[at]), out place))
                {
                    return [];
                }
            }

            var found = new List<string>();
            var open = new Stack<int>(_places[place].On.Where(on => !char.IsLetterOrDigit(on.Next) && on.Next != '_').Select(on => on.To));

            while (open.TryPop(out var under))
            {
                Work.Step();

                if (_places[under].Name is { } name)
                {
                    found.Add(name);
                }

                foreach (var (_, to) in _places[under].On)
                {
                    open.Push(to);
                }
            }

            return [.. found.Order(StringComparer.Ordinal)];
        }
    }
}
