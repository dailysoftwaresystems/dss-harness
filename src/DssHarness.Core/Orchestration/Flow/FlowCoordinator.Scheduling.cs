namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One thing the schedule of a run did, or the place it came to, as it says it once done (<see cref="FlowCoordinator.Scheduled"/>).</summary>
internal enum FlowTurnKind
{
    /// <summary>The look at what follows begins: rounds are made until one changes nothing.</summary>
    Pass,

    /// <summary>A round begins: each scope draws what is due in it, in the order the scopes were made, then each open group is ended that has no more to do.</summary>
    Round,

    /// <summary>A loop that decides at a step of its own read its decision there, or made what follows from one it had read.</summary>
    Decided,

    /// <summary>A work item's place was left, drawn while its item was of another kind.</summary>
    PlaceLeft,

    /// <summary>A step a scope declares was drawn - to run, skipped, failed over its <c>when</c> or never run - or the place of a work item, by the first of its steps not drawn yet.</summary>
    Drawn,

    /// <summary>
    /// The round about to open has its check drawn again instead, for what plan updates owe the round is not what the check was
    /// handed: the redirect that draws it was decided, and the round waits on it.
    /// </summary>
    CheckSentAgain,

    /// <summary>An open group had its turn: it ended, its outputs failed it, a step of it was taken back to be drawn again, or, a loop, it went on, asked at its bound or ended the iteration it stands after.</summary>
    GroupTurned,

    /// <summary>A redirect the run owed was made.</summary>
    Redirected,

    /// <summary>The run's stop was carried to every step drawn and not started.</summary>
    StopCarried,

    /// <summary>A round changed nothing: nothing more follows.</summary>
    Settled,

    /// <summary>Every step nothing holds any more was given the place of the pass that freed it.</summary>
    Freed,

    /// <summary>
    /// A step a stop left was taken back as a session began, to be drawn again, or one its group or the run would have ended over, written off
    /// for what blocks it no more: one turn for each taken back.
    /// </summary>
    TookBack,

    /// <summary>Admission said of each step that waits whether it starts, and on what it waits where it does not.</summary>
    Walked,

    /// <summary>A step admission let start was started.</summary>
    Started,

    /// <summary>Admission ended: every step it let start was started, or one of them changed the run and what follows is looked at again first.</summary>
    Admitted,
}

/// <summary>One thing the schedule of a run did.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Scope">The scope it was done in, where it is of one scope.</param>
/// <param name="Step">The step drawn, as it is declared.</param>
/// <param name="Instance">The instance it was done to: the loop, the group, the redirect's handler, the step started.</param>
/// <param name="Walk">What admission said of each step that waits, in the order it was asked of them.</param>
internal readonly record struct FlowTurn(FlowTurnKind Kind, Scope? Scope = null, WorkflowStep? Step = null, FlowInstance? Instance = null, IReadOnlyList<FlowWalked>? Walk = null);

/// <summary>What admission said of one step that waits.</summary>
/// <param name="Instance">The step.</param>
/// <param name="WaitsOn">What it waits on, in the words of <see cref="FlowWaits"/>; empty where it starts.</param>
/// <param name="Processes">How many processes it is given, where it starts.</param>
/// <param name="Loose">
/// Whether admission did not look at it - a step behind one of its queue, or one its tree bars - so what it waits on is its
/// queue's word, not its own; false for such a step of a queue with a limit and a tree of its own, whose word - the limit,
/// or a claim its tree or the main tree meets at its turn - is the one the walk over every step says, and for one what holds
/// its class or the run holds, parked in its queue, which waits on that word.
/// </param>
internal readonly record struct FlowWalked(FlowInstance Instance, IReadOnlyList<string> WaitsOn, int Processes, bool Loose = false);

/// <summary>What looks at one engine: at each snapshot it takes, at each thing its schedule does, at each write of its records, at each asking of its steps' runner, and at what its loop waits on.</summary>
/// <param name="Taken">Looks at its snapshots (<see cref="FlowCoordinator.Taken"/>); null for nothing.</param>
/// <param name="Scheduled">Looks at what its schedule does (<see cref="FlowCoordinator.Scheduled"/>); null for nothing.</param>
/// <param name="Records">The records the engine is given, made of the run's own: what looks at each write that reaches them; null for the run's own as they are.</param>
/// <param name="Runner">The runner the engine is given, made of its own: what looks at each step it is asked to run, and each handoff, with what the step is handed; null for its own as it is.</param>
/// <param name="Made">What is done with the engine once it is made, before it is driven: where what looks at it reads it whole once it is done with; null for nothing.</param>
/// <param name="BeforeTheDriveEnds">What is done at the end of each session it drives (<see cref="FlowCoordinator.BeforeTheDriveEnds"/>); null for nothing.</param>
/// <param name="AsTheDriveBegins">What is done as each session it drives begins (<see cref="FlowCoordinator.AsTheDriveBegins"/>); null for nothing.</param>
/// <param name="AsTheLoopsWaitTurns">What is done each time what its loop waits on may have turned (<see cref="FlowCoordinator.AsTheLoopsWaitTurns"/>); null for nothing.</param>
/// <param name="AgentsLooked">What is done each time the run looked for read-only agents that are over, and began the deletion of each it found; null for nothing.</param>
/// <param name="AdviceMoment">How long a <c>pause</c> step's question stands before its advisor is asked, where a test says it; null for the run's own (<see cref="FlowCoordinator.AdviceMoment"/>).</param>
internal readonly record struct FlowLooks(
    Action<FlowSnapshot, Func<FlowRunNow>>? Taken,
    Action<FlowTurn, FlowCoordinator.ScheduleView>? Scheduled,
    Func<IFlowRecords, IFlowRecords>? Records = null,
    Func<IFlowStepRunner, IFlowStepRunner>? Runner = null,
    Action<FlowCoordinator>? Made = null,
    Action? BeforeTheDriveEnds = null,
    Action? AsTheDriveBegins = null,
    Action? AsTheLoopsWaitTurns = null,
    Action<FlowCoordinator.ScheduleView>? AgentsLooked = null,
    TimeSpan? AdviceMoment = null);

/// <content>What the schedule of a run says it did, and the run as the schedule reads it.</content>
public sealed partial class FlowCoordinator
{
    private ScheduleView? _scheduleView;

    /// <summary>
    /// What is done with each thing the schedule does, right after it is done and before the next is looked for, beside the
    /// run as the schedule reads it: nothing, save where a test holds the schedule to its rules written plainly. Null for
    /// nothing; given as the coordinator is made, by what looks at it (<see cref="Looks"/>), never changed after.
    /// </summary>
    internal Action<FlowTurn, ScheduleView>? Scheduled { get; private init; }

    /// <summary>
    /// What looks at the engine (<see cref="FlowLooks"/>), given as it is made: the one way each of its hooks is set - at each
    /// snapshot it takes (<see cref="Taken"/>), at each thing its schedule does (<see cref="Scheduled"/>), as each session it
    /// drives begins and ends (<see cref="AsTheDriveBegins"/>, <see cref="BeforeTheDriveEnds"/>) and each time what its loop
    /// waits on may have turned (<see cref="AsTheLoopsWaitTurns"/>). What it does with the records, the runner and the engine
    /// made is its maker's, before the engine is driven. None where nothing looks.
    /// </summary>
    internal FlowLooks Looks
    {
        get => _looks;
        init
        {
            _looks = value;
            Taken = value.Taken;
            Scheduled = value.Scheduled;
            BeforeTheDriveEnds = value.BeforeTheDriveEnds;
            AsTheDriveBegins = value.AsTheDriveBegins;
            AsTheLoopsWaitTurns = value.AsTheLoopsWaitTurns;
        }
    }

    /// <summary>What looks at the engine, as given (<see cref="Looks"/>).</summary>
    private readonly FlowLooks _looks;

    /// <summary>Says what the schedule did. Always true, so a place that changed the run says it as it says it changed.</summary>
    private bool Turned(FlowTurnKind kind, FlowInstance? instance = null, Scope? scope = null, WorkflowStep? step = null)
    {
        Scheduled?.Invoke(new(kind, scope, step, instance), _scheduleView ??= new(this));
        return true;
    }

    /// <summary>Says what the schedule did where it <paramref name="changed"/> the run, and answers whether it did.</summary>
    private bool Turned(bool changed, FlowTurnKind kind, FlowInstance? instance = null, Scope? scope = null)
        => changed && Turned(kind, instance, scope);

    /// <summary>Says what admission said of every step that waits.</summary>
    private void Walked(QueueWalk walk)
        => Scheduled?.Invoke(
            new(FlowTurnKind.Walked, Walk: Work.Uncounted(() => WholeWalk(walk)).Select(decision => new FlowWalked(decision.Instance, decision.WaitsOn, decision.Instance.Processes, decision.Loose && !IsParked(decision.Instance) && Queued.WantOf(decision.Instance)?.Key is not { ToldPerStep: not null })).ToList()),
            _scheduleView ??= new(this));

    /// <summary>
    /// The run as its schedule reads it, live: what stands in it, and the answers the schedule takes from what is none of
    /// its own rules - what a step claims, what an expression reads, which use governs a step, what an issue's fix holds.
    /// The schedule's own rules are not here: what holds it to them writes them itself.
    /// </summary>
    /// <param name="run">The run.</param>
    internal sealed class ScheduleView(FlowCoordinator run)
    {
        /// <summary>The definition the run holds.</summary>
        public WorkflowDefinition Definition => run._definition;

        /// <summary>The work-item group as the definition declares it, and the check its rounds open from; null for one it declares none of.</summary>
        public (FlowScope.Placed? Group, FlowScope.Placed? OpeningCheck) WorkItems => (run._workGroup, run._openingCheck);

        /// <summary>Every instance the run made, in the order it made them.</summary>
        public IReadOnlyCollection<FlowInstance> Created => run._created;

        /// <summary>What the run keeps of its instances.</summary>
        public FlowRunKept Kept => run._kept;

        /// <summary>Whether something keeps the agents <paramref name="maker"/> made, whatever its own visits do, asked anew of the run as it stands.</summary>
        /// <param name="maker">A declared reasoning step.</param>
        public bool KeepsTheAgentsOf(FlowScope.Placed maker) => run.KeeperOf(maker) is not null;

        /// <summary>Whether the visit after <paramref name="made"/>, still to be drawn, goes on in the agent that one made.</summary>
        /// <param name="made">A visit of a reasoning step.</param>
        public bool GoesOnInItsNextVisit(FlowInstance made) => run.GoesOnInItsNextVisit(made);

        /// <summary>
        /// What the run keeps of where the names its triages give lead to and of where each issue's fix stands
        /// (<see cref="NamedChains"/>), each beside what a reading of the run as it stands makes of it from nothing: the
        /// kept is let go, and each of its answers is made again - they must say the same, or something it read turned and
        /// nothing told it (<see cref="ChainsTurned"/>). What is read again is kept in its place: it says the same. And,
        /// for each step whose issues stop it, which of those may yet be fixed as the run judged them where what each reads
        /// turned (<see cref="UnsettledOf"/>), beside each asked again (<see cref="KeepsItsStep"/>), what the fixes of other
        /// issues do for each issue as kept (<see cref="NamedFixesOf"/>) beside their visits read again, what stands for each
        /// triage's issue as kept (<see cref="IssuesStanding"/>) beside it read anew (<see cref="StandsAs"/>), and the run's counts of
        /// its issues as kept (<see cref="PreExistingCounts"/>) beside every issue counted again: a turn that reaches none of
        /// them shows as a judgment or a count gone stale.
        /// </summary>
        /// <returns>What each answer is of, as the run keeps it, and as it is read again.</returns>
        public List<(string What, string Kept, string Read)> NamedChainsBeside()
        {
            List<(string What, string Kept, string Read)> beside = [];

            if (run._namedChains is null)
            {
                return Judged(beside);
            }

            // As the run would answer now: what reads a triage told as turned is let go before it is asked.
            var kept = run.Chains;

            // Let go here, not through what a turn tells, so a turn that lets nothing go shows as a kept answer gone stale.
            run._namedChains = null;
            var read = run.Chains;

            foreach (var (triage, joining, end, led) in kept.Ends.ToList())
            {
                beside.Add(($"the chain of {(joining ? "joins" : "repeats")} from {triage.Spelling}", end?.Spelling ?? "none", read.EndFrom(triage, joining)?.Spelling ?? "none"));

                if (joining && end is not null)
                {
                    beside.Add(($"where the joins from {triage.Spelling} came to lead there", led.ToString(System.Globalization.CultureInfo.InvariantCulture), read.LedFrom(triage).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }
            }

            foreach (var (triage, standing) in kept.Standings.ToList())
            {
                beside.Add(($"where the fix of {triage.Spelling}'s issue stands", Said(standing), Said(read.StandingOf(triage))));
            }

            return Judged(beside);

            FlowMadeOrder Unsettled(FlowInstance reporter)
            {
                var left = new FlowMadeOrder.Stored();

                foreach (var triage in run._kept.Stopping(reporter).Where(run.KeepsItsStep))
                {
                    left.Put(triage);
                }

                return left;
            }

            // Asked after the kept chains are held to a reading, for a judgment asks the chains and makes them as it does; and
            // judging nothing, so the engine's own judging costs what it costs: one that what turned reaches it judges anew.
            List<(string What, string Kept, string Read)> Judged(List<(string What, string Kept, string Read)> said)
            {
                var turning = new HashSet<FlowInstance>(run.NamedAround(run._stopsTurned), ReferenceEqualityComparer.Instance);

                foreach (var reporter in run._kept.Triages.Select(triage => triage.RaisedBy).OfType<FlowInstance>().Distinct<FlowInstance>(ReferenceEqualityComparer.Instance).ToList())
                {
                    var judged = run._unsettled.GetValueOrDefault(reporter);
                    said.Add((
                        $"the issues that stop {reporter.Spelling} and may yet be fixed",
                        string.Join(", ", run._kept.Stopping(reporter).Where(triage => turning.Contains(triage) ? run.KeepsItsStep(triage) : judged?.Holds(triage) == true).Select(triage => triage.Spelling)),
                        string.Join(", ", run._kept.Stopping(reporter).Where(run.KeepsItsStep).Select(triage => triage.Spelling))));

                    // One an issue of which turned is looked at again before anything follows (RunTheReportersAgain).
                    if (!run._stoppedTurned.Contains(reporter) && !run._kept.Stopping(reporter).Any(turning.Contains))
                    {
                        said.Add(($"what {reporter.Spelling} waits for", reporter.WaitsForIssues ?? string.Empty, run.IssuesWaitedFor(reporter, Unsettled(reporter)) ?? string.Empty));
                    }
                }

                if (turning.Count == 0 && run._stoppedTurned.Count == 0 && run._answersTurned.Count == 0)
                {
                    foreach (var asks in run._kept.Triages.Where(triage => run.OpenAskOf(triage) is not null).ToList())
                    {
                        var waiting = run._kept.Triages.Where(triage => ReferenceEquals(run.AnswerWaitedFor(triage), asks)).Select(triage => triage.RaisedBy!).Distinct<FlowInstance>(ReferenceEqualityComparer.Instance).OrderBy(step => step.MadeAt).ToList();
                        said.Add((
                            $"what stands still for the answer {asks.Spelling} asks for",
                            run.QuestionOf(run.OpenAskOf(asks)!)!.Problem.Split('\n')[^1],
                            FlowQuestion.WhatWaits(waiting.FirstOrDefault()?.Spelling, Math.Max(0, waiting.Count - 1))));
                    }
                }

                var leading = new HashSet<FlowInstance>(run.NamedAround(run._leadsTurned), ReferenceEqualityComparer.Instance);

                foreach (var naming in run._kept.Triages.ToList())
                {
                    said.Add((
                        $"the fix of another's issue {naming.Spelling} leads to",
                        Led(leading.Contains(naming) ? run.LeadOf(naming) : run._namedFixes.Leads.TryGetValue(naming, out var lead) ? lead : null),
                        Led(run.LeadOf(naming))));
                }

                if (leading.Count == 0)
                {
                    // Nothing turned since the fixes named were last read, so what is kept of them is what they do now.
                    var read = run._kept.Triages.ToList().Select(naming => (Naming: naming, Lead: run.LeadOf(naming)))
                        .Where(each => each.Lead is not null)
                        .GroupBy(each => (each.Lead!.Value.Issue, each.Lead!.Value.Source))
                        .Select(fix => fix.OrderBy(each => each.Lead!.Value.From).ThenBy(each => each.Naming.MadeAt).First())
                        .ToLookup(fix => fix.Lead!.Value.Issue, fix => (fix.Naming, Lead: fix.Lead!.Value, Visits: run.RecoveriesOf(fix.Lead!.Value.Source).Where(visit => run.WithKey(visit) > fix.Lead!.Value.From).ToList()));

                    foreach (var issue in run._namedFixes.All.Select(held => held.Key).Concat(read.Select(held => held.Key)).Distinct().ToList())
                    {
                        var held = run._namedFixes.Of(issue);
                        var fixes = read[issue].Select(fix => (fix.Naming, AtWork: fix.Visits.Where(FixAtWork).MinBy(visit => visit.MadeAt), Done: fix.Visits.Where(visit => visit.State == FlowInstanceState.Done).ToList())).ToList();
                        said.Add((
                            $"what the fixes of other issues do for {issue.Title} ({issue.Where})",
                            $"at work [{Spelt(held.AtWork)}], first done [{string.Join(", ", held.FirstDone.Oldest.Select(naming => $"{naming.Spelling} {run._namedFixes.FirstDoneOf(naming).ToString(System.Globalization.CultureInfo.InvariantCulture)}"))}], last done [{Spelt(held.LastDone)}], waiting {held.Waiting.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                            $"at work [{Spelt(fixes.Select(fix => fix.AtWork).OfType<FlowInstance>().OrderBy(visit => visit.MadeAt))}], first done [{string.Join(", ", fixes.Where(fix => fix.Done.Count > 0).Select(fix => (fix.Naming, First: fix.Done.Min(visit => visit.EndedIn))).OrderBy(fix => fix.First).ThenBy(fix => fix.Naming.MadeAt).Select(fix => $"{fix.Naming.Spelling} {fix.First.ToString(System.Globalization.CultureInfo.InvariantCulture)}"))}], last done [{Spelt(fixes.Where(fix => fix.Done.Count > 0).Select(fix => fix.Done.MaxBy(visit => visit.MadeAt)!).OrderBy(visit => visit.MadeAt))}], waiting {read[issue].Count(fix => run._pendingFixes.Holds(fix.Lead.Source)).ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
                    }
                }

                // Judged as the run would answer now, those that turned judged anew, and nothing kept of it.
                var undecided = new HashSet<FlowInstance>(run.NamedAround(run._undecidedTurned), ReferenceEqualityComparer.Instance);
                var triages = run._kept.Triages.ToList();
                said.Add((
                    "the issues undecided or being fixed",
                    string.Join(", ", triages.Where(triage => undecided.Contains(triage) ? run.MayStillFix(triage) : run._undecided.Contains(triage))
                        .Concat(run._undecided.Where(kept => !undecided.Contains(kept)).Except(triages).OrderBy(kept => kept.MadeAt)).Select(kept => kept.Spelling)),
                    string.Join(", ", triages.Where(run.MayStillFix).Select(triage => triage.Spelling))));

                said.AddRange(StandingBeside());
                var whole = run._tally.Select(run.CountedOf).ToList();

                // What the checks would be handed now, as the run counts its issues again - each place what turned reaches,
                // by the one rule of that - in a copy, for a reading keeps nothing.
                var taken = run._taken.Copy();
                var counts = run.PreExistingCounts(reading: taken);
                said.Add((
                    "the issues the recovery takes",
                    string.Join(", ", taken.Now.All),
                    string.Join(", ", whole.Select(one => one.Taken).OfType<string>().Distinct(StringComparer.Ordinal))));
                said.Add((
                    "the run's issues counted listed, fixed, duplicate and unproven",
                    counts?.ToString() ?? "none",
                    run._tally.Count == 0 ? "none" : new WorkflowPreExisting(whole.Count(one => one.Listed), whole.Count(one => one.Fixed), whole.Count(one => one.Duplicate), whole.Count(one => one.Unproven)).ToString()));
                return said;
            }

            static string Spelt(IEnumerable<FlowInstance> visits) => string.Join(", ", visits.Select(visit => visit.Spelling));

            static string Led(NamedLead? lead)
                => lead is { } led ? $"{led.Source.Spelling} for {led.Issue.Title} ({led.Issue.Where}) by {led.Joined?.Spelling ?? "no join"}" : "none";

            static string Said(IssueStanding standing)
                => $"{standing.Fate}, not fixed in {standing.NotFixedIn.ToString(System.Globalization.CultureInfo.InvariantCulture)}, done [{string.Join(", ", standing.Done.Select(visit => visit.Spelling))}], keys {standing.DoneLatest.ToString(System.Globalization.CultureInfo.InvariantCulture)} and {standing.AtWorkEarliest.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }

        /// <summary>What stands for the issue of each triage, as the run keeps it (<see cref="IssuesStanding"/>) and as it is read anew (<see cref="StandsAs"/>): the two are one, whatever turned and whichever session read it.</summary>
        public IEnumerable<(string What, string Kept, string Read)> StandingBeside()
        {
            var stands = run.IssuesStanding;
            var titles = new StandingIssues();

            foreach (var triage in run._kept.Triages)
            {
                run.KeepAsOne(titles, triage);
            }

            return
            [
                .. run._kept.Triages.Select(triage => ($"what stands for the issue of {triage.Spelling}", stands.By(triage)?.Spelling ?? "none", run.StandsAs(triage)?.Spelling ?? "none")),
                .. run._kept.Triages.Where(triage => triage.Issue is not null).Select(triage => ($"the titles of the issue of {triage.Spelling}", stands.TitlesOf(triage.Issue!.Key()), titles.TitlesOf(triage.Issue.Key()))),
            ];
        }

        /// <summary>
        /// The steps whose stopping issues are all settled, one of them fixed, that were not sent back, though the run looked at what
        /// turned: none, for whatever settles an issue has its step looked at (<see cref="RunTheReportersAgain"/>). None is said of
        /// what turned since.
        /// </summary>
        public IReadOnlyList<string> LeftStopped()
        {
            var turning = run.NamedAround(run._stopsTurned).Select(triage => triage.RaisedBy).Concat(run._stoppedTurned).OfType<FlowInstance>().ToHashSet<FlowInstance>(ReferenceEqualityComparer.Instance);

            return
            [
                .. run._kept.Triages.Select(triage => triage.RaisedBy).OfType<FlowInstance>().Distinct<FlowInstance>(ReferenceEqualityComparer.Instance)
                    .Where(reporter => !turning.Contains(reporter) && !run._kept.Stopping(reporter).Any(run.KeepsItsStep) && run.FixedSince(reporter) is not null)
                    .Select(reporter => reporter.Spelling),
            ];
        }

        /// <summary>Each issue the run took as it tells it (<c>{run.preExisting}</c>), in one order.</summary>
        public IReadOnlyList<string> IssuesTold => [.. run._tally.Select(run.Said).OfType<string>().Order(StringComparer.Ordinal)];

        /// <summary>The id the run tells the issue <paramref name="triage"/> took by; null while it took none.</summary>
        public string? ToldBy(FlowInstance triage) => run._tally.PlaceOf(triage) is { } at ? run._tally[at].Id : null;

        /// <summary>Whether an issue the run took is undecided or being fixed (<see cref="IssuesUndecided"/>), every triage judged anew.</summary>
        public bool IssuesUndecidedAnew => run._kept.Triages.Any(run.MayStillFix);

        /// <summary>Whether <paramref name="step"/> starts only once each issue is decided and its fix ended.</summary>
        public bool WaitsForTheIssues(FlowInstance step) => run.WaitsForTheIssues(step);

        /// <summary>The step whose id is <paramref name="id"/>; null where the run holds none.</summary>
        public FlowInstance? At(string id) => run._instances.GetValueOrDefault(id);

        /// <summary>Each question of a person's disagreement that stands open, in the order raised, read of every question the run raised.</summary>
        public IReadOnlyList<string> DisagreementsOpenAnew => [.. run._questions.Where(asked => asked is { Kind: FlowQuestions.Disagreement, State: "open" }).Select(asked => asked.Id)];

        /// <summary>Whether <paramref name="step"/> begins the run's end, which waits for each disagreement to be decided.</summary>
        public bool WaitsForTheDisagreements(FlowInstance step) => run.WaitsForTheDisagreements(step);

        /// <summary>What the engine finds upstream of <paramref name="instance"/>.</summary>
        public IReadOnlyList<FlowInstance> UpstreamOf(FlowInstance instance) => run.UpstreamOf(instance);

        /// <summary>Whether <paramref name="target"/> is upstream of <paramref name="instance"/>, as the rule says it of the two alone.</summary>
        public bool IsUpstream(FlowInstance target, FlowInstance instance) => run.Upstream(target, instance);

        /// <summary>Every scope the run opened, in the order it opened them.</summary>
        public IReadOnlyList<Scope> Scopes => run._scopes;

        /// <summary>
        /// The look the schedule's round makes next after <paramref name="after"/>, in a scope opened before
        /// <paramref name="until"/>, as the round finds it (<see cref="FlowSchedule.Next"/>): what a change of the run since it
        /// was last looked at may have turned - a step of a scope to draw, or the scope's own look where the step is null. Takes
        /// nothing as looked at. Null where none is due.
        /// </summary>
        /// <param name="after">Where the look before it stands; null for the round's first.</param>
        /// <param name="until">How many scopes the run had opened as the round began.</param>
        public (Scope Scope, (int Scope, int Step) Key, WorkflowStep? Step)? NextLook((int Scope, int Step)? after, int until)
            => run._schedule.Next(after, until) is { } look ? (look.Scope, look.Key, look.Step) : null;

        /// <summary>How many walks of the open groups the schedule has begun: the groups a round's walk looks at are those opened before its own began (<see cref="GroupAfter"/>).</summary>
        public int GroupWalks => run._schedule.GroupWalks;

        /// <summary>
        /// The next open group after <paramref name="after"/> that the schedule looks at in the walk of the groups begun after
        /// <paramref name="walks"/> of them, in the order the run made them (<see cref="FlowSchedule.GroupAfter"/>): one a change
        /// may have ended. Takes nothing as looked at. Null where none is.
        /// </summary>
        /// <param name="after">The one before it; null for the walk's first.</param>
        /// <param name="walks">How many walks of the groups had begun before it.</param>
        public FlowInstance? GroupAfter(FlowInstance? after, int walks) => run._schedule.GroupAfter(after, walks);

        /// <summary>
        /// The place the pass under way draws the steps it frees in (<see cref="_drawing"/>): taken at its first draw - a
        /// record's, or its end's - so a step a write of the pass drew stands in it as one its end draws does; null where
        /// the pass has drawn nothing yet.
        /// </summary>
        public long? Drawing => run._drawing?.Place;

        /// <summary>Whether a hard stop was asked: set by whoever asks, on any thread, at any moment of a pass.</summary>
        public bool HardStop => run._hardStop;

        /// <summary>Whether a pause is under way.</summary>
        public bool Pausing => run._pausing;

        /// <summary>Whether a failure is ending the run.</summary>
        public bool Stopping => run._stopping;

        /// <summary>Whether the always phase has begun.</summary>
        public bool AlwaysPhase => run._alwaysPhase;

        /// <summary>Whether something just done changed the run so that what follows is looked at again before anything more starts.</summary>
        public bool AnsweredAtOnce => run._answeredAtOnce;

        /// <summary>The visit that plans the update the run is held for; null where none is under way, and where the step that plans it is still to be raised.</summary>
        public FlowInstance? HeldPlanner => run._heldPlanner;

        /// <summary>The redirects the run owes, in the order they were decided.</summary>
        public IReadOnlyList<Redirect> Redirects => [.. run._redirects.Select(redirect => new Redirect(redirect.Handler, redirect.Asking is not null, redirect.SentBack, redirect.Set, redirect.Frozen, run.LeavesBesides(redirect)))];

        /// <summary>
        /// The askings of the run's advisor under way - neither taken nor let go of, for one let go of holds nothing
        /// (<see cref="_letGo"/>): the step each was asked for, and whether the loop has read its end
        /// (<see cref="Advising.Ended"/>), and whether it waits for room holding nothing of the main tree (<see cref="Advising.LetsFoldsGoOn"/>) - as the engine weighs it, which changes only as the loop reads a message, as a
        /// pass takes an asking or lets it go, and as one begins.
        /// </summary>
        public IReadOnlyList<(FlowInstance? Instance, bool Ended, bool LetsFoldsGoOn)> Advising => [.. run._advising.Select(asked => (asked.Instance, asked.Ended, asked.LetsFoldsGoOn))];

        /// <summary>Whether <paramref name="step"/> takes a seat of the open agents before it starts, of an agent that is paused or for a fix a stopped step waits for, as the engine reads it now.</summary>
        public bool NeedsASeat(FlowInstance step) => run.SeatFor(step, run.IsForAWaitedFixAnew) is not null;

        /// <summary>What <paramref name="step"/>, one that mends a red, waits for another work item to mend, who met what read again of every step the run made; null for none.</summary>
        /// <param name="step">A step not started.</param>
        public string? MenderWaitedForAnew(FlowInstance step) => run.MenderWaitedForAnew(step);

        /// <summary>The triage <paramref name="step"/>, a step of the visit that makes small mends, waits for, whose issue is mended with them; null for none.</summary>
        /// <param name="step">A step not started.</param>
        public FlowInstance? StillToJoin(FlowInstance step) => run.StillToJoin(step);

        /// <summary>What <paramref name="step"/> waits on where it makes a worktree and the disk was read short of room for one; null where it does not, or was not.</summary>
        public string? WaitsForTheDisk(FlowInstance step) => run._diskShort is { } shortOf && run.MakesATree(step) ? shortOf : null;

        /// <summary>The steps whose folds a session before this one was cut off in, in the order they were intended, each by the visit that stands now.</summary>
        public IReadOnlyList<FlowInstance> FoldsPartWay => [.. run._foldsPartWay.Select(run.StandingVisitOf).OfType<FlowInstance>()];

        /// <summary>The steps whose agent is open.</summary>
        public IReadOnlyCollection<FlowInstance> AgentsOpen => run._agentsOpen.Values;

        /// <summary>Every plan update the run took, in the order taken, as the engine holds them.</summary>
        public IReadOnlyList<FlowUpdateEntry> Updates => run._updates.Updates;

        /// <summary>The ids of the plan updates the engine keeps as done, adding an iteration or a round that stands and is not made (what it may take back).</summary>
        public IReadOnlyCollection<string> AddedNotMade => run._addedNotMade;

        /// <summary>Whether the run holds an instance of <paramref name="id"/>: one it made and has not taken back.</summary>
        public bool HoldsInstance(string id) => run._instances.ContainsKey(id);

        /// <summary>The instance of <paramref name="id"/> the run holds; null where it holds none.</summary>
        public FlowInstance? InstanceOf(string id) => run._instances.GetValueOrDefault(id);

        /// <summary>The run's plan updates as their record stands: what the updates put since an earlier one are read of (<see cref="FlowUpdatesFile.PutSince"/>).</summary>
        public FlowUpdatesFile UpdatesFile => run._updates;

        /// <summary>Every update that added the iteration or round <paramref name="id"/> that stands, in the order taken: one look (<see cref="FlowUpdatesFile.Adding"/>).</summary>
        public IReadOnlyList<FlowUpdateEntry> Adding(string id) => run._updates.Adding(id);

        /// <summary>Whether <paramref name="instance"/> itself stands in the run: made, and not taken back - though one drawn again under its id may stand.</summary>
        public bool Stands(FlowInstance instance) => run._instances.TryGetValue(instance.Id, out var held) && ReferenceEquals(held, instance);

        /// <summary>The scopes and the loops the askings of held steps keep what they last read of: never of an instance the run took back, for none of those was asked (<see cref="RedrawWhatTheStopLeft"/>).</summary>
        public (IReadOnlyCollection<Scope> Scopes, IReadOnlyCollection<FlowInstance> Loops) Asked
            => ([.. run._decidedAt.Keys.Concat(run._scopeAsked.Keys)], run._loopAsked.Keys);

        /// <summary>Whether the engine holds <paramref name="agent"/> open, as it keeps that by the agent's name.</summary>
        public bool IsOpen(string agent) => run.IsOpen(agent);

        /// <summary>Whether the engine holds <paramref name="triage"/> among the fixes that wait, as it keeps that by the triage.</summary>
        public bool WaitsToBeFixed(FlowInstance triage) => run._pendingFixes.Holds(triage);

        /// <summary>The triages whose fix waits.</summary>
        public IReadOnlyCollection<FlowInstance> FixesWaiting => run._pendingFixes.All;

        /// <summary>
        /// Whether <paramref name="triage"/>, one whose fix waits, is kept waiting though no turn may free it as it should: its
        /// queue is not to be asked next, and nothing the fix waits for is at work; or it waits on no visit at work - a queue
        /// lost, neither asked nor waiting, among them; or it waits on the visit a triage tells fixes the issue, and on no
        /// triage that tells it.
        /// </summary>
        public bool WaitsForNothing(FlowInstance triage)
        {
            if (run._pendingFixes.IsToBeAsked(triage))
            {
                return false;
            }

            var on = run._pendingFixes.WaitedOnBy(triage).OfType<FlowInstance>().ToList();
            return run.FixWaitsFor(run._pendingFixes.AskedFor(triage)) is not { } wait
                || !on.Any(FixAtWork)
                || wait.Through is not null && on.Contains(wait.Visit) && !on.Any(IsTriage);
        }

        /// <summary>The order the engine gives the next answer, without giving it: one past what it counts.</summary>
        public int NextAnswerOrder => run._answers + 1;

        /// <summary>Every question the run raised, in the order it did.</summary>
        public IReadOnlyList<FlowQuestion> Questions => run._questions;

        /// <summary>The limits of the run's own: reasoning agents, parallel processes, open agents.</summary>
        public (int MaxReasoningAgents, int MaxParallelProcesses, int MaxOpenAgents) Limits
        {
            get
            {
                var limit = run.Limit();
                return (limit.MaxReasoningAgents, limit.MaxParallelProcesses, limit.MaxOpenAgents);
            }
        }

        /// <summary>What each issue being fixed holds.</summary>
        public IReadOnlyList<FlowIssueHold> IssueHolds => run.IssueHolds();

        /// <summary>An instance's id, as a reader is told it.</summary>
        public string Spelt(string id) => run._ids.Spelt(id);

        /// <summary>The next visit of the step <paramref name="name"/> of <paramref name="scope"/>, which is not drawn yet, as a reader is told it.</summary>
        public string SpeltNext(Scope scope, string name) => run._ids.Said(run._ids.Member(scope.Id, name, scope.Visits.GetValueOrDefault(name) + 1));

        /// <summary>What <paramref name="instance"/> claims as it starts.</summary>
        public IReadOnlyList<FlowClaim> ClaimsOf(FlowInstance instance) => run.ClaimsOf(instance);

        /// <summary>The agent's tree an asking of the advisor for <paramref name="instance"/> works in; null for the main tree.</summary>
        public string? AdvisedTreeOf(FlowInstance? instance) => run.AdvisedTreeOf(instance);

        /// <summary>How many processes <paramref name="instance"/> asks for.</summary>
        public int ProcessesAskedBy(FlowInstance instance) => run.ProcessesAskedBy(instance);

        /// <summary>The use that governs <paramref name="key"/> for <paramref name="instance"/>; null where the run's own holds.</summary>
        public FlowGoverning? GoverningOf(FlowInstance instance, FlowUseKey key) => run.GoverningOf(instance, key);

        /// <summary>Whether the check the plan update's <c>then</c> names refuses the plan <paramref name="planner"/> made, in <paramref name="scope"/>.</summary>
        public bool TheThenRefuses(FlowInstance planner, Scope scope) => run.TheThenRefuses(planner, scope);

        /// <summary>Whether what the <c>then</c> of the plan update under way has run again is decided: its entry names it.</summary>
        public bool TheThenIsDecided => run.UnderWayUpdate?.Then is not null;

        /// <summary>Whether what the plan update's <c>then</c> set going in <paramref name="scope"/> on the plan <paramref name="planner"/> made is over.</summary>
        /// <param name="planner">The step that plans the update.</param>
        /// <param name="scope">The scope it plans it in.</param>
        /// <param name="neverPassed">Whether all of it is over but a step the plan never passes.</param>
        public bool TheThenIsOver(FlowInstance planner, Scope scope, out bool neverPassed)
        {
            var over = run.ThenIsOver(planner, scope, out var unpassed);
            neverPassed = unpassed is not null;
            return over;
        }

        /// <summary>Whether a plan update owes <paramref name="loop"/>'s next iteration work.</summary>
        public bool IterationOwed(FlowInstance loop) => run.IterationOwed(loop);

        /// <summary>What <paramref name="expression"/> reads in <paramref name="scope"/>; null where it cannot be read.</summary>
        public bool? Holds(string expression, Scope scope) => run.Holds(expression, scope, out var problem) is var holds && problem is null ? holds : null;
    }

    /// <summary>A redirect the run owes.</summary>
    /// <param name="Handler">The handler whose <c>then</c> sends the run back.</param>
    /// <param name="Asks">Whether it still asks about an open agent.</param>
    /// <param name="SentBack">The step it sends back, whose work in the main tree is taken in first; null where it sends none.</param>
    /// <param name="Set">What it resets: each step, with its scope.</param>
    /// <param name="Frozen">What starts nothing until it is made: by the scope's id, the steps - every one where null.</param>
    /// <param name="Left">What it leaves beside what it resets, raised for the ending of one of those: it waits until none of it runs, too.</param>
    internal readonly record struct Redirect(
        FlowInstance Handler,
        bool Asks,
        FlowInstance? SentBack,
        IReadOnlyList<(Scope Scope, WorkflowStep Declaration)> Set,
        IReadOnlyDictionary<string, HashSet<string>?> Frozen,
        IReadOnlyList<FlowInstance> Left);
}
