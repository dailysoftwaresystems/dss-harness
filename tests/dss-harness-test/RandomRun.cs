using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A run of a workflow drawn from a seed (<see cref="RandomFlow"/>), driven as the same seed says: how each step ends and
/// which of those running ends first, the pauses and stops asked of it, the answers and the plan updates it is given, in a
/// session and between two, and, for one seed of nine, records on the disk which another engine takes the run up from - also
/// where a session was cut short. Every engine of it is held by the kit, in every pass, to the run read from nothing and to
/// the schedule's rules written plainly.
/// </summary>
/// <remarks>
/// A pass's end is where everything from outside the engine happens, on the engine's own thread: a step that runs ends there
/// and nowhere else, so the order of a run is the seed's. The one thing left to another thread is the engine's own wake once
/// an advice has ended, which may make a pass more; so a failure says, with the workflow, everything that was done to the run.
/// </remarks>
internal sealed class RandomRun : IFlowStepRunner, IFlowRunnerFacts, IFlowAdvisorRunner, IFlowStreamAccount
{
    /// <summary>The most sessions a run is driven for: one not done by then is left as it stands.</summary>
    private const int Sessions = 12;

    /// <summary>
    /// How long a session may go on with no pass of it ending, the last resort of a stall the kit cannot tell as it comes
    /// (<see cref="SessionAsync"/>): never what a session as a whole may take.
    /// </summary>
    private static readonly TestBound Bound = TestBound.Hang;

    /// <summary>How many passes of the run's engines have ended.</summary>
    private int _passes;

    /// <summary>
    /// What the kit held to wake the engine as its last pass ended, in words: the steps it was running, an advice, a timer
    /// of the engine's own - or that it held none of them, where the engine could only end its session there.
    /// </summary>
    private volatile string _heldAtTheLastPass = "no pass has ended";

    /// <summary>What each step the engine left waiting waits on, by its spelling, as admission last said it; taken out as it starts.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _waitsNow = new(StringComparer.Ordinal);

    private readonly int _seed;
    private readonly RandomFlow _flow;

    /// <summary>The definition the run begins with: the workflow's, and of every other seed with how long each step took in earlier runs, by which its steps start.</summary>
    private readonly WorkflowDefinition _definition;
    private readonly Met _met;
    private readonly Random _chance;
    private readonly TimerClock _clock = new() { OnItsMover = true };

    /// <summary>The steps the engine asked its runner for, in the order asked, those that ended taken out as a pass ends.</summary>
    private readonly List<Asked> _asked = [];

    /// <summary>The askings of the run's advisor whose runner has not ended, in the order asked.</summary>
    private readonly Queue<TaskCompletionSource<FlowAdvice>> _advising = new();

    /// <summary>What was done to the run, a line each.</summary>
    private readonly StringBuilder _done = new();

    /// <summary>What was done to the run and what it did - each thing its schedule did, and what its records say of each change - in the order of both, a line each.</summary>
    private readonly StringBuilder _told = new();

    /// <summary>What chance decides of the launches of steps that go on with an answer, apart from what drives the rest of the run.</summary>
    private readonly Random _launching;

    /// <summary>
    /// The attempt of each reasoning step a session ended, or git did not answer, since an answer let it go on, and whether a
    /// launch of it began since: what its next run is held to - that very attempt where none did, a later one where one did.
    /// Steps asked for their handoffs each write theirs on a thread of the pool, side by side.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Attempt, bool Began, string How)> _leftGoing = new(StringComparer.Ordinal);

    /// <summary>When a launch of each attempt last began, as its stream would say it.</summary>
    private readonly Dictionary<(string Instance, int Attempt), DateTimeOffset> _launched = [];

    /// <summary>The runs git did not answer once: the next of each it does.</summary>
    private readonly HashSet<(string Instance, int Attempt, int Answers)> _silenced = [];

    /// <summary>
    /// The reasoning step that reaches its turns in its first attempt and is answered <c>more</c>: null until one is asked
    /// for, in a run drawn to have one - half of them, and each whose records are on the disk - for steps left to chance reach
    /// a limit, and are let go on, too seldom for every hundred seeds to end a session in each way between the two.
    /// </summary>
    private (bool Wanted, string? Instance) _limited;

    /// <summary>The first run of a step that was not the attempt it was held to (<see cref="_leftGoing"/>), in words; null while none was.</summary>
    private string? _wrong;

    /// <summary>Whether a session of the run was asked to end between an answer and the launch it lets begin.</summary>
    private bool _endedBefore;

    /// <summary>What was asked last that ends a session, in a word.</summary>
    private string _ending = "none";

    private FlowCoordinator? _engine;

    /// <summary>The updates of its plan offered to a session under way whose answer has not been read.</summary>
    private readonly List<Task<FlowWeighed>> _offered = [];

    /// <summary>How many updates of its plan the run said it took, and how many its records hold.</summary>
    private (int Said, int Held) _updates;

    /// <summary>
    /// What has come of the update every run that takes updates of its plan is offered of the plan's second item, beside what
    /// chance offers it: whether it was offered, and whether it was planned. For half of those runs it is offered as that item
    /// is built, and planned before the build ends, so the item is brought to rest with that build in flight, a step of it
    /// waiting (<see cref="FlowWaits.EndedForUpdate"/>); for the others (<see cref="RandomFlow.ItemWaits"/>) as that item waits,
    /// the step that builds it drawn and nothing of it started, so its place is left and drawn again for the item's new kind
    /// (<see cref="FlowTurnKind.PlaceLeft"/>). Until it is offered no step of the run fails, for a run that ended first would
    /// meet neither: one driven by chance alone meets them too seldom for every hundred seeds to. For a run that withdraws an
    /// item at its round's check (<see cref="RandomFlow.WithdrawnAtItsCheck"/>) it is offered instead as that check is at work,
    /// and withdraws the first item of the list the check is making (<see cref="WithdrawnFromTheRoundsList"/>).
    /// </summary>
    private (bool Offered, bool Planned) _changing;

    /// <summary>
    /// Whether an update offered of the plan was done or given up, as the run's records of its updates say: until then the
    /// check of a run that withdraws an item at it (<see cref="RandomFlow.WithdrawnAtItsCheck"/>) goes on.
    /// </summary>
    private bool _planSettled;

    /// <summary>
    /// Whether a round about to open had its check drawn again (<see cref="FlowTurnKind.CheckSentAgain"/>): until then nothing
    /// is asked of a run that withdraws an item at that check (<see cref="RandomFlow.WithdrawnAtItsCheck"/>) but that update, no
    /// step of it fails, and no update is handed it between two sessions - a pause, a stop or another update would draw the
    /// check again before the round opens, or take the item out first.
    /// </summary>
    private bool _sentAgain;

    /// <summary>Cuts the session short, where the run's records are on the disk; null where they are not.</summary>
    private CancellationTokenSource? _cut;

    private RandomRun(int seed, Met met)
    {
        (_seed, _met) = (seed, met);
        _flow = RandomFlow.Of(seed);
        _definition = seed % 2 == 0 ? _flow.Definition : FlowStepWorksTests.Timed(_flow.Definition, step => Mixed($"{Number(seed)} {step.Name}") & 0xFF);
        _chance = new Random(Mixed($"{Number(seed)} driven"));
        _launching = new Random(Mixed($"{Number(seed)} launching"));
        _limited.Wanted = seed % 9 == 4 || _launching.Next(2) == 0;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a number of runs met, so a row says of them that they go by everything a schedule goes by.</summary>
    internal sealed class Met
    {
        /// <summary>The types of the steps a runner was asked for or that asked a person.</summary>
        public SortedSet<string> Types { get; } = new(StringComparer.Ordinal);

        /// <summary>What the schedules did.</summary>
        public SortedSet<FlowTurnKind> Turns { get; } = [];

        /// <summary>The waits whose words end in what is waited for, by the words that begin each.</summary>
        private static readonly string[] Naming = [FlowWaits.Hold(string.Empty), FlowWaits.Resumes(string.Empty), FlowWaits.EndedForUpdate(string.Empty), FlowWaits.Answer(string.Empty), "the fix of '"];

        /// <summary>Everything admission may say a step waits on that is no step: each word of its own, and each wait that names something by the words that begin it.</summary>
        public static IReadOnlyList<string> EveryWait { get; } =
        [
            FlowWaits.Claim,
            FlowWaits.Quiet,
            FlowWaits.ReasoningAgents,
            FlowWaits.ParallelProcesses,
            FlowWaits.OpenAgents,
            FlowWaits.Resume,
            FlowWaits.Always,
            FlowWaits.Stop,
            FlowWaits.IssueWork,
            FlowWaits.Advice,
            FlowWaits.Redirect,
            .. Naming,
        ];

        /// <summary>What steps waited on, as admission said it or a record of the run did: one that names something by the words that begin it.</summary>
        public SortedSet<string> Waits { get; } = new(StringComparer.Ordinal);

        /// <summary>How the sessions ended.</summary>
        public SortedSet<FlowRunStatus> Ends { get; } = [];

        /// <summary>How many engines took a run up from its records on the disk.</summary>
        public int TakenUp { get; set; }

        /// <summary>How many plan updates were taken, each as its answer said so.</summary>
        public int Updates { get; set; }

        /// <summary>
        /// How many walks began with the main tree held for writing by a step that runs while steps reasoning in two agents'
        /// trees or more waited on a claim: where each of those keeps its tree from the steps behind it on that tree.
        /// </summary>
        public int WrittenAsAWalkBegan { get; set; }

        /// <summary>
        /// What left a step to go on in its attempt, no launch of it begun since its answer - a pause, a stop, a session cut
        /// short, git not answering - each of which the step's next run was that very attempt after.
        /// </summary>
        public SortedSet<string> WentOn { get; } = new(StringComparer.Ordinal);

        /// <summary>What a step waited on.</summary>
        public void Waited(IReadOnlyList<string> waits)
        {
            foreach (var wait in waits)
            {
                _ = Waits.Add(Naming.FirstOrDefault(words => wait.StartsWith(words, StringComparison.Ordinal)) ?? wait);
            }
        }

        /// <summary>One thing a schedule of <paramref name="run"/> did.</summary>
        public void Add(FlowTurn turn, FlowCoordinator.ScheduleView run)
        {
            _ = Turns.Add(turn.Kind);

            if (turn is { Kind: FlowTurnKind.Started, Instance.Step.Type: { } type })
            {
                _ = Types.Add(type);
            }

            // A step started in this walk is not running yet as the walk is told: one that runs held its claims as it began.
            if (turn is { Kind: FlowTurnKind.Walked, Walk: { } walk }
                && run.Created.Any(step => step is { State: FlowInstanceState.Running, Step.IsGroup: false } && step.HeldClaims.Contains(new FlowClaim(FlowClaims.Main, FlowClaimKind.Write)))
                && walk.Where(said => said is { Instance.Step.Type: "reason", WaitsOn: [FlowWaits.Claim] })
                    .Select(said => run.ClaimsOf(said.Instance).FirstOrDefault(claim => claim.Tree != FlowClaims.Main)?.Tree)
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
                    .Skip(1)
                    .Any())
            {
                WrittenAsAWalkBegan++;
            }
        }
    }

    /// <summary>Drives the run of <paramref name="seed"/> to its end, or for as many sessions as a run is driven.</summary>
    /// <param name="seed">The seed.</param>
    /// <param name="met">What the run met is added to it.</param>
    /// <returns>What was done to the run and what it did, in order: the same for a seed however its machine is loaded.</returns>
    public static async Task<string> DriveAsync(int seed, Met met)
    {
        var run = new RandomRun(seed, met);

        try
        {
            await run.DriveAsync().ConfigureAwait(false);
            return run._told.ToString();
        }
        catch (Exception failed) when (!Token.IsCancellationRequested)
        {
            throw new InvalidOperationException($"the run of seed {Number(seed)}: {failed.Message}\n\nWhat was done to it:\n{run._done}\nIts workflow:\n{run._flow.Text}", failed);
        }
    }

    private async Task DriveAsync()
    {
        using var temp = _seed % 9 == 4 ? new TempDirectory() : null;
        var harness = temp is null ? null : new HarnessFactory();
        var layout = temp is null ? null : OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var records = Kept();

        try
        {
            _engine = Engine(records, resume: null, Written);

            for (var session = 1; ; session++)
            {
                using var cut = new CancellationTokenSource();
                _cut = harness is null ? null : cut;
                var ended = await SessionAsync(_engine, cut, session).ConfigureAwait(false);
                Did($"session {Number(session)} ended {ended?.ToString() ?? "cut short"}");

                if (ended is { } how)
                {
                    _ = _met.Ends.Add(how);
                }

                ReadTheAnswers();
                Assert.True(_wrong is null, _wrong);

                if (ended is FlowRunStatus.Done or FlowRunStatus.Failed || session == Sessions)
                {
                    Assert.Equal(_updates.Held, _updates.Said);
                    return;
                }

                var takenUp = harness is not null && (ended is null || Once(2));

                if (takenUp)
                {
                    // The engine before is gone with its process: nothing it asked for ends any more.
                    foreach (var asked in _asked.Where(asked => !asked.HasEnded))
                    {
                        Left(asked);
                    }

                    _asked.Clear();
                    records!.Dispose();
                    records = Kept();
                    _engine = Engine(records, new FlowResume(harness!.OrchestrationStore, layout!, harness.FileSystem).Load(_flow.Definition, harness!.OrchestrationStore.ReadDefinition(layout!)!), Written);
                    _met.TakenUp++;
                    Did("another engine took the run up");
                }

                Between(_engine, answersAll: takenUp);
            }
        }
        finally
        {
            records?.Dispose();
        }

        FlowUpdatesFile? Written() => harness?.OrchestrationStore.ReadFlowUpdates(layout!);

        FlowRunRecords? Kept()
            => harness is null ? null : new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout!, FlowRunContext.Of("r1", _definition));
    }

    /// <summary>
    /// Session <paramref name="number"/> of <paramref name="engine"/>: how it ended, or null where it was cut short. However
    /// long it takes as a whole on a busy machine, it goes on for as long as a pass of it ends. The engine waits only on what
    /// the kit holds - a step it runs, an advice, a timer of the engine's own, each ended or moved on as a pass ends
    /// (<see cref="APassEnds"/>) - and whether it then waits or ends its session is decided inside the engine, past the last
    /// pass the kit sees: so the kit tells, at each pass, what it held to wake it, and a session that ends no pass within
    /// <see cref="Bound"/> - the last resort, never a bound on the run - fails naming the stall: the session, the passes
    /// ended, what the kit held as the last ended and what the steps left waiting wait on. The engine's task is cancelled
    /// with it, and a session that ended meanwhile is taken as it ended, never failed.
    /// </summary>
    private async Task<FlowRunStatus?> SessionAsync(FlowCoordinator engine, CancellationTokenSource cut, int number)
    {
        var session = Task.Run(() => engine.RunAsync(cut.Token), Token);
        var began = Volatile.Read(ref _passes);

        while (true)
        {
            var passes = Volatile.Read(ref _passes);
            _ = await Task.WhenAny(session, Task.Delay(Bound.Span, Token)).ConfigureAwait(false);
            Token.ThrowIfCancellationRequested();

            if (session.IsCompleted)
            {
                try
                {
                    return (await session.ConfigureAwait(false)).Status;
                }
                catch (OperationCanceledException) when (cut.IsCancellationRequested)
                {
                    return null;
                }
            }

            if (passes != Volatile.Read(ref _passes))
            {
                // A pass ended since: the session is at work.
                continue;
            }

            await cut.CancelAsync().ConfigureAwait(false);
            throw new InvalidOperationException(
                $"session {Number(number)} stalled: no pass of it ended in {Bound.Span.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s after {Number(passes - began)} of it had; "
                + $"as the last ended, {_heldAtTheLastPass}; {WaitsNow()}");
        }
    }

    /// <summary>What the steps the engine left waiting wait on, in words, each by its spelling.</summary>
    private string WaitsNow()
    {
        lock (_waitsNow)
        {
            return _waitsNow.Count == 0
                ? "no step waits"
                : "it waits on " + string.Join("; ", _waitsNow.OrderBy(waiting => waiting.Key, StringComparer.Ordinal).Select(waiting => $"'{waiting.Key}': {string.Join(", ", waiting.Value)}"));
        }
    }

    /// <summary>What step <paramref name="instance"/>, left waiting, waits on now.</summary>
    private void LeftWaiting(FlowInstance instance, IReadOnlyList<string> waits)
    {
        _met.Waited(waits);

        lock (_waitsNow)
        {
            _waitsNow[instance.Spelling] = waits;
        }
    }

    /// <summary>One thing a schedule of <paramref name="run"/> did: a step that starts waits no more.</summary>
    private void Scheduled(FlowTurn turn, FlowCoordinator.ScheduleView run)
    {
        _met.Add(turn, run);
        _ = _told.Append(turn.Kind).Append(' ').Append(turn.Instance?.Spelling).Append('\n');
        _sentAgain |= turn.Kind == FlowTurnKind.CheckSentAgain;

        if (turn is { Kind: FlowTurnKind.Started, Instance: { } started })
        {
            lock (_waitsNow)
            {
                _ = _waitsNow.Remove(started.Spelling);
            }
        }
    }

    /// <summary>An engine of the run, over its records where they are on the disk.</summary>
    private FlowCoordinator Engine(FlowRunRecords? records, FlowResumeState? resume, Func<FlowUpdatesFile?> updates)
    {
        FlowSnapshot? before = null;

        return TestAdvice.Coordinator(
            _definition,
            this,
            this,
            _clock,
            inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["request"] = "build the tool" },
            records: new PassEnds(records, APassEnds, Updated, said => _told.Append(said).Append('\n')),
            resume: resume,
            runName: "r1",
            updates: updates,
            advisor: this,
            streamAccount: this,
            deleteAgent: (_, _, _) => Task.FromResult(new CommandOutcome(HarnessExit.Success, string.Empty)),
            startAsking: asking => asking(),
            leftWaiting: LeftWaiting,
            beforeTheAdviceIsWaitedFor: EndTheAdvice,
            taken: snapshot =>
            {
                // A record may say a wait that ends before admission is asked again: a stop, which the round after carries. What
                // holds a whole class of steps is said once for the class, never in each step's own record, so as such a word
                // turns the steps are read as a reader of the records is told them.
                var turned = FlowWaitClasses.All.Any(kind => !string.Equals(snapshot.Waits.WordOf(kind), before?.Waits.WordOf(kind), StringComparison.Ordinal));

                foreach (var step in turned ? snapshot.Steps : snapshot.Since(before).Put)
                {
                    _met.Waited(step.WaitsOn);
                }

                before = snapshot;
            },
            scheduled: Scheduled);
    }

    /// <summary>What the run's records of its updates hold as they are written: how many updates of its plan it took, and whether one was done or given up.</summary>
    private void Updated(FlowUpdatesFile updates)
    {
        _updates.Held = updates.Updates.Count(update => update.Cause == FlowUpdateCauses.Amendment);
        _planSettled |= updates.Updates.Any(update => update is { Cause: FlowUpdateCauses.Amendment, State: FlowUpdateStates.Done or FlowUpdateStates.Failed or FlowUpdateStates.Refused });
    }

    /// <summary>What is done to the run between two sessions: its questions answered - all of them, or most - and, where it takes them, an update of its plan.</summary>
    private void Between(FlowCoordinator engine, bool answersAll)
    {
        foreach (var asked in engine.OpenQuestions)
        {
            if ((answersAll || !Once(5)) && AnswerTo(asked) is var (answer, text))
            {
                var taken = engine.TryAnswer(asked.Id, answer, text, out var problem);
                Did($"{asked.Id} ({asked.Kind}) answered '{answer}'{(taken ? string.Empty : $", refused: {problem}")}");
            }
        }

        if (!_flow.Updates || (_flow.WithdrawnAtItsCheck && !_sentAgain))
        {
            return;
        }

        if (Once(3))
        {
            var handed = engine.AmendmentHandedOver("build the parser as well", "amend-orchestrator-request", out var problem);
            Answered(handed, problem, "an amendment between two sessions");
        }
        else if (Once(4) && engine.Questions.LastOrDefault(asked => !engine.OpenQuestions.Contains(asked)) is { } last && AnswerTo(last) is var (changed, text))
        {
            var taken = engine.TryChangeAnswer(changed, text, out var problem);

            if (taken)
            {
                // The answer changed may be the one a step goes on with: what it does then is the new answer's to say.
                _leftGoing.Clear();
            }

            Did($"the last answer changed to '{changed}'{(taken ? string.Empty : $", refused: {problem}")}");
        }
    }

    /// <summary>Reads what became of each update offered to a session: one left unread as its session ended was taken by none.</summary>
    private void ReadTheAnswers()
    {
        foreach (var offered in _offered.Where(offered => offered.IsCompleted).ToList())
        {
            _ = _offered.Remove(offered);

            if (offered is { IsCompletedSuccessfully: true, Result: var (how, problem) })
            {
                Answered(how, problem, "the amendment offered while the session ran");
            }
        }
    }

    /// <summary>Counts an update of the plan where the run took it, and says what became of it.</summary>
    private void Answered(FlowHandedOver how, string? problem, string update)
    {
        if (how is FlowHandedOver.Taken)
        {
            _updates.Said++;
            _met.Updates++;
        }

        Did($"{update}: {how}{(problem is null ? string.Empty : $", {problem}")}");
    }

    /// <summary>One of the answers <paramref name="asked"/> takes, rarely the one that ends the run; null where it takes none.</summary>
    private (string Answer, string? Text)? AnswerTo(FlowQuestion asked)
    {
        if (asked is { Kind: "turnLimit", Instance: { } limited } && limited == _limited.Instance && _launched.Count(launch => launch.Key.Instance == limited) == 1)
        {
            return ("more", null);
        }

        var held = asked.Held.Where(option => option.Answer != "abort" || Once(10)).ToList();

        if (held.Count == 0)
        {
            return null;
        }

        var option = held[_chance.Next(held.Count)];
        return (option.Answer, option.Text ? "as it says" : null);
    }

    /// <summary>
    /// What is done to the run as a pass of its engine ends, before the engine waits: now and then something is asked of it,
    /// and then a step that runs ends - so the engine never waits on what nothing ends - or, where none does, time passes,
    /// which every wait of the engine's own ends by. One pass is let end with nothing ended and no time passed: a run drawn
    /// to withdraw an item at its round's check (<see cref="RandomFlow.WithdrawnAtItsCheck"/>) holds that check running
    /// while the update offered beside it is not settled, and where the check is all that runs the engine goes on by the
    /// update's own steps alone, which it starts itself - a run where they never settle it is a stall the session's
    /// <see cref="Bound"/> names, never a wait the kit ends.
    /// </summary>
    private void APassEnds()
    {
        Volatile.Write(ref _passes, _passes + 1);

        // A reason step asked for its handoff answers it as the pass that asked ends, before the engine waits for it: here, on
        // the engine's own thread, in the order they were asked for, never as threads come to it.
        foreach (var handsOff in _asked.Where(asked => asked is { HandsOff: true, HasEnded: false }).ToList())
        {
            Left(handsOff);
        }

        _ = _asked.RemoveAll(asked => asked.HasEnded);
        ReadTheAnswers();

        if (_engine is not { } engine)
        {
            return;
        }

        AskOf(engine);

        if (_cut is { IsCancellationRequested: true } && _asked.Any(asked => asked is { GoesOn: true, Began: false, HasEnded: false }))
        {
            // The process is gone: what ran before its launch never comes to one, and ends nothing.
            _heldAtTheLastPass = "the kit cut the session short";
            return;
        }

        var running = _asked.Where(asked => !asked.HandsOff).ToList();

        _heldAtTheLastPass = running.Count > 0
            ? $"the kit ran {string.Join(", ", running.Select(asked => $"'{asked.Run.Spelling}'"))} and ended one or two of them"
            : _advising.Count > 0
                ? "the kit ended an advice"
                : "the kit held no step running and no advice, and moved its clock an hour";

        if (_advising.Count > 0 && (running.Count == 0 || Once(3)))
        {
            EndTheAdvice();

            if (running.Count == 0)
            {
                return;
            }
        }

        if (running.Count == 0)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            _heldAtTheLastPass += _clock.Waiting == 0 ? ", which no timer of the engine's own waited on: nothing it held could wake the engine" : ", which timers of the engine's own wait on";
            return;
        }

        if (running.FirstOrDefault(EndsBeforeTheOthers) is { } first)
        {
            Did($"'{first.Run.Spelling}', attempt {Number(first.Run.Attempt)}, ended {Said(first.Result)}, the others going on");
            Ended(first);
            return;
        }

        if (_flow.WithdrawnAtItsCheck && _changing.Offered && !_planSettled)
        {
            // The round's check is at work until the update offered beside it is done, so the update withdraws an item of a
            // list not made yet; the engine has that update to go on with where nothing else runs.
            _ = running.RemoveAll(asked => IsTheRoundsCheck(asked.Run));

            if (running.Count == 0)
            {
                _heldAtTheLastPass = "the kit held the round's check running while the update offered beside it was planned, and ended nothing";
                return;
            }
        }

        if (_changing is { Offered: true, Planned: false } && running.Any(asked => !BuildsItemTwo(asked.Run)))
        {
            // The room the planning waits for is another step's: the item's build goes on until the update is planned.
            _ = running.RemoveAll(asked => BuildsItemTwo(asked.Run));
        }

        for (var ends = Once(4) ? 2 : 1; ends > 0 && running.Count > 0; ends--)
        {
            var next = running[_chance.Next(running.Count)];
            _ = running.Remove(next);
            Did($"'{next.Run.Spelling}', attempt {Number(next.Run.Attempt)}, ended {Said(next.Result)}");
            Ended(next);
        }
    }

    /// <summary>Ends <paramref name="asked"/> as it was drawn to: a launch of it began by then, save where git did not answer it before one.</summary>
    private void Ended(Asked asked)
    {
        if (asked.Result.GoesOn)
        {
            _leftGoing[asked.Run.Instance] = (asked.Run.Attempt, false, "git");
        }
        else
        {
            asked.Launch();
        }

        asked.End(asked.Result);
    }

    /// <summary>What is asked of the engine while it runs, once in some passes: a pause, a stop, an answer, an update of its plan, the end of its session, or a minute's wait.</summary>
    private void AskOf(FlowCoordinator engine)
    {
        if (_flow.WithdrawnAtItsCheck && !_sentAgain)
        {
            if (!_changing.Offered && _asked.Any(asked => IsTheRoundsCheck(asked.Run)))
            {
                _changing.Offered = true;
                Offer(engine);
            }

            return;
        }

        if (_asked.Any(asked => asked is { GoesOn: true, Began: false, HasEnded: false, HandsOff: false }) && (!_endedBefore || _launching.Next(2) == 0))
        {
            // Between an answer and the launch it lets begin: a session ends there in each way one does,
            // cut short first where its records are on the disk, for few runs keep theirs there.
            var how = _cut is not null && !_endedBefore ? 2 : _launching.Next(_cut is null ? 2 : 3);
            _endedBefore = true;

            switch (how)
            {
                case 0:
                    Did("a pause asked, before a launch that goes on with an answer");
                    _ending = "pause";
                    engine.RequestPause("command");
                    return;
                case 1:
                    Did("a stop asked, before a launch that goes on with an answer");
                    _ending = "stop";
                    engine.RequestStop();
                    return;
                default:
                    Did("the session cut short, before a launch that goes on with an answer");
                    _ending = "cut";
                    _cut!.Cancel();
                    return;
            }
        }

        if (_flow.Updates && !_changing.Offered && (_flow.ItemWaits ? ItemTwoWaits(engine) : _asked.Any(asked => BuildsItemTwo(asked.Run))))
        {
            _changing.Offered = true;
            Offer(engine);
            return;
        }

        if (_asked.Any(asked => asked.Run.Step.Always == true) && Once(3))
        {
            // An always step that the next session finds not started waits there for that session's always phase.
            Did("a pause asked, of every step, in the always phase");
            _ending = "pause";
            engine.RequestPause("command", all: true);
            return;
        }

        if (_flow.Updates && _asked.Any(asked => asked.Run.Step.Name is "plan" or "build") && Once(4))
        {
            // The planning of the update waits for the plan under way, and a work item under way is brought to rest for it.
            Offer(engine);
            return;
        }

        if (_advising.Count > 0 && engine.OpenQuestions is [var advised, ..] && Once(2) && AnswerTo(advised) is var (given, said))
        {
            // The step asks its runner again only once the runner of the advice its answer ended has ended.
            Did($"{advised.Id} ({advised.Kind}) answered '{given}' while its advice runs");
            _ = engine.OfferAnswerAsync(advised.Id, given, said);
            return;
        }

        switch (_chance.Next(60))
        {
            case 0 or 1:
                var all = Once(2);
                Did(all ? "a pause asked, of every step" : "a pause asked");
                _ending = "pause";
                engine.RequestPause("command", all);
                break;
            case 2:
                Did("a stop asked");
                _ending = "stop";
                engine.RequestStop();
                break;
            case 3 when _cut is { } cut:
                Did("the session cut short");
                _ending = "cut";
                cut.Cancel();
                break;
            case 4 or 5 or 6:
                Did("a minute passed");
                _clock.Advance(TimeSpan.FromSeconds(61));
                break;
            case >= 7 and <= 14 when engine.OpenQuestions is [var asked, ..] && AnswerTo(asked) is var (answer, text):
                Did($"{asked.Id} ({asked.Kind}) answered '{answer}' while the session runs");
                _ = engine.OfferAnswerAsync(asked.Id, answer, text);
                break;
            case >= 15 and <= 18 when _flow.Updates:
                Offer(engine);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Whether <paramref name="asked"/> ends before any other step that runs: one that says so by its name
    /// (<see cref="RandomFlow.EndsFirst"/>), and the planning and the check of an update offered of the plan's second item.
    /// </summary>
    private bool EndsBeforeTheOthers(Asked asked)
        => asked.Run.Step.Name is var name
            && (name.StartsWith(RandomFlow.EndsFirst, StringComparison.Ordinal) || (_changing.Offered && name is "planupdate" or "check"));

    /// <summary>Whether <paramref name="run"/> is of the check that opens the rounds of the plan's work items.</summary>
    private static bool IsTheRoundsCheck(FlowStepRun run)
        => run.Step.Name == "item-check";

    /// <summary>
    /// The plan as an update leaves it that withdraws the first item of the list the round's check at work is making - the items
    /// that check will answer with, which the kit drew as it was asked - and keeps the others.
    /// </summary>
    private JsonObject WithdrawnFromTheRoundsList()
    {
        var listed = _asked.FirstOrDefault(asked => IsTheRoundsCheck(asked.Run) && !asked.HasEnded)?.Result.Output?["items"] as JsonArray ?? new JsonArray();
        var names = listed.OfType<JsonObject>().Select(item => item["name"]?.GetValue<string>()).OfType<string>().ToList();
        var withdrawn = names.FirstOrDefault() ?? "one";
        return Concluded([Piece("removed", Item(withdrawn))], [.. names.Where(name => name != withdrawn).Select(name => (JsonNode)Item(name))]);
    }

    /// <summary>Whether <paramref name="run"/> builds the plan's second work item.</summary>
    private static bool BuildsItemTwo(FlowStepRun run)
        => run.Step.Name == "build" && IsItemTwo(run.Item);

    /// <summary>Whether the step that builds the plan's second work item is drawn and waits, nothing of that item started.</summary>
    private static bool ItemTwoWaits(FlowCoordinator engine)
        => engine.Instances.Values.Any(step => step is { State: FlowInstanceState.NotStarted, Step.Name: "build", DeclaredScope: { Began: false } scope } && IsItemTwo(scope.Item));

    /// <summary>Whether <paramref name="item"/> is the plan's second work item.</summary>
    private static bool IsItemTwo(FlowValue item)
        => item.ToNode() is JsonObject named && named["name"]?.GetValue<string>() == "two";

    /// <summary>Offers the run an update of its plan while its session runs.</summary>
    private void Offer(FlowCoordinator engine)
    {
        Did("an amendment offered while the session runs");
        _offered.Add(engine.OfferAmendmentAsync("build the printer as well"));
    }

    /// <summary>
    /// Asks nothing and recommends nothing: for half of the questions at once, and for the others once a pass ends it
    /// (<see cref="EndTheAdvice"/>), whatever ended the asking before - as a runner does that takes its time to go.
    /// </summary>
    public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
    {
        if (Once(2))
        {
            return Task.FromResult(Unadvised);
        }

        var asking = new TaskCompletionSource<FlowAdvice>();
        _advising.Enqueue(asking);
        return asking.Task;
    }

    /// <summary>Ends every runner of the advisor still at work.</summary>
    private void EndTheAdvice()
    {
        while (_advising.TryDequeue(out var asking))
        {
            asking.SetResult(Unadvised);
        }
    }

    /// <summary>What the run's advisor answers.</summary>
    private static FlowAdvice Unadvised => new(Answer: null, Why: null, Text: null, NotObtained: TestAdvice.NotObtained);

    /// <inheritdoc/>
    public bool WritesTree(string runner) => runner == "writes";

    /// <inheritdoc/>
    public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        // How it ends is the step's and its attempt's, whatever ran before it: two drawings of one seed that differ in one
        // step are driven alike elsewhere.
        var chance = new Random(Mixed($"{Number(_seed)}|{run.Spelling}|{Number(run.Attempt)}|{Number(run.Answers.Count)}|{run.Target}"));
        var answer = AnswerOf(
            run,
            chance,
            passes: (_flow.Updates && !_changing.Offered) || (_flow.WithdrawnAtItsCheck && !_sentAgain) || run.Step.Name.StartsWith(RandomFlow.EndsFirst, StringComparison.Ordinal));

        if (_changing is { Offered: true, Planned: false } && run.Step.Name == "planupdate")
        {
            _changing.Planned = true;
            answer = Passed(_flow.WithdrawnAtItsCheck ? WithdrawnFromTheRoundsList() : ItemTwoChanged);
        }

        if (_limited is { Wanted: true, Instance: null } && run.Step.Type == "reason" && run.Attempt == 1 && !(_flow.WithdrawnAtItsCheck && !_sentAgain))
        {
            _limited.Instance = run.Instance;
            answer = FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
        }

        if (_leftGoing.TryRemove(run.Instance, out var left))
        {
            // Said as the session ends (DriveAsync): what a runner raises is the engine's to end the step with.
            if (!(left.Began ? run.Attempt > left.Attempt : (run.Attempt == left.Attempt || run.GoesOnFrom <= left.Attempt) && run.Answers.Any(run.Holds)))
            {
                _wrong ??= $"'{run.Spelling}' runs attempt {Number(run.Attempt)} after its attempt {Number(left.Attempt)}, which went on with an answer, was ended by {left.How} {(left.Began ? "once" : "before")} a launch of it began";
            }
            else if (!left.Began)
            {
                _ = _met.WentOn.Add(left.How);
            }
        }

        var goesOn = run.Step.Type == "reason" && run.Answers.Any(run.Holds);

        if (goesOn && FlowUse.RetriesOf(_definition, run.DeclaredIn(_definition), run.Step) > 0 && _launching.Next(3) == 0 && _silenced.Add((run.Instance, run.Attempt, run.Answers.Count)))
        {
            answer = Silent;
        }

        if (_launched.TryGetValue((run.Instance, run.Attempt), out var before))
        {
            // A launch of an earlier run of the attempt was before this one began, which the run's clock, standing still, says not.
            _launched[(run.Instance, run.Attempt)] = before.AddSeconds(-1);
        }

        // One that goes on begins its launch at once, or only as it ends.
        var asked = new Asked(run, answer, goesOn, () => _launched[(run.Instance, run.Attempt)] = _clock.GetUtcNow());
        _asked.Add(asked);

        if (!goesOn || (!answer.GoesOn && _launching.Next(3) == 0))
        {
            asked.Launch();
        }

        // A step that a stop ends where it stands, save, of those that run legs, one of twelve: that one goes on past its
        // stop until it ends of itself, as a build that hears nothing does.
        if (run.Step.Type == "reason" || chance.Next(12) != 0)
        {
            _ = cancellationToken.Register(() => Left(asked));
        }

        return asked.Ending;
    }

    /// <summary>Ends <paramref name="asked"/> as a stop does, or as its process ended, where nothing did: what its next run is held to is kept.</summary>
    private void Left(Asked asked)
    {
        if (asked is { GoesOn: true, HasEnded: false })
        {
            _leftGoing[asked.Run.Instance] = (asked.Run.Attempt, asked.Began, _ending);
        }

        asked.End(Stopped);
    }

    /// <inheritdoc/>
    public string? Account(FlowStepRun run) => null;

    /// <inheritdoc/>
    public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
        => Task.FromResult<FlowCutAttempt?>(_launched.TryGetValue((run.Instance, run.Attempt), out var began)
            ? new FlowCutAttempt(new FlowStepAttempt(run.Attempt), [], null) { LaunchBeganAt = began }
            : null);

    /// <summary>What a step that goes on with an answer ends with where git did not answer it before a launch.</summary>
    private static FlowStepResult Silent
        => FlowStepResult.Refused(DssHarness.Core.Results.Unanswered.Ending(DssHarness.Core.Git.GitFailure.Of("git is silent"))!) with { GoesOn = true };

    /// <inheritdoc/>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        => Task.FromResult(Mixed(run.Spelling) % 2 == 0 ? "what I did, and what is left" : null);

    /// <summary>What a runner ended by a stop answers.</summary>
    private static FlowStepResult Stopped => FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "stopped");

    /// <summary>How an attempt of a step ends, where nothing ends it before.</summary>
    /// <param name="run">The attempt.</param>
    /// <param name="chance">What it is drawn by.</param>
    /// <param name="passes">Whether it passes, whatever is drawn.</param>
    private static FlowStepResult AnswerOf(FlowStepRun run, Random chance, bool passes)
    {
        var (name, type) = (run.Step.Name, run.Step.Type);

        if (name.StartsWith(RandomFlow.Facts, StringComparison.Ordinal))
        {
            return Passed(JsonNode.Parse("""
                {
                  "holds": true,
                  "fails": false,
                  "list": ["one", "two"],
                  "none": [],
                  "leg": "native",
                  "shards": 3,
                  "form": {"list": ["--list"]},
                  "items": [{"name": "one"}],
                  "classes": [],
                  "record": {"classes": []},
                  "findings": []
                }
                """));
        }

        if (name == RandomFlow.Triage)
        {
            return Passed(Triaged(run, chance));
        }

        if (name.StartsWith(RandomFlow.Reports, StringComparison.Ordinal))
        {
            // Each of these reports an issue of its own, so it is triaged whatever another step reported.
            return Passed(OutputOf(run, chance)) with { PreExisting = [Issue(chance) with { Title = $"hole met by {name}" }] };
        }

        var drawn = chance.Next(24);

        return (passes ? 24 : drawn) switch
        {
            0 or 1 or 2 => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "leg 'native' ended Red (20)"),
            3 => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "its legs did not all run"),
            4 when type == "reason" => FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true },
            4 or 5 or 6 when type == "fold" && run.Answers.Count == 0 => FlowStepResult.Asking(new FlowQuestion(string.Empty, "foldTwoChanges", string.Empty, "both trees changed one file", WorkflowValidator.AnswersOf["foldTwoChanges"])),
            _ => Passed(OutputOf(run, chance)) with { PreExisting = run.Step.OnPreExisting is not null && chance.Next(2) == 0 ? [Issue(chance)] : [] },
        };
    }

    private static FlowStepResult Passed(JsonNode? output)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);

    /// <summary>What a step answers as it passes: what a loop reads, and, of the steps of a plan, the plan.</summary>
    private static JsonNode OutputOf(FlowStepRun run, Random chance)
        => run.Step.Name switch
        {
            "plan" => Concluded([], Item("one"), Item("two")),
            "planupdate" => chance.Next(4) switch
            {
                0 => Concluded([], Item("one"), Item("two")),
                1 => Concluded([Piece("added", Item("three"))], Item("one"), Item("two"), Item("three")),
                2 => ItemTwoChanged,
                _ => Concluded([Piece("removed", Item("one"))], Item("two")),
            },
            "check" or "item-check" => new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = Checked(run) },
            _ => new JsonObject { ["ok"] = run.Step.Type == "validate-plan" || chance.Next(2) == 0, ["blocking"] = chance.Next(2) == 0, ["problems"] = new JsonArray() },
        };

    /// <summary>The plan as an update leaves it that changes its second item.</summary>
    private static JsonObject ItemTwoChanged => Concluded([Piece("changed", Item("two"))], Item("one"), Item("two"));

    /// <summary>The items a check of a plan was asked of, with those the run still owes a plan update and the plan names no more.</summary>
    private static JsonArray Checked(FlowStepRun run)
    {
        var checkedItems = new JsonArray();
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in new[] { "items", "owed" })
        {
            if (run.Read?.GetValueOrDefault(key) is { IsMissing: false } read && read.ToNode() is JsonArray listed)
            {
                foreach (var item in listed.OfType<JsonObject>().Where(item => item["name"]?.GetValue<string>() is { } name && names.Add(name)))
                {
                    checkedItems.Add(item.DeepClone());
                }
            }
        }

        return checkedItems;
    }

    /// <summary>A plan, as the step that makes it answers: its work items, and what an update of it adds, changes and takes away.</summary>
    private static JsonObject Concluded(JsonArray scope, params IReadOnlyList<JsonNode> items)
        => new() { ["items"] = new JsonArray([.. items]), ["scope"] = scope };

    private static JsonObject Item(string name)
        => new()
        {
            ["name"] = name,
            ["title"] = $"The {name} item",
            ["ownedPaths"] = name == "two" ? new JsonArray($"src/{name}/**", "src/Parser.cs") : new JsonArray($"src/{name}/**"),
            ["classes"] = new JsonArray(),
            ["noClass"] = $"the {name} item decides nothing: it adds a file",
        };

    private static JsonObject Piece(string kind, JsonNode item)
        => new() { ["kind"] = kind, ["item"] = item, ["changed"] = "what the request says now", ["keep"] = "what stays", ["undo"] = "what is taken back", ["instead"] = "what is done instead" };

    /// <summary>One of three issues that were there before the run, so steps report the same one twice.</summary>
    private static FlowPreExistingReport Issue(Random chance)
        => new($"hole {Number(chance.Next(3))}", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: chance.Next(2) == 0);

    /// <summary>What a triage of an issue answers: most often that the run fixes it, and now and then that it is another's, which may be none the triage may name.</summary>
    private static JsonObject Triaged(FlowStepRun run, Random chance)
    {
        var course = new[] { "fix", "fix", "fix", "list", "next", "unproven", "duplicate", "join" }[chance.Next(8)];
        var answer = new JsonObject
        {
            ["course"] = course,
            ["title"] = run.Issue?.Title ?? "a hole",
            ["description"] = "what it is",
            ["where"] = new JsonArray("src/Parser.cs"),
            ["why"] = "not related to the work",
            ["proof"] = new JsonObject
            {
                ["kind"] = "read",
                ["at"] = "abc123",
                ["file"] = "src/Parser.cs",
                ["lines"] = "10-14",
                ["quote"] = "the broken thing",
            },
        };

        if (course is "duplicate" or "join")
        {
            answer[course == "join" ? "joins" : "duplicates"] = "pe-1";
        }

        return answer;
    }

    private bool Once(int of) => _chance.Next(of) == 0;

    private void Did(string what)
    {
        _ = _done.Append("- ").Append(what).Append('\n');
        _ = _told.Append("- ").Append(what).Append('\n');
    }

    private static string Said(FlowStepResult result)
        => result.Asked is { } asked ? $"asking {asked.Kind}"
            : result.Limit is { } limit ? $"at its limit of {limit}"
            : result.Passed ? "passed"
            : $"failed {Number(result.Exit)}";

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>A number of <paramref name="text"/>, the same on every machine and in every process.</summary>
    private static int Mixed(string text)
    {
        var mixed = 2_166_136_261u;

        foreach (var letter in text)
        {
            mixed = unchecked((mixed ^ letter) * 16_777_619u);
        }

        // The last letters reach every bit: two attempts of one step end each in its own way.
        return unchecked((int)(mixed ^ (mixed >> 15)));
    }

    /// <summary>One attempt a runner was asked for, ended where the run's drive ends it.</summary>
    /// <param name="run">The attempt.</param>
    /// <param name="result">How it ends where nothing ends it before.</param>
    /// <param name="goesOn">Whether it is a reasoning step's that goes on with an answer.</param>
    /// <param name="launched">Told as a launch of it begins.</param>
    private sealed class Asked(FlowStepRun run, FlowStepResult result, bool goesOn, Action launched)
    {
        /// <summary>Whether it is a reasoning step's that goes on with an answer.</summary>
        public bool GoesOn { get; } = goesOn;

        /// <summary>Whether a launch of it began.</summary>
        public bool Began { get; private set; }

        /// <summary>Begins a launch of a reasoning step's, once.</summary>
        public void Launch()
        {
            if (!Began && Run.Step.Type == "reason")
            {
                Began = true;
                launched();
                Run.Events.LaunchBegan(true);
            }
        }

        /// <summary>Its end, which goes on where it is made: what the engine's ask of its runner does next is done as the attempt ends, so two that end in one pass reach it in order.</summary>
        private readonly TaskCompletionSource<FlowStepResult> _ending = new();

        public FlowStepRun Run { get; } = run;

        public FlowStepResult Result { get; } = result;

        public Task<FlowStepResult> Ending => _ending.Task;

        public bool HasEnded => _ending.Task.IsCompleted;

        /// <summary>Whether its agent was asked for its handoff, which ends the attempt by itself.</summary>
        public bool HandsOff => Run.Telling?.Asked is not null;

        /// <summary>Ends it, where nothing did before.</summary>
        public void End(FlowStepResult with) => _ = _ending.TrySetResult(with);
    }
}
