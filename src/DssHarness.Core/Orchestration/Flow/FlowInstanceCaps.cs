using System.Globalization;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The caps on the step instances of a run (<c>maxInstances</c>): the run's own, and one for each use that governs itself and
/// declares one. Each step is governed by one cap - that of the nearest use around it that declares one, across every instance
/// of that use, and the run's own where none does, so a use that declares none never widens the run's - by where it is
/// declared (<see cref="FlowUse.Governing"/>'s rule, read once for every place in one walk of the definition). The one owner
/// of which cap governs a place, of what a cap leaves room for and of what is said at one, which the engine asks as it makes
/// an instance (<see cref="Count.Passes"/>), the status as it says what may still come (<see cref="Count.Room"/>), and the
/// check of the names the run gives its agents (<see cref="MostAgents"/>).
/// </summary>
/// <remarks>
/// What a cap counts is every step instance the run's records hold, whatever became of it: one skipped, or one the run never
/// ran, among them. Making one is refused where it would pass its cap, save where the instance says that its step never runs
/// - skipped, or not run: that is how a run passes a step by and how it ends, and a run at its cap still ends saying so. A
/// step or a handler's visit whose <c>when</c> cannot be read is made too, failed for that, and counted: its <c>when</c> is
/// read before the cap is asked, so it fails for its <c>when</c> alone and is never refused - where its making passed the
/// cap, a new attempt of it is refused again while the run holds more than the cap allows. What is refused leaves a record
/// too - the instance failed as it is made, never begun - which counts, and which the most a run's status says may come
/// does not hold: it runs nothing.
/// </remarks>
internal sealed class FlowInstanceCaps
{
    private readonly FlowScope.Tree _tree;

    /// <summary>What is known of each place, by its number in the definition (<see cref="FlowScope.Placed.Index"/>).</summary>
    private readonly Placed[] _places;

    /// <summary>Every cap: the run's own first, then each use's in the order the uses are declared.</summary>
    private readonly List<Cap> _caps = [];

    /// <summary>The step the <c>amend</c> block names, which plans each plan update; null where the definition has no such block.</summary>
    private readonly FlowScope.Placed? _planner;

    /// <summary>
    /// The caps of <paramref name="definition"/>: one walk of its places, each place's cap read from its group's, and one back,
    /// each group's steps counted from its members'.
    /// </summary>
    /// <param name="definition">The resolved definition the run holds.</param>
    public FlowInstanceCaps(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        _tree = FlowScope.Of(definition);
        _planner = definition.Amend is { } amended ? _tree.At(amended.Step) : null;
        _places = new Placed[_tree.All.Count];

        var run = Add(null, definition.MaxInstances ?? WorkflowDefinition.DefaultMaxInstances);

        foreach (var place in Work.Each(_tree.All))
        {
            // A group is placed before its members, so what governs the steps declared in it is found already.
            var around = place.Parent is { } group ? _places[group.Index].Inside : run;
            var first = _caps.Count;
            var inside = FlowUse.GoverningInside(place, FlowUseKey.MaxInstances) is { Own.MaxInstances: { } most } use ? Add(use, most) : around;

            _places[place.Index] = new Placed(around, inside, first);
            around.Declares += place.IsRecovery ? 0 : 1;
        }

        for (var at = _tree.All.Count - 1; at >= 0; at--)
        {
            Work.Step();

            // A member is placed after its group, so what is declared in it is counted whole before it is counted in its group.
            var place = _tree.All[at];
            var counted = _places[at];

            if (place.Parent is { } group && ReferenceEquals(_places[group.Index].Around, counted.Around))
            {
                _places[group.Index].Within += counted.Within + (place.IsRecovery ? 0 : 1);
            }
        }

        Cap Add(FlowGoverning? use, int most)
        {
            var cap = new Cap(_caps.Count, use, most);
            _caps.Add(cap);
            return cap;
        }
    }

    /// <summary>Every cap: the run's own first, then each use's in the order the uses are declared.</summary>
    public IReadOnlyList<Cap> All => _caps;

    /// <summary>The cap the instances of <paramref name="place"/> are counted against.</summary>
    /// <param name="place">A step of the definition, or a recovery's own place.</param>
    public Cap Of(FlowScope.Placed place)
    {
        ArgumentNullException.ThrowIfNull(place);

        Work.Step();
        return _places[place.Index].Around;
    }

    /// <summary>
    /// The most agents the run may name itself (<see cref="OrchestrationRules.GeneratedAgentPrefix"/> and a number): what the
    /// caps allow of the steps that name one (<see cref="WorkflowStepTypes.MakesAgent"/>, and the step that plans a plan
    /// update, which is given one of its own where the agent it goes on with is gone), each cap once, for one count of names
    /// serves them all. 0 where no step names one.
    /// </summary>
    public long MostAgents()
        => Work.Each(_tree.All)
            .Where(place => WorkflowStepTypes.MakesAgent(place.Step) || ReferenceEquals(place, _planner))
            .Select(Of)
            .Distinct()
            .Sum(cap => (long)cap.Most);

    /// <summary>What <paramref name="place"/> brings against each cap where it is made with everything declared in it: itself and each step, once.</summary>
    /// <param name="place">The place.</param>
    private IEnumerable<(Cap Cap, long Brings)> Whole(FlowScope.Placed place)
    {
        Work.Step();

        var counted = _places[place.Index];

        yield return (counted.Around, 1 + counted.Within);

        // Every other cap that governs a step in it is that of a use placed in it, itself the first, and governs none beside
        // it: the caps stand in the order their uses are placed, so those are one stretch of them.
        for (var at = counted.FirstCap; at < _caps.Count && _caps[at].Use!.Place.Index <= place.Last; at++)
        {
            Work.Step();
            yield return (_caps[at], _caps[at].Declares);
        }
    }

    /// <summary>One place, as the caps read it.</summary>
    /// <param name="around">The cap its own instances are counted against.</param>
    /// <param name="inside">The cap the instances of the steps declared directly in it are counted against.</param>
    /// <param name="firstCap">How many caps are of a use placed before it, the run's own among them: where the first placed in it stands among them.</param>
    private sealed class Placed(Cap around, Cap inside, int firstCap)
    {
        /// <summary>The cap its own instances are counted against.</summary>
        public Cap Around { get; } = around;

        /// <summary>The cap the instances of the steps declared directly in it are counted against.</summary>
        public Cap Inside { get; } = inside;

        /// <summary>Where the first cap of a use placed in it, itself the first, stands among the caps.</summary>
        public int FirstCap { get; } = firstCap;

        /// <summary>How many steps declared in it, at any depth, are counted against <see cref="Around"/>, itself not among them.</summary>
        public int Within { get; set; }
    }

    /// <summary>One cap.</summary>
    /// <param name="order">Its place among the caps (<see cref="All"/>).</param>
    /// <param name="use">The use whose own it is; null for the run's.</param>
    /// <param name="most">The most step instances it allows.</param>
    public sealed class Cap(int order, FlowGoverning? use, int most)
    {
        /// <summary>Its place among the caps (<see cref="All"/>).</summary>
        public int Order { get; } = order;

        /// <summary>The use whose own it is; null for the run's.</summary>
        public FlowGoverning? Use { get; } = use;

        /// <summary>The most step instances it allows.</summary>
        public int Most { get; } = most;

        /// <summary>How many steps the definition declares that it governs: no recovery's own place, which is no step.</summary>
        internal int Declares { get; set; }
    }

    /// <summary>What is asked for at once: one place, some times over.</summary>
    /// <param name="Place">The step or the group, or a recovery's own place.</param>
    /// <param name="Whole">Whether it is asked for with every step declared in it, once each; itself alone otherwise.</param>
    /// <param name="Times">How many of it.</param>
    public readonly record struct Asked(FlowScope.Placed Place, bool Whole = false, long Times = 1);

    /// <summary>A cap that what was asked for would pass.</summary>
    /// <param name="Cap">The cap.</param>
    /// <param name="WouldBring">How many step instances there would be against it.</param>
    public sealed record Passed(Cap Cap, long WouldBring)
    {
        /// <summary>The refusal at the cap, worded once for whatever would have passed it.</summary>
        /// <param name="what">What was asked for, as the words begin: <c>group 'items'</c>.</param>
        public string Said(string what)
            => Cap.Use is { } use
                ? $"{what} would bring the workflow '{use.Step.Use!.Name}' to {Number(WouldBring)} step instances, and at most {Number(Cap.Most)} are allowed (its maxInstances, counted across every instance of the use in the place of the run's own cap). "
                    + "Raise the workflow's maxInstances, or lower a loop's bounds"
                : $"{what} would bring this run to {Number(WouldBring)} step instances, and at most {Number(Cap.Most)} are allowed (maxInstances). "
                    + "A step instance is one run of a step: one for each work item, each iteration and each visit. Raise maxInstances, or lower a loop's bounds";

        private static string Number(long number) => number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The step instances of a run, counted against the cap that governs each: kept as the run makes one and as it takes one
    /// back, so asking what a cap leaves room for never counts the run again, however many instances it holds.
    /// </summary>
    /// <param name="caps">The caps of the run's definition.</param>
    public sealed class Count(FlowInstanceCaps caps)
    {
        private readonly long[] _held = new long[caps.All.Count];

        /// <summary>Counts <paramref name="by"/> instances of <paramref name="place"/> more, or fewer where it is below zero.</summary>
        /// <param name="place">The place they are instances of; null for a record that names none of the definition, which is the run's own.</param>
        /// <param name="by">How many.</param>
        public void Add(FlowScope.Placed? place, long by) => _held[place is null ? 0 : caps.Of(place).Order] += by;

        /// <summary>How many more step instances <paramref name="cap"/> leaves room for: none where the run holds as many as it allows, or more.</summary>
        /// <param name="cap">A cap of the run's definition.</param>
        public long Room(Cap cap)
        {
            ArgumentNullException.ThrowIfNull(cap);
            return Math.Max(0, cap.Most - _held[cap.Order]);
        }

        /// <summary>
        /// The first cap, the run's own before each use's in the order the uses are declared, that all of
        /// <paramref name="asked"/> made together would pass; null where every one leaves room. What the run holds already is
        /// counted, never read again: the work is what is asked for, and each cap it would be counted against.
        /// </summary>
        /// <param name="asked">What would be made.</param>
        public Passed? Passes(params IReadOnlyCollection<Asked> asked)
        {
            ArgumentNullException.ThrowIfNull(asked);

            var bringing = new SortedDictionary<int, long>();

            foreach (var each in asked)
            {
                Work.Step();

                foreach (var (cap, brings) in each.Whole ? caps.Whole(each.Place) : [(caps.Of(each.Place), 1L)])
                {
                    bringing[cap.Order] = bringing.GetValueOrDefault(cap.Order) + (brings * each.Times);
                }
            }

            foreach (var (order, brings) in bringing)
            {
                if (brings > 0 && _held[order] + brings > caps.All[order].Most)
                {
                    return new Passed(caps.All[order], _held[order] + brings);
                }
            }

            return null;
        }

        /// <summary>The cap that governs <paramref name="place"/> where the run already holds more than it allows; null where it does not.</summary>
        /// <param name="place">The place.</param>
        public Passed? PassedAt(FlowScope.Placed place)
        {
            var cap = caps.Of(place);
            return _held[cap.Order] > cap.Most ? new Passed(cap, _held[cap.Order]) : null;
        }
    }
}
