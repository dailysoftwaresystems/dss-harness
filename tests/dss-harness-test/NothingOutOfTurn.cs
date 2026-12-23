using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// Holds each thing an engine's schedule does to its rules written plainly (<see cref="PlainSchedule"/>): every engine a row
/// makes through the kit (<see cref="TestAdvice.Coordinator"/>) is held so, at every step it draws, every group it ends, every
/// redirect it makes and every step it starts, in every pass of every flow a row runs. What it does next is what the rules
/// say is due next of the run as it stands then, in their order; where a round ends, or a pass, nothing was left due; and
/// admission says of each step that waits whether it starts, with how many processes, and on what it waits, as the rules do.
/// Each turn is held at the cost of what the engine's schedule looks at then (<see cref="PlainSchedule.Turned"/>) and of the
/// steps it keeps as running and not started; what no look of it reaches - a scope or a group a change turned and the
/// schedule was never told of - is held once the engine is done with, against a round over the whole run (<see cref="End"/>).
/// </summary>
/// <remarks>
/// One thing changes beside a pass, on another thread: a hard stop is asked. Where it was between the rules' reading of the
/// run and the engine's, or while the rules are read, the two may say otherwise and both be right, and that one look decides
/// nothing. A runner of the advisor that ends is no such thing: the engine weighs its end only as the loop reads it
/// (<see cref="FlowCoordinator.ScheduleView.Advising"/>), as the rules do.
/// </remarks>
/// <param name="kept">
/// What holds the sets the engine keeps of its instances at the cost of each change (<see cref="KeptLooks"/>): told of each
/// turn before the rules are held, and as each pass gives its place to what it frees after; null for nothing.
/// </param>
internal sealed class NothingOutOfTurn(KeptLooks? kept = null)
{
    /// <summary>What the rules say is due in the round under way, read on as the engine does it; null between two passes.</summary>
    private IEnumerator<PlainSchedule.Due>? _round;

    /// <summary>What the rules say is due next; null where nothing is left of the round.</summary>
    private PlainSchedule.Due? _due;

    /// <summary>Whether the round under way did something.</summary>
    private bool _turned;

    /// <summary>Whether a hard stop came between the rules' reading and the engine's, so nothing more of the round under way is held to them.</summary>
    private bool _lost;

    /// <summary>
    /// The steps that waited with no earlier pass's place as the pass settled - none, or the one a write of this pass gave -
    /// each with what the rules say holds it, nothing where the pass frees it; and the steps that ran then.
    /// </summary>
    private (IReadOnlyList<(FlowInstance Step, IReadOnlyList<string> Holds)> Waiting, IReadOnlyList<FlowInstance> Running) _settled = ([], []);

    /// <summary>The steps admission let start and the engine has not started yet, in order.</summary>
    private readonly Queue<FlowInstance> _starting = new();

    /// <summary>The step found waiting to run alone as admission was last asked.</summary>
    private FlowInstance? _barrier;

    private bool _hardStop;

    /// <summary>The run, as the last turn left it; null before the first.</summary>
    private FlowCoordinator.ScheduleView? _run;

    /// <summary>Looks at what the schedule did, counted as no step of what a row counts.</summary>
    /// <param name="turn">What it did.</param>
    /// <param name="run">The run, as that left it.</param>
    public void Look(FlowTurn turn, FlowCoordinator.ScheduleView run)
        => _ = DssHarness.Core.Work.Uncounted(() =>
        {
            kept?.Turned(turn, run);

            var hardStop = run.HardStop;
            var stopped = hardStop != _hardStop;
            var beside = stopped;
            (_hardStop, _run) = (hardStop, run);

            switch (turn.Kind)
            {
                case FlowTurnKind.Pass:
                    // One before it that a failure cut short left its round where it stood.
                    (_round, _due, _turned, _lost) = (null, null, false, false);
                    break;
                case FlowTurnKind.Round:
                    NothingIsLeft(run, stopped);
                    (_turned, _lost) = (false, false);
                    _round = new PlainSchedule(run).Turned().GetEnumerator();
                    ReadOn();
                    break;
                case FlowTurnKind.Settled:
                    NothingIsLeft(run, stopped);
                    NothingIsMissed(run);
                    _round = null;
                    _settled = (new PlainSchedule(run).Undrawn(), [.. run.Kept.Running.Where(step => !step.Step.IsGroup)]);
                    break;
                case FlowTurnKind.Freed:
                    TheStepsFreed(beside);
                    kept?.Freed(run);
                    break;
                case FlowTurnKind.TookBack:
                    // A take-back as a session begins is none of what a round draws: what it leaves is what the rounds after it are held to.
                    break;
                case FlowTurnKind.Walked:
                    TheWalk(turn.Walk!, run, beside);
                    break;
                case FlowTurnKind.Started:
                    Must.Hold(_starting.TryDequeue(out var next) && ReferenceEquals(next, turn.Instance), $"'{turn.Instance!.Spelling}' was started, and admission let {next?.Spelling ?? "nothing"} start next");
                    break;
                case FlowTurnKind.Admitted:
                    Must.Hold(
                        _starting.Count == 0 || run.AnsweredAtOnce || run.HardStop || _starting.Peek().State is not FlowInstanceState.NotStarted,
                        $"admission let {string.Join(", ", _starting.Select(step => step.Spelling))} start, and ended before");
                    _starting.Clear();
                    break;
                default:
                    Did(turn, run, stopped);
                    break;
            }

            return true;
        });

    /// <summary>Holds what the engine did to what was due.</summary>
    private void Did(FlowTurn turn, FlowCoordinator.ScheduleView run, bool stopped)
    {
        if (_lost)
        {
            return;
        }

        var asDue = _due is { } due
            && due.Kind == turn.Kind
            && ReferenceEquals(due.Scope, turn.Scope)
            && ReferenceEquals(due.Step, turn.Step)
            && ReferenceEquals(due.Instance, turn.Instance);

        if (!asDue && stopped)
        {
            _lost = true;
            return;
        }

        Must.Hold(asDue, $"the schedule did '{Said(run, turn.Kind, turn.Scope, turn.Step, turn.Instance)}' where {Expected(run)} was due");

        if (_due is { Named: { } named, Scope: { } scope })
        {
            Must.Hold(
                scope.Members.GetValueOrDefault(named)?.NotRunCause == _due.NotRun,
                $"{Expected(run)} was due {(_due.NotRun is { } why ? $"as never run, {why}" : "to run as its own rules say")}, and was drawn {(scope.Members.GetValueOrDefault(named)?.NotRunCause is { } drawn ? $"as never run, {drawn}" : "to run")}");
        }

        if (_due?.Steps is { } carried)
        {
            var left = carried.Where(step => step is not { State: FlowInstanceState.NotRun, NotRunCause: FlowNotRunCause.RunEnded }).ToList();
            var ended = carried.OrderBy(step => step.EndedIn).ToList();
            Must.Hold(left.Count == 0, $"the stop was carried, and left {Spelt(left)}");
            Must.Hold(ended.SequenceEqual(carried, ReferenceEqualityComparer.Instance), $"the stop was carried to {Spelt(ended)}, and the rules carry it to {Spelt(carried)}");
        }

        _turned = true;
        ReadOn();
    }

    /// <summary>Reads what is due next, of the run as it stands.</summary>
    private void ReadOn()
        => _due = _round!.MoveNext() ? _round.Current : null;

    /// <summary>Holds the round that ends to have left nothing due.</summary>
    private void NothingIsLeft(FlowCoordinator.ScheduleView run, bool stopped)
        => Must.Hold(_due is null || _lost || stopped, $"the round ended, and {Expected(run)} was due");

    /// <summary>Holds the pass that ends to have left nothing due: the round that ends it did nothing, or one after it would have done nothing.</summary>
    private void NothingIsMissed(FlowCoordinator.ScheduleView run)
    {
        if (!_turned || _lost)
        {
            return;
        }

        _due = new PlainSchedule(run).Turned().FirstOrDefault();
        Must.Hold(_due is null, $"the pass ended, and {Expected(run)} was due");
    }

    /// <summary>
    /// Holds the engine whole, once, as it is done with: what a round over the whole run finds due first
    /// (<see cref="PlainSchedule.Round"/>) is what the round its schedule would make next finds first
    /// (<see cref="PlainSchedule.Turned"/>) - nothing where nothing is due. Each look of the second is one of the first, in
    /// the same order, so where they differ the first is one the schedule never looks at: a scope or a group that a change
    /// turned and the schedule was never told of, which no turn's look reaches. However the engine was left - a pass a crash
    /// cut short leaves due what the schedule was told of - this holds. Nothing where no turn was.
    /// </summary>
    public void End()
    {
        if (_run is not { } run)
        {
            return;
        }

        _ = DssHarness.Core.Work.Uncounted(() =>
        {
            if (new PlainSchedule(run).Round().FirstOrDefault() is { } due)
            {
                var looked = new PlainSchedule(run).Turned().FirstOrDefault();
                _due = due;
                Must.Hold(
                    looked is not null
                        && looked.Kind == due.Kind
                        && ReferenceEquals(looked.Scope, due.Scope)
                        && ReferenceEquals(looked.Step, due.Step)
                        && ReferenceEquals(looked.Instance, due.Instance),
                    $"the engine was done with, and {Expected(run)} was due, which its schedule never looks at");
            }

            return true;
        });
    }

    /// <summary>Holds the steps the pass gave its place to those the rules say nothing held any more as it settled.</summary>
    private void TheStepsFreed(bool beside)
    {
        var freed = _settled.Waiting.Select(waiting => waiting.Step).Where(step => step.DrawnIn != 0).ToList();
        var ruled = _settled.Waiting.Where(waiting => waiting.Holds.Count == 0).Select(waiting => waiting.Step).ToList();
        var asFreed = freed.SequenceEqual(ruled, ReferenceEqualityComparer.Instance);

        if (beside && !asFreed)
        {
            return;
        }

        // What held each step, and what ran, as the pass settled: a run drawn from a seed is told by its failure alone.
        Must.Hold(asFreed, $"the pass gave its place to {Spelt(freed)}, and the rules say it frees {Spelt(ruled)}; {Spelt(_settled.Running)} ran, and of those that waited {Held(_settled.Waiting)}");
        Must.Hold(freed.Select(step => step.DrawnIn).Distinct().Count() <= 1, $"the pass gave {Spelt(freed)} more than one place");
    }

    /// <summary>Holds what admission said of every step that waits to what the rules say.</summary>
    private void TheWalk(IReadOnlyList<FlowWalked> walk, FlowCoordinator.ScheduleView run, bool beside)
    {
        var plain = new PlainSchedule(run).Walk(_barrier);

        // The engine walked before the rules did, and either may have moved while they read: what they read then is no longer
        // the run the engine walked.
        beside = beside || run.HardStop != _hardStop;

        Must.Hold(
            beside || Same(plain, walk),
            $"admission said\n{string.Join('\n', walk.Select(Said))}\nwhere its rules say\n{string.Join('\n', plain.Select(Said))}");

        _barrier = walk.FirstOrDefault(said => said.Instance.Step.Alone == true && said.WaitsOn is [FlowWaits.Quiet]).Instance;
        _starting.Clear();

        foreach (var starts in walk.Where(said => said.WaitsOn.Count == 0))
        {
            _starting.Enqueue(starts.Instance);
        }

        // A step the engine did not look at - behind one of its queue, or one its tree bars - says its queue's word, not its
        // own: it is held to wait, and what on is not asked of it - save of a queue with a limit and a tree of its own, whose
        // steps say the limit or the claim their tree or the main tree meets at their turn, as the rules do (FlowWalked.Loose).
        static bool Same(IReadOnlyList<FlowWalked> plain, IReadOnlyList<FlowWalked> engine)
            => plain.Count == engine.Count
                && plain.Zip(engine).All(said => ReferenceEquals(said.First.Instance, said.Second.Instance)
                    && (said.Second.Loose
                        ? said.First.WaitsOn.Count > 0
                        : said.First.WaitsOn.SequenceEqual(said.Second.WaitsOn, StringComparer.Ordinal)
                            && (said.First.WaitsOn.Count > 0 || said.First.Processes == said.Second.Processes)));

        static string Said(FlowWalked said)
            => said.WaitsOn.Count == 0
                ? $"  {said.Instance.Spelling} starts, {said.Processes.ToString(System.Globalization.CultureInfo.InvariantCulture)} processes"
                : $"  {said.Instance.Spelling} waits on {string.Join(", ", said.WaitsOn)}{(said.Loose ? " (its queue's word)" : "")}";
    }

    /// <summary>Steps, as a row says them.</summary>
    private static string Spelt(IReadOnlyList<FlowInstance> steps) => steps.Count == 0 ? "none" : string.Join(", ", steps.Select(step => step.Spelling));

    /// <summary>What holds each of <paramref name="waiting"/>, as a row says it.</summary>
    private static string Held(IReadOnlyList<(FlowInstance Step, IReadOnlyList<string> Holds)> waiting)
        => string.Join("; ", waiting.Select(one => $"'{one.Step.Spelling}' was held by {(one.Holds.Count == 0 ? "nothing" : string.Join(", ", one.Holds))}"));

    /// <summary>What was due next, as a row says it.</summary>
    private string Expected(FlowCoordinator.ScheduleView run)
        => _due is { } due ? $"'{Said(run, due.Kind, due.Scope, due.Step, due.Instance)}'" : "nothing";

    /// <summary>One thing the schedule does, as a row says it.</summary>
    private static string Said(FlowCoordinator.ScheduleView run, FlowTurnKind kind, Scope? scope, WorkflowStep? step, FlowInstance? instance)
        => $"{kind} {string.Join(" of ", new[] { step?.Name, instance?.Spelling, scope is null ? null : scope.Id.Length == 0 ? "the run" : run.Spelt(scope.Id) }.OfType<string>())}";
}
