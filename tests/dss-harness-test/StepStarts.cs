using System.Runtime.CompilerServices;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The starts a test's step runner has seen, by the name its rows wait on, and every wait a test hands it on what its run
/// does - a start, a record its records watch for, anything else a row gives it (<see cref="Until{T}(Task{T}, string)"/>),
/// what the session under way answers it with (<see cref="OfTheSession"/>), a session's end (<see cref="Ended{T}(Task{T}, string)"/>, or by its engine alone, <see cref="FlowSessionEnds"/>): the way a
/// row whose runner holds them (<see cref="IHoldsStepStarts"/>) waits on those, by no clock; what such a row awaits otherwise
/// keeps a bound of its own, which <c>StepStartsTests</c> reads its source for. A wait for a
/// start ends once the start is made, at once where it was made already; one the run does not make fails the wait, naming what
/// it waited for and every start made before, in order: as soon as the session it waits in has ended without it, where an
/// engine of the runner was driving one as the wait began; at once where none was, for a session that ended before the wait
/// began made all it was going to (<see cref="WaitAsync(string)"/>); and as soon as the session it is handed has ended, where
/// the test drives one on another thread that may not have begun yet (<see cref="WaitAsync(string, Task)"/>). Each engine the
/// test's looks make tells the starts of its runner when each of its sessions begins and ends (<see cref="TestAdvice.Looks"/>,
/// <see cref="IHoldsStepStarts"/>); the test's own token ends every wait besides.
/// <para>
/// And every wait fails as soon as the run goes quiet without it, again with no clock: the test awaits it
/// (<see cref="RunWait{T}.GetAwaiter"/>), and so is held on the run, as is every other flow of the test that acts on the run
/// (<see cref="Beside"/>); every engine of the runner that drives a session waits on nothing but its runners' calls and its
/// clock - no message unread, no deletion in flight (<see cref="FlowCoordinator.LoopWaitsOn"/>); each of those calls is held on
/// the test's hand (<see cref="Gate{T}"/>), or until its step is asked for its handoff (<see cref="AskedAsync"/>), or itself
/// awaits a wait of these; and each work of its clock is held by a clock
/// the test alone moves (<see cref="IHoldsTimers"/>). Nothing can then happen until the test acts, and the test waits on the
/// run: without this, a wait on a start spelt otherwise beside a step held on a hand the test opens later would hold the test
/// process for as long as it lives, for that session never ends. A run any of whose calls works on, or whose clock passes by
/// itself, is never said quiet, nor is one a flow of the test may still act on; so a class whose runner holds its starts holds
/// every call it keeps from ending on such a hand - a wait beside one held otherwise would have no end but the test's own token,
/// as one begun after the last session of its run has none.
/// </para>
/// </summary>
internal sealed class StepStarts
{
    /// <summary>The guard of everything below: every change is made, and the run's quiet read, under it.</summary>
    private readonly object _guard = new();

    /// <summary>Every start made, by its names, each said once.</summary>
    private readonly HashSet<string> _madeNames = new(StringComparer.Ordinal);

    /// <summary>Every start made, in order, as a failure says them.</summary>
    private readonly List<string> _made = [];

    /// <summary>The clocks that tell these of each wait armed on them (<see cref="IHoldsTimers.TellsEachArmed"/>), each asked once.</summary>
    private readonly HashSet<IHoldsTimers> _clocks = new(ReferenceEqualityComparer.Instance);

    /// <summary>The waits on a start not made yet, by the name each waits on.</summary>
    private readonly Dictionary<string, List<Pending>> _starts = new(StringComparer.Ordinal);

    /// <summary>
    /// Each engine of the runner that drives a session now, with what tells what its loop waits on, where on its runners'
    /// calls and its clock alone (<see cref="FlowCoordinator.LoopWaitsOn"/>).
    /// </summary>
    private readonly Dictionary<object, Func<FlowLoopWait?>> _engines = new(ReferenceEqualityComparer.Instance);

    /// <summary>The waits begun while the engines drive, or held for the drive since, each failed where the last session ends without it.</summary>
    private List<Pending> _inTheDrive = [];

    /// <summary>
    /// The waits on what the run gives begun while no session was under way (<see cref="Until{T}(Task{T}, string)"/>), each
    /// held for the next session to begin: what the records of a session write is waited on from before that session.
    /// </summary>
    private List<Pending> _beforeTheDrive = [];

    /// <summary>
    /// Every wait awaited that has not ended, each with the engine whose call awaits it - which is counted held until the wait
    /// ends, as on a hand - or null where a flow of the test does.
    /// </summary>
    private readonly Dictionary<Pending, object?> _awaited = [];

    /// <summary>The flows of the test that act and are held on no wait of these: the test's own until it awaits one, and each beside it (<see cref="Beside"/>).</summary>
    private int _acting = 1;

    /// <summary>
    /// The calls of the run's runners held on the test's hand (<see cref="Gate{T}"/>), or on a wait of these, by the engine whose drive each was
    /// made in (<see cref="Driving"/>): a call an ended session left held counts against no engine that drives, so it never
    /// stands for a call of another's.
    /// </summary>
    private readonly Dictionary<object, int> _held = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The engine whose session the flow that reads it is part of: set as that session begins, on the engine's own flow
    /// (<see cref="SessionBegan"/>), and so read by every call its loop makes, an asking started on the pool among them;
    /// null outside any.
    /// </summary>
    private static readonly AsyncLocal<object?> Driving = new();

    /// <summary>What a hand made outside any engine's session is held against, which no engine is.</summary>
    private static readonly object NoEngine = new();

    /// <summary>
    /// The askings for a handoff that calls wait for beside what else holds them (<see cref="UnlessAsked{T}"/>), each until its
    /// call goes on: one that has come has a call about to go on, though it is still counted held.
    /// </summary>
    private readonly HashSet<Task> _askings = new(ReferenceEqualityComparer.Instance);

    /// <summary>The starts each engine a test's looks were handed tells of its sessions, for as long as the engine lives.</summary>
    private static readonly ConditionalWeakTable<FlowCoordinator, StepStarts> Told = [];

    /// <summary>The starts a runner holds: its own, or those of the runner it stands over; new ones, no test's to wait on by name, for a runner that holds none.</summary>
    /// <param name="runner">The runner an engine is given.</param>
    public static StepStarts Of(IFlowStepRunner runner) => (runner as IHoldsStepStarts)?.Starts ?? new();

    /// <summary>The starts <paramref name="engine"/> tells of its sessions (<see cref="Tells"/>).</summary>
    /// <param name="engine">An engine a test's looks were handed (<see cref="TestAdvice.Looks"/>).</param>
    public static StepStarts Of(FlowCoordinator engine)
        => Told.TryGetValue(engine, out var starts) ? starts : throw Xunit.Sdk.FailException.ForFailure("an engine no looks of a test's were handed: TestAdvice.Coordinator, or TestAdvice.Held, makes one that is");

    /// <summary>Says <paramref name="engine"/>, just made, tells these starts of its sessions.</summary>
    /// <param name="engine">The engine.</param>
    public void Tells(FlowCoordinator engine) => Told.Add(engine, this);

    /// <summary>
    /// Says the runner was asked for <paramref name="name"/>, completing every wait on it and on each of
    /// <paramref name="alsoAs"/> - the other names a row may wait on the same start by; <paramref name="name"/> alone is
    /// said among the starts made. A runner says it last, once it holds all its answer is made of - the hold, the script - and
    /// has kept all it keeps of the run: the row it wakes may give the step another hold at once, which is the next run's.
    /// </summary>
    /// <param name="name">The start, as the runner names it.</param>
    /// <param name="alsoAs">Other names of the same start, such as the instance with its attempt.</param>
    public void Made(string name, params string[] alsoAs)
    {
        List<(Pending Wait, string Said)> ended = [];

        lock (_guard)
        {
            _made.Add(name);

            foreach (var said in (string[])[name, .. alsoAs])
            {
                _ = _madeNames.Add(said);

                if (_starts.Remove(said, out var waiting))
                {
                    ended.AddRange(waiting.Where(Settle).Select(wait => (wait, said)));
                }
            }
        }

        foreach (var (wait, said) in ended)
        {
            wait.Ended(Task.FromResult(said));
        }

        AsMade?.Invoke(name);
    }

    /// <summary>Told each start, by its name, on the runner's own thread as it is made: what a row the start wakes does before its runner goes on.</summary>
    public Action<string>? AsMade { get; set; }

    /// <summary>Says a session of <paramref name="engine"/>, an engine the runner was given, began (<see cref="FlowLooks.AsTheDriveBegins"/>).</summary>
    /// <param name="engine">The engine.</param>
    /// <param name="waitsOn">What tells what its loop waits on, where on its runners' calls and its clock alone (<see cref="FlowCoordinator.LoopWaitsOn"/>).</param>
    public void SessionBegan(object engine, Func<FlowLoopWait?> waitsOn)
    {
        lock (_guard)
        {
            _engines.Add(engine, waitsOn);
            _inTheDrive.AddRange(_beforeTheDrive.Where(wait => !wait.Done));
            _beforeTheDrive = [];
        }

        Driving.Value = engine;
    }

    /// <summary>
    /// Says a session of <paramref name="engine"/> ended (<see cref="FlowLooks.BeforeTheDriveEnds"/>), after its last record:
    /// once none is driven, every wait begun while one was, or held for it since, and not ended, fails. Each start a session
    /// made was said before.
    /// </summary>
    /// <param name="engine">The engine.</param>
    public void SessionEnded(object engine)
    {
        List<Pending> over = [];

        lock (_guard)
        {
            Assert.True(_engines.Remove(engine), "a session ended that was never said to begin");

            if (_engines.Count == 0)
            {
                over.AddRange(_inTheDrive.Where(wait => !wait.Came && Settle(wait)));
                _inTheDrive = [];
            }
        }

        if (ReferenceEquals(Driving.Value, engine))
        {
            Driving.Value = null;
        }

        foreach (var wait in over)
        {
            wait.Failed($"{wait.Never}: the session it waited in ended without it; {MadeSoFar()}");
        }

        // A session that ended leaves the others it was driven beside to say the run's quiet alone.
        Look();
    }

    /// <summary>Says what an engine's loop waits on may have turned (<see cref="FlowLooks.AsTheLoopsWaitTurns"/>): the run's quiet is read again.</summary>
    public void LoopTurned() => Look();

    /// <summary>
    /// Waits until <paramref name="name"/> is started in the session an engine of the runner drives as the wait begins, under
    /// the test's own token: the row fails, naming it and every start made before, in order, as soon as that session has
    /// ended without it, or the run went quiet without it - or at once where no session is driven and it was not made.
    /// </summary>
    /// <param name="name">The start waited for.</param>
    public RunWait<string> WaitAsync(string name)
    {
        lock (_guard)
        {
            if (_madeNames.Contains(name))
            {
                return new(null, Task.FromResult(name));
            }

            if (_engines.Count == 0)
            {
                return new(null, Task.FromException<string>(Xunit.Sdk.FailException.ForFailure($"'{name}' was never started, and no session of the run is under way; {MadeSoFar()}")));
            }

            var wait = new Pending<string>(this, $"'{name}' was never started", name);
            Waiting(name, wait);
            _inTheDrive.Add(wait);
            return wait.Wait;
        }
    }

    /// <summary>
    /// Waits until <paramref name="name"/> is started in <paramref name="session"/>, driven on another thread, under the test's
    /// own token: the row fails, naming it and every start made before, in order, as soon as that session has ended without
    /// it, or the run went quiet without it.
    /// </summary>
    /// <param name="name">The start waited for.</param>
    /// <param name="session">The session the start is made in, as the test started it.</param>
    public RunWait<string> WaitAsync(string name, Task session)
    {
        Pending<string> wait;

        lock (_guard)
        {
            if (_madeNames.Contains(name))
            {
                return new(null, Task.FromResult(name));
            }

            wait = new Pending<string>(this, $"'{name}' was never started", name);
            Waiting(name, wait);
        }

        _ = session.ContinueWith(
            _ =>
            {
                if (Settled(wait))
                {
                    wait.Failed($"{wait.Never}: its session ended without it; {MadeSoFar()}");
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return wait.Wait;
    }

    /// <summary>
    /// Waits until either <paramref name="name"/> is started or <paramref name="what"/>, anything else the run gives, has come,
    /// and gives the start's name, or null where the other came first: one wait, ended under one guard by whichever comes
    /// first, so a start made is never on its way through a wait of its own while the run is read quiet without it - what two
    /// waits composed by <see cref="Task.WhenAny(Task[])"/> would be. It fails as <see cref="Until{T}(Task{T}, string)"/> does.
    /// </summary>
    /// <param name="name">The start waited for.</param>
    /// <param name="what">What else the run may give, as the test reads it: the source itself, never another wait's task.</param>
    /// <param name="never">What failing says never came, as a clause.</param>
    public RunWait<string?> EitherAsync(string name, Task what, string never)
    {
        Pending<string?> wait;

        lock (_guard)
        {
            if (_madeNames.Contains(name))
            {
                return new(null, Task.FromResult<string?>(name));
            }

            wait = new Pending<string?>(this, never, name, what);
            Waiting(name, wait);
            InTheDrive(wait);
        }

        EndedBy(wait, what, ended => ended.IsCompletedSuccessfully ? Task.FromResult<string?>(null) : ended);
        return wait.Wait;
    }

    /// <summary>Holds <paramref name="wait"/> for the sessions under way, or for the next to begin where none is; called under the guard.</summary>
    private void InTheDrive(Pending wait) => (_engines.Count == 0 ? _beforeTheDrive : _inTheDrive).Add(wait);

    /// <summary>Ends <paramref name="wait"/> as <paramref name="what"/> ends, with what <paramref name="read"/> reads of it.</summary>
    private void EndedBy(Pending wait, Task what, Func<Task, Task> read)
        => _ = what.ContinueWith(
            ended =>
            {
                if (Settled(wait))
                {
                    wait.Ended(read(ended));
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    /// <summary>
    /// Waits until <paramref name="what"/> - a record written, a question asked, a session's end, anything the run gives -
    /// has come, and gives what it gave, under the test's own token: the row fails, saying <paramref name="never"/> and every
    /// start made before, in order, as soon as the run went quiet without it, or the last session under way as it began - or
    /// the next to begin, where none was - has ended without it.
    /// </summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="what">What the run gives, as the test reads it.</param>
    /// <param name="never">What failing says never came, as a clause: "the change 'Done' was never written".</param>
    public RunWait<T> Until<T>(Task<T> what, string never) => Until(what, never, came: what);

    /// <summary>
    /// Waits until <paramref name="session"/>, a session of the run the test drives on another thread, has ended, and gives
    /// its end, under the test's own token: the row fails, saying <paramref name="never"/> and every start made before, in
    /// order, as soon as the run went quiet while the session was under way. Of no session's drive, for the session's own
    /// end (<see cref="SessionEnded"/>) is said before its task ends.
    /// </summary>
    /// <typeparam name="T">What the session ends with.</typeparam>
    /// <param name="session">The session, as the test started it.</param>
    /// <param name="never">What failing says never came, as a clause: "the session never ended".</param>
    public RunWait<T> Ended<T>(Task<T> session, string never) => Until(session, never, came: session, ofTheDrive: false);

    /// <summary>
    /// Waits until <paramref name="what"/>, what the session under way answers the test with - an offer weighed - has come, as
    /// <see cref="Until{T}(Task{T}, string)"/> does: the row fails at once where no session is under way and it has not come,
    /// for a session that ended before it was asked gives it no more and the next is not asked it, as
    /// <see cref="WaitAsync(string)"/> fails of a start.
    /// </summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="what">What the session gives, as the test reads it.</param>
    /// <param name="never">What failing says never came, as a clause.</param>
    public RunWait<T> OfTheSession<T>(Task<T> what, string never)
    {
        // Looked at and held for the drive under one guard: a session that ends between the two fails it.
        lock (_guard)
        {
            return _engines.Count > 0 || what.IsCompleted
                ? Until(what, never)
                : new(null, Task.FromException<T>(Xunit.Sdk.FailException.ForFailure($"{never}, and no session of the run is under way; {MadeSoFar()}")));
        }
    }

    /// <summary>
    /// What a call of a step's run waits on until its step is asked for its handoff (<see cref="AgentHandoffSignal.WhenAsked"/>):
    /// counted held until then, or until <paramref name="cancellationToken"/> ends, and let go of before it goes on.
    /// </summary>
    /// <param name="handoff">The handoff its run is told by.</param>
    /// <param name="cancellationToken">What ends the call's wait besides.</param>
    public Task<AgentHandoffAsked> AskedAsync(AgentHandoffSignal handoff, CancellationToken cancellationToken)
        => new Gate<AgentHandoffAsked>(this).HandAsync(handoff, asked => asked, cancellationToken);

    /// <summary>
    /// What <paramref name="held"/> ends with, or - where the step is asked for its handoff first - what
    /// <paramref name="handedOff"/> makes of the asking, as a client ends a turn it is asked in: the one way a call ends by what
    /// holds it, by its step's asking, or by its own token. However it ends, the token <paramref name="held"/> was handed ends
    /// first, so a hand that held it (<see cref="Gate{T}.Hand(CancellationToken)"/>) counts it held no more by the time it goes
    /// on; and an asking that has come keeps the run from quiet until then.
    /// </summary>
    /// <typeparam name="T">What the call answers.</typeparam>
    /// <param name="handoff">The handoff its run is told by; null for a run no handoff is asked of, which ends by the others alone.</param>
    /// <param name="held">What holds it, handed the token that lets it go.</param>
    /// <param name="handedOff">What it answers once asked.</param>
    /// <param name="cancellationToken">The call's own token.</param>
    public async Task<T> UnlessAsked<T>(AgentHandoffSignal? handoff, Func<CancellationToken, Task<T>> held, Func<AgentHandoffAsked, T> handedOff, CancellationToken cancellationToken)
    {
        using var letsGo = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var asked = handoff?.WhenAsked;

        if (asked is not null)
        {
            lock (_guard)
            {
                _ = _askings.Add(asked);
            }
        }

        try
        {
            var holding = held(letsGo.Token);

            return asked is null || await Task.WhenAny(holding, asked).WaitAsync(cancellationToken).ConfigureAwait(false) == holding
                ? await holding.WaitAsync(cancellationToken).ConfigureAwait(false)
                : handedOff(await asked.ConfigureAwait(false));
        }
        finally
        {
            letsGo.Cancel();

            if (asked is not null)
            {
                lock (_guard)
                {
                    _ = _askings.Remove(asked);
                }
            }
        }
    }

    /// <summary>
    /// The wait of <see cref="Until{T}(Task{T}, string)"/>, which <paramref name="came"/> - what the run gives itself - tells has
    /// come before its ending reaches it; failed by the end of the sessions it waited in where it is <paramref name="ofTheDrive"/>.
    /// </summary>
    private RunWait<T> Until<T>(Task<T> what, string never, Task came, bool ofTheDrive = true)
    {
        var wait = new Pending<T>(this, never, start: null, came);

        lock (_guard)
        {
            if (ofTheDrive)
            {
                InTheDrive(wait);
            }
        }

        EndedBy(wait, what, ended => ended);
        return wait.Wait;
    }

    /// <summary>
    /// Waits until the run's records have written a snapshot <paramref name="holds"/> says, as <see cref="Until{T}(Task{T}, string)"/>
    /// does: the row fails saying no snapshot written held it, in the words the test's own call spelt it in.
    /// </summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="what">What the records give once one is written, as the test reads it.</param>
    /// <param name="holds">What the snapshot must hold, as the source text of the test's call (its caller's argument expression).</param>
    public RunWait<T> Written<T>(Task<T> what, string holds)
        => Until(what, $"no snapshot written held {string.Join(' ', holds.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");

    /// <summary>Waits until <paramref name="what"/> has come, as <see cref="Until{T}(Task{T}, string)"/> does, for what gives nothing.</summary>
    /// <param name="what">What the run gives, as the test reads it.</param>
    /// <param name="never">What failing says never came, as a clause.</param>
    public RunWait<bool> Until(Task what, string never)
        => Until(what.ContinueWith(ended => { ended.GetAwaiter().GetResult(); return true; }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default), never, came: what);

    /// <summary>
    /// Runs <paramref name="act"/>, a flow of the test beside its own that acts on the run - a stop, a pause, an answer, a
    /// command - counted as acting until it ends, save where it awaits a wait of these: the run is never said quiet while it
    /// may still act. Its task, for the test to wait on.
    /// </summary>
    /// <param name="act">The flow.</param>
    public Task Beside(Func<Task> act)
    {
        Task acting;

        lock (_guard)
        {
            _acting++;
        }

        // A flow of the test's, wherever it is started - in a hook an engine's own flow runs, among others: never a call of the run's.
        var driving = Driving.Value;
        Driving.Value = null;

        try
        {
            acting = act();
        }
        catch
        {
            Acted();
            throw;
        }
        finally
        {
            Driving.Value = driving;
        }

        _ = acting.ContinueWith(_ => Acted(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return acting;
    }

    /// <summary>Says a flow beside the test's own ended, and reads the run's quiet again.</summary>
    private void Acted()
    {
        lock (_guard)
        {
            _acting--;
        }

        Look();
    }

    /// <summary>Says <paramref name="wait"/>, on a start not made, waits on <paramref name="name"/>; called under the guard.</summary>
    private void Waiting(string name, Pending wait)
    {
        if (!_starts.TryGetValue(name, out var waiting))
        {
            waiting = [];
            _starts.Add(name, waiting);
        }

        waiting.Add(wait);
    }

    /// <summary>
    /// Says the flow that calls this awaits <paramref name="wait"/>, held on it until it ends - a flow of the test, which acts no
    /// more until then, or a call of an engine's, counted held in its drive - and reads the run's quiet again. One a token of its
    /// own has let go of already (<paramref name="leave"/>) is held on nothing: its flow goes on at once.
    /// </summary>
    private void Awaited(Pending wait, Leave leave)
    {
        lock (_guard)
        {
            var call = Driving.Value;

            if (wait.Done || leave.Left || !_awaited.TryAdd(wait, call))
            {
                return;
            }

            GoesOn(call, by: -1);
        }

        Look();
    }

    /// <summary>
    /// Says the flow that awaits <paramref name="wait"/> goes on without it, its own token ended, and reads the run's quiet
    /// again; one that has still to await it is held on it no more by <paramref name="leave"/>.
    /// </summary>
    private void LetGo(Pending wait, Leave leave)
    {
        lock (_guard)
        {
            leave.Now();

            if (!_awaited.Remove(wait, out var call))
            {
                return;
            }

            GoesOn(call, by: 1);
        }

        Look();
    }

    /// <summary>
    /// Moves by <paramref name="by"/> the flows that go on, held on no wait: the test's, or - where <paramref name="call"/> names
    /// an engine - the calls of its drive, by those held; called under the guard.
    /// </summary>
    private void GoesOn(object? call, int by)
    {
        if (call is null)
        {
            _acting += by;
        }
        else
        {
            MoveHeld(call, -by);
        }
    }

    /// <summary>Moves the count of calls held on the test's hand in <paramref name="engine"/>'s drive by <paramref name="by"/>; called under the guard.</summary>
    private void MoveHeld(object engine, int by)
    {
        var now = _held.GetValueOrDefault(engine) + by;

        if (now == 0)
        {
            _ = _held.Remove(engine);
        }
        else
        {
            _held[engine] = now;
        }
    }

    /// <summary>Ends <paramref name="wait"/>'s pending, once, under the guard: whether this ended it.</summary>
    private bool Settled(Pending wait)
    {
        lock (_guard)
        {
            return Settle(wait);
        }
    }

    /// <summary>
    /// Ends <paramref name="wait"/>'s pending, once; called under the guard: the flow that awaits it acts again. Whether this
    /// ended it.
    /// </summary>
    private bool Settle(Pending wait)
    {
        if (!wait.End())
        {
            return false;
        }

        if (_awaited.Remove(wait, out var call))
        {
            GoesOn(call, by: 1);
        }

        return true;
    }

    /// <summary>
    /// Reads the run's quiet and, where it is quiet, fails the waits it is held on: no flow of the test acts, and at least one
    /// wait is awaited; every engine of the runner that drives a session waits on its runners' calls and its clock alone; every
    /// one of those calls is held, as many held in each engine's drive as it has in flight; a clock the test alone moves holds
    /// every work of its clock; and none awaited has come, nor an asking a call waits for, for its flow is then about to act -
    /// asked last, so what a loop gave before it said it waits is seen. The waits the engines' own
    /// calls await fail first, where there are any: those calls then go on, and the run with them, and the test's waits are read
    /// again as it next goes quiet. One look at each engine driving, at the moment it is read.
    /// </summary>
    private void Look()
    {
        List<Pending> quiet;
        var (calls, timers) = (0, 0);

        lock (_guard)
        {
            if (_acting != 0 || _awaited.Count == 0 || _engines.Count == 0)
            {
                return;
            }

            foreach (var (engine, waitsOn) in _engines)
            {
                if (waitsOn() is not { } wait
                    || wait.Calls != _held.GetValueOrDefault(engine)
                    || wait.Due.Count > 0 && !Hold(wait))
                {
                    return;
                }

                calls += wait.Calls;
                timers += wait.Due.Count;
            }

            // Only now, every engine heard: a loop needs no guard to give what is waited for, so one asked before could give it
            // and then say it waits.
            if (_awaited.Keys.Any(wait => wait.Came) || _askings.Any(asked => asked.IsCompleted))
            {
                return;
            }

            var ofCalls = _awaited.Values.Any(call => call is not null);
            quiet = [.. _awaited.Where(awaited => awaited.Value is not null == ofCalls).Select(awaited => awaited.Key).ToList().Where(Settle)];
        }

        var held = calls switch
        {
            0 => "with no call in flight",
            1 => "its one call in flight held by the test",
            _ => $"each of its {calls} calls in flight held by the test",
        };

        var due = timers switch
        {
            0 => string.Empty,
            1 => ", the one wait of its clock by a clock the test alone moves",
            _ => $", each of the {timers} waits of its clock by a clock the test alone moves",
        };

        foreach (var wait in quiet)
        {
            wait.Failed($"{wait.Never}: the run went quiet without it, {held}{due}; {MadeSoFar()}");
        }
    }

    /// <summary>
    /// Whether a clock the test alone moves holds every wait of the clock <paramref name="wait"/> says, each by a timer that
    /// stands on it. The clock tells of each armed from before it is asked, so one said before it stood is read again as it
    /// does; called under the guard.
    /// </summary>
    private bool Hold(FlowLoopWait wait)
    {
        if (wait.Clock is not IHoldsTimers clock)
        {
            return false;
        }

        if (_clocks.Add(clock))
        {
            clock.TellsEachArmed(Look);
        }

        return clock.Holds(wait.Due);
    }

    /// <summary>Every start made, in order, as a failure says them.</summary>
    private string MadeSoFar()
    {
        lock (_guard)
        {
            return _made.Count == 0 ? "the run started none" : $"the run started, in order: {string.Join(", ", _made)}";
        }
    }

    /// <summary>
    /// One wait of the test on its run not ended yet: what failing it says never came. Ended once, under the guard of the
    /// starts it is of (<see cref="Settle"/>), and only then completed.
    /// </summary>
    /// <param name="starts">The starts it is of.</param>
    /// <param name="never">What failing says never came.</param>
    /// <param name="start">The start it waits on; null for a wait on anything else.</param>
    /// <param name="what">What the run gives, for a wait on anything else; null for a wait on a start alone.</param>
    internal abstract class Pending(StepStarts starts, string never, string? start, Task? what)
    {
        private bool _done;

        /// <summary>What failing says never came.</summary>
        public string Never { get; } = never;

        /// <summary>
        /// Whether what it waits on has come, its ending on its way (a continuation the thread pool runs): neither the run's
        /// quiet nor a session's end fails it then.
        /// </summary>
        public bool Came => what is { IsCompleted: true };

        /// <summary>Whether it ended; read under the guard.</summary>
        public bool Done => _done;

        /// <summary>Ends it, once, under the guard - by the starts it is of alone (<see cref="Settle"/>): whether this ended it.</summary>
        public bool End()
        {
            if (_done)
            {
                return false;
            }

            _done = true;
            return true;
        }

        /// <summary>Says the flow that calls this awaits it, by what lets it go.</summary>
        public void Awaited(Leave leave) => starts.Awaited(this, leave);

        /// <summary>Says the flow that awaits it goes on without it, by what lets it go.</summary>
        public void LetGo(Leave leave) => starts.LetGo(this, leave);

        /// <summary>Completes it as what it waited on ended: with what came - a start's name, for a wait on a start - or its fault or cancellation.</summary>
        public abstract void Ended(Task ended);

        /// <summary>Fails it, saying <paramref name="message"/>.</summary>
        public abstract void Failed(string message);

        /// <inheritdoc/>
        public override string ToString() => start ?? Never;
    }

    /// <summary>
    /// What a token of a wait's own did to it (<see cref="RunWait{T}.WaitAsync"/>): once it let the wait go, whoever awaits the wait
    /// it was given to is held on it no more. Read and changed under the guard of the starts the wait is of.
    /// </summary>
    /// <param name="of">What lets go the wait it was made of, which lets this one go as well; null for a wait's own first.</param>
    internal sealed class Leave(Leave? of = null)
    {
        private bool _left;

        /// <summary>Whether the wait was let go.</summary>
        public bool Left => _left || of is { Left: true };

        /// <summary>Lets it go.</summary>
        public void Now() => _left = true;
    }

    /// <summary>A wait of the test on its run, with what the test awaits, there from its making: none can end before it can say so.</summary>
    /// <typeparam name="T">What it gives.</typeparam>
    private sealed class Pending<T> : Pending
    {
        private readonly TaskCompletionSource<T> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Makes the wait (<see cref="Pending"/>).</summary>
        public Pending(StepStarts starts, string never, string? start, Task? what = null)
            : base(starts, never, start, what)
            => Wait = new RunWait<T>(this, _outcome.Task).WaitAsync(TestContext.Current.CancellationToken);

        /// <summary>What the test awaits.</summary>
        public RunWait<T> Wait { get; }

        /// <inheritdoc/>
        public override void Ended(Task ended)
        {
            if (ended.IsCanceled)
            {
                _ = _outcome.TrySetCanceled();
            }
            else if (ended.Exception is { } raised)
            {
                _ = _outcome.TrySetException(raised.InnerExceptions);
            }
            else
            {
                _ = _outcome.TrySetResult(((Task<T>)ended).Result);
            }
        }

        /// <inheritdoc/>
        public override void Failed(string message) => _ = _outcome.TrySetException(Xunit.Sdk.FailException.ForFailure(message));
    }

    /// <summary>
    /// A hand the test holds a call of its run's runners on - a step's run, an asking - until it opens it: each call waiting on
    /// it is counted held (<see cref="Hand()"/>) until it is opened, so the run can be read quiet (<see cref="StepStarts"/>).
    /// Built to be derived by the hand that hands nothing (<see cref="Gate"/>).
    /// </summary>
    /// <typeparam name="T">What opening it hands the call.</typeparam>
    internal class Gate<T>
    {
        private readonly TaskCompletionSource<T> _open;
        private readonly StepStarts _starts;
        private readonly Dictionary<object, int> _handed = new(ReferenceEqualityComparer.Instance);
        private bool _opened;

        /// <summary>
        /// A hand <paramref name="starts"/> read. Opening it goes on with each call it held on another thread, save where
        /// <paramref name="inline"/> asks it go on with them before the opening returns.
        /// </summary>
        /// <param name="starts">The starts of the run whose calls wait on it.</param>
        /// <param name="inline">Whether each call it held goes on inside the opening.</param>
        public Gate(StepStarts starts, bool inline = false)
        {
            _starts = starts;
            _open = new(inline ? TaskCreationOptions.None : TaskCreationOptions.RunContinuationsAsynchronously);
        }

        /// <summary>Whether the test has opened it.</summary>
        public bool IsOpen => _open.Task.IsCompleted;

        /// <summary>
        /// What a call waits on: held until the hand opens, counted held from now where the hand is shut, in the drive of the
        /// engine whose session the call is part of.
        /// </summary>
        public Task<T> Hand() => Hand(CancellationToken.None);

        /// <summary>
        /// What a call waits on, as <see cref="Hand()"/>, ended besides by <paramref name="cancellationToken"/>: a call its
        /// token ends is counted held no more, and one whose token has ended already is never counted.
        /// </summary>
        /// <param name="cancellationToken">What ends the call's wait besides.</param>
        public Task<T> Hand(CancellationToken cancellationToken)
        {
            var starts = _starts;
            object engine;

            lock (starts._guard)
            {
                if (_opened)
                {
                    return _open.Task;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled<T>(cancellationToken);
                }

                engine = Driving.Value ?? NoEngine;
                _handed[engine] = _handed.GetValueOrDefault(engine) + 1;
                starts.MoveHeld(engine, 1);
            }

            // The call's own wait listens for the token before the hand does, and so hears it after (a token's callbacks run
            // last first): the hand lets the call go before the call goes on, so one ended is never counted held beside
            // another at work of its own.
            var held = _open.Task.WaitAsync(cancellationToken);

            if (cancellationToken.CanBeCanceled)
            {
                var ended = cancellationToken.Register(() =>
                {
                    lock (starts._guard)
                    {
                        if (_opened)
                        {
                            return;
                        }

                        _handed[engine] -= 1;
                        starts.MoveHeld(engine, -1);
                    }

                    starts.Look();
                });

                _ = _open.Task.ContinueWith(_ => ended.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            starts.Look();
            return held;
        }

        /// <summary>
        /// What a call of a step's run waits on: this hand, or its step's being asked for its handoff, whichever comes first
        /// (<see cref="UnlessAsked{T}"/>).
        /// </summary>
        /// <param name="handoff">The handoff its run is told by; null for a run no handoff is asked of.</param>
        /// <param name="handedOff">What it answers once asked.</param>
        /// <param name="cancellationToken">What ends the call's wait besides.</param>
        public Task<T> HandAsync(AgentHandoffSignal? handoff, Func<AgentHandoffAsked, T> handedOff, CancellationToken cancellationToken)
            => _starts.UnlessAsked(handoff, Hand, handedOff, cancellationToken);

        /// <summary>Opens it, handing <paramref name="value"/> to every call held on it and to each that waits on it after: whether this opened it.</summary>
        /// <param name="value">What it hands.</param>
        public bool TrySetResult(T value) => Opened(() => _open.TrySetResult(value));

        /// <summary>Opens it, handing <paramref name="value"/>, as <see cref="TrySetResult(T)"/> does; the row fails where it was open already.</summary>
        /// <param name="value">What it hands.</param>
        public void SetResult(T value) => Assert.True(TrySetResult(value), "a hand the test opened twice");

        /// <summary>Opens it by <paramref name="open"/>, the calls it held counted held no more before any goes on.</summary>
        private bool Opened(Func<bool> open)
        {
            var starts = _starts;

            lock (starts._guard)
            {
                if (_opened)
                {
                    return false;
                }

                _opened = true;
                foreach (var (engine, count) in _handed)
                {
                    starts.MoveHeld(engine, -count);
                }

                _handed.Clear();
            }

            return open();
        }
    }

    /// <summary>A hand the test holds a call on that hands it nothing as it opens (<see cref="Gate{T}"/>).</summary>
    internal sealed class Gate : Gate<bool>
    {
        /// <summary>A hand <paramref name="starts"/> read.</summary>
        /// <param name="starts">The starts of the run whose calls wait on it.</param>
        public Gate(StepStarts starts)
            : base(starts)
        {
        }

        /// <summary>Opens it: whether this opened it.</summary>
        public bool TrySetResult() => TrySetResult(true);

        /// <summary>Opens it; the row fails where it was open already.</summary>
        public void SetResult() => SetResult(true);
    }
}

/// <summary>
/// A wait of a test on what its run does (<see cref="StepStarts"/>): awaited, it says the flow that awaits it is held on the
/// run, so a run gone quiet without what it waits for fails it rather than hold the test process. Read without waiting
/// through <see cref="Task"/>.
/// </summary>
/// <typeparam name="T">What it gives.</typeparam>
/// <param name="pending">What its starts know of it; null for a wait that ended as it was made.</param>
/// <param name="task">What it ends with.</param>
/// <param name="leave">What lets go of it besides; null for nothing.</param>
internal sealed class RunWait<T>(StepStarts.Pending? pending, Task<T> task, StepStarts.Leave? leave = null)
{
    private readonly StepStarts.Leave _leave = leave ?? new();

    /// <summary>What it ends with, read without saying the test waits on it.</summary>
    public Task<T> Task => task;

    /// <summary>Whether it ended.</summary>
    public bool IsCompleted => task.IsCompleted;

    /// <summary>Says the flow that awaits it is held on the run, and hands the await what it ends with.</summary>
    public TaskAwaiter<T> GetAwaiter()
    {
        pending?.Awaited(_leave);
        return task.GetAwaiter();
    }

    /// <summary>The same wait, ended besides by <paramref name="cancellationToken"/>: the flow that awaits it then goes on, held on it no more.</summary>
    /// <param name="cancellationToken">What ends it besides.</param>
    public RunWait<T> WaitAsync(CancellationToken cancellationToken)
    {
        // Listened for before the wait lets go, and so heard after it: the flow is counted going on before it does.
        var ended = task.WaitAsync(cancellationToken);
        var leave = new StepStarts.Leave(_leave);

        if (pending is { } wait && cancellationToken.CanBeCanceled)
        {
            var letsGo = cancellationToken.Register(() => wait.LetGo(leave));
            _ = task.ContinueWith(_ => letsGo.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return new(pending, ended, leave);
    }
}

/// <summary>
/// The one way a row waits for a session's end by its engine alone: by no clock, through the starts the engine tells of its
/// sessions (<see cref="StepStarts.Ended{T}(Task{T}, string)"/>), so a run gone quiet without its session ending fails the
/// row, saying so, rather than hold the test process.
/// </summary>
internal static class FlowSessionEnds
{
    /// <summary>Drives a session of <paramref name="engine"/> to its end.</summary>
    /// <param name="engine">The engine.</param>
    /// <param name="cancellationToken">The session's token.</param>
    public static RunWait<FlowSessionEnd> EndsAsync(this FlowCoordinator engine, CancellationToken cancellationToken) => engine.Ends(engine.RunAsync(cancellationToken));

    /// <summary>Waits for the end of <paramref name="session"/>, a session of <paramref name="engine"/> the row began.</summary>
    /// <param name="engine">The engine.</param>
    /// <param name="session">The session, as the row began it.</param>
    public static RunWait<FlowSessionEnd> Ends(this FlowCoordinator engine, Task<FlowSessionEnd> session) => StepStarts.Of(engine).Ended(engine.Said(session), "the session never ended");

    /// <summary>
    /// <paramref name="session"/>, which writes how it ended into the test's output where it did not end done, before whoever waits for it goes on: each step whose failure
    /// ended the run, with its error, and each question it leaves open. The output is shown of a test that fails alone, so whatever a row
    /// asserts of a run, a red one says which step failed and why.
    /// </summary>
    /// <param name="engine">The session's engine.</param>
    /// <param name="session">The session.</param>
    public static Task<FlowSessionEnd> Said(this FlowCoordinator engine, Task<FlowSessionEnd> session)
    {
        if (TestContext.Current.TestOutputHelper is { } output)
        {
            _ = session.ContinueWith(
                ended =>
                {
                    if (ended.Result.Status != FlowRunStatus.Done)
                    {
                        output.WriteLine(TextOf(engine, ended.Result));
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.OnlyOnRanToCompletion,
                TaskScheduler.Default);
        }

        return session;
    }

    /// <summary>How a session of <paramref name="engine"/> ended, as <see cref="Said"/> writes it.</summary>
    /// <param name="engine">The engine.</param>
    /// <param name="end">The end.</param>
    internal static string TextOf(FlowCoordinator engine, FlowSessionEnd end)
    {
        var failed = end.Failed.ToHashSet(StringComparer.Ordinal);
        var steps = failed.Count == 0 ? [] : engine.Instances.Values.Where(step => failed.Contains(step.Spelling)).Select(step => $"\n  {step.Spelling} ({step.Exit}): {step.Error}");

        return $"the session ended {end.Status}: {end.Summary}{string.Concat(steps)}{string.Concat(end.OpenQuestions.Select(asked => $"\n  {asked.Id} ({asked.Kind}) is open: {asked.Problem}"))}";
    }

    /// <summary>Waits until the loop of <paramref name="engine"/> has weighed <paramref name="offer"/>, an answer or an amendment the row handed it, by no clock: the row
    /// fails as the session under way ends or goes quiet without it, and at once where none is - an offer made then is kept for the next
    /// session (<see cref="StepStarts.OfTheSession"/>).</summary>
    /// <param name="engine">The engine.</param>
    /// <param name="offer">What the engine answers it with, as it gave it (<see cref="FlowCoordinator.OfferAnswerAsync"/>, <see cref="FlowCoordinator.OfferAmendmentAsync"/>): ended as it is weighed, with nothing between.</param>
    public static RunWait<FlowWeighed> Weighed(this FlowCoordinator engine, Task<FlowWeighed> offer) => StepStarts.Of(engine).OfTheSession(offer, "what was offered was never weighed");
}

/// <summary>A step runner of a test that holds the starts its rows wait on (<see cref="StepStarts"/>), its own or those of the runner it stands over.</summary>
internal interface IHoldsStepStarts
{
    /// <summary>The starts it holds; null where it stands over a runner that holds none.</summary>
    StepStarts? Starts { get; }
}

/// <summary>A clock of a test that holds the waits made on it until the test moves it: a wait of a run's it holds is held on the test's hand, as a call is on a <see cref="StepStarts.Gate"/>.</summary>
internal interface IHoldsTimers
{
    /// <summary>
    /// Whether each of <paramref name="waits"/> passes only once the test moves the clock: whether a timer of its own stands on
    /// the clock for each, armed for as long and due no sooner. One said and not armed yet is not held.
    /// </summary>
    /// <param name="waits">The waits, as the run says them.</param>
    bool Holds(IReadOnlyList<FlowClockWait> waits);

    /// <summary>Has <paramref name="told"/> done after each timer armed on the clock from now on, on the thread that armed it, under no guard of the clock's.</summary>
    /// <param name="told">What is done.</param>
    void TellsEachArmed(Action told);

    /// <summary>
    /// How long a timer armed for <paramref name="bound"/> stands: a delay and a bounded wait arm whole milliseconds, what is left
    /// of one cut off, so a wait and its timer are of one length by this alone.
    /// </summary>
    /// <param name="bound">How long the wait was made for, or its timer.</param>
    static TimeSpan ArmedFor(TimeSpan bound) => new(bound.Ticks - (bound.Ticks % TimeSpan.TicksPerMillisecond));
}
