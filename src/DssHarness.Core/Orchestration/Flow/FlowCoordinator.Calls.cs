namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What the loop waits on as it waits for what the run learns, said to a test that asks: where the loop waits on nothing but
/// its runners' calls in flight and its clock, how many calls there are, and each wait of the clock (<see cref="LoopWaitsOn"/>)
/// - a wake or the budget's tick, and any other work of the clock's armed that tells the loop as it passes (a step's time
/// limit, an asking's drop bound). A test whose fakes hold those calls, on a clock it alone moves, then knows the run will do
/// nothing more until it acts, with no clock of its own: what else of the engine's own is in flight - a read-only agent's
/// deletion, a message the loop has not read - keeps it from saying so. Where the loop awaits work of its own outside that
/// wait - a pause's or a plan update's handoff turns, the end of the askings a session leaves - it reads no message, and
/// waits on what each of those is parked on (<see cref="Parks"/>): a call, and the bound of the clock it is waited for by.
/// A record is written on the thread that makes the change, the loop's own or an asker's, so none is in flight while the
/// loop waits. Nothing is counted where no test asks (<see cref="AsTheLoopsWaitTurns"/>).
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The guard of what the loop's wait is said to be: every count below is read and changed under it.</summary>
    private readonly object _waitSaid = new();

    /// <summary>What the loop's wait for what the run learns has due on the clock - its wakes, the budget's tick (<see cref="WaitNextAsync"/>); null while the loop does not wait.</summary>
    private IReadOnlyList<FlowClockWait>? _loopWaits;

    /// <summary>
    /// The calls of the run's runners in flight: each step's run (<see cref="IFlowStepRunner.RunAsync"/>) and each asking of
    /// the advisor, from its start until its answer is posted to the loop, and each reading of a handoff turn's answer
    /// (<see cref="IFlowHandoffRunner.HandoffAsync"/>) until it ends.
    /// </summary>
    private int _callsInFlight;

    /// <summary>The engine's own work under way that the loop awaits outside its wait, each until it ends (<see cref="AwaitedByTheLoop"/>); none while the loop waits for what the run learns.</summary>
    private int _awaitedByTheLoop;

    /// <summary>What each work the loop awaits outside its wait is parked on now, for those that are (<see cref="Parks"/>).</summary>
    private readonly HashSet<Parked> _parked = new(ReferenceEqualityComparer.Instance);

    /// <summary>The read-only agents' deletions in flight, the engine's own work that goes on beside its loop's wait: each from its start until it ends.</summary>
    private int _deletionsInFlight;

    /// <summary>The messages posted to the loop and not read yet (<see cref="PostToTheLoop"/>), each counted before it is written, so none is in the channel uncounted.</summary>
    private int _unread;

    /// <summary>
    /// The work of the run's clock armed that tells the loop as it passes, outside the loop's own wakes and tick - a step's
    /// time limit, an asking's drop bound: each from its arming until it has posted to the loop, or is disarmed
    /// (<see cref="ClockArmed"/>).
    /// </summary>
    private readonly HashSet<FlowClockWait> _clockArmed = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What is done each time what the loop waits on may have turned (<see cref="LoopWaitsOn"/>) - the loop begins or
    /// ends a wait, a call or a deletion begins or ends, a message is posted or read: nothing, save where a test holds its
    /// run's calls and asks then whether the run waits on them alone. Called on whichever thread turned it, under no guard of
    /// the engine's. Null for nothing, and then nothing is counted; given as the coordinator is made, by what looks at it
    /// (<see cref="Looks"/>), never changed after.
    /// </summary>
    internal Action? AsTheLoopsWaitTurns { get; private init; }

    /// <summary>
    /// What the loop waits on where it waits on its runners' calls and its clock alone, no deletion under way: how many calls
    /// are in flight, and each wait of the clock due or armed. It waits for what the run learns, no message unread; or awaits
    /// work of its own, all of it parked on a call that has not ended (<see cref="Parks"/>), whatever was posted meanwhile, for
    /// it reads nothing until that work ends. Null where it waits on anything else, does not wait, or no test asks
    /// (<see cref="AsTheLoopsWaitTurns"/>). Read at the moment it is asked, under the guard every count is changed under, so it
    /// is never a reading of a wait that has turned since.
    /// </summary>
    internal FlowLoopWait? LoopWaitsOn()
    {
        lock (_waitSaid)
        {
            if (_deletionsInFlight > 0)
            {
                return null;
            }

            var due = _awaitedByTheLoop > 0
                ? _parked.Count == _awaitedByTheLoop && _parked.All(parked => parked.StillWaits) ? _parked.Select(parked => parked.Due) : null
                : _unread == 0 ? _loopWaits : null;

            return due is null ? null : new FlowLoopWait(_callsInFlight, [.. due, .. _clockArmed], _clock);
        }
    }

    /// <summary>
    /// Starts each of <paramref name="works"/>, work of the engine's own the loop awaits outside its wait for what the run
    /// learns, and gives what each ends with, in order: counted under way, every one from before the first starts until it
    /// ends, so the loop is said to wait only where each still under way is parked (<see cref="Parks"/>).
    /// </summary>
    /// <typeparam name="T">What each ends with.</typeparam>
    /// <param name="works">What starts each.</param>
    private Task<T[]> AwaitedByTheLoop<T>(IReadOnlyList<Func<Task<T>>> works)
    {
        Turn(ref _awaitedByTheLoop, works.Count);
        return Task.WhenAll([.. works.Select(work => EndCounted(work(), () => Turn(ref _awaitedByTheLoop, -1)))]);
    }

    /// <summary>
    /// Says a work the loop awaits (<see cref="AwaitedByTheLoop"/>) waits from here on <paramref name="call"/> to end, until
    /// <paramref name="due"/> passes or <paramref name="ends"/> does, and goes on as what this hands back is disposed; null, and
    /// nothing said, where no test asks.
    /// </summary>
    /// <param name="call">What it waits on: a call of the run's runners, or several.</param>
    /// <param name="due">The wait of the clock that bounds it, armed already: a test told of it may move its clock past it at once.</param>
    /// <param name="ends">What ends the wait besides.</param>
    private Parked? Parks(Task call, FlowClockWait due, CancellationToken ends = default)
    {
        if (AsTheLoopsWaitTurns is not { } turned)
        {
            return null;
        }

        var parked = new Parked(this, call, due, ends);

        lock (_waitSaid)
        {
            _ = _parked.Add(parked);
        }

        turned();
        return parked;
    }

    /// <summary>A wait of the run's clock made now, due once <paramref name="bound"/> has passed.</summary>
    /// <param name="bound">How long the clock is waited on.</param>
    private FlowClockWait DueIn(TimeSpan bound) => new(bound, _clock.GetUtcNow() + bound);

    /// <summary>Does <paramref name="ended"/> as <paramref name="work"/> ends, however it ends, where a test asks what the loop waits on; hands the work back.</summary>
    private TWork EndCounted<TWork>(TWork work, Action ended)
        where TWork : Task
    {
        if (AsTheLoopsWaitTurns is not null)
        {
            _ = work.ContinueWith(_ => ended(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return work;
    }

    /// <summary>What a work the loop awaits is parked on (<see cref="Parks"/>), until it is disposed.</summary>
    /// <param name="engine">The engine.</param>
    /// <param name="call">What it waits on.</param>
    /// <param name="due">The wait of the clock that bounds it.</param>
    /// <param name="ends">What ends the wait besides.</param>
    private sealed class Parked(FlowCoordinator engine, Task call, FlowClockWait due, CancellationToken ends) : IDisposable
    {
        /// <summary>The wait of the clock that bounds it.</summary>
        public FlowClockWait Due => due;

        /// <summary>Whether neither what it waits on nor what ends the wait has ended: the work is then about to go on, though it has not said so.</summary>
        public bool StillWaits => !call.IsCompleted && !ends.IsCancellationRequested;

        /// <summary>Says the work goes on.</summary>
        public void Dispose()
        {
            lock (engine._waitSaid)
            {
                _ = engine._parked.Remove(this);
            }

            engine.AsTheLoopsWaitTurns?.Invoke();
        }
    }

    /// <summary>Posts <paramref name="message"/> to the loop, counted unread until the loop reads it (<see cref="ReadPosted"/>): the one way a message reaches it.</summary>
    /// <param name="message">The message.</param>
    /// <returns>Whether it was written.</returns>
    private bool PostToTheLoop(Message message)
    {
        Turn(ref _unread, 1);

        if (_messages.Writer.TryWrite(message))
        {
            return true;
        }

        Turn(ref _unread, -1);
        return false;
    }

    /// <summary>Reads the first message posted to the loop, where one waits, counting it read: the one way one is taken from the channel.</summary>
    /// <param name="message">The message read.</param>
    /// <returns>Whether one waited.</returns>
    private bool ReadPosted(out Message message)
    {
        if (!_messages.Reader.TryRead(out message))
        {
            return false;
        }

        Turn(ref _unread, -1);
        return true;
    }

    /// <summary>Says the loop begins its wait for what the run learns.</summary>
    /// <param name="tick">The budget's tick; null where none is due.</param>
    private void LoopWaitsBeside(FlowClockWait? tick)
    {
        if (AsTheLoopsWaitTurns is null)
        {
            return;
        }

        // Said to the test alone, so no step of the engine's own work.
        List<FlowClockWait> due = Core.Work.Uncounted<List<FlowClockWait>>(() => [.. _wakes.All.Select(wake => new FlowClockWait(wake.Bound, wake.At))]);

        if (tick is not null)
        {
            due.Add(tick);
        }

        LoopWaits(due);
    }

    /// <summary>Says the loop begins, or ends, its wait for what the run learns.</summary>
    /// <param name="due">What the wait has due on the clock; null as it ends.</param>
    private void LoopWaits(IReadOnlyList<FlowClockWait>? due)
    {
        if (AsTheLoopsWaitTurns is not { } turned)
        {
            return;
        }

        lock (_waitSaid)
        {
            _loopWaits = due;
        }

        turned();
    }

    /// <summary>
    /// Starts <paramref name="call"/>, a call of the run's runners, counted in flight until its task has ended - what it posts to
    /// the loop posted by then - and hands it back: a wait on the task then never reads the call ended while the task still
    /// has to.
    /// </summary>
    /// <typeparam name="TCall">The call's task.</typeparam>
    /// <param name="call">What starts it, raising nothing itself.</param>
    private TCall CallInFlight<TCall>(Func<TCall> call)
        where TCall : Task
    {
        Turn(ref _callsInFlight, 1);
        return EndCounted(call(), () => Turn(ref _callsInFlight, -1));
    }

    /// <summary>
    /// Counts a work of the run's clock armed now that tells the loop once <paramref name="bound"/> has passed (<see cref="_clockArmed"/>), and hands back what
    /// ends the count: called once it has posted to the loop - after the post, so it is never uncounted while its message is
    /// not - or once it is disarmed, whichever comes first; the second call does nothing. Nothing is counted where no test
    /// asks.
    /// </summary>
    /// <param name="bound">How long the clock is waited on.</param>
    private Action ClockArmed(TimeSpan bound)
    {
        if (AsTheLoopsWaitTurns is null)
        {
            return static () => { };
        }

        var armed = DueIn(bound);

        lock (_waitSaid)
        {
            _ = _clockArmed.Add(armed);
        }

        return () =>
        {
            lock (_waitSaid)
            {
                if (!_clockArmed.Remove(armed))
                {
                    return;
                }
            }

            AsTheLoopsWaitTurns?.Invoke();
        };
    }

    /// <summary>
    /// Counts <paramref name="deletion"/>, a read-only agent's deletion begun, in flight until it ends, however it ends, and
    /// hands it back: what the session's end waits for is the deletion itself.
    /// </summary>
    /// <param name="deletion">The deletion.</param>
    private Task CountedInFlight(Task deletion)
    {
        Turn(ref _deletionsInFlight, 1);
        return EndCounted(deletion, () => Turn(ref _deletionsInFlight, -1));
    }

    /// <summary>
    /// Moves one count of what the loop's wait is said to be by <paramref name="by"/>, under its guard, and tells the test that
    /// asks once the guard is let go of; nothing where none asks.
    /// </summary>
    /// <param name="count">The count.</param>
    /// <param name="by">How far it moves.</param>
    private void Turn(ref int count, int by)
    {
        if (AsTheLoopsWaitTurns is not { } turned)
        {
            return;
        }

        lock (_waitSaid)
        {
            count += by;
        }

        turned();
    }
}

/// <summary>What a run's loop waits on, where on its runners' calls and its clock alone (<see cref="FlowCoordinator.LoopWaitsOn"/>).</summary>
/// <param name="Calls">How many of its runners' calls are in flight.</param>
/// <param name="Due">Each wait of the clock due or armed.</param>
/// <param name="Clock">The run's clock.</param>
internal sealed record FlowLoopWait(int Calls, IReadOnlyList<FlowClockWait> Due, TimeProvider Clock);

/// <summary>One wait a run made on its clock.</summary>
/// <param name="Bound">How long it was made for.</param>
/// <param name="At">When it is due, by that clock.</param>
internal sealed record FlowClockWait(TimeSpan Bound, DateTimeOffset At);
