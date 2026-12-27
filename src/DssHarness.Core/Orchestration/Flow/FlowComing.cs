using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Everything a run may still make past the instances its records hold, counted by the engine's own bounds and rules, so
/// that the most the facts say is left is a bound: the engine makes no more without a person's answer, pause, stop or
/// change of plan, each of which can grant more. One walk goes over every way the
/// engine makes an instance.
/// <para>
/// In each scope still open - the flow's top level while the run goes on, and each group, iteration, item and visit of the
/// recovery not ended:
/// </para>
/// <list type="bullet">
/// <item>each member not drawn yet, once; in a group each step an issue, an update or a step sent back raises among them, for
/// a group that fails leaves a record that it never ran of each step of it not drawn;</item>
/// <item>each member whose newest visit is owed another (<see cref="Records.OwesAnother"/>): one a redirect left, a group's retry, what
/// a failure's stop ended or kept from running, a check a plan update ended, and an <c>always</c> step, which the next
/// session runs again; and each a failure wrote off that its group has gone past (<see cref="Records.IsFailing"/>);</item>
/// <item>what is sent back already, once: each step a redirect decided and not made resets
/// (<see cref="FlowFile.Redirects"/>), the step a visit of the recovery puts right, where the visit is under way or ended
/// with that not decided, and what the <c>then</c> of a handler raised, or owed its raise, sends the run back over;</item>
/// <item>each handler whose source can still end, to its bound (<see cref="WorkflowStep.VisitsAllowed"/>) widened by what was
/// granted it, with the steps its <c>then</c> sends the run back over (<see cref="FlowScopeResets"/>) at each visit - and the
/// record of one passed by before it is ever raised (<see cref="PassedBeside"/>). One whose <c>then</c> sends the run back
/// over a group around it (<see cref="Redirect.Loops"/>) is counted once each time that group is made - the visit that sends
/// the run back, or its record passed by - and each turn of its loop, to its bound, in the scope the loop goes round in: what
/// it sends the run back over there, the group anew among it;</item>
/// <item>each member that can still fail and whose failure a recovery can take (<see cref="FlowScope.Tree.PolicyOf"/>), the one it
/// reaches (<see cref="FlowScope.Tree.RecoveryReaching"/>), to that recovery's bound (<see cref="FlowRecover.VisitsAllowed"/>)
/// widened by what was granted it: the visit whole, its take-ins among its steps, the step itself again - a handler
/// past its own bound - and, of what depends on it and runs again with it (<see cref="FlowResets"/>), each step that holds a
/// record already, with the record each can be left without having run where its group fails meanwhile
/// (<see cref="CutBeside"/>): where neither is, what depends on the step has waited for it since it last ran;</item>
/// <item>each pre-existing issue still to settle: its triage, where one is owed; the recovery the triage can send it to
/// (<see cref="WorkflowStep.OnAddress"/>), to its bound; the step it stops, which then runs again with what depends on it;
/// and a triage more for each other issue it may name, where that one ends without what it needs.</item>
/// </list>
/// <para>
/// In a group ended done or failed, each <c>always</c> step that runs after it and has not yet. Of each repeat not ended,
/// the iterations past those it made, to its bound (<see cref="FlowRepeat.Bound"/>) widened by what was granted it
/// (<see cref="FlowGrants"/>); each bound here - a loop's, a handler's, a recovery's - with what an answer the workflow gives
/// beforehand will still grant past it, no person asked (<see cref="Beforehand"/>); and of each plan update done, each piece not carried out, one item of the work-item group, and
/// the round its owed work waits for. What such a visit makes is counted whole - a group with all that is in it, its loops
/// to their bounds and its own scope's handlers and recovery - and what no numeric bound holds is named instead: a
/// <c>forEach</c> whose items are not drawn, a repeat with no numeric bound, a step whose pre-existing issues each raise a
/// triage, a step whose own making sends the run back over it, made anew with every bound in it anew, and a plan update
/// still to be planned.
/// </para>
/// </summary>
/// <remarks>
/// The definition's steps are weighed once each, by their place among its placed steps (<see cref="FlowScope.Tree"/>),
/// however many things ask: what a step makes is made of what its members make by one walk that keeps a stack of its own
/// (<see cref="Memo{TKey, TAnswer}"/>), so no definition is too deep for it, and what a redirect sends the run back over is
/// weighed without being listed (<see cref="ReachedWeights"/>). How many instances that is and the longest it takes are two
/// weighings of the same parts (<see cref="Weighing"/>), so the time counts what the number counts. The run's records are
/// read once into what each member of each scope holds, and then each open scope looks at its own members alone: the work
/// is linear in the definition, the records, and the members of the scopes still open. No step's path is made but where
/// something says it.
/// </remarks>
internal sealed partial class FlowComing
{
    private readonly WorkflowDefinition _definition;
    private readonly FlowScope.Tree _tree;
    private readonly FlowScope.Placed? _planner;
    private readonly FlowInstanceTree _ids;
    private readonly Records _records;
    private readonly Scope _top;
    private readonly Dictionary<FlowScope.Placed, Scope> _scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FlowScope.Placed, string?> _policies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FlowScope.Placed, Redirect?> _redirects = new(ReferenceEqualityComparer.Instance);
    private readonly Weighing _counts;
    private readonly List<(NoBound Why, string What)> _unbounded = [];
    private readonly HashSet<(NoBound Why, FlowScope.Placed Place)> _saidUnbounded = [];
    private readonly Dictionary<(string Kind, string Where), int> _beforehand = [];
    private readonly Dictionary<string, int> _iterationsBeforehand;
    private (IReadOnlyDictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)> By, Weighing Weighing)? _longest;

    /// <summary>What may still come of the run whose records these are.</summary>
    /// <param name="placed">The run's state whole, beside the workflow the run began with.</param>
    /// <param name="ids">The tree of the run's instances <paramref name="raises"/> are named in: no record of a run of keys holds one of them, so no other tree reads it.</param>
    /// <param name="left">The instances not ended.</param>
    /// <param name="raises">The visits of handlers an ending owes a raise, each as the session that goes on raises it: what is left holds each already, and what comes of it is counted here.</param>
    /// <param name="questions">The run's questions and answers; null where it holds none.</param>
    /// <param name="updates">The run's plan updates; null where it holds none.</param>
    public FlowComing(FlowPlaced placed, FlowInstanceTree ids, IReadOnlyList<FlowStepRecord> left, IReadOnlyList<FlowStepRecord> raises, FlowQuestionsFile? questions, FlowUpdatesFile? updates)
    {
        var flow = placed.Flow;

        _definition = placed.Definition;
        _tree = placed.Tree;
        _planner = _definition.Amend?.Step is { Length: > 0 } planner ? _tree.At(planner) : null;
        _ids = ids;
        _top = new Scope(null, _tree.Top);

        // Each visit, each iteration, item and visit of the recovery, each handler passed by, and each step left undrawn, has a
        // record of its own.
        _counts = new Weighing(this, (made, place) => made switch
        {
            Made.Visit or Made.Round or Made.Passed => 1,
            Made.Undrawn => ScopeOf(place.Parent).Resets.Of(place).Nodes - 1,
            _ => 0,
        });

        // Every handler whose then sends the run back over a group around it, in the scope its loop goes round in.
        foreach (var handler in Work.Each(_tree.All).Where(placed => placed.Step.On is not null && placed.Step.Then is not null))
        {
            if (RedirectOf(handler) is { Holder: not null } inward)
            {
                ScopeOf(inward.Target.Parent).Inward.Add(inward);
            }
        }

        var answers = Work.Each(FlowGrants.In(questions)).ToList();

        _iterationsBeforehand = Work.Each(answers).Where(one => one is { Grant: FlowGrant.Iteration, Beforehand: true }).CountBy(one => one.About, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        _records = new Records(this, flow, left, raises, answers, FlowGrants.FailuresFixed(questions), updates);

        if (!FlowStatus.HasEnded(flow.Status))
        {
            Issues(flow);
            SentBackByUpdates(placed, updates);
            ScopeAt(string.Empty, _top);
            Units.AddRange(_records.TakenIn);

            foreach (var ended in Work.Each(flow.Steps).Where(held => held.Group && held.State is nameof(FlowInstanceState.Done) or nameof(FlowInstanceState.Failed)))
            {
                if (_records.ScopeHeldBy(ended) is { } place && ScopeOf(place) is { AfterIt.Count: > 0 } scope)
                {
                    ScopeAt(ended.Instance, scope, ended: true);
                }
            }
        }

        var granted = FlowGrants.Iterations(questions, updates, _ids);
        var withdrawn = Work.Each(updates?.Updates ?? []).Where(update => update.AddedWithdrawnBy is not null).ToLookup(update => update.Id, StringComparer.Ordinal);

        foreach (var group in Work.Each(left).Where(held => held.Group))
        {
            Group(group, granted.GetValueOrDefault(group.Instance), withdrawn);
        }

        Updates(updates);

        Count = Work.Each(Units).Aggregate(0L, (whole, unit) => Add(whole, Times(unit.Times, _counts.Of(unit))));

        // What its own making comes to again is made anew each time, every bound inside it begun again.
        foreach (var (_, place) in _counts.Cycles)
        {
            Unbound(NoBound.OverItself, place);
        }

        // Asked for the most and the longest later on, what a unit makes is weighed again, and adds no word.
        Unbounded = [.. Work.Each(_unbounded).GroupBy(one => one.Why, one => one.What).Select(same => Said(same.Key, [.. same]))];
        GivenBeforehand = [.. _beforehand.Select(given => (given.Key.Kind, given.Key.Where, given.Value))];
    }

    /// <summary>What one unit of what may come makes: a visit of a step, what a visit made already still makes, one round of a group, what one redirect resets, a handler passed by, or the steps a failing group leaves undrawn.</summary>
    public enum Made
    {
        /// <summary>One visit of the step at the unit's place: its own record, and all that is in it (<see cref="Inside"/>).</summary>
        Visit,

        /// <summary>All one visit of the step at the unit's place makes past its own record, which something else counts.</summary>
        Inside,

        /// <summary>One iteration or item of the group at the unit's place, or one visit of the recovery there: its own record and its members.</summary>
        Round,

        /// <summary>One visit of every step a redirect to the step at the unit's place resets (<see cref="FlowScopeResets"/>), each with all that is in it.</summary>
        Resets,

        /// <summary>The record of the handler at the unit's place that an ending passed by: nothing runs.</summary>
        Passed,

        /// <summary>The record of each step that depends on the one at the unit's place, left when its group fails before that one is put right (<see cref="CutBeside"/>): nothing runs.</summary>
        Undrawn,
    }

    /// <summary>One thing the run may still make, of which step, and how many times at most.</summary>
    /// <param name="Made">What one of it makes.</param>
    /// <param name="Place">The step's place, or the recovery's.</param>
    /// <param name="Times">How many times at most.</param>
    public readonly record struct Unit(Made Made, FlowScope.Placed Place, long Times);

    /// <summary>Every unit of what may come, in the order found.</summary>
    public List<Unit> Units { get; } = [];

    /// <summary>How many instances the units make at most, every one counted whole.</summary>
    public long Count { get; }

    /// <summary>What no numeric bound holds, each reason said once of all it is the reason of, in the order first met. Where there is one, no number says how much may come.</summary>
    public IReadOnlyList<string> Unbounded { get; }

    /// <summary>
    /// What the workflow's own answers, given with no person asked, can still grant past a bound counted here
    /// (<see cref="Beforehand"/>): the kind of the question, what writes the answer, and how many more at most at one bound -
    /// one or more, for only an answer that grants more past the bound is kept (<see cref="LeftBeforehand"/>) - in the order
    /// found.
    /// </summary>
    public IReadOnlyList<(string Kind, string Where, int Times)> GivenBeforehand { get; }

    /// <summary>
    /// The longest one unit takes by this run's own times, of the same parts its number is counted of: each step it makes at
    /// its longest, one after another, a repeat to its bound - a step with no time to go by adding nothing, as what no
    /// numeric bound holds does. Each step of the definition is timed once for the times asked by.
    /// </summary>
    /// <param name="unit">The unit.</param>
    /// <param name="times">The shortest and longest time each step of the definition took to end Done, by its place.</param>
    public long LongestOf(Unit unit, IReadOnlyDictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)> times)
    {
        if (_longest is not { } longest || !ReferenceEquals(longest.By, times))
        {
            var own = new Dictionary<FlowScope.Placed, long>(ReferenceEqualityComparer.Instance);

            foreach (var (place, time) in Work.Each(times))
            {
                own[place.Same] = time.Longest.Ticks;
            }

            // A group's record spans its members' work, which is timed in them.
            _longest = longest = (times, new Weighing(this, (made, place) => made == Made.Visit && place.Members.Count == 0 ? own.GetValueOrDefault(place.Same) : 0));
        }

        return longest.Weighing.Of(unit);
    }

    /// <summary>Saturating addition, for a bound that only says at most.</summary>
    public static long Add(long one, long other) => one > long.MaxValue - other ? long.MaxValue : one + other;

    /// <summary>Saturating multiplication, for a bound that only says at most.</summary>
    public static long Times(long one, long other) => one == 0 || other == 0 ? 0 : one > long.MaxValue / other ? long.MaxValue : one * other;

    /// <summary>Why no numeric bound holds what a step makes.</summary>
    private enum NoBound
    {
        /// <summary>What it makes sends the run back over it.</summary>
        OverItself,

        /// <summary>Each pre-existing issue it reports raises a triage, and their number is its answer's to say.</summary>
        Triages,

        /// <summary>It repeats, and no number holds its iterations.</summary>
        Repeats,

        /// <summary>The items it goes over are not drawn yet.</summary>
        Items,

        /// <summary>A plan update whose plan is still to be made holds what that plan will.</summary>
        Planned,
    }

    /// <summary>
    /// Keeps once that no numeric bound holds what the step at <paramref name="place"/> makes, and <paramref name="why"/>: asked
    /// for each of its instances and each way it is weighed, its path is made the first time alone.
    /// </summary>
    private void Unbound(NoBound why, FlowScope.Placed place)
    {
        if (_saidUnbounded.Add((why, place.Same)))
        {
            _unbounded.Add((why, $"'{place.Path}'"));
        }
    }

    /// <summary>
    /// Why no numeric bound holds what each of <paramref name="what"/> makes, the one reason said once of them all. The steps
    /// that report pre-existing issues are counted where there are several: any reason step of the workflow may be one, and
    /// which has nothing to say of what this run will find.
    /// </summary>
    private static string Said(NoBound why, IReadOnlyList<string> what) => (why, what.Count == 1) switch
    {
        (NoBound.OverItself, true) => $"{what[0]} can send the run back over itself, made anew each time with every bound in it",
        (NoBound.OverItself, _) => $"{ReportText.Listed(what, "and")} can each send the run back over itself, made anew each time with every bound in it",
        (NoBound.Triages, true) => $"{what[0]} raises a triage for each pre-existing issue it reports",
        (NoBound.Triages, _) => $"{what.Count.ToString(CultureInfo.InvariantCulture)} steps raise a triage for each pre-existing issue they report",
        (NoBound.Repeats, true) => $"{what[0]} repeats with no numeric bound of its own",
        (NoBound.Repeats, _) => $"{ReportText.Listed(what, "and")} repeat with no numeric bound of their own",
        (NoBound.Items, _) => $"the items of {ReportText.Listed(what, "and")} are not drawn yet",
        (_, true) => $"plan update {what[0]} is still to be planned",
        _ => $"plan updates {ReportText.Listed(what, "and")} are still to be planned",
    };

    /// <summary>
    /// How many more than its bound and what was granted it <paramref name="placed"/> is given by an answer the workflow gives
    /// beforehand to a question of <paramref name="kind"/> (<see cref="FlowScope.Tree.AnswerTo"/>), as the engine gives it: with
    /// no person asked, its times less the <paramref name="given"/> given already where the bound is counted. Never past the
    /// bound of a handler a failure alone raises where a recovery reaches the failure, which no question is asked about.
    /// </summary>
    /// <param name="placed">The repeat, the handler, or the step a recovery is taken for.</param>
    /// <param name="kind">The bound's question.</param>
    /// <param name="given">How many of them were given there already.</param>
    /// <remarks>
    /// A site that counts what is made says it too (<see cref="GivenBeforehand"/>): only where it counts, never where a
    /// reading merely asks how many are left (<see cref="LeftBeforehand"/>), so the sentence holds the number counted.
    /// </remarks>
    private int Beforehand(FlowScope.Placed placed, string kind, int given = 0)
    {
        var (more, where) = LeftBeforehand(placed, kind, given);

        if (where is not null)
        {
            _beforehand[(kind, where)] = Math.Max(more, _beforehand.GetValueOrDefault((kind, where)));
        }

        return more;
    }

    /// <summary>
    /// How many more than its bound <paramref name="placed"/> is given by an answer the workflow gives beforehand to a
    /// question of <paramref name="kind"/>, less the <paramref name="given"/> given already, and where that answer is
    /// written; none and null where none is given. A pure reading: nothing is said of it (<see cref="Beforehand"/>).
    /// </summary>
    /// <param name="placed">The repeat, the handler, or the step a recovery is taken for.</param>
    /// <param name="kind">The bound's question.</param>
    /// <param name="given">How many of them were given there already.</param>
    private (int More, string? Where) LeftBeforehand(FlowScope.Placed placed, string kind, int given = 0)
        => _tree.AnswerTo(placed, kind) is not { } answer
            || FlowGrants.Beforehand(kind, answer.Entry, given) is not (> 0 and var more)
            || (kind == "visitBound" && placed.Step.On!.Outcome == "failure" && RecoveryFor(placed.Parent) is not null)
                ? (0, null)
                : (more, answer.Where);

    /// <summary>
    /// How many visits more <paramref name="recover"/> may make for one thing it took <paramref name="made"/> times: what its
    /// bound leaves of them, each visit an answer gave past it and not made yet, and what is given beforehand past it, said.
    /// An answer's visit is that answer's own: one made on it is none of those the bound leaves, nor of those another gave.
    /// </summary>
    /// <param name="recover">The recovery.</param>
    /// <param name="taken">The step whose failure, or the triage whose issue, it takes.</param>
    /// <param name="granted">The visits answers gave it that are still to be made, and how many answers given beforehand gave.</param>
    /// <param name="made">How many it made.</param>
    /// <param name="owedByAFix">Whether a <c>fix</c> of the visit that failed last gives it its next, which is one of those the bound leaves where it leaves any.</param>
    private int RecoveriesLeft(FlowRecover recover, FlowScope.Placed taken, (int ToCome, int Beforehand) granted, int made, bool owedByAFix)
        => Math.Max(owedByAFix ? 1 : 0, recover.VisitsAllowed - made) + granted.ToCome + Beforehand(taken, "recoveryBound", granted.Beforehand);

    /// <summary>How many visits a handler makes at most in a scope made anew: its bound, and what is given beforehand past it, said.</summary>
    private int VisitsOf(FlowScope.Placed handler) => handler.Step.VisitsAllowed + Beforehand(handler, "visitBound");

    /// <summary>The scope whose members are declared in <paramref name="place"/>, or at the flow's top level for none.</summary>
    private Scope ScopeOf(FlowScope.Placed? place)
        => place is null ? _top : _scopes.TryGetValue(place, out var held) ? held : _scopes[place] = new Scope(place, place.Members);

    /// <summary>
    /// Whether a visit of <paramref name="scope"/> makes <paramref name="member"/> once by itself: each step its schedule draws,
    /// and, in a group, each step something raises but a handler - a take-in and the step that plans a plan update - for a
    /// group that fails leaves a record that it never ran of each of its steps not drawn. Never a handler, whose visits and
    /// place-holders its source's endings make (<see cref="PassedBeside"/>), and at the flow's top level, which no group holds,
    /// nothing that is raised.
    /// </summary>
    private bool Makes(Scope scope, FlowScope.Placed member)
        => member.Step.On is null
            && (scope.Place is not null || !member.Step.IsRaised && (_planner is null || !ReferenceEquals(member.Same, _planner.Same)));

    /// <summary>
    /// The recovery that can take a failure of <paramref name="member"/>, with its place: the one a failure in its scope
    /// reaches (<see cref="RecoveryFor"/>), where the policy that decides for it is <c>recover</c>; null where none can.
    /// </summary>
    private (FlowRecover Recover, FlowScope.Placed Place)? RecoveryOf(FlowScope.Placed member)
        => PolicyOf(member) == WorkflowStep.Recover ? RecoveryFor(member.Parent) : null;

    /// <summary>The recovery what is declared in <paramref name="scope"/> reaches, with its place (<see cref="FlowScope.Tree.RecoveryReaching"/>); null where none does.</summary>
    private (FlowRecover Recover, FlowScope.Placed Place)? RecoveryFor(FlowScope.Placed? scope)
        => _tree.RecoveryReaching(scope) is { } place && (place.Parent is { } user ? user.Step.Use?.Recover : _definition.Recover) is { } recover
            ? (recover, place)
            : null;

    /// <summary>
    /// Whether a recovery that puts a failure of <paramref name="member"/> right has the step run again: a handler, raised again
    /// for the ending it was raised for, or a step a redirect resets (<see cref="FlowResets.IsReset"/>) - never one of the
    /// <c>always</c> phase, which nothing sends the run back to. What depends on a step reset is reset with it, and is drawn once
    /// more where it holds a record by then: where none was made in the meantime (<see cref="CutBeside"/>), it has waited for
    /// the step since that last ran, and its one visit is counted already.
    /// </summary>
    private static bool RunsAgain(Scope scope, FlowScope.Placed member) => member.Step.On is not null || scope.Resets.NumberOf(member) != 0;

    /// <summary>
    /// Whether the group <paramref name="member"/> is in can fail while that step is at work, or is being put right: a group
    /// that fails leaves every step of it not drawn a record that it never ran, and what depends on this step, which waits for
    /// it, is among them - and is drawn again as the run is sent back to the step, each time anew. So where another step of the
    /// group can be at work beside it (<see cref="Scope.AnyBeside"/>), or the group is a <c>forEach</c>, whose other items can;
    /// never at the flow's top level, which no failure ends that way.
    /// </summary>
    private static bool CutBeside(Scope scope, FlowScope.Placed member)
        => scope.Place is { } group && scope.Resets.NumberOf(member) != 0 && (group.Step.ForEach is not null || scope.AnyBeside(member));

    /// <summary>
    /// Whether an ending can pass <paramref name="handler"/> by, leaving a record of it skipped or never run beside its visits,
    /// and one after it still raise it: a handler passed by before it was ever raised has that record, and one raised before
    /// has none. So where its source can end again - sent back by another handler, or put right by the recovery after a
    /// failure this one does not answer - and some ending of it does not raise the handler; where its source can be left a
    /// record that it never ran, which raises nothing, and be drawn again (<see cref="CutIn"/>); or where its source is a
    /// handler itself, which can be passed by, what it raises following it, or be raised for more endings than one.
    /// </summary>
    private bool PassedBeside(Scope scope, FlowScope.Placed handler) => PassedIn(scope).Contains(handler);

    /// <summary>The handlers of <paramref name="scope"/> an ending can pass by before one raises them (<see cref="PassedBeside"/>), found once for the scope, each after its source.</summary>
    private HashSet<FlowScope.Placed> PassedIn(Scope scope)
    {
        if (scope.Passed is { } held)
        {
            return held;
        }

        // The steps that can end more than once, where nothing but the bounds counted holds them.
        var again = new HashSet<FlowScope.Placed>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<FlowScope.Placed>(Work.Each(scope.Members).Where(member => member.Step.On is null));

        scope.Passed = held = new(ReferenceEqualityComparer.Instance);

        while (pending.TryDequeue(out var source))
        {
            if (RecoveryOf(source) is not null || SentBackBy(scope).ContainsKey(source))
            {
                again.Add(source);
            }

            foreach (var handler in Work.Each(scope.HandlersOf[source.Name]))
            {
                if (PassedBy(scope, handler, source, again.Contains(source)))
                {
                    held.Add(handler);
                }

                if (again.Contains(source) && handler.Step.VisitsAllowed + LeftBeforehand(handler, "visitBound").More > 1)
                {
                    again.Add(handler);
                }

                pending.Enqueue(handler);
            }
        }

        return held;
    }

    /// <summary>Whether an ending of <paramref name="source"/>, which <paramref name="handler"/> answers, can pass the handler by before another raises it (<see cref="PassedBeside"/>): asked once its source was, where that is a handler.</summary>
    private bool PassedBy(Scope scope, FlowScope.Placed handler, FlowScope.Placed source, bool again)
    {
        var on = handler.Step.On!;
        var whole = on.Codes.Count == 0 && handler.Step.When is null;

        if (source.Step.On is not null && (scope.Passed!.Contains(source) || (again && !(whole && on.Outcome == "end"))))
        {
            return true;
        }

        return (ByAnother(SentBackBy(scope), source, than: handler) && !(whole && on.Outcome == "end" && source.Step.When is null))
            || (RecoveryOf(source) is not null && !(whole && on.Outcome is "end" or "failure"))
            || ByAnother(CutIn(scope), source, than: source);
    }

    /// <summary>Whether what leads to <paramref name="step"/> by <paramref name="led"/> (<see cref="LedTo"/>) is another than <paramref name="than"/>, or more than it.</summary>
    private static bool ByAnother(Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)> led, FlowScope.Placed step, FlowScope.Placed than)
    {
        var (one, another) = led.GetValueOrDefault(step);

        return one is not null && (another is not null || !ReferenceEquals(one, than));
    }

    /// <summary>
    /// The handlers that send the run back to a step of <paramref name="scope"/> or over it, two of them where there are more
    /// (<see cref="LedTo"/>). Found once for the scope.
    /// </summary>
    private Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)> SentBackBy(Scope scope)
    {
        if (scope.SentBackBy is { } held)
        {
            return held;
        }

        var pending = new Stack<(FlowScope.Placed Step, FlowScope.Placed By)>();

        foreach (var handler in Work.Each(scope.Members).Where(member => member.Step.On is not null))
        {
            if (RedirectOf(handler) is { Holder: null } redirect)
            {
                pending.Push((redirect.Target, handler));
            }
        }

        foreach (var inward in Work.Each(scope.Inward))
        {
            pending.Push((inward.Target, inward.Handler));
        }

        return scope.SentBackBy = LedTo(scope, pending);
    }

    /// <summary>
    /// The steps of <paramref name="scope"/> its group's failure can leave a record that they never ran, and the run is sent back
    /// over after that, so they are drawn again: each with the steps at work as the group fails (<see cref="CutBeside"/>) whose
    /// ending then sends it back, two of them where there are more (<see cref="LedTo"/>) - never itself, which was drawn. Such a
    /// step is one a recovery can take, what depends on it sent back with it; or one a handler here answers, or that holds one
    /// whose <c>then</c> names a step here, what that resets sent back - but for the step it names, where that one ended before
    /// the one at work began. Found once for the scope.
    /// </summary>
    private Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)> CutIn(Scope scope)
    {
        if (scope.CutBy is { } held)
        {
            return held;
        }

        var pending = new Stack<(FlowScope.Placed Step, FlowScope.Placed By)>();

        foreach (var member in Work.Each(scope.Place is null ? [] : scope.Members))
        {
            if (RecoveryOf(member) is not null)
            {
                From(member, member);
            }

            if (member.Step.On is { } on && RedirectOf(member) is { Holder: null } redirect && _tree.Member(on.Step, scope.Place) is { } source)
            {
                From(redirect.Target, source);
            }
        }

        foreach (var inward in Work.Each(scope.Place is null ? [] : scope.Inward))
        {
            From(inward.Target, inward.Holder!);
        }

        return scope.CutBy = LedTo(scope, pending);

        // What the ending of a step at work sends back; one no redirect resets - a handler, the recovery - is taken to have
        // another at work beside it.
        void From(FlowScope.Placed target, FlowScope.Placed working)
        {
            if (scope.Resets.NumberOf(working) != 0 && !CutBeside(scope, working))
            {
                return;
            }

            if (!ReferenceEquals(target, working) && !scope.Resets.WaitsFor(working).Holds(scope.Resets.NumberWaitedFor(target)))
            {
                pending.Push((target, working));
                return;
            }

            foreach (var dependent in scope.Resets.Next(target))
            {
                pending.Push((dependent, working));
            }
        }
    }

    /// <summary>
    /// What leads to each step of <paramref name="scope"/> a redirect resets, from each of <paramref name="pending"/> on to
    /// every step that depends on it, two of them where there are more: whether another than one does is all that is asked
    /// (<see cref="ByAnother"/>), so each step takes at most two on to what depends on it.
    /// </summary>
    private static Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)> LedTo(Scope scope, Stack<(FlowScope.Placed Step, FlowScope.Placed By)> pending)
    {
        var held = new Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)>(ReferenceEqualityComparer.Instance);

        while (pending.TryPop(out var at))
        {
            Work.Step();

            var (one, another) = held.GetValueOrDefault(at.Step);

            if (scope.Resets.NumberOf(at.Step) == 0 || another is not null || ReferenceEquals(one, at.By))
            {
                continue;
            }

            held[at.Step] = one is null ? (at.By, null) : (one, at.By);

            foreach (var dependent in scope.Resets.Next(at.Step))
            {
                pending.Push((dependent, at.By));
            }
        }

        return held;
    }

    /// <summary>The policy that decides a failure of <paramref name="member"/> (<see cref="FlowScope.Tree.PolicyOf"/>), read once for the place that writes it.</summary>
    private string? PolicyOf(FlowScope.Placed member)
    {
        if (FlowScope.Tree.OnFailureOf(member) is not { } writer)
        {
            return null;
        }

        return _policies.TryGetValue(writer, out var held) ? held : _policies[writer] = FlowScope.Tree.PolicyOf(writer);
    }

    /// <summary>Where the <c>then</c> of a handler sends the run back to, at each of its visits.</summary>
    /// <param name="Handler">The handler.</param>
    /// <param name="Target">The step its <c>then</c> names (<see cref="FlowScope.Tree.ThenOf"/>), in whose scope it resets what depends on it.</param>
    /// <param name="Holder">The place of the target's scope the handler stands in; null where the handler is declared beside the target.</param>
    /// <param name="Loops">
    /// Whether it resets its holder, made anew and holding the handler again: its loop goes round in the target's scope and is
    /// counted there to the handler's bound, as the engine counts the handler's visits, and not in the handler's own.
    /// </param>
    private sealed record Redirect(FlowScope.Placed Handler, FlowScope.Placed Target, FlowScope.Placed? Holder, bool Loops);

    /// <summary>What the <c>then</c> of <paramref name="handler"/> sends the run back over, found once for it; null where it names no step.</summary>
    private Redirect? RedirectOf(FlowScope.Placed handler)
    {
        if (_redirects.TryGetValue(handler, out var held))
        {
            return held;
        }

        if (_tree.ThenOf(handler) is not { } then)
        {
            return _redirects[handler] = null;
        }

        var resets = ScopeOf(then.Step.Parent).Resets;

        return _redirects[handler] = new Redirect(handler, then.Step, then.Holder, then.Holder is { } holder && resets.Of(then.Step).Holds(resets.NumberOf(holder)));
    }

    /// <summary>One scope of the definition: the flow's top level, or the members of one place, with what its handlers and redirects do there, each made once, the first time it is asked.</summary>
    /// <param name="place">The place that declares the members; null for the top level.</param>
    /// <param name="members">The members, in declaration order.</param>
    private sealed class Scope(FlowScope.Placed? place, IReadOnlyList<FlowScope.Placed> members)
    {
        private FlowScopeResets? _resets;
        private IReadOnlyList<FlowScope.Placed>? _afterIt;
        private ILookup<string, FlowScope.Placed>? _handlersOf;
        private ILookup<string, Redirect>? _inwardOf;
        private ReachedWeights? _ended;

        /// <summary>The place that declares the members; null for the top level.</summary>
        public FlowScope.Placed? Place => place;

        /// <summary>The members, in declaration order.</summary>
        public IReadOnlyList<FlowScope.Placed> Members => members;

        /// <summary>What a redirect to each member resets.</summary>
        public FlowScopeResets Resets => _resets ??= new FlowScopeResets(members, FlowScope.Tree.AlwaysAround(place) is not null);

        /// <summary>The members that run in the <c>always</c> phase, after a visit of the group that declares them has ended: each <c>always</c> step of a group that is not, nor is in one that is.</summary>
        public IReadOnlyList<FlowScope.Placed> AfterIt
            => _afterIt ??= place is null || FlowScope.Tree.AlwaysAround(place) is not null ? [] : [.. Work.Each(members).Where(member => member.Step.Always == true)];

        /// <summary>The handlers that send the run back over each member (<see cref="FlowComing.SentBackBy"/>); null until asked.</summary>
        public Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)>? SentBackBy { get; set; }

        /// <summary>The handlers an ending can pass by before one raises them (<see cref="FlowComing.PassedIn"/>); null until asked.</summary>
        public HashSet<FlowScope.Placed>? Passed { get; set; }

        /// <summary>The steps whose ending sends each member, left undrawn, back (<see cref="FlowComing.CutIn"/>); null until asked.</summary>
        public Dictionary<FlowScope.Placed, (FlowScope.Placed? One, FlowScope.Placed? Another)>? CutBy { get; set; }

        /// <summary>
        /// Whether another step of the scope can be at work beside <paramref name="member"/>, a step a redirect resets: one that
        /// neither waits for it nor is waited for by it, or a handler its being done raises of one that is - for what depends
        /// on a step done does not wait for that handler, as it waits for one a failure raised.
        /// </summary>
        /// <param name="member">The step.</param>
        public bool AnyBeside(FlowScope.Placed member)
        {
            if (_ended is null)
            {
                _ended = new ReachedWeights(Resets.Count);

                foreach (var step in Work.Each(Resets.Steps))
                {
                    _ended.Give(Resets.NumberWaitedFor(step), Work.Each(HandlersOf[step.Name]).Any(handler => handler.Step.On!.Outcome != "failure") ? 0 : 1);
                }
            }

            return Resets.Count - Resets.Of(member).Nodes > _ended.Of(Resets.WaitsFor(member));
        }

        /// <summary>The handlers each member's ending raises, by its name.</summary>
        public ILookup<string, FlowScope.Placed> HandlersOf
            => _handlersOf ??= Work.Each(members).Where(member => member.Step.On is not null).ToLookup(handler => handler.Step.On!.Step, StringComparer.Ordinal);

        /// <summary>Every handler that stands inside a member and whose <c>then</c> names a step of this scope, in declaration order.</summary>
        public List<Redirect> Inward { get; } = [];

        /// <summary>The <see cref="Inward"/> handlers each member holds, by its name.</summary>
        public ILookup<string, Redirect> InwardOf => _inwardOf ??= Work.Each(Inward).ToLookup(inward => inward.Holder!.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// What one of <paramref name="key"/> makes past its own record, in the order it is weighed, with how many of each: a visit
    /// what is inside it - never what an issue it triages is sent to, which is the issue's to count (<see cref="Issues"/>),
    /// however often it is triaged; inside a group one round of it, or one for each iteration of a repeat; a round each member
    /// its scope makes by itself once (<see cref="Makes"/>), each
    /// handler to its bound with what its <c>then</c> sends the run back over at each visit, and passed by beside them
    /// (<see cref="PassedBeside"/>) - once where its loop goes round outside, each visit making the group it stands in anew -
    /// each member a recovery can take to the recovery's bound with the member again and the
    /// records what depends on it can be left each time (<see cref="CutBeside"/>), and each
    /// turn of a handler inside a member whose loop goes round here, to its bound, what it resets here; a redirect's resets, the step it goes to, and what
    /// is reset with each step that depends on it.
    /// </summary>
    private List<(Made Made, FlowScope.Placed Place, long Times)> PartsOf((Made Made, FlowScope.Placed Place) key)
    {
        var (made, place) = key;
        var parts = new List<(Made, FlowScope.Placed, long)>();

        switch (made)
        {
            case Made.Visit:
                if (place.Step.OnPreExisting is not null)
                {
                    Unbound(NoBound.Triages, place);
                }

                if (place.Members.Count > 0)
                {
                    parts.Add((Made.Inside, place, 1));
                }

                break;

            case Made.Inside:
                if (place.Step.Repeat is { } repeat)
                {
                    if (repeat.Bound(0) == int.MaxValue)
                    {
                        Unbound(NoBound.Repeats, place);
                    }
                    else
                    {
                        parts.Add((Made.Round, place, repeat.Bound(Beforehand(place, "loopBound"))));
                    }
                }
                else if (place.Step.ForEach is not null)
                {
                    Unbound(NoBound.Items, place);
                }
                else
                {
                    Members();
                }

                break;

            case Made.Round:
                Members();
                break;

            case Made.Resets when ScopeOf(place.Parent).Resets is var resets && resets.NumberOf(place) != 0:
                // Every step the redirect resets is weighed by then, and itself last: the resets of each that depends on it
                // hold what depends on that.
                foreach (var dependent in resets.Next(place))
                {
                    parts.Add((Made.Resets, dependent, 1));
                }

                parts.Add((Made.Visit, place, 1));
                break;
        }

        return parts;

        void Members()
        {
            var scope = ScopeOf(place);

            foreach (var member in Work.Each(place.Members))
            {
                if (member.Step.On is not null)
                {
                    var redirect = RedirectOf(member);
                    var visits = redirect is { Loops: true } ? 1 : VisitsOf(member);

                    if (redirect is { Loops: false })
                    {
                        parts.Add((Made.Resets, redirect.Target, visits));
                    }

                    parts.Add((Made.Visit, member, visits));

                    if (PassedBeside(scope, member))
                    {
                        parts.Add((Made.Passed, member, 1));
                    }
                }
                else if (Makes(scope, member))
                {
                    parts.Add((Made.Visit, member, 1));
                }

                if (RecoveryOf(member) is var (recover, recovery))
                {
                    var taken = recover.VisitsAllowed + Beforehand(member, "recoveryBound");

                    parts.Add((Made.Round, recovery, taken));

                    if (RunsAgain(scope, member))
                    {
                        parts.Add((Made.Visit, member, taken));
                    }

                    if (CutBeside(scope, member))
                    {
                        parts.Add((Made.Undrawn, member, taken));
                    }
                }
            }

            foreach (var inward in Work.Each(scope.Inward).Where(inward => inward.Loops))
            {
                parts.Add((Made.Resets, inward.Target, VisitsOf(inward.Handler)));
            }
        }
    }

    /// <summary>The recovery an issue <paramref name="triage"/> triages can be sent to, with its place, where it is a step an issue raises whose <c>onAddress</c> says so; null for every other step.</summary>
    private (FlowRecover Recover, FlowScope.Placed Place)? FixOf(FlowScope.Placed triage)
        => triage.Step.Raised is not null && triage.Step.OnAddress == WorkflowStep.Recover ? RecoveryFor(triage.Parent) : null;

    /// <summary>
    /// What one of each thing the run may still make weighs, by what one record of its own weighs and the parts it is made of
    /// (<see cref="PartsOf"/>): how many instances, or how long. Each place is weighed once, whatever asks.
    /// </summary>
    private sealed class Weighing
    {
        private readonly FlowComing _coming;
        private readonly Func<Made, FlowScope.Placed, long> _own;
        private readonly Memo<(Made Made, FlowScope.Placed Place), long> _weights;
        private readonly Dictionary<(Made Made, FlowScope.Placed Place), List<(Made Made, FlowScope.Placed Place, long Times)>> _parts = [];
        private readonly Dictionary<Scope, ReachedWeights> _resets = new(ReferenceEqualityComparer.Instance);

        /// <param name="coming">What asks it.</param>
        /// <param name="own">What one of a thing weighs by itself, without its parts.</param>
        public Weighing(FlowComing coming, Func<Made, FlowScope.Placed, long> own)
        {
            _coming = coming;
            _own = own;
            _weights = new(key => (_parts[key] = coming.PartsOf(key)).Select(part => (part.Made, part.Place)), Weigh, key => own(key.Made, key.Place));
        }

        /// <summary>What comes to itself again while it is made, each once (<see cref="Memo{TKey, TAnswer}.Cycles"/>).</summary>
        public IReadOnlyCollection<(Made Made, FlowScope.Placed Place)> Cycles => _weights.Cycles;

        /// <summary>What one of <paramref name="made"/> at <paramref name="place"/> weighs by itself, without its parts.</summary>
        public long One(Made made, FlowScope.Placed place) => _own(made, place);

        /// <summary>What one <paramref name="unit"/> weighs at most.</summary>
        public long Of(Unit unit) => _weights.Of((unit.Made, unit.Place));

        /// <summary>What one of <paramref name="key"/> weighs at most, from what each of its parts weighs.</summary>
        private long Weigh((Made Made, FlowScope.Placed Place) key, IReadOnlyList<long> weights)
        {
            _parts.Remove(key, out var parts);

            if (key.Made == Made.Resets)
            {
                var scope = _coming.ScopeOf(key.Place.Parent);

                if (!_resets.TryGetValue(scope, out var held))
                {
                    _resets[scope] = held = new ReachedWeights(scope.Resets.Count);
                }

                if (scope.Resets.NumberOf(key.Place) is not 0 and var number)
                {
                    held.Give(number, weights[^1]);
                }

                return held.Of(scope.Resets.Of(key.Place)) is var reset && reset > long.MaxValue ? long.MaxValue : (long)reset;
            }

            var whole = _own(key.Made, key.Place);

            for (var at = 0; at < weights.Count; at++)
            {
                Work.Step();
                whole = Add(whole, Times(parts![at].Times, weights[at]));
            }

            return whole;
        }
    }

    /// <summary>
    /// What a group instance not ended may still make: its own scope's, or a loop's iterations past those it made, or a
    /// <c>forEach</c>'s items not drawn - its declaration the one its record names, never the one its id spells, for a group
    /// of the recovery taken inside another nests its id where the failure was taken.
    /// </summary>
    /// <param name="group">The group's record.</param>
    /// <param name="granted">How many iterations past its own bound it was granted (<see cref="FlowGrants.Iterations"/>).</param>
    /// <param name="withdrawn">The plan updates whose added iteration a later one took back, by their ids.</param>
    private void Group(FlowStepRecord group, int granted, ILookup<string, FlowUpdateEntry> withdrawn)
    {
        if (_records.PlaceOf(group) is not { } place)
        {
            return;
        }

        if (place.Step.Repeat is { } repeat && _ids.IterationOf(group.Instance) is null)
        {
            // A repeat instance not ended is a loop of its own, beside the iterations it made: its bound widened by what
            // was granted it, past the iterations it has made - each counted as the engine counts them, from the
            // iteration a plan update was planned in where its record says one was (FlowLoopCount).
            var takenBack = Work.Each(group.Counted?.AddedBy ?? []).Distinct(StringComparer.Ordinal).SelectMany(added => withdrawn[added]).ToList();
            var bound = repeat.Bound(FlowLoopCount.Given(granted, group.Counted, takenBack));

            if (bound == int.MaxValue)
            {
                Unbound(NoBound.Repeats, place);
                return;
            }

            // What its bound is answered beforehand is given it past that, once the bound is met.
            bound += Beforehand(place, "loopBound", _iterationsBeforehand.GetValueOrDefault(group.Instance));

            var made = FlowLoopCount.Made(_records.IterationsOf(group.Instance), group.Counted);

            if (bound - made > 0)
            {
                Units.Add(new Unit(Made.Round, place, bound - made));
            }

            return;
        }

        if (place.Step.ForEach is not null && _ids.ItemOrNone(group.Instance) != group.Instance)
        {
            if (!_records.Opened(group.Instance))
            {
                Unbound(NoBound.Items, place);
            }

            return;
        }

        ScopeAt(group.Instance, ScopeOf(place));
    }

    /// <summary>
    /// What the scope <paramref name="container"/> - whose members <paramref name="scope"/> declares - may still make: each
    /// member not drawn there yet, or owed another visit (<see cref="Records.OwesAnother"/>); what is sent back there already, once; each
    /// handler whose source can still end there, or that holds a granted visit not carried out yet, to its bound with what its
    /// <c>then</c> sends the run back over; and each member that can still end there and whose failure a recovery can take, to
    /// the recovery's bound with the member again and what runs again with it - what a visit sends the run back over being able
    /// to end again, until nothing more can. Each member is found to end once, and each handler and redirect is asked of once, the first time it
    /// can come.
    /// </summary>
    /// <param name="container">The scope's instance; empty at the top level.</param>
    /// <param name="scope">What declares its members.</param>
    /// <param name="ended">Whether the group's visit has ended, done or failed, and makes nothing but the <c>always</c> steps that run after it (<see cref="Scope.AfterIt"/>).</param>
    private void ScopeAt(string container, Scope scope, bool ended = false)
    {
        var ending = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Queue<string>();
        var owed = new HashSet<FlowScope.Placed>(ReferenceEqualityComparer.Instance);
        var raised = new HashSet<FlowScope.Placed>(ReferenceEqualityComparer.Instance);
        var reset = new HashSet<FlowScope.Placed>(ReferenceEqualityComparer.Instance);
        var along = new Dictionary<FlowScope.Placed, int>(ReferenceEqualityComparer.Instance);
        var taken = 0;

        foreach (var member in Work.Each(ended ? scope.AfterIt : scope.Members))
        {
            var held = _records.Of(container, member.Name);

            if (held is not { Recorded: true }
                ? Makes(scope, member)
                : held.SentBack || held.Owed > 0 || (!ended && !held.Left && held.Newest?.Question is null && EachSessionRuns(scope, member)))
            {
                Owe(member, Math.Max(held?.Owed ?? 0, 1));
            }

            if (held is null)
            {
                continue;
            }

            if (held.TakesAlong)
            {
                TakeAlong(member, 1, stands: true);
            }

            if (held.Left || held.Deciding || held.RaiseOwed)
            {
                End(member.Name);
            }

            if (!ended && !_records.IsFailing(container))
            {
                // Its group went past the failure that left it never run (FlowCoordinator.IsWrittenOff): it is drawn again, a handler as it was raised.
                if (held.Newest is { State: nameof(FlowInstanceState.NotRun), NotRunCause: nameof(FlowNotRunCause.GroupFailed), RaisedByUpdate: null } never && member.Step is { Raised: null, RaisedBySendBack: false })
                {
                    if (member.Step.On is null)
                    {
                        Owe(member);
                    }
                    else if (never.RaisedBy is not null)
                    {
                        End(member.Name);
                    }
                }
                else if (held.Newest is { State: nameof(FlowInstanceState.Failed) } failed && (failed.FailureOf() is FlowFailure.PassedOver || failed is { HandledBy: not null, Failure: null }))
                {
                    WrittenOffBehind(member);
                }
            }

            // A visit raised, or owed its raise: its then is still to come, and all that is in a visit not made yet.
            if (member.Step.On is not null && (held.Raising || held.Left))
            {
                if (held.RaiseOwed)
                {
                    Units.Add(new Unit(Made.Inside, member, 1));
                }

                SendBack(member, 1);
            }

            // A visit an answer granted, which its source's ending still owes.
            if (held.Granted is { } granted)
            {
                foreach (var handler in Work.Each(scope.HandlersOf[member.Name]).Where(handler => granted.GetValueOrDefault(handler.Name).Owed))
                {
                    Raise(handler);
                }
            }
        }

        foreach (var inward in Work.Each(ended ? [] : scope.InwardOf[FlowScope.Recovery]))
        {
            // The recovery declared here is taken for a failure any depth inside, and its handler sends the run back here.
            Again(inward.Target);
        }

        while (waiting.TryDequeue(out var name))
        {
            foreach (var handler in Work.Each(scope.HandlersOf[name]))
            {
                Raise(handler);
            }

            foreach (var inward in Work.Each(scope.InwardOf[name]))
            {
                Turn(inward);
            }

            if (_tree.Member(name, scope.Place) is { } member)
            {
                Recover(member);

                // What its failure kept from running is drawn again, once it runs again itself.
                WrittenOffBehind(member);
            }
        }

        foreach (var member in Work.Each(scope.Members).Where(member => member.Step.OnPreExisting is not null && ending.Contains(member.Name)))
        {
            Unbound(NoBound.Triages, member);
        }

        void End(string name)
        {
            if (ending.Add(name))
            {
                waiting.Enqueue(name);
            }
        }

        void WrittenOffBehind(FlowScope.Placed member)
        {
            foreach (var dependent in Work.Each(scope.Resets.Next(member)))
            {
                if (_records.Of(container, dependent.Name) is { Newest.NotRunCause: nameof(FlowNotRunCause.DependencyFailed) })
                {
                    Owe(dependent);
                }
            }
        }

        // One more visit, however many things each owe it, for the next visit answers them all: more only of a step each of
        // whose visits stands for itself (Records.Stands).
        void Owe(FlowScope.Placed member, long times = 1)
        {
            if (owed.Add(member))
            {
                Units.Add(new Unit(Made.Visit, member, times));
                End(member.Name);
            }
        }

        // What a redirect to the step resets can end again, each step of the scope walked once however many redirects reset it.
        void Again(FlowScope.Placed target)
        {
            var pending = new Stack<FlowScope.Placed>([target]);

            while (pending.TryPop(out var at))
            {
                Work.Step();

                if (scope.Resets.NumberOf(at) == 0 || !reset.Add(at))
                {
                    continue;
                }

                End(at.Name);

                foreach (var dependent in scope.Resets.Next(at))
                {
                    pending.Push(dependent);
                }
            }
        }

        // What a step sent back takes with it, each time: every step that depends on it and stands by then is drawn again,
        // whatever left it its record, and one not drawn, whose next visit is counted already, once more where its group can fail
        // meanwhile. Each step is walked once, whatever takes it along: one taken before is not looked into again, for it is not
        // drawn from then on. A step that ends again only where something sends the run back to it first holds none as it
        // does, what depends on it having been sent back with it then.
        void TakeAlong(FlowScope.Placed sentBack, long times, bool stands)
        {
            var undrawn = !stands;
            var taking = ++taken;
            var pending = new Stack<FlowScope.Placed>(stands && scope.Resets.NumberOf(sentBack) != 0 ? [sentBack] : []);

            while (pending.TryPop(out var at))
            {
                foreach (var dependent in Work.Each(scope.Resets.Next(at)))
                {
                    if (!along.TryAdd(dependent, taking))
                    {
                        undrawn |= along[dependent] != taking;
                        continue;
                    }

                    if (_records.Of(container, dependent.Name) is { Recorded: true, Owed: 0, SentBack: false } && !owed.Contains(dependent))
                    {
                        Owe(dependent);
                    }
                    else
                    {
                        undrawn = true;
                    }

                    pending.Push(dependent);
                }
            }

            if (CutBeside(scope, sentBack) && times - (undrawn ? 0 : 1) is > 0 and var cut)
            {
                Units.Add(new Unit(Made.Undrawn, sentBack, cut));
            }
        }

        void SendBack(FlowScope.Placed handler, long times)
        {
            if (RedirectOf(handler) is { } redirect)
            {
                Units.Add(new Unit(Made.Resets, redirect.Target, times));

                if (redirect.Holder is null)
                {
                    Again(redirect.Target);
                }
            }
        }

        void Raise(FlowScope.Placed handler)
        {
            if (raised.Contains(handler))
            {
                return;
            }

            var held = _records.Of(container, handler.Name);
            var granted = _records.Of(container, handler.Step.On!.Step)?.Granted?.GetValueOrDefault(handler.Name) ?? default;
            var allowed = handler.Step.VisitsAllowed + granted.Count + Beforehand(handler, "visitBound", granted.Beforehand);
            var remaining = allowed - (held?.Raised ?? 0) - (held is { RaiseOwed: true } ? 1 : 0);

            if (remaining <= 0)
            {
                return;
            }

            raised.Add(handler);
            End(handler.Name);

            // One whose loop goes round outside is raised here once more at most: its visit makes this scope anew, and each
            // turn is counted where the loop goes round (Turn).
            var loops = RedirectOf(handler) is { Loops: true };

            Units.Add(new Unit(Made.Visit, handler, loops ? 1 : remaining));

            if (held is not ({ Recorded: true } or { RaiseOwed: true }) && PassedBeside(scope, handler))
            {
                Units.Add(new Unit(Made.Passed, handler, 1));
            }

            if (!loops)
            {
                SendBack(handler, remaining);
            }
        }

        // A handler inside a member that can still end, whose then sends the run back to a step of this scope: what it
        // resets here can end again. Where it makes that member anew, its loop goes round here and each turn is counted here,
        // to its bound past its visits made anywhere in this scope's instance - as the engine counts them - widened by what
        // was granted it: what the turn resets, its own visit being counted in the member it stands in.
        void Turn(Redirect inward)
        {
            if (inward.Loops)
            {
                var (visits, granted, beforehand) = _records.TurnsOf(container, inward.Handler);
                var remaining = inward.Handler.Step.VisitsAllowed + granted + Beforehand(inward.Handler, "visitBound", beforehand) - visits;

                if (remaining > 0)
                {
                    Units.Add(new Unit(Made.Resets, inward.Target, remaining));
                }
            }

            Again(inward.Target);
        }

        void Recover(FlowScope.Placed member)
        {
            if (RecoveryOf(member) is not var (recover, recovery))
            {
                return;
            }

            var held = _records.Of(container, member.Name);
            var granted = held?.RecoveriesGranted ?? default;
            var remaining = RecoveriesLeft(recover, member, granted, held?.Recovered ?? 0, held?.Newest is { } newest && _records.OwedByAFix(newest.Instance));

            if (remaining <= 0)
            {
                return;
            }

            Units.Add(new Unit(Made.Round, recovery, remaining));

            if (RunsAgain(scope, member))
            {
                Units.Add(new Unit(Made.Visit, member, remaining));
                TakeAlong(member, remaining, stands: owed.Contains(member) || held is { Left: true } or { Deciding: true });
            }
        }
    }

    /// <summary>
    /// Whether each session of the run runs <paramref name="member"/> once, though it ended in the one before: a step of the
    /// <c>always</c> phase - an <c>always</c> step, or one in a group that is - in a scope not ended.
    /// </summary>
    private bool EachSessionRuns(Scope scope, FlowScope.Placed member)
        => (member.Step.Always == true || FlowScope.Tree.AlwaysAround(scope.Place) is not null) && Makes(scope, member);

    /// <summary>
    /// What the pre-existing issues the run has met may still make, past the triage of each that is at work, which is among
    /// what is left: the triage of each a step reported that none is raised for yet; for each a triage may still send to fix,
    /// or sent and no visit has fixed yet, the recovery to its bound widened by what was granted that issue - once for the
    /// issue, however often it is triaged; the step it stops again, once it is settled; and a triage of its own for each that
    /// names another's, where that one ends without what the name needs - which happens once at most for any two of the issues
    /// not settled, for what ended so is named by none again. Read in the order the run took them, which each names an earlier
    /// one by.
    /// </summary>
    private void Issues(FlowFile flow)
    {
        // What each triage's name leads to in the end - itself, where it names none.
        var roots = new Dictionary<string, FlowStepRecord>(StringComparer.Ordinal);

        // Where each that joined another's came to lead there: as the last of the joins on the way ended.
        var led = new Dictionary<string, long>(StringComparer.Ordinal);
        var naming = new Dictionary<FlowScope.Placed, long>(ReferenceEqualityComparer.Instance);
        var beingFixed = 0L;
        var reporters = new HashSet<string>(StringComparer.Ordinal);
        var takenIn = new List<FlowScope.Placed>();
        var sent = 0;

        foreach (var record in Work.Each(flow.Steps))
        {
            if (record.IssuesOwed is { Count: > 0 } issues && _records.PlaceOf(record)?.Step.OnPreExisting is { } raised && _tree.Member(raised, null) is { } raising)
            {
                Triages(raising, issues.Count);

                if (Work.Each(issues).Any(issue => issue.Blocks))
                {
                    RunsAgainFor(record.Instance, raising);
                }
            }

            if (record.Issue is not { } issue || _records.PlaceOf(record) is not { Step.Raised: not null } triage)
            {
                continue;
            }

            var course = record.State == nameof(FlowInstanceState.Done) ? Said(record, "course") : null;
            var named = _records.FixesOf(record.Instance).Count > 0 || GivenAlone(record) ? null
                : course == "join" ? Said(record, "joins") ?? string.Empty
                : course == "duplicate" ? Said(record, "duplicates")
                : null;
            var root = named is null ? record : _ids.Find(named) is { } at ? roots.GetValueOrDefault(at) : null;

            if (root is not null)
            {
                roots[record.Instance] = root;
            }

            if (course == "join" && named is not null)
            {
                led[record.Instance] = Math.Max(record.EndedIn ?? 0, _ids.Find(named) is { } through ? led.GetValueOrDefault(through) : 0);
            }

            // Whether what it leads to may still be triaged, or fixed.
            var fixes = _records.FixesOf(root?.Instance ?? record.Instance);
            var triaging = root is not null && _records.MayGoOn(root);
            var open = triaging || (root is { State: nameof(FlowInstanceState.Done) } && fixes.Done is null && (fixes.Count == 0 ? Said(root, "course") == "fix" || GivenAlone(root) : fixes.GoOn));

            if (triaging || (open && course == "join"))
            {
                Names(triage, 1);
            }
            else if (open && ReferenceEquals(root, record))
            {
                beingFixed++;
            }

            if (ReferenceEquals(root, record))
            {
                if (open)
                {
                    Fix(triage, _records.RecoveriesGranted(record.Instance), fixes.Count, 1, _records.OwedByAFix(record.Instance));
                }
            }
            else if (course == "join" ? fixes.Done is null && !open : root is { State: not nameof(FlowInstanceState.Done) } && !open)
            {
                // What it names ended without what it needs, and it is triaged again on its own, once.
                if (_records.LastTriageOf(record) == record.Instance)
                {
                    Triages(triage, 1);
                    open = true;
                }
            }
            else if (triaging || (course == "join" && (open || !_records.WentWith(led[record.Instance], fixes.Done!))))
            {
                // Triaged again on its own, it may be sent to fix; and one a visit at work, or done, did not take with the issue
                // it joins is given visits of its own.
                Fix(triage, default, 0, 1);
                open = true;
            }

            if (issue.Blocks && record.RaisedBy is { } reporter && (open || (fixes.Done is { } mended && !_records.SentBackBy(mended, reporter))))
            {
                RunsAgainFor(reporter, triage);
            }
        }

        // For any two of the issues not settled, the one that names the other is triaged again where that one ends without what
        // it needs: never one sent to fix, which names none. Of two triaged by different steps either may name the other, so
        // each of the two steps counts it.
        var unsettled = beingFixed + naming.Values.Sum();

        foreach (var (triage, many) in Work.Each(naming))
        {
            if (Add(Times(many, unsettled - many), Times(many, many - 1) / 2) is > 0 and var again)
            {
                Units.Add(new Unit(Made.Visit, triage, again));
            }
        }

        // Each step an issue stopped that works in an agent takes in what the main tree holds as it is sent back: the visits
        // counted above hold one for each issue, and one visit that settles the issues of several steps makes one for each.
        foreach (var takeIn in Work.Each(takenIn).Skip(sent))
        {
            foreach (var member in Work.Each(takeIn.Members).Where(member => member.Step.RaisedBySendBack))
            {
                Units.Add(new Unit(Made.Visit, member, 1));
            }
        }

        void Triages(FlowScope.Placed triage, int issues)
        {
            Units.Add(new Unit(Made.Visit, triage, issues));
            Fix(triage, default, 0, issues);
            Names(triage, issues);
            _records.CanEnd(triage.Name);
        }

        void Names(FlowScope.Placed triage, int issues) => naming[triage] = naming.GetValueOrDefault(triage) + issues;

        void Fix(FlowScope.Placed triage, (int ToCome, int Beforehand) granted, int made, int issues, bool owedByAFix = false)
        {
            if (FixOf(triage) is var (recover, recovery)
                && RecoveriesLeft(recover, triage, granted, made, owedByAFix) is > 0 and var remaining)
            {
                Units.Add(new Unit(Made.Round, recovery, Times(remaining, issues)));
                sent += issues;
            }
        }

        void RunsAgainFor(string reporter, FlowScope.Placed triage)
        {
            if (reporters.Add(reporter) && _records.SendBack(reporter) is { Agent: not null } && FixOf(triage) is var (_, recovery))
            {
                takenIn.Add(recovery);
            }
        }

        // Whether it joined another's issue and was given a fix of its own since, which its record says before any visit of it is made: from then on it leads to none.
        static bool GivenAlone(FlowStepRecord triage)
            => triage.State == nameof(FlowInstanceState.Done) && Said(triage, "course") == "join" && (triage.Output as JsonObject)?[FlowCoordinator.FixedAlone] is not null;

        // A text its answer says, as the engine reads one (FlowCoordinator.TextOf).
        static string? Said(FlowStepRecord triage, string name)
            => triage.Output is JsonObject said && said[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    /// <summary>
    /// Sends back, in what the records hold, what plan updates done have the run draw again, before the scopes are counted,
    /// which read it (<see cref="ScopeAt"/>): the check of a round that may still open from it, where what updates owe the
    /// round is not what it was handed (<see cref="CheckToDrawAgain"/>) - the engine draws it by
    /// a redirect to it, as a step sent back is drawn (<see cref="FlowCoordinator"/>'s <c>DrawTheCheckAgain</c>) - and what
    /// the round one adds to the work-item group with no repeat around it draws again (<see cref="RoundDrawnAgain"/>). Each
    /// is counted where its scope is as a step sent back is: its visit again, what depends on it taken along, and all its new
    /// ending can raise - its handlers to their bounds, with what each sends the run back over, and the recovery that takes
    /// its failure.
    /// </summary>
    /// <param name="placed">The run's state whole, beside the workflow the run began with.</param>
    /// <param name="updates">The run's plan updates; null where it holds none.</param>
    private void SentBackByUpdates(FlowPlaced placed, FlowUpdatesFile? updates)
    {
        var group = FlowUpdateGates.WorkGroupOf(_definition);
        var round = group is not null && FlowUpdateGates.LoopAround(group) is null;

        if (group is not null && updates is not null && CheckToDrawAgain(placed, updates, group) is { } check)
        {
            _ = _records.SendBack(check);
        }

        foreach (var update in Work.Each(updates?.Updates ?? []))
        {
            // One round for every update that owes one: the round carries the work of each.
            if (round && OwesARound(update))
            {
                round = false;
                RoundDrawnAgain(placed, group!);
            }
        }
    }

    /// <summary>
    /// The newest visit of the check that opens the rounds of the work-item group <paramref name="group"/>, by its id, where a
    /// round may still open from it and what updates owe that round is not what the visit was handed, so the engine draws it
    /// again before the round opens (<see cref="FlowOwedWork.DiffersFrom"/>, the question it asks itself); null where none is
    /// drawn so. A round may open from it where the group was not drawn since, or where the visit drawn since may yet be
    /// replaced (<see cref="FlowCoordinator"/>'s <c>RoundMayOpenFrom</c>): the engine asks that of what only it holds - a
    /// round still at work whose failure is under way, a failure still to be decided, a redirect owed that resets it, from a
    /// handler, the recovery or an answer - so the records count every visit drawn after the check whose failure did not
    /// end the run for good (<see cref="FlowInstance.EndsTheRunForGood"/>), at work, paused or ended however it ended, as
    /// one that may be replaced: counted though it may never go, more than the engine makes, never less. Nothing is drawn
    /// so where nothing is owed and the visit was handed nothing, as the engine asks it.
    /// </summary>
    /// <param name="placed">The run's state whole, beside the workflow the run began with.</param>
    /// <param name="updates">The run's plan updates.</param>
    /// <param name="group">The work-item group.</param>
    private string? CheckToDrawAgain(FlowPlaced placed, FlowUpdatesFile updates, FlowScope.Placed group)
    {
        var owed = new FlowOwedWork(updates);

        if (FlowUpdateGates.OpeningCheckOf(ScopeOf(group.Parent).Members, group.Step) is not { } opener)
        {
            return null;
        }

        var steps = FlowGateSteps.Of(FlowUpdateGates.StepsOf(placed, _ids));

        if (FlowUpdateGates.NewestOf(steps, opener) is not { Instance: { } visit } check
            || _records.Of(visit) is not { } record)
        {
            return null;
        }

        if (FlowUpdateGates.NewestOf(steps, group) is { Instance: { } drawn } round
            && round.Made > check.Made
            && _records.Of(drawn) is { } held
            && FlowInstance.EndsTheRunForGood(held.FailureOf(), held.EndedByQuestion))
        {
            return null;
        }

        // The check's list is read only where a withdrawal it was not handed asks it, as the engine reads it.
        HashSet<string>? listed = null;

        bool Listed(string name)
            => (listed ??= ((record.Output as JsonObject)?["items"] as JsonArray ?? []).Select(FlowWorkItems.NameOf).OfType<string>().ToHashSet(StringComparer.Ordinal)).Contains(name);

        return owed.DiffersFrom(record.Joined, Listed, out _) ? visit : null;
    }

    /// <summary>
    /// Sends back, in what the records hold, what the round a plan update adds to the work-item group <paramref name="group"/>,
    /// which has no repeat around it, draws again (<see cref="FlowCoordinator"/>'s <c>OpenTheRoundAgain</c>): the newest visit
    /// of the check that opens its rounds (<see cref="FlowUpdateGates.OpeningCheckOf"/>), or of the group where none does, in
    /// the scope the group's newest visit stands in (<see cref="FlowUpdateGates.NewestOf"/>) - the group among what depends on
    /// the check. The engine puts each group around that scope that had ended in progress again, and each ends anew: where
    /// the records hold one ended, what is sent back is the outermost such group's visit, in the scope it stands in, so all
    /// its new ending can raise is counted, with all that is in it - more than the engine makes, never less; where that one is
    /// an item of a loop whose own visit is still open, one item of that loop more is counted, whole, whose own ending raises
    /// nothing. Nothing where the records hold no visit of the group: its first is counted where its scope is, as any step not
    /// drawn yet.
    /// </summary>
    /// <param name="placed">The run's state whole, beside the workflow the run began with.</param>
    /// <param name="group">The work-item group.</param>
    private void RoundDrawnAgain(FlowPlaced placed, FlowScope.Placed group)
    {
        if (FlowUpdateGates.NewestOf(FlowGateSteps.Of(FlowUpdateGates.StepsOf(placed, _ids)), group) is not { Instance: { } newest })
        {
            return;
        }

        var (container, name, _) = _ids.MemberOf(newest);

        name = FlowUpdateGates.OpeningCheckOf(ScopeOf(group.Parent).Members, group.Step)?.Name ?? name;

        while (container.Length > 0 && !_records.IsLeft(container))
        {
            Work.Step();

            if (_ids.LoopOf(container) is { } loop && _records.IsLeft(loop))
            {
                if (_records.PlaceOf(loop) is { } place)
                {
                    Units.Add(new Unit(Made.Round, place, 1));
                }

                return;
            }

            (container, name, _) = _ids.MemberOf(container);
        }

        if (_records.Of(container, name)?.Newest is { } visit)
        {
            _ = _records.SendBack(visit.Instance);
        }
    }

    /// <summary>
    /// Whether <paramref name="update"/>, done, owes the work-item group a round none is made for yet: the round its entry
    /// names and the records do not hold, or - where it names none and asked nothing at a loop's bound - a piece whose work is
    /// owed to the round after the one that ended.
    /// </summary>
    /// <param name="update">A plan update of the run.</param>
    private bool OwesARound(FlowUpdateEntry update)
        => update.State == FlowUpdateStates.Done
            && (update.StandingIteration is { } added
                ? _ids.Reads(added) && _ids.LoopOf(added) is null && !_records.Holds(added)
                : update.AskedAtBound is null && update.OwesAPiece);

    /// <summary>
    /// What plan updates may still make: each piece of one done that is not carried out to an end, one item of the
    /// work-item group; the iteration of the loop around that group that owed work waits for and none is made for yet; and
    /// one queued or under way, whatever its plan will hold, which no numeric bound holds. A check drawn again for what an
    /// update changed, and the round one adds to a group with no repeat around it, are counted as steps sent back
    /// (<see cref="SentBackByUpdates"/>).
    /// </summary>
    private void Updates(FlowUpdatesFile? updates)
    {
        var group = FlowUpdateGates.WorkGroupOf(_definition);
        var loop = group is null ? null : FlowUpdateGates.LoopAround(group);
        var roundOwed = false;

        foreach (var update in Work.Each(updates?.Updates ?? []))
        {
            if (update.State is FlowUpdateStates.Queued or FlowUpdateStates.UnderWay)
            {
                _unbounded.Add((NoBound.Planned, update.Id));
            }

            if (update.State != FlowUpdateStates.Done || group is null)
            {
                continue;
            }

            if (Work.Each(update.ThePieces).Count(piece => FlowUpdatePieceKinds.Carried.Contains(piece.Kind, StringComparer.Ordinal) && piece.Ended is null) is > 0 and var pieces)
            {
                Units.Add(new Unit(Made.Round, group, pieces));
            }

            // The loop owes one next iteration for every update whose work waits for it, as the engine owes it
            // (FlowInstance.OweAnIteration): counted once, however many owe it.
            if (loop is not null && !roundOwed && OwesARound(update))
            {
                Units.Add(new Unit(Made.Round, loop, 1));
                roundOwed = true;
            }
        }
    }

    /// <summary>
    /// What the run's records hold of each member of each of its scopes, of each loop, of each issue, and of each handler
    /// whose loop goes round in a scope around it: read once, in a few passes of the records and the answers given.
    /// </summary>
    private sealed class Records
    {
        private readonly FlowComing _coming;
        private readonly FlowFile _flow;
        private readonly Dictionary<(string Container, string Name), Held> _held = [];
        private readonly Dictionary<string, FlowStepRecord> _made = new(StringComparer.Ordinal);
        private readonly HashSet<string> _left;
        private readonly Dictionary<string, int> _iterations = new(StringComparer.Ordinal);
        private readonly HashSet<string> _opened = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Container, FlowScope.Placed Handler), (int Visits, int Granted, int Beforehand)> _turns = [];
        private readonly HashSet<(string? Check, string Update)> _checked;
        private readonly Dictionary<string, Fixes> _fixes = new(StringComparer.Ordinal);
        private readonly HashSet<(string Visit, string SentBack)> _sentBack = [];
        private readonly HashSet<string> _failing = new(StringComparer.Ordinal);
        private readonly HashSet<string> _owedByAFix = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (int ToCome, int Beforehand)> _recoveriesGranted = new(StringComparer.Ordinal);
        private Dictionary<(string? Reporter, string Step, (string Title, string Where) Issue), string>? _lastTriages;
        private Dictionary<string, long>? _diagnosed;

        /// <param name="coming">What asks it.</param>
        /// <param name="flow">The run's state.</param>
        /// <param name="left">The instances not ended.</param>
        /// <param name="raises">The visits of handlers an ending owes a raise.</param>
        /// <param name="granted">What the answers given granted past a bound (<see cref="FlowGrants.In"/>).</param>
        /// <param name="fixedFailures">The questions about a failure a <c>fix</c> stands on (<see cref="FlowGrants.FailuresFixed"/>).</param>
        /// <param name="updates">The run's plan updates; null where it holds none.</param>
        public Records(FlowComing coming, FlowFile flow, IReadOnlyList<FlowStepRecord> left, IReadOnlyList<FlowStepRecord> raises, IReadOnlyList<FlowGranted> granted, HashSet<string> fixedFailures, FlowUpdatesFile? updates)
        {
            _coming = coming;
            _flow = flow;
            _left = Work.Each(left).Select(held => held.Instance).ToHashSet(StringComparer.Ordinal);
            _checked = Work.Each(updates?.Updates ?? []).Select(update => (update.Check, update.Id)).ToHashSet();

            var ids = coming._ids;
            var asked = new HashSet<(string Instance, string Question)>();

            foreach (var held in Work.Each(flow.Steps))
            {
                if (held.Question is { } question)
                {
                    asked.Add((held.Instance, question));
                }

                if (!ids.Reads(held.Instance))
                {
                    continue;
                }

                _made[held.Instance] = held;

                var of = At(held.Instance);

                // An iteration or an item stands under its loop's own visit, which stands for the step.
                if (ids.LoopOf(held.Instance) is null && (of.Newest is not { } newest || ids.VisitOf(newest.Instance) <= ids.VisitOf(held.Instance)))
                {
                    of.Newest = held;
                }

                of.Recorded = true;
                of.Raised += held.RaisedBy is null ? 0 : 1;
                of.Left |= IsLeft(held);

                if (ids.LoopOf(held.Instance) is { } loop)
                {
                    _opened.Add(loop);

                    if (ids.IterationOf(held.Instance) is not null)
                    {
                        _iterations[loop] = _iterations.GetValueOrDefault(loop) + 1;
                    }
                }
            }

            foreach (var held in Work.Each(_made.Values).Where(held => held.Failing is not null || held.FailureOf() is FlowFailure.TakenByGroup))
            {
                // The group that took it, or failed by itself, and the loop one of whose items or iterations it is, which fails with it.
                var group = held.Failing is not null ? held.Instance : ids.MemberOf(held.Instance).Scope;

                _ = _failing.Add(group);

                if (ids.LoopOf(group) is { } loop)
                {
                    _ = _failing.Add(loop);
                }
            }

            foreach (var held in Work.Each(_made.Values).Where(Stands))
            {
                var of = At(held.Instance);

                of.Owed += OwesAnother(held) ? 1 : 0;
                of.Deciding |= IsToDecide(held);

                // Its ending waits on the handlers it raised, or owes their raise.
                foreach (var handler in Work.Each(held.Handlers ?? []).Where(handler => held.LeftBy is null && handler.State is "owed" or "raised"))
                {
                    At(ids.MemberOf(held.Instance).Scope, handler.Handler).Raising = true;
                }
            }

            foreach (var visit in Work.Each(_made.Values).Where(held => held.IsRecoveryVisit(PlaceOf(held))))
            {
                if (_made.GetValueOrDefault(visit.RaisedBy!) is { } source)
                {
                    Recovers(visit, source);

                    // A failed visit answered fix gives its next, whatever the bound leaves, until that is made.
                    if (visit is { Retried: true, Answers: [.., { Kind: "failure" } given] } && fixedFailures.Contains(given.Question))
                    {
                        _ = _owedByAFix.Add(source.Instance);
                    }
                }
            }

            foreach (var raise in Work.Each(raises))
            {
                var of = At(raise.Instance);

                of.RaiseOwed = of.Raising = true;
            }

            // What a redirect decided and not made yet resets, whichever visit of it the redirect names: a step is sent back, not a visit.
            foreach (var reset in Work.Each(flow.Redirects ?? []).SelectMany(redirect => Work.Each(redirect.Steps)).Where(ids.Reads))
            {
                At(reset).SentBack = true;
            }

            foreach (var (question, about, grant, handler, beforehand) in Work.Each(granted).Where(one => ids.Reads(one.About)))
            {
                var given = beforehand ? 1 : 0;

                if (grant == FlowGrant.Recovery)
                {
                    // The visit an answer gave is still to come only while the record of what asked names the question yet.
                    var toCome = asked.Contains((about, question)) ? 1 : 0;

                    if (_made.GetValueOrDefault(about) is { } source && IsSentToFix(source))
                    {
                        var (count, before) = _recoveriesGranted.GetValueOrDefault(about);

                        _recoveriesGranted[about] = (count + toCome, before + given);
                    }
                    else
                    {
                        var of = At(about);

                        of.RecoveriesGranted = (of.RecoveriesGranted.ToCome + toCome, of.RecoveriesGranted.Beforehand + given);
                    }
                }
                else if (grant == FlowGrant.Visit && handler is not null)
                {
                    var visits = At(about).Granted ??= new(StringComparer.Ordinal);
                    var (count, before, owed) = visits.GetValueOrDefault(handler);

                    visits[handler] = (count + 1, before + given, owed || asked.Contains((about, question)));
                }
            }

            Turns(flow, raises, granted);
        }

        /// <summary>What a visit of the recovery that ended done, and has not sent back yet the step it put right, makes as it does: the take-ins it raises for that step's agent.</summary>
        public List<Unit> TakenIn { get; } = [];

        /// <summary>Whether the group <paramref name="container"/> is a scope of took a failure, or failed by itself, that nothing has gone past: it starts nothing more.</summary>
        /// <param name="container">The scope's instance; empty at the top level.</param>
        public bool IsFailing(string container)
            => _failing.Contains(container) || (container.Length > 0 && _coming._ids.LoopOf(container) is { } loop && _failing.Contains(loop));

        /// <summary>
        /// Whether <paramref name="held"/> stands for its step as the run goes on: its newest visit - or any visit of a step each
        /// of whose visits answers something of its own, the triage of one issue or the take-in of one step sent back.
        /// </summary>
        private bool Stands(FlowStepRecord held)
            => ReferenceEquals(At(held.Instance).Newest, held) || PlaceOf(held) is { Step: { Raised: not null } or { RaisedBySendBack: true } };

        /// <summary>
        /// Whether the step whose visit ended as <paramref name="held"/> says is owed another, by that record alone: a redirect
        /// left the visit (<see cref="FlowStepRecord.LeftBy"/>); it failed and its next is owed in its place - the schedule
        /// draws it, or the recovery takes it once its retry waits no more (<see cref="FlowStepRecord.Retried"/>); its failure ended the run, and the session that goes on runs it again, or the
        /// run ended before it started (<see cref="FlowNotRunCause.RunEnded"/>); or a plan update it raised ended it, and it
        /// runs again on the list that update made (<see cref="FlowStepRecord.EndedFor"/>).
        /// </summary>
        private bool OwesAnother(FlowStepRecord held)
            => held.LeftBy is not null
                || held.Retried == true
                || (held.FailureOf() is FlowFailure.EndedRun and var failure && !FlowInstance.EndsTheRunForGood(failure, held.EndedByQuestion) && held.HandledBy is null)
                || (held.NotRunCause == nameof(FlowNotRunCause.RunEnded) && (held.RaisedBy is not null || PlaceOf(held)?.Step.On is null))
                || (held is { State: nameof(FlowInstanceState.Stopped), EndedFor: { } update } && _checked.Contains((held.Instance, update)));

        /// <summary>
        /// Counts <paramref name="visit"/>, a visit of the recovery, where what it was taken for counts them: for an issue, by the
        /// triage that sent it; for a failure, by the step that failed - which runs again as that visit ends done, unless the
        /// visit's own record says that is decided (<see cref="FlowStepRecord.Reruns"/>), and which a visit that failed itself may
        /// have taken again.
        /// </summary>
        /// <param name="visit">The visit.</param>
        /// <param name="source">What it was taken for.</param>
        private void Recovers(FlowStepRecord visit, FlowStepRecord source)
        {
            var done = visit.State == nameof(FlowInstanceState.Done);

            foreach (var sent in Work.Each(visit.Reruns ?? []))
            {
                _sentBack.Add((visit.Instance, sent));
            }

            if (IsSentToFix(source))
            {
                var fixes = FixesOf(source.Instance);

                _fixes[source.Instance] = new Fixes(fixes.Count + 1, fixes.GoOn || MayGoOn(visit), done ? visit : fixes.Done);
                return;
            }

            var of = At(source.Instance);

            of.Recovered++;

            if (!Stands(source) || source.LeftBy is not null)
            {
                return;
            }

            // A done visit whose own record does not yet hold its source among what it sent the run back to still owes that
            // rerun (FlowPlaced holds no record of a done visit that keeps no such list).
            if (IsLeft(visit) || (done && !SentBackBy(visit, source.Instance)))
            {
                of.SentBack = of.TakesAlong = true;

                // One still at work holds its take-ins among the steps it has not drawn yet.
                if (done && source.Agent is not null)
                {
                    TakenIn.AddRange(Work.Each(PlaceOf(visit)?.Members ?? []).Where(member => member.Step.RaisedBySendBack).Select(member => new Unit(Made.Visit, member, 1)));
                }
            }
            else if (!done && MayGoOn(visit))
            {
                of.Deciding = true;
            }
        }

        /// <summary>Whether a recovery taken for <paramref name="source"/> fixes the issue it triaged: false for a step's failure, and for a triage that failed, which sent nothing to fix and which no recovery takes.</summary>
        private static bool IsSentToFix(FlowStepRecord source) => source.Issue is not null && source.State != nameof(FlowInstanceState.Failed);

        private Held At(string container, string name) => _held.TryGetValue((container, name), out var held) ? held : _held[(container, name)] = new Held();

        private Held At(string instance)
        {
            var (container, name, _) = _coming._ids.MemberOf(instance);

            return At(container, name);
        }

        /// <summary>Whether <paramref name="held"/> has not ended.</summary>
        public bool IsLeft(FlowStepRecord held) => IsLeft(held.Instance);

        /// <summary>Whether the instance <paramref name="instance"/> has not ended: false where the records hold it ended, or hold it not.</summary>
        public bool IsLeft(string instance) => _left.Contains(instance);

        /// <summary>Whether <paramref name="held"/> ended and what its ending comes to is still to decide: it asks, or its failure is owed to the session that goes on.</summary>
        private static bool IsToDecide(FlowStepRecord held) => held.Question is not null || held.FailureOf() is FlowFailure.Owed;

        /// <summary>Whether what becomes of <paramref name="held"/> is not known yet: it has not ended, its ending is still to decide, or its step is owed another visit. Asked of an issue's triage and of a visit of the recovery alone, neither of which a recovery takes.</summary>
        public bool MayGoOn(FlowStepRecord held) => IsLeft(held) || IsToDecide(held) || OwesAnother(held);

        /// <summary>The record of the instance <paramref name="instance"/>; null where the records hold none.</summary>
        public FlowStepRecord? Of(string instance) => _made.GetValueOrDefault(instance);

        /// <summary>Whether the records hold the instance <paramref name="instance"/>.</summary>
        public bool Holds(string instance) => _made.ContainsKey(instance);

        /// <summary>The visits of the recovery the triage <paramref name="triage"/> sent its issue to.</summary>
        public Fixes FixesOf(string triage) => _fixes.GetValueOrDefault(triage);

        /// <summary>Whether <paramref name="visit"/>, a visit of the recovery, has decided that <paramref name="step"/>, a visit it put right, runs again (<see cref="FlowStepRecord.Reruns"/>).</summary>
        public bool SentBackBy(FlowStepRecord visit, string step) => _sentBack.Contains((visit.Instance, step));

        /// <summary>How many visits of the recovery past its bound answers gave the issue <paramref name="triage"/> triaged that are still to be made, and how many answers given beforehand gave.</summary>
        public (int ToCome, int Beforehand) RecoveriesGranted(string triage) => _recoveriesGranted.GetValueOrDefault(triage);

        /// <summary>Whether a <c>fix</c> of the failed visit of the recovery taken last for <paramref name="source"/> owes it another.</summary>
        public bool OwedByAFix(string source) => _owedByAFix.Contains(source);

        /// <summary>Says that a visit of the top level's member <paramref name="name"/> is counted already, and can end.</summary>
        public void CanEnd(string name) => At(string.Empty, name).Deciding = true;

        /// <summary>Says that the step of <paramref name="instance"/> is sent back, where that visit stands still; null where it does not, or the records hold none.</summary>
        public FlowStepRecord? SendBack(string instance)
        {
            if (_made.GetValueOrDefault(instance) is not { LeftBy: null } held || !Stands(held))
            {
                return null;
            }

            var of = At(instance);

            of.SentBack = of.TakesAlong = true;
            return held;
        }

        /// <summary>The last triage raised of the issue <paramref name="triage"/> triages, as its reporter reported it: another than itself where it was triaged again on its own.</summary>
        public string LastTriageOf(FlowStepRecord triage)
        {
            if (_lastTriages is null)
            {
                _lastTriages = [];

                foreach (var raised in Work.Each(_flow.Steps).Where(held => held.Issue is not null && !held.IsRecoveryVisit(PlaceOf(held))))
                {
                    _lastTriages[Reported(raised)] = raised.Instance;
                }
            }

            return _lastTriages[Reported(triage)];

            // The issue by its one reading of identity (FlowPreExistingReport.Key), with who reported it and the triage step.
            static (string?, string, (string, string)) Reported(FlowStepRecord triage) => (triage.RaisedBy, triage.Step, triage.Issue!.Key());
        }

        /// <summary>
        /// Whether <paramref name="visit"/>, of the fix of an issue another joined, took that one's with it: the first
        /// step of that visit began after the join led to it, so its diagnosis read both.
        /// </summary>
        /// <param name="led">Where in the run's own order the join came to lead to that fix: where the last of the joins on the way ended.</param>
        /// <param name="visit">The visit, done.</param>
        public bool WentWith(long led, FlowStepRecord visit)
        {
            if (_diagnosed is null)
            {
                // Each record stands after the group it is in, and a visit inside another begins after what it was taken for.
                var ids = _coming._ids;
                var around = new Dictionary<string, string>(StringComparer.Ordinal);

                _diagnosed = new(StringComparer.Ordinal);

                foreach (var held in Work.Each(_flow.Steps).Where(held => ids.Reads(held.Instance)))
                {
                    var visited = around.GetValueOrDefault(ids.MemberOf(held.Instance).Scope);

                    if ((held.IsRecoveryVisit(PlaceOf(held)) ? held.Instance : held.Group ? visited : null) is { } standing)
                    {
                        around[held.Instance] = standing;
                    }

                    if (visited is not null && held.AttemptBegan is { } began)
                    {
                        _diagnosed[visited] = Math.Min(began, _diagnosed.GetValueOrDefault(visited, long.MaxValue));
                    }
                }
            }

            return !_diagnosed.TryGetValue(visit.Instance, out var first) || first > led;
        }

        /// <summary>The place whose members the group instance <paramref name="group"/> holds; null for a loop's own visit, whose iterations or items hold them, and where the definition holds none.</summary>
        public FlowScope.Placed? ScopeHeldBy(FlowStepRecord group)
            => _coming._ids.Reads(group.Instance) && PlaceOf(group) is { } place && (place.Step is { Repeat: null, ForEach: null } || _coming._ids.LoopOf(group.Instance) is not null)
                ? place
                : null;

        /// <summary>What the records hold of the member <paramref name="name"/> of the scope <paramref name="container"/>; null where they hold nothing of it.</summary>
        public Held? Of(string container, string name) => _held.GetValueOrDefault((container, name));

        /// <summary>How many iterations the repeat instance <paramref name="loop"/> made.</summary>
        public int IterationsOf(string loop) => _iterations.GetValueOrDefault(loop);

        /// <summary>Whether the loop's own instance <paramref name="loop"/> opened an iteration or an item.</summary>
        public bool Opened(string loop) => _opened.Contains(loop);

        /// <summary>The place of the step <paramref name="record"/> is of, as it names one (<see cref="FlowScope.Tree.PlaceOf(FlowStepRecord)"/>); null where the definition holds none there.</summary>
        public FlowScope.Placed? PlaceOf(FlowStepRecord record) => _coming._tree.PlaceOf(record);

        /// <summary>The place of the step the instance <paramref name="instance"/> is of, as its record names it; null where the records hold none of it, or the definition holds none there.</summary>
        public FlowScope.Placed? PlaceOf(string instance) => _made.GetValueOrDefault(instance) is { } held ? PlaceOf(held) : null;

        /// <summary>
        /// The visits made of <paramref name="handler"/> anywhere in the scope <paramref name="container"/>, where its loop goes
        /// round, those an answer granted it there, and how many of these one given beforehand did.
        /// </summary>
        public (int Visits, int Granted, int Beforehand) TurnsOf(string container, FlowScope.Placed handler) => _turns.GetValueOrDefault((container, handler));

        /// <summary>
        /// Counts the visits of each handler whose loop goes round in a scope around it, one owed its raise among them, and
        /// those granted it, in the instance
        /// of that scope each stands in: one walk down the run's group instances, holding the one each place is at on the
        /// way, so each visit finds its own in one look however deep it stands.
        /// </summary>
        private void Turns(FlowFile flow, IReadOnlyList<FlowStepRecord> raises, IReadOnlyList<FlowGranted> granted)
        {
            var ids = _coming._ids;
            var loops = Work.Each(_coming._redirects.Values).OfType<Redirect>().Where(redirect => redirect.Loops).ToDictionary(redirect => redirect.Handler.Same);

            if (loops.Count == 0)
            {
                return;
            }

            // Each visit of one, and each granted it, by the scope instance it stands in.
            var turned = new Dictionary<string, List<(Redirect Redirect, int Visits, int Granted, int Beforehand)>>(StringComparer.Ordinal);
            var asked = Work.Each(flow.Steps).Where(held => ids.Reads(held.Instance)).ToLookup(held => held.Instance, StringComparer.Ordinal);

            foreach (var visit in Work.Each(flow.Steps).Where(held => held.RaisedBy is not null && ids.Reads(held.Instance)).Concat(Work.Each(raises)))
            {
                if (PlaceOf(visit) is { } place && loops.TryGetValue(place.Same, out var loop))
                {
                    Turn(visit.Instance, (loop, 1, 0, 0));
                }
            }

            foreach (var (_, about, _, handler, beforehand) in Work.Each(granted).Where(one => one.Grant == FlowGrant.Visit && one.Handler is not null))
            {
                if (asked[about].LastOrDefault() is { } source && PlaceOf(source) is { } raising
                    && _coming._tree.Member(handler!, raising.Parent) is { } raised && raised.Step.On?.Step == raising.Name
                    && loops.TryGetValue(raised.Same, out var loop))
                {
                    Turn(about, (loop, 0, 1, beforehand ? 1 : 0));
                }
            }

            if (turned.Count == 0)
            {
                return;
            }

            var inside = Work.Each(flow.Steps).Where(held => held.Group && ids.Reads(held.Instance)).DistinctBy(held => held.Instance, StringComparer.Ordinal)
                .ToLookup(held => ids.MemberOf(held.Instance).Scope, StringComparer.Ordinal);
            var standing = new Dictionary<FlowScope.Placed, string>(ReferenceEqualityComparer.Instance);
            var walk = new Stack<(string Container, FlowScope.Placed? Place, string? Before, bool Left)>([(string.Empty, null, null, false)]);

            while (walk.TryPop(out var at))
            {
                Work.Step();

                if (at.Left)
                {
                    // Out of it: the instance of its place the walk stood in before stands again.
                    if (at.Before is { } before)
                    {
                        standing[at.Place!] = before;
                    }
                    else
                    {
                        standing.Remove(at.Place!);
                    }

                    continue;
                }

                if (at.Place is { } place)
                {
                    walk.Push(at with { Before = standing.GetValueOrDefault(place), Left = true });
                    standing[place] = at.Container;
                }

                foreach (var (redirect, made, more, beforehand) in Work.Each(turned.GetValueOrDefault(at.Container) ?? []))
                {
                    // The instance of the scope its loop goes round in that it stands in: the run's own at the top level.
                    if ((redirect.Target.Parent is { } around ? standing.GetValueOrDefault(around.Same) : string.Empty) is { } container)
                    {
                        var (visits, given, before) = _turns.GetValueOrDefault((container, redirect.Handler));

                        _turns[(container, redirect.Handler)] = (visits + made, given + more, before + beforehand);
                    }
                }

                foreach (var held in Work.Each(inside[at.Container]))
                {
                    if (PlaceOf(held) is { } declared)
                    {
                        walk.Push((held.Instance, declared.Same, null, false));
                    }
                }
            }

            void Turn(string instance, (Redirect Redirect, int Visits, int Granted, int Beforehand) turn)
            {
                var container = ids.MemberOf(instance).Scope;

                (turned.TryGetValue(container, out var held) ? held : turned[container] = []).Add(turn);
            }
        }
    }

    /// <summary>The visits of the recovery one triage sent its issue to.</summary>
    /// <param name="Count">How many there are.</param>
    /// <param name="GoOn">Whether what becomes of one of them is not known yet.</param>
    /// <param name="Done">The last that ended done, and so fixed it; null where none did.</param>
    private readonly record struct Fixes(int Count, bool GoOn, FlowStepRecord? Done);

    /// <summary>What the run's records hold of one member of one of its scopes.</summary>
    private sealed class Held
    {
        /// <summary>Whether an instance of it is recorded: the schedule drew it, or something raised it.</summary>
        public bool Recorded { get; set; }

        /// <summary>The record of its newest visit; null where none is recorded.</summary>
        public FlowStepRecord? Newest { get; set; }

        /// <summary>Whether an instance of it has not ended.</summary>
        public bool Left { get; set; }

        /// <summary>How many visits more are owed it by what its records say (<see cref="Records.OwesAnother"/>): one, or one for each visit that stands for itself.</summary>
        public int Owed { get; set; }

        /// <summary>Whether it is sent back, and not drawn again yet: by a redirect decided, or by a visit of the recovery that puts it right.</summary>
        public bool SentBack { get; set; }

        /// <summary>Whether a visit of the recovery sends it back by a redirect not decided yet, which takes every step that depends on it along: one decided says each step it resets.</summary>
        public bool TakesAlong { get; set; }

        /// <summary>Whether it ended and what its ending comes to is still to decide.</summary>
        public bool Deciding { get; set; }

        /// <summary>Whether an ending waits on a visit of it, a handler, made or owed still.</summary>
        public bool Raising { get; set; }

        /// <summary>Whether an ending owes it, a handler, its raise: the visit is counted among what is left, and no record holds it.</summary>
        public bool RaiseOwed { get; set; }

        /// <summary>How many of its instances another's ending raised.</summary>
        public int Raised { get; set; }

        /// <summary>How often a recovery took it.</summary>
        public int Recovered { get; set; }

        /// <summary>How many visits of the recovery past its bound answers gave it that are still to be made, and how many answers given beforehand gave.</summary>
        public (int ToCome, int Beforehand) RecoveriesGranted { get; set; }

        /// <summary>How many visits past its bound an answer granted each handler its endings raise, by the handler's name, how many of them one given beforehand did, and whether one is still owed; null where none was.</summary>
        public Dictionary<string, (int Count, int Beforehand, bool Owed)>? Granted { get; set; }
    }
}
