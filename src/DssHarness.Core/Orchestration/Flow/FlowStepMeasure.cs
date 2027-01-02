using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What one step instance's work measured, written by the engine as it runs and read by the report: when it was ready,
/// how long it waited and for what, how long it ran, and what each of its attempts used - the model that served it, the
/// tokens of every kind, the dollars at the price of that moment, and the tools it called. Held on the instance's record
/// (<see cref="FlowStepRecord.Measure"/>), one owner, kept across a resume, and null until the engine draws the instance:
/// an instance no pass of the engine's found free holds none. Every change of it is one of this record's own: an attempt's entry
/// opened as the attempt starts (<see cref="Running"/>), each turn charged into it (<see cref="Charged"/>), its ending
/// (<see cref="Ended"/>), and every wait settled where its causes change (<see cref="Waiting"/>) - the totals and the
/// run time those of its entries, which each change moves by what it changed (<see cref="FlowStepEntries"/>).
/// </summary>
/// <param name="ReadyAt">
/// When everything the instance depends on ended and nothing of the run's held it, so it was free to be drawn: the
/// moment the engine's pass that freed it began, every step one pass frees ready at the same moment; null where the
/// engine never drew it.
/// </param>
/// <param name="Waited">
/// How long it waited after it was ready, split by the engine's own causes (<see cref="FlowWaits"/> and the words a
/// record's <c>waitsOn</c> holds): the run's limits and claims, its machine's queue, memory or room, a person's answer.
/// Each entry names its cause and its seconds, exact as the clock gave them, and one cause that waited more than once is
/// one entry, summed. What it waited on before it was ready - the steps it depends on - is theirs, never its own.
/// </param>
/// <param name="Ran">The seconds its attempts' runs took, summed - the time its own work ran, exact as the clock gave it; null where none ended.</param>
/// <param name="Paused">
/// The seconds it stood stopped for the run's own pause - a safe pause, a stop, a crash - waiting on the resume;
/// waits on every other cause are <paramref name="Waited"/>'s, and none is counted twice.
/// </param>
/// <param name="Attempts">One entry per attempt the instance made, in order, each opened as its attempt starts.</param>
/// <param name="Advice">
/// What the advisor spent answering the instance's own questions, summed; null where none was asked of it. It is no
/// attempt's own spend - the advisor works in its own records, beside the step - and the run's total counts it with
/// the attempts'.
/// </param>
/// <param name="Totals">The attempts summed: every token, every dollar, the turns and the uncounted reasons; null where it holds no attempt.</param>
/// <param name="WaitingOn">
/// What the instance waits on now, in the words a record's <c>waitsOn</c> holds; null where it waits on nothing. The
/// open period is kept with <paramref name="WaitingSince"/> so a resume closes it as this session would - a wait on a
/// person that spans two sessions is one wait, whole.
/// </param>
/// <param name="WaitingSince">When the open wait began; null where none is open.</param>
/// <param name="WaitingAhead">
/// Who the open wait stands behind in the machine's queue, as its legs' admissions were last told: each class of the
/// queue with the tenants ahead in it, joined over the period so far. Null where the open wait is on no queue.
/// </param>
public sealed record FlowStepMeasure(
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? ReadyAt = null,
    IReadOnlyList<FlowStepWait>? Waited = null,
    double? Ran = null,
    double? Paused = null,
    IReadOnlyList<FlowStepAttempt>? Attempts = null,
    FlowStepAdvice? Advice = null,
    FlowStepTotals? Totals = null,
    IReadOnlyList<string>? WaitingOn = null,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? WaitingSince = null,
    IReadOnlyList<QueueAhead>? WaitingAhead = null)
{
    /// <summary>
    /// How many times its machine held its attempts back or let them start again (<see cref="FlowStepHold"/>); null for none.
    /// What places each hold the run's log says alone after the record it follows (<see cref="FlowStepHold.N"/>), and tells a
    /// resume which of them a step's own record, which no hold rewrites, holds already.
    /// </summary>
    public int? Holds { get; init; }

    /// <summary>What is wrong with this measure; null when nothing is.</summary>
    public string? Problem()
        => Holds is < 0 ? $"it counts {Holds?.ToString(CultureInfo.InvariantCulture)} holds"
            : Attempts?.Select(attempt => attempt.Problem()).FirstOrDefault(problem => problem is not null) is { } attempt ? attempt
            : Attempts is { } numbered && numbered.Select(entry => entry.N).Distinct().Count() != numbered.Count ? "it holds one attempt's entry twice"
            : Waited?.Select(wait => wait.Problem()).FirstOrDefault(problem => problem is not null) is { } wait ? wait
            : Waited is { } causes && causes.Select(entry => entry.Cause).Distinct(StringComparer.Ordinal).Count() != causes.Count ? "it holds one cause's wait twice"
            : Attempts is { Count: > 0 } && Totals is null ? "it holds attempts and no totals"
            : Attempts is { Count: > 0 } && !double.IsFinite(Entries().Totals.Usd ?? 0) ? "its attempts' dollars sum past the largest number a record holds"
            : WaitingSince is null != (WaitingOn is null || WaitingOn.Count == 0) ? "an open wait without its time, or a time without its wait"
            : Ran is < 0 ? $"it ran {Ran?.ToString("0.0", CultureInfo.InvariantCulture)} seconds"
            : Paused is < 0 ? $"it stood paused {Paused?.ToString("0.0", CultureInfo.InvariantCulture)} seconds"
            : Advice?.Problem() is { } advice ? $"its advice: {advice}"
            : null;

    /// <summary>
    /// The spend this measure holds - its attempts' and its advice's - as the run's total counts it: the attempts' as their
    /// entries sum them (<see cref="FlowStepEntries"/>), exactly, the one rule its totals are read by too, so the run's
    /// dollars - a session's charges and a resume's sum alike - are the sum of its steps' to the bit.
    /// </summary>
    [JsonIgnore]
    public (FlowDollars Dollars, long Tokens) Spent
    {
        get
        {
            var attempts = Entries();
            var totals = attempts.Totals;
            var dollars = new FlowDollars(attempts.Usd, totals.Uncounted);
            var tokens = totals.Tokens?.AllTokens ?? 0;

            if (Advice is { } advice)
            {
                dollars = dollars.Plus(new FlowDollars(advice.Usd ?? 0, advice.Uncounted));
                tokens += advice.Tokens ?? 0;
            }

            return (dollars, tokens);
        }
    }

    /// <summary>
    /// This measure with its open wait brought to <paramref name="on"/> at <paramref name="at"/>: the period that was
    /// open, where the causes changed, is closed into <see cref="Waited"/> by its causes - or into <see cref="Paused"/>
    /// where the cause was the resume - and the new period opens where there is one to open. Where the wait is on the
    /// machine's queue, <paramref name="ahead"/> - who stands behind it there - is joined into what the open period has
    /// already seen, and folded into the queue's entry as the period closes, so a wait behind another repository's units
    /// says whose they were. The engine settles this at every place it writes what an instance waits on, so the causes
    /// are always the record's own words, and an unchanged set of causes keeps the period open as it was. Seconds are
    /// kept exact as the clock gave them, so a wait split at every change sums to the whole of it.
    /// </summary>
    /// <param name="on">What the instance waits on now; empty where it waits on nothing.</param>
    /// <param name="at">Now, as the engine's clock says it.</param>
    /// <param name="ahead">Who stands ahead in the machine's queue, where the wait is on it; null where it is not said.</param>
    public FlowStepMeasure Waiting(IReadOnlyList<string> on, DateTimeOffset at, IReadOnlyList<QueueAhead>? ahead = null)
        => WaitingClosed(on, at, ahead, Closing(on, at));

    /// <summary>
    /// The seconds of the open wait that bringing it to <paramref name="on"/> at <paramref name="at"/> closes
    /// (<see cref="Waiting"/>), exact as the clock gave
    /// them; null where it closes none - the causes are the same, none is open, or no time passed.
    /// </summary>
    /// <param name="on">What the instance waits on now.</param>
    /// <param name="at">Now, as the engine's clock says it.</param>
    internal double? Closing(IReadOnlyList<string> on, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(on);

        return WaitingOn is { Count: > 0 } causes && !causes.SequenceEqual(on, StringComparer.Ordinal) && WaitingSince is { } since && at > since
            ? (at - since).TotalSeconds
            : null;
    }

    /// <summary>
    /// As <see cref="Waiting"/>, the period that closes
    /// <paramref name="closed"/> seconds long (<see cref="Closing"/>): what a reader of a hold the run's log says alone folds by
    /// (<see cref="FlowStepHold"/>), whose record says the open period's start to the second only.
    /// </summary>
    internal FlowStepMeasure WaitingClosed(IReadOnlyList<string> on, DateTimeOffset at, IReadOnlyList<QueueAhead>? ahead, double? closed)
    {
        ArgumentNullException.ThrowIfNull(on);

        if (WaitingOn is not null && WaitingOn.SequenceEqual(on, StringComparer.Ordinal))
        {
            return this with { WaitingAhead = Joined(WaitingAhead, ahead) };
        }

        var waited = Waited;
        var paused = Paused;

        if (WaitingOn is { Count: > 0 } causes && closed is { } seconds)
        {
            // The closed period's seconds folded into its causes - each merged with its own earlier periods, so a cause
            // that waited twice is one entry - and the machine's queue's entry with who the period waited behind.
            foreach (var cause in causes)
            {
                if (cause == FlowWaits.Resume)
                {
                    paused = (paused ?? 0) + seconds;
                    continue;
                }

                var held = waited?.FirstOrDefault(wait => wait.Cause == cause);

                waited = held is { } wait
                    ? [.. waited!.Select(other => ReferenceEquals(other, wait) ? wait with { Seconds = wait.Seconds + seconds, Ahead = Joined(wait.Ahead, WaitingAhead) } : other)]
                    : [.. waited ?? [], new FlowStepWait(cause, seconds, cause == FlowWaits.MachineQueue ? WaitingAhead : null)];
            }
        }

        var open = on.Contains(FlowWaits.MachineQueue) ? ahead : null;

        return this with
        {
            Waited = waited,
            Paused = paused,
            WaitingOn = on.Count > 0 ? on : null,
            WaitingSince = on.Count > 0 ? at : null,
            WaitingAhead = open is { Count: > 0 } ? open : null,
        };
    }

    /// <summary>
    /// This measure with every wait <paramref name="other"/> says in the place of its own - when the instance was ready, what
    /// it waited on and how long, how long it stood paused, and the wait open now - its attempts and what was spent as they are.
    /// </summary>
    /// <param name="other">The same instance's measure, whose waits are the newer.</param>
    public FlowStepMeasure WaitedAs(FlowStepMeasure other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return this with
        {
            ReadyAt = other.ReadyAt,
            Waited = other.Waited,
            Paused = other.Paused,
            WaitingOn = other.WaitingOn,
            WaitingSince = other.WaitingSince,
            WaitingAhead = other.WaitingAhead,
        };
    }

    /// <summary>
    /// Two standings in the machine's queue as one, each class once; null where neither stands anywhere. What was kept itself
    /// where nothing told adds to it, so a wait that did not change leaves the measure equal to what it was.
    /// </summary>
    private static IReadOnlyList<QueueAhead>? Joined(IReadOnlyList<QueueAhead>? kept, IReadOnlyList<QueueAhead>? told)
        => QueueAhead.Joined([.. kept ?? [], .. told ?? []]) is not { Count: > 0 } joined ? null
            : kept is not null && joined.SequenceEqual(kept) ? kept
            : joined;

    /// <summary>
    /// This measure with attempt <paramref name="attempt"/> running from <paramref name="at"/>: its entry opened, or -
    /// where the attempt goes on after an answer let it, the same attempt it was - a new run of it opened on its entry,
    /// how its last run ended cleared, for it has not ended yet. The one place an attempt's entry is made, so every turn
    /// it spends from here on is charged into it.
    /// </summary>
    /// <param name="attempt">The attempt, from 1.</param>
    /// <param name="at">When it starts, as the engine's clock says it.</param>
    public FlowStepMeasure Running(int attempt, DateTimeOffset at)
        => With(attempt, entry => entry with
        {
            StartedAt = entry.StartedAt ?? at,
            FinishedAt = null,
            Outcome = null,
            Exit = null,
            Error = null,
            Cause = null,
            Exception = null,
            Runs = entry.IsRunning ? entry.Runs : FlowStepRuns.Of(entry.Runs, entry.Ran).Opened(at),
        });

    /// <summary>
    /// This measure with one turn of attempt <paramref name="attempt"/> charged into its entry - the one place a turn is
    /// counted in a step's measure, the run's own total charged with the same turn beside it. A turn of an attempt that
    /// is over still reaches that attempt's own entry, for no attempt's spend is another's.
    /// </summary>
    /// <param name="attempt">The attempt the turn belongs to.</param>
    /// <param name="turn">The turn's spend.</param>
    /// <remarks>
    /// A turn is charged for what it costs alone, never for how many attempts the step made: its entry is found by its
    /// number and replaced where the entries are held, the others shared as they stand, and the totals move by what that
    /// one entry changed (<see cref="FlowStepEntries"/>) - so a step's charging is linear in its turns, as every other change
    /// of its measure is in what it changes.
    /// </remarks>
    /// <exception cref="Results.HarnessException">
    /// Where the turn's dollars, the attempt's, its model's part or the step's totals with it pass the largest double
    /// (<see cref="AgentPrices.Counted"/>): refused naming the prices the turn was counted at, nothing charged.
    /// </exception>
    public FlowStepMeasure Charged(int attempt, FlowTurnSpend turn)
    {
        ArgumentNullException.ThrowIfNull(turn);

        var charged = With(attempt, entry => entry.Charged(turn));
        _ = AgentPrices.Counted(charged.Totals?.Usd ?? 0, "what the step's attempts spent", turn.PricedAt);
        return charged;
    }

    /// <summary>
    /// This measure with attempt <paramref name="attempt"/>'s open run closed at <paramref name="at"/> and its entry
    /// refined by <paramref name="ending"/> - how it ended and the account its runner gave of it - every member the
    /// ending does not name left as the entry held it: its spend above all, which only its turns charge. Its
    /// <see cref="FlowStepAttempt.FinishedAt"/> is when its work last stopped: an ending given after it stopped - an
    /// answer that fails an attempt that asked, a stop of one a crash cut off - keeps that time.
    /// </summary>
    /// <param name="attempt">The attempt that ended, or whose run stopped.</param>
    /// <param name="at">When it ended, as the engine's clock says it.</param>
    /// <param name="ending">The ending, applied to the entry once its run is closed.</param>
    public FlowStepMeasure Ended(int attempt, DateTimeOffset at, Func<FlowStepAttempt, FlowStepAttempt> ending)
    {
        ArgumentNullException.ThrowIfNull(ending);

        return With(attempt, entry => ending(entry.Stopped(at)) with
        {
            FinishedAt = entry.IsRunning || entry.Runs is not { Count: > 0 } ? at : entry.Runs[^1].FinishedAt ?? at,
        });
    }

    /// <summary>
    /// This measure with every attempt before <paramref name="attempt"/> that says no outcome ended, stopped; this one where
    /// each says its own. Such an attempt is over, for the step went on to a later one, and its record never said how: an
    /// earlier release ended the entry of no attempt a handoff stopped. Nor did it say when, so its open run ends where it
    /// began - a time nobody took is never made up - and its entry says so. What each spent stands as it was charged.
    /// </summary>
    /// <param name="attempt">The attempt the step is on.</param>
    public FlowStepMeasure EndedBefore(int attempt)
    {
        return Attempts?.Any(LeftOpen) == true ? Holding(FlowStepEntries.Of(Attempts.Select(entry => LeftOpen(entry) ? Closed(entry) : entry))) : this;

        bool LeftOpen(FlowStepAttempt entry) => entry.N < attempt && entry.Outcome is null;

        static FlowStepAttempt Closed(FlowStepAttempt entry)
        {
            var at = entry.Runs is { Count: > 0 } runs ? runs[^1].FinishedAt ?? runs[^1].StartedAt : entry.StartedAt;

            return (at is { } ended ? entry.Stopped(ended) : entry) with
            {
                FinishedAt = at,
                Outcome = nameof(FlowInstanceState.Stopped),
                Error = "it is over, and neither how nor when it ended was recorded",
            };
        }
    }

    /// <summary>
    /// This measure with attempt <paramref name="attempt"/>'s open run closed at <paramref name="at"/> - while its
    /// machine holds its work back, which is a wait and not its run - or a run opened at <paramref name="at"/> where none
    /// is open, as its machine lets its work start again: the run time is the time its work ran, the wait the
    /// time its machine kept it.
    /// </summary>
    /// <param name="attempt">The attempt in flight.</param>
    /// <param name="held">Whether its machine holds its work back now.</param>
    /// <param name="at">Now, as the engine's clock says it.</param>
    /// <param name="ran">
    /// The seconds the run it closes took, as the engine counted them as it closed it (<see cref="FlowStepHold.Ran"/>); null to
    /// count them from the run's times.
    /// </param>
    public FlowStepMeasure Held(int attempt, bool held, DateTimeOffset at, double? ran = null)
        => With(attempt, entry => held
            ? entry.Stopped(at, ran)
            : entry.IsRunning ? entry : entry with { Runs = FlowStepRuns.Of(entry.Runs, entry.Ran).Opened(at) });

    /// <summary>
    /// This measure with the question <paramref name="question"/> written onto attempt <paramref name="attempt"/>'s entry
    /// as the one raised while it was the step's own: kept there after the question is answered, so what each attempt's
    /// ending asked is the attempt's own, never the step's newest question.
    /// </summary>
    /// <param name="attempt">The attempt that was the step's own when the question was raised.</param>
    /// <param name="question">The question's id.</param>
    public FlowStepMeasure Asked(int attempt, string question)
        => With(attempt, entry => entry with { Question = question });

    /// <summary>
    /// This measure with attempt <paramref name="attempt"/> ended by the question <paramref name="question"/> it asked, its
    /// record saying it running still, for the process ended between the two: its run closed as it asked, its entry standing
    /// paused on that question, and what it spent past its record owed still (<see cref="FlowStepAttempt.SpendOwed"/>); this
    /// one where its entry says how it ended already.
    /// </summary>
    /// <param name="attempt">The attempt the step is on.</param>
    /// <param name="question">The question's id.</param>
    /// <param name="at">When it was asked.</param>
    public FlowStepMeasure AskedUnsaid(int attempt, string question, DateTimeOffset at)
        => EntryOf(attempt) is { Outcome: null, IsRunning: true }
            ? Ended(attempt, at, entry => entry with { Outcome = nameof(FlowInstanceState.Paused), Question = question, SpendOwed = true })
            : this;

    /// <summary>
    /// Whether the record this measure is of, which says attempt <paramref name="attempt"/> running, was written before the
    /// question <paramref name="question"/> that attempt ended by asking, and never since: its entry stands paused on that
    /// question - written just before it - or runs still, the question asked in its last run and named by no attempt, as a
    /// record written since would name it.
    /// </summary>
    /// <param name="attempt">The attempt the record stands on.</param>
    /// <param name="question">The question's id.</param>
    /// <param name="raisedAt">When it was asked.</param>
    public bool IsBeforeItAsked(int attempt, string question, DateTimeOffset raisedAt)
        => EntryOf(attempt) is { } entry
            && (entry.Outcome == nameof(FlowInstanceState.Paused)
                ? entry.Question == question
                : entry is { Outcome: null, IsRunning: true } && raisedAt >= entry.Runs![^1].StartedAt && !Attempts!.Any(each => each.Question == question));

    /// <summary>
    /// This measure with what attempt <paramref name="attempt"/> spends from now on owed (<see cref="FlowStepAttempt.SpendOwed"/>):
    /// its runner did not end within the drain's bound of its stop, and may outlive the session, which alone is told its turns.
    /// </summary>
    /// <param name="attempt">The attempt, which has an entry.</param>
    public FlowStepMeasure SpendStillOwed(int attempt) => With(attempt, static entry => entry with { SpendOwed = true });

    /// <summary>This measure with attempt <paramref name="attempt"/>'s spend owed no more (<see cref="FlowStepAttempt.SpendOwed"/>), its entry given what its stream says of it.</summary>
    /// <param name="attempt">The attempt.</param>
    /// <param name="accounted">Gives the entry its account.</param>
    public FlowStepMeasure SpendCharged(int attempt, Func<FlowStepAttempt, FlowStepAttempt> accounted)
    {
        ArgumentNullException.ThrowIfNull(accounted);
        return With(attempt, entry => accounted(entry) with { SpendOwed = null });
    }

    /// <summary>
    /// This measure with <paramref name="why"/> - what attempt <paramref name="attempt"/> answered that is kept nowhere,
    /// or, where its runner did not end within the drain's bound of a stop or of its time limit, what its answer would
    /// keep (<see cref="FlowStepRun.AnswerKeeps"/>), for no answer came, and why - written onto its entry
    /// (<see cref="FlowStepAttempt.KeptNowhere"/>), after what an earlier answer of the same attempt said there: the
    /// attempt's own, never another attempt's, so no retry says it in its place.
    /// </summary>
    /// <param name="attempt">The attempt whose answer it is, or would be.</param>
    /// <param name="why">What is kept nowhere, and why.</param>
    public FlowStepMeasure KeptNowhere(int attempt, string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return With(attempt, entry => entry with { KeptNowhere = entry.KeptNowhere is { } said ? $"{ReportText.Clause(said)}; {why}" : why });
    }

    /// <summary>
    /// This measure with the first problem of each red entry of the output attempt <paramref name="attempt"/> gave its step
    /// whose digest holds one, each with which entry it is of (<see cref="FlowStepAttempt.RedFirsts"/>); as it is where the
    /// output holds no red entry.
    /// </summary>
    /// <param name="attempt">The attempt whose output the step took.</param>
    /// <param name="digests">The digest of each red entry, null for one none was read of (<see cref="FlowStepResult.RedDigests"/>).</param>
    public FlowStepMeasure Red(int attempt, IReadOnlyList<Results.ResultDigest?> digests)
    {
        ArgumentNullException.ThrowIfNull(digests);

        return digests.Count == 0 ? this : With(attempt, entry => entry with
        {
            RedFirsts = [.. digests.SelectMany((digest, at) => digest?.FirstSaid() is { } said ? [new FlowStepRedFirst(at, said)] : Array.Empty<FlowStepRedFirst>())],
        });
    }

    /// <summary>
    /// The first problem of each red entry of the output its step holds that has one, in the output's order: those of the
    /// last attempt that gave the step an output with a red entry (<see cref="FlowStepAttempt.RedFirsts"/>). Null where none did.
    /// The entries keep which is that attempt (<see cref="FlowStepEntries.RedFirsts"/>), so it is read at the cost of one entry.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<FlowStepRedFirst>? RedFirsts => Attempts is null ? null : Entries().RedFirsts;

    /// <summary>
    /// How many of the attempts put right what kept the step from its verdict (<see cref="FlowStepAttempt.Again"/>), none of
    /// the step's tries: the count its entries keep (<see cref="FlowStepEntries.PutRight"/>), read at each ending of the step
    /// at no attempt's cost.
    /// </summary>
    [JsonIgnore]
    public int PutRight => Attempts is null ? 0 : Entries().PutRight;

    /// <summary>
    /// This measure with the backoff the engine waits before attempt <paramref name="attempt"/> runs again written onto
    /// its entry: the wait is the failed attempt's own, what its ending cost the run in time before the next began.
    /// </summary>
    /// <param name="attempt">The attempt that will run again.</param>
    /// <param name="seconds">The backoff, in seconds.</param>
    public FlowStepMeasure RetryingIn(int attempt, double seconds)
        => With(attempt, entry => entry with { RetryAfter = seconds });

    /// <summary>This measure with attempt <paramref name="attempt"/> going on itself, no launch of it begun since the answer that let it (<see cref="FlowStepAttempt.GoesOn"/>).</summary>
    /// <param name="attempt">The attempt.</param>
    public FlowStepMeasure GoingOn(int attempt)
        => With(attempt, entry => entry with { Again = FlowStepAttempt.GoesOn });

    /// <summary>
    /// This measure with attempt <paramref name="next"/> going on in the place of attempt <paramref name="ended"/>, which ended
    /// with no launch begun since the answer that let it go on (<see cref="FlowStepAttempt.GoesOn"/>): the answer and the
    /// conversation it goes on with, paid for, are the next one's (<see cref="FlowStepAttempt.GoesOnFrom"/>), and how often the
    /// machine did not answer is counted anew.
    /// </summary>
    /// <param name="ended">The attempt that ended.</param>
    /// <param name="next">The step's next attempt.</param>
    public FlowStepMeasure TakesUp(int ended, int next)
    {
        var from = EntryOf(ended)?.GoesOnFrom ?? ended;

        return With(ended, entry => entry.Launched()).With(next, entry => entry with { Again = FlowStepAttempt.GoesOn, GoesOnFrom = from });
    }

    /// <summary>
    /// This measure with attempt <paramref name="attempt"/> going on itself once <paramref name="seconds"/> have passed
    /// (<see cref="FlowStepAttempt.GoesOn"/>): one more time the machine did not answer it.
    /// </summary>
    /// <param name="attempt">The attempt.</param>
    /// <param name="seconds">The wait, in seconds.</param>
    public FlowStepMeasure GoingOnIn(int attempt, double seconds)
        => With(attempt, entry => entry with { Again = FlowStepAttempt.GoesOn, RetryAfter = seconds, Unanswered = (entry.Unanswered ?? 0) + 1 });

    /// <summary>This measure with what the attempt after <paramref name="attempt"/> does (<see cref="FlowStepAttempt.Again"/>) written onto its entry.</summary>
    /// <param name="attempt">The attempt that put right what kept the step from its verdict.</param>
    /// <param name="writes">Whether the next one writes into config.json.</param>
    public FlowStepMeasure Again(int attempt, bool writes)
        => With(attempt, entry => entry with { Again = writes ? FlowStepAttempt.Writes : FlowStepAttempt.RunsAgain });

    /// <summary>
    /// This measure with <paramref name="advice"/>'s spend added to its advice: the advisor's tokens and dollars are
    /// the run's, charged with the attempt's own at the one place a token is counted, and kept here beside them.
    /// </summary>
    /// <param name="advice">What one asking of the advisor spent, as its answer carried it.</param>
    /// <param name="agent">The agent whose tree the asking worked in; null where it worked in none.</param>
    /// <remarks>
    /// An asking kept in a numbered directory is marked charged here (<see cref="FlowStepAdvice.Charged"/>), in the one record
    /// that holds its spend, so whatever write holds the one holds the other; one marked already changes nothing.
    /// The advice's dollars are the exact sum of every asking's, rounded once (<see cref="ExactCarry"/>), never a running sum
    /// of doubles; a sum past the largest double is refused naming the advisor's model
    /// (<see cref="AgentPrices.Counted"/>), nothing charged.
    /// </remarks>
    public FlowStepMeasure Advised(FlowAdvice advice, string? agent = null)
    {
        ArgumentNullException.ThrowIfNull(advice);

        var number = FlowAdvicesLeft.NumberOf(advice.Directory);

        if (number is { } known
            ? FlowAdvicesCharged.Hold(Advice?.Charged, known, agent)
            : advice.Tokens is null && advice.Usd is null && advice.Uncounted is null)
        {
            return this;
        }

        var charged = number is { } one ? FlowAdvicesCharged.With(Advice?.Charged, one, agent) : Advice?.Charged;

        if (Advice is not { } held)
        {
            return this with { Advice = new FlowStepAdvice(advice.Model, advice.Tokens, advice.Usd, advice.Uncounted, charged) };
        }

        var sum = held.UsdCarried.Behind(held.Usd) + ExactSum.Of(advice.Usd);
        double? usd = held.Usd is null && advice.Usd is null ? null : AgentPrices.Counted(sum.Rounded, "what the advisor spent on the step's questions", () => AgentPrices.PricedAt(null, advice.Model ?? held.Model, []));

        return this with
        {
            Advice = held with
            {
                Model = held.Model ?? advice.Model,
                Tokens = held.Tokens is null && advice.Tokens is null ? null : (held.Tokens ?? 0) + (advice.Tokens ?? 0),
                Usd = usd,
                Uncounted = held.Uncounted ?? advice.Uncounted,
                Charged = charged,
                UsdCarried = ExactCarry.Of(sum),
            },
        };
    }

    /// <summary>
    /// This measure with its totals and run time those of its entries (<see cref="FlowStepEntries"/>), whatever the record it
    /// was read from said of them - one an earlier release wrote summing its dollars as doubles among them - so a resumed
    /// step's totals are always its entries', as every change this build makes keeps them; this one where it holds no attempt.
    /// </summary>
    internal FlowStepMeasure HeldByItsEntries() => Attempts is { Count: > 0 } ? Holding(Entries()) : this;

    /// <summary>
    /// The entry of attempt <paramref name="attempt"/>; null where this measure holds none: found by its number - the last
    /// first, for the attempt a step is on is its last (<see cref="FlowStepEntries.IndexOf"/>) - never by a walk of the
    /// entries, so a step on its n-th attempt finds its entry at the cost of one, and n retries are linear in n.
    /// </summary>
    /// <param name="attempt">The attempt, from 1.</param>
    public FlowStepAttempt? EntryOf(int attempt)
    {
        if (Attempts is not { Count: > 0 })
        {
            return null;
        }

        var entries = Entries();
        var at = entries.IndexOf(attempt);
        return at >= 0 ? entries[at] : null;
    }

    /// <summary>
    /// This measure with attempt <paramref name="attempt"/>'s entry changed by <paramref name="change"/> - made where
    /// it holds none yet - and its totals and run time moved by what that entry changed.
    /// </summary>
    private FlowStepMeasure With(int attempt, Func<FlowStepAttempt, FlowStepAttempt> change)
    {
        var attempts = Entries();
        var at = attempts.IndexOf(attempt);

        return Holding(at >= 0 ? attempts.Replaced(at, change(attempts[at])) : attempts.Added(change(new FlowStepAttempt(attempt))));
    }

    /// <summary>
    /// The entries as a change replaces one of them, the others shared as they stand: those this build's changes made, as
    /// they are, and those a read gave, held so once.
    /// </summary>
    private FlowStepEntries Entries() => Attempts as FlowStepEntries ?? FlowStepEntries.Of(Attempts ?? []);

    /// <summary>This measure with <paramref name="attempts"/> as its entries, and their totals and run time, which they keep.</summary>
    /// <param name="attempts">The entries, in the order of their numbers.</param>
    private FlowStepMeasure Holding(FlowStepEntries attempts)
        => this with
        {
            Attempts = attempts,
            Totals = attempts.Totals,
            Ran = attempts.Ran,
        };
}

/// <summary>
/// A measure's entries as its changes hold them - the one owner of a step's totals and run time: in the order of their
/// numbers, a change replacing one entry or adding one and sharing the others as they stand, and what they sum to kept with
/// them and moved by what the one entry changed - every token, the dollars exactly (<see cref="ExactSum"/>), the attempts
/// that give a reason for what they could not count, the turns, and the seconds their runs took exactly - so no change of a
/// step's measure, a turn's charge or a run held or let go, reads the other entries, and its totals are always theirs. A
/// list of attempts a record read gives is put in the order of their numbers and summed once, by the first change of its
/// measure. Each entry summed is a step of the work counted (<see cref="Work.Step"/>), and so is each entry read, by its
/// place or in turn, wherever it is read (<see cref="Work.Looked{T}"/>): a walk of the entries a change makes is counted as
/// the work it is.
/// </summary>
internal sealed class FlowStepEntries : IReadOnlyList<FlowStepAttempt>
{
    /// <summary>The order of a measure's entries: by their numbers.</summary>
    private static readonly IComparer<FlowStepAttempt> ByNumber = Comparer<FlowStepAttempt>.Create((one, other) => one.N.CompareTo(other.N));

    private readonly ImmutableList<FlowStepAttempt> _entries;

    private readonly Sums _sums;

    /// <summary>The entries as a reader reads them: each read a step of the work counted.</summary>
    private readonly IReadOnlyList<FlowStepAttempt> _looked;

    private FlowStepEntries(ImmutableList<FlowStepAttempt> entries, Sums sums)
    {
        _entries = entries;
        _sums = sums;
        _looked = Work.Looked(entries);
    }

    /// <summary>The entries' dollars summed exactly: what <see cref="Totals"/> rounds once, and the run's spend adds exactly (<see cref="FlowStepMeasure.Spent"/>).</summary>
    public ExactSum Usd => _sums.Usd;

    /// <summary>
    /// The entries summed: every token, every dollar - rounded once from their exact sum - the first reason an entry gives
    /// for what it could not count, in the order of their numbers, and the turns; each member null where no entry holds any of it.
    /// </summary>
    public FlowStepTotals Totals
        => new(
            _sums.WithTokens > 0 ? _sums.Tokens : null,
            _sums.WithUsd > 0 ? _sums.Usd.Rounded : null,
            _sums.Uncounted.IsEmpty ? null : _entries[IndexOf(_sums.Uncounted.Min)].Uncounted,
            _sums.Turns > 0 ? _sums.Turns : null);

    /// <summary>The seconds the entries' runs took, summed exactly and rounded once; null where no run of any ended.</summary>
    public double? Ran => _sums.WithRan > 0 ? _sums.Ran.Rounded : null;

    /// <summary>
    /// The first problems of the red entries of the highest attempt that holds them (<see cref="FlowStepAttempt.RedFirsts"/>),
    /// read at the cost of that one entry - the sums keep which attempts hold them, as they keep those that give a reason for
    /// what they could not count; null where none does.
    /// </summary>
    public IReadOnlyList<FlowStepRedFirst>? RedFirsts => _sums.RedFirsts.IsEmpty ? null : this[IndexOf(_sums.RedFirsts.Max)].RedFirsts;

    /// <summary>How many entries put right what kept their step from its verdict (<see cref="FlowStepAttempt.Again"/>).</summary>
    public int PutRight => _sums.PutRight;

    /// <inheritdoc/>
    public int Count => _entries.Count;

    /// <inheritdoc/>
    public FlowStepAttempt this[int index] => _looked[index];

    /// <summary>
    /// <paramref name="attempts"/> held as a measure's changes hold them: in the order of their numbers, and summed once;
    /// the same entries where they are held so already.
    /// </summary>
    /// <param name="attempts">The entries, in any order.</param>
    public static FlowStepEntries Of(IEnumerable<FlowStepAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);

        if (attempts is FlowStepEntries held)
        {
            return held;
        }

        var entries = ImmutableList.CreateRange(attempts.Select(Held).OrderBy(entry => entry.N));
        return new(entries, entries.Aggregate(Sums.None, (sums, entry) => sums.With(entry)));
    }

    /// <summary>Where attempt <paramref name="attempt"/>'s entry stands; -1 where it has none: the last first, for the attempt a step is on is its last, then by its number.</summary>
    /// <param name="attempt">The attempt, from 1.</param>
    public int IndexOf(int attempt)
    {
        if (_entries.Count > 0 && _entries[^1].N == attempt)
        {
            return _entries.Count - 1;
        }

        var at = _entries.BinarySearch(new FlowStepAttempt(attempt), ByNumber);
        return at >= 0 ? at : -1;
    }

    /// <summary>These entries with the one at <paramref name="at"/> replaced by <paramref name="entry"/>, the same attempt's, their sums moved by what it changed.</summary>
    /// <param name="at">Where the entry stands.</param>
    /// <param name="entry">What it is now.</param>
    public FlowStepEntries Replaced(int at, FlowStepAttempt entry)
    {
        var held = Held(entry);
        return new(_entries.SetItem(at, held), _sums.Without(_entries[at]).With(held));
    }

    /// <summary>These entries with <paramref name="entry"/>, an attempt they hold none of, placed by its number, their sums moved by it.</summary>
    /// <param name="entry">The new entry.</param>
    public FlowStepEntries Added(FlowStepAttempt entry)
    {
        var held = Held(entry);
        var at = _entries.BinarySearch(held, ByNumber);
        return new(_entries.Insert(at >= 0 ? at : ~at, held), _sums.With(held));
    }

    /// <inheritdoc/>
    public IEnumerator<FlowStepAttempt> GetEnumerator() => _looked.GetEnumerator();

    /// <inheritdoc/>
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary><paramref name="entry"/> with its runs held as a change holds them (<see cref="FlowStepRuns"/>), so its run time is read without its runs.</summary>
    /// <param name="entry">The entry.</param>
    private static FlowStepAttempt Held(FlowStepAttempt entry)
        => entry.Runs is null or FlowStepRuns ? entry : entry with { Runs = FlowStepRuns.Of(entry.Runs, entry.Ran) };

    /// <summary>
    /// What a measure's entries sum to: every token and how many entries hold tokens, the dollars exactly and how many
    /// entries hold dollars, the numbers of the entries that give a reason for what they could not count, the turns, the
    /// seconds of their runs exactly with how many entries have a run that ended, the numbers of the entries that hold
    /// the first problems of their output's red entries, and how many put right what kept their step from its verdict -
    /// moved by one entry at a time.
    /// </summary>
    private readonly record struct Sums(
        AgentUsage Tokens,
        int WithTokens,
        ExactSum Usd,
        int WithUsd,
        ImmutableSortedSet<int> Uncounted,
        int Turns,
        ExactSum Ran,
        int WithRan,
        ImmutableSortedSet<int> RedFirsts,
        int PutRight)
    {
        /// <summary>The sums of no entry.</summary>
        public static Sums None { get; } = new(AgentUsage.None, 0, default, 0, ImmutableSortedSet<int>.Empty, 0, default, 0, ImmutableSortedSet<int>.Empty, 0);

        /// <summary>These sums with <paramref name="entry"/> added.</summary>
        /// <param name="entry">An entry, its runs held (<see cref="Held"/>).</param>
        public Sums With(FlowStepAttempt entry)
        {
            Work.Step();

            var runs = FlowStepRuns.Of(entry.Runs, entry.Ran);

            return new(
                entry.Tokens is { } tokens ? Tokens.Plus(tokens) : Tokens,
                WithTokens + (entry.Tokens is null ? 0 : 1),
                Usd + ExactSum.Of(entry.Usd),
                WithUsd + (entry.Usd is null ? 0 : 1),
                entry.Uncounted is null ? Uncounted : Uncounted.Add(entry.N),
                checked(Turns + (entry.Turns ?? 0)),
                Ran + Seconds(runs),
                WithRan + (runs.Ended > 0 ? 1 : 0),
                entry.RedFirsts is null ? RedFirsts : RedFirsts.Add(entry.N),
                PutRight + (entry.PutRight ? 1 : 0));
        }

        /// <summary>These sums with <paramref name="entry"/>, one they were made with, taken out.</summary>
        /// <param name="entry">The entry, as they hold it.</param>
        public Sums Without(FlowStepAttempt entry)
        {
            var runs = FlowStepRuns.Of(entry.Runs, entry.Ran);

            return new(
                entry.Tokens is { } tokens ? Tokens.Less(tokens) : Tokens,
                WithTokens - (entry.Tokens is null ? 0 : 1),
                Usd - ExactSum.Of(entry.Usd),
                WithUsd - (entry.Usd is null ? 0 : 1),
                entry.Uncounted is null ? Uncounted : Uncounted.Remove(entry.N),
                checked(Turns - (entry.Turns ?? 0)),
                Ran - Seconds(runs),
                WithRan - (runs.Ended > 0 ? 1 : 0),
                entry.RedFirsts is null ? RedFirsts : RedFirsts.Remove(entry.N),
                PutRight - (entry.PutRight ? 1 : 0));
        }

        /// <summary>
        /// The seconds <paramref name="runs"/>' entry says they took (<see cref="FlowStepAttempt.Ran"/>), as the entry rounds them
        /// once: so the step's run time is the same sum of its entries' however each was read - held in this session, or a
        /// record's - and a resume reads the engine's.
        /// </summary>
        private static ExactSum Seconds(FlowStepRuns runs) => runs.Ended > 0 ? ExactSum.Of(runs.Seconds.Rounded) : default;
    }
}

/// <summary>
/// An attempt's runs as its changes hold them: a run opened at the end and the last one closed, the others shared as they
/// stand, with the seconds of those that ended summed exactly (<see cref="ExactSum"/>) and how many ended kept with them -
/// so neither a run opened or closed nor its attempt's run time reads the runs before it, however often its machine holds
/// its work back and lets it go. A list of runs a record read gives is held so once, by the first change of its attempt's
/// measure. Each run summed is a step of the work counted (<see cref="Work.Step"/>), and so is each run read, by its place
/// or in turn, wherever it is read (<see cref="Work.Looked{T}"/>).
/// </summary>
internal sealed class FlowStepRuns : IReadOnlyList<FlowStepSpan>
{
    /// <summary>No run.</summary>
    private static readonly FlowStepRuns None = new(ImmutableList<FlowStepSpan>.Empty, default, 0);

    private readonly ImmutableList<FlowStepSpan> _runs;

    /// <summary>The runs as a reader reads them: each read a step of the work counted.</summary>
    private readonly IReadOnlyList<FlowStepSpan> _looked;

    private FlowStepRuns(ImmutableList<FlowStepSpan> runs, ExactSum seconds, int ended)
    {
        _runs = runs;
        _looked = Work.Looked(runs);
        Seconds = seconds;
        Ended = ended;
    }

    /// <summary>The seconds of the runs that ended, summed exactly; the open one counts nothing until it ends.</summary>
    public ExactSum Seconds { get; }

    /// <summary>How many of the runs ended.</summary>
    public int Ended { get; }

    /// <inheritdoc/>
    public int Count => _runs.Count;

    /// <inheritdoc/>
    public FlowStepSpan this[int index] => _looked[index];

    /// <summary>
    /// <paramref name="runs"/> held as an attempt's changes hold them, their seconds the engine's: <paramref name="ran"/>, what
    /// the attempt's entry says they took (<see cref="FlowStepAttempt.Ran"/>), where it says it - a record says the runs' times
    /// to the second, so they are never summed again from those - and the runs' own seconds summed once where it does not, as
    /// in a record made in memory, whose times are exact. The same runs where they are held so already, and none where there are none.
    /// </summary>
    /// <param name="runs">The runs, in order; null where the attempt holds none.</param>
    /// <param name="ran">The seconds the entry says its runs that ended took; null where it says none.</param>
    public static FlowStepRuns Of(IReadOnlyList<FlowStepSpan>? runs, double? ran)
    {
        if (runs is FlowStepRuns held)
        {
            return held;
        }

        if (runs is null or { Count: 0 })
        {
            return None;
        }

        var list = ImmutableList.CreateRange(runs);
        var seconds = default(ExactSum);
        var ended = 0;

        foreach (var run in list)
        {
            Work.Step();
            seconds += ran is null ? ExactSum.Of(run.Seconds) : default;
            ended += run.FinishedAt is null ? 0 : 1;
        }

        return new(list, ran is { } said ? ExactSum.Of(said) : seconds, ended);
    }

    /// <summary>These runs with one more opened at <paramref name="at"/>, after the last, which has ended.</summary>
    /// <param name="at">When it starts.</param>
    public FlowStepRuns Opened(DateTimeOffset at)
    {
        Work.Step();
        return new(_runs.Add(new FlowStepSpan(at)), Seconds, Ended);
    }

    /// <summary>
    /// These runs with the last, which is open, closed at <paramref name="at"/> - or where it began, where that is later - its
    /// seconds added: <paramref name="seconds"/> where the engine counted them already, else its own (<see cref="Closing"/>).
    /// </summary>
    /// <param name="at">When it stopped.</param>
    /// <param name="seconds">The seconds the run took, as the engine counted them where it closed it; null to count them from its times.</param>
    public FlowStepRuns ClosedAt(DateTimeOffset at, double? seconds = null)
    {
        Work.Step();

        var open = _runs[^1];
        var closed = open with { FinishedAt = at > open.StartedAt ? at : open.StartedAt };

        return new(_runs.SetItem(_runs.Count - 1, closed), Seconds + ExactSum.Of(seconds ?? closed.Seconds), Ended + 1);
    }

    /// <summary>The seconds the last run, which is open, would take, closed at <paramref name="at"/>: none where that is not after it began.</summary>
    /// <param name="at">When it would stop.</param>
    public double Closing(DateTimeOffset at) => (_runs[^1] with { FinishedAt = at }).Seconds;

    /// <inheritdoc/>
    public IEnumerator<FlowStepSpan> GetEnumerator() => _looked.GetEnumerator();

    /// <inheritdoc/>
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// The first problem of one red entry of the output an attempt gave its step, with which entry it is: an entry that has none
/// is left out rather than kept as a null item, which no list of a record the harness reads back holds
/// (<see cref="Configuration.NonNullLists"/>).
/// </summary>
/// <param name="Entry">The entry's place in the output's <c>red</c>; the first is 0.</param>
/// <param name="Said">Its first problem, one line (<see cref="Results.ResultDigest.FirstSaid"/>).</param>
public sealed record FlowStepRedFirst(int Entry, string Said);

/// <summary>
/// What one attempt of a step asked of the codebase graph in pages past the first: how many pages it asked for in
/// all, over every answer it asked of, and the deepest page one answer reached - which operation asked it, how many
/// pages past the first were asked of that answer, and the page it reached. Counted from the <c>graph</c> calls the
/// attempt's run answered, each naming the page it asked for; an ask refused - a page past an answer's last - counts
/// nothing, for it read nothing.
/// </summary>
/// <param name="Asked">How many pages past the first the attempt asked for, over every answer it asked of.</param>
/// <param name="Deepest">The deepest ask one answer reached; null where the attempt asked for no page past the first.</param>
public sealed record FlowStepGraphPages(int Asked, FlowStepGraphAsk? Deepest = null)
{
    /// <summary>What is wrong with this count; null when nothing is.</summary>
    public string? Problem()
        => Asked < 0 ? $"it asked for {Asked.ToString(CultureInfo.InvariantCulture)} graph page(s)"
            : (Asked > 0) != (Deepest is not null) ? "a count that asked for a page names its deepest ask, and one that asked for none names no"
            : Deepest?.Problem() is { } deepest ? $"its deepest ask: {deepest}"
            : null;

    /// <summary>
    /// Two counts as one: the pages asked summed, and the deepest ask the deeper of them - the first where both
    /// reached as deep, for the count that was held keeps what it had. The deeper ask's own count stands as its
    /// account held it, for the two counts were kept apart.
    /// </summary>
    /// <param name="held">The count held; null where none was.</param>
    /// <param name="more">The count to add; null where none was.</param>
    public static FlowStepGraphPages? Merged(FlowStepGraphPages? held, FlowStepGraphPages? more)
        => held is null ? more
            : more is null ? held
            : new(held.Asked + more.Asked, more.Deepest?.Page > held.Deepest?.Page ? more.Deepest : held.Deepest);
}

/// <summary>The deepest page one answer of an attempt reached: the operation that asked it, how many pages past the first were asked of that answer, and the page.</summary>
/// <param name="Op">The operation, as the call named it.</param>
/// <param name="Asked">
/// How many pages past the first were asked of that answer - by the key the graph tool kept the page's answer under, its
/// ask as the tool resolved it (<see cref="Agents.Runtime.GraphToolAnswer.PageOf"/>, <see cref="GraphPageAsk.Answer"/>), so
/// each spelling of one ask counts as one answer.
/// </param>
/// <param name="Page">The deepest page the answer reached.</param>
public sealed record FlowStepGraphAsk(string Op, int Asked, int Page)
{
    /// <summary>What is wrong with this ask; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Op) ? "a graph ask names no operation"
            : Asked < 1 || Page < 2 ? "a graph ask asks for a page past the first, and at least one"
            : null;
}

/// <summary>What the advisor spent answering one step's own questions: its tokens and dollars, charged to the run as any
/// attempt's are and kept on the step's measure beside them - never in an attempt, for the advisor's turns are its
/// own, in its own records, and an attempt's tokens are its stream's alone.
/// </summary>
/// <param name="Model">The model that served the advisor, where one did.</param>
/// <param name="Tokens">Every token its turns used, of every kind; null where none was reported.</param>
/// <param name="Usd">What they cost, as far as each turn could be counted; null where none was reported.</param>
/// <param name="Uncounted">Why a turn's cost could not be counted; null where every turn's was.</param>
/// <param name="Charged">Which of the step's advices the spend above holds; null where it says none, as a record of a release up to 0.7.2 does.</param>
public sealed record FlowStepAdvice(string? Model = null, long? Tokens = null, double? Usd = null, string? Uncounted = null, IReadOnlyList<FlowAdvicesCharged>? Charged = null)
{
    /// <summary>Whether <paramref name="other"/> is the same spend of the same advices.</summary>
    /// <param name="other">The spend, or <see langword="null"/>.</param>
    public bool Equals(FlowStepAdvice? other)
        => other is not null
            && string.Equals(Model, other.Model, StringComparison.Ordinal)
            && Tokens == other.Tokens
            && Usd.Equals(other.Usd)
            && string.Equals(Uncounted, other.Uncounted, StringComparison.Ordinal)
            && (Charged ?? []).SequenceEqual(other.Charged ?? []);

    /// <summary>The spend's hash, over what makes two of them equal.</summary>
    public override int GetHashCode() => HashCode.Combine(Model, Tokens, Usd, Uncounted, Charged?.Count ?? 0);

    /// <summary>The exact sum of the askings' dollars behind <see cref="Usd"/>, carried as each is kept (<see cref="FlowStepMeasure.Advised"/>).</summary>
    [JsonIgnore]
    internal ExactCarry UsdCarried { get; init; }

    /// <summary>What is wrong with this advice's spend; null when nothing is.</summary>
    public string? Problem()
        => Tokens is < 0 ? $"its advice used {Tokens?.ToString(CultureInfo.InvariantCulture)} tokens"
            : FlowStepTotals.CostProblem("its advice", Usd) is { } usd ? usd
            : Charged?.FirstOrDefault(run => run.From < 1 || run.To < run.From) is { } wrong ? string.Create(CultureInfo.InvariantCulture, $"it says advices {wrong.From} to {wrong.To} are charged")
            : null;
}

/// <summary>
/// Advices of one step charged to the run, by the numbers their directories are named by: every one from the first to the last.
/// Runs and never a list of each, for a record that holds them is written whole at every change of it, and a step's advices
/// are charged one after another.
/// </summary>
/// <param name="From">The first one's number.</param>
/// <param name="To">The last one's.</param>
/// <param name="Agent">The agent whose tree they worked in, whose step's directory numbers them; null for the run's own.</param>
public sealed record FlowAdvicesCharged(int From, int To, string? Agent = null)
{
    /// <summary>Whether <paramref name="runs"/> hold the advice <paramref name="number"/> of <paramref name="agent"/>.</summary>
    /// <param name="runs">The runs; null for none.</param>
    /// <param name="number">The advice's number.</param>
    /// <param name="agent">The agent it worked in the tree of; null where it worked in none.</param>
    public static bool Hold(IReadOnlyList<FlowAdvicesCharged>? runs, int number, string? agent)
        => runs?.Any(run => run.From <= number && number <= run.To && string.Equals(run.Agent, agent, StringComparison.Ordinal)) is true;

    /// <summary><paramref name="runs"/> with the advice <paramref name="number"/> of <paramref name="agent"/>, which none of them holds: joined to the runs it touches.</summary>
    /// <param name="runs">The runs; null for none.</param>
    /// <param name="number">The advice's number.</param>
    /// <param name="agent">The agent it worked in the tree of; null where it worked in none.</param>
    public static IReadOnlyList<FlowAdvicesCharged> With(IReadOnlyList<FlowAdvicesCharged>? runs, int number, string? agent)
    {
        var joined = new FlowAdvicesCharged(number, number, agent);
        List<FlowAdvicesCharged> kept = [];

        foreach (var run in runs ?? [])
        {
            if (!string.Equals(run.Agent, agent, StringComparison.Ordinal) || (run.To != number - 1 && run.From != number + 1))
            {
                kept.Add(run);
            }
            else
            {
                joined = joined with { From = Math.Min(joined.From, run.From), To = Math.Max(joined.To, run.To) };
            }
        }

        kept.Add(joined);
        return kept;
    }
}

/// <summary>One cause the instance waited on, and how long.</summary>
/// <param name="Cause">The cause, as <see cref="FlowWaits"/> names it.</param>
/// <param name="Seconds">How long it waited on it, exact as the clock gave it.</param>
/// <param name="Ahead">
/// Where the cause is the machine's queue, who it waited behind there: each class of the queue with the tenants that
/// stood ahead in it, joined over the whole wait; null on every other cause, and where it waited behind none.
/// </param>
public sealed record FlowStepWait(string Cause, double Seconds, IReadOnlyList<QueueAhead>? Ahead = null)
{
    /// <summary>Whether <paramref name="other"/> is the same wait: its cause, its seconds, and who it waited behind in order.</summary>
    /// <param name="other">The wait, or <see langword="null"/>.</param>
    public bool Equals(FlowStepWait? other)
        => other is not null
            && string.Equals(Cause, other.Cause, StringComparison.Ordinal)
            && Seconds == other.Seconds
            && (Ahead ?? []).SequenceEqual(other.Ahead ?? []);

    /// <summary>The wait's hash, over its cause, its seconds and who it waited behind.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Cause, StringComparer.Ordinal);
        hash.Add(Seconds);

        foreach (var standing in Ahead ?? [])
        {
            hash.Add(standing);
        }

        return hash.ToHashCode();
    }

    /// <summary>What is wrong with this wait; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Cause) ? "a wait names no cause"
            : Seconds < 0 ? $"a wait of '{Cause}' is {Seconds.ToString("0.0", CultureInfo.InvariantCulture)} seconds"
            : null;
}

/// <summary>One run of an attempt: from when its work ran to when it stopped - an asking, a pause, its machine holding it back, its end.</summary>
/// <param name="StartedAt">When the run began.</param>
/// <param name="FinishedAt">When it stopped; null while it runs.</param>
public sealed record FlowStepSpan(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt = null)
{
    /// <summary>Its seconds, where it has ended; nothing while it runs.</summary>
    [JsonIgnore]
    public double Seconds => FinishedAt is { } ended && ended > StartedAt ? (ended - StartedAt).TotalSeconds : 0;
}

/// <summary>One conversation a reasoning step's attempt held with its model.</summary>
/// <param name="Tokens">What it held at its last answer, by the provider's own count; null where none was measured.</param>
/// <param name="Context">What its model's context holds; null where none was measured.</param>
/// <param name="Ended"><see cref="HandedOff"/> or <see cref="Filled"/>, where its context ended it; null where it ended as its attempt did, or goes on.</param>
/// <param name="Progress">What it came to that none before it had (<see cref="StepProgress"/>), where its context ended it: none where it came to nothing. Null where it was not measured.</param>
public sealed record FlowStepConversation(long? Tokens = null, long? Context = null, string? Ended = null, IReadOnlyList<string>? Progress = null)
{
    /// <summary>What <see cref="Ended"/> says of one whose agent handed its work off before the context was full.</summary>
    public const string HandedOff = "handedOff";

    /// <summary>What <see cref="Ended"/> says of one whose context filled.</summary>
    public const string Filled = "filled";

    /// <summary>What is said of one that came to nothing none before it had.</summary>
    public const string CameNoFurther = "its last conversation came no further than those before it: it left no tree none of them began on, and read nothing none before it had";

    /// <summary>Whether it came further than those before it; null where that was not measured.</summary>
    [JsonIgnore]
    public bool? CameFurther => Progress is null ? null : Progress.Count > 0;

    /// <summary>What it held of its model's context, and how that ended it, as a line says it.</summary>
    public string Said()
        => (Tokens is { } tokens
                ? string.Create(CultureInfo.InvariantCulture, $"{tokens:N0}{(Context is { } context ? $" of {context:N0}" : string.Empty)} tokens")
                : "not measured")
            + (Ended switch { HandedOff => ", handed off", Filled => ", its context filled", _ => string.Empty });

    /// <summary>
    /// The conversations of an attempt's runs so far with those of one more: a run goes on in the last one held, unless its
    /// context ended it. An account of the whole attempt stands in their place, each keeping the progress it was measured by.
    /// </summary>
    /// <param name="held">Those held; null for none.</param>
    /// <param name="more">Those of the run; null for none.</param>
    /// <param name="whole">Whether <paramref name="more"/> is of every run of the attempt.</param>
    public static IReadOnlyList<FlowStepConversation>? Merged(IReadOnlyList<FlowStepConversation>? held, IReadOnlyList<FlowStepConversation>? more, bool whole)
    {
        if (held is not [.., var last] || more is not [var first, ..])
        {
            return whole ? more : held is [_, ..] ? held : more;
        }

        return whole ? [.. more.Select((one, at) => at < held.Count ? one with { Progress = one.Progress ?? held[at].Progress } : one)]
            : last.Ended is not null ? [.. held, .. more]
            : [.. held.Take(held.Count - 1), first with { Tokens = first.Tokens ?? last.Tokens, Context = first.Context ?? last.Context }, .. more.Skip(1)];
    }
}

/// <summary>
/// What one attempt of a step instance used: when it began and ended and the runs it took between, how it ended, what
/// served it and what that cost - model by model - and what it called: the record the report's per-step rows and the
/// budget's answer read.
/// </summary>
/// <param name="N">The attempt's number, from 1.</param>
/// <param name="StartedAt">When this attempt began; null where the engine never started it.</param>
/// <param name="FinishedAt">When it last stopped; null while it runs or where the engine never ended it.</param>
/// <param name="Outcome">How it ended, as the record's state names it (done, failed, paused, stopped); null while it runs.</param>
/// <param name="Exit">The code it ended with; null while it runs.</param>
/// <param name="Error">Why it ended as it did, where the code alone cannot say; null where none or while it runs.</param>
/// <param name="Cause">The cause its ending was recorded with; null where none.</param>
/// <param name="Provider">The provider that served the attempt last; null for a machine step.</param>
/// <param name="Model">The model that served it - the last after any fallback; null for a machine step.</param>
/// <param name="Effort">The effort the model was asked with; null where none.</param>
/// <param name="FallbackFrom">The model the attempt began on and left, where a fallback moved it; null where none did.</param>
/// <param name="FallbackReason">Why it moved: the reason the walk gives.</param>
/// <param name="Tokens">The tokens the attempt's turns used, by kind, summed; null where none was reported.</param>
/// <param name="Usd">What the attempt cost at the prices of the models serving it, as far as each turn could be counted.</param>
/// <param name="Uncounted">Why a part of its cost could not be counted - a model with no price, a launch billed to usage credits, a stream a crash left that does not read; null where every part was.</param>
/// <param name="Turns">
/// The agent's turns - the model's answers, one response each, on every client (<see cref="Agents.AgentRunResult.Turns"/>),
/// as its runner's count reads them from the stream (<see cref="AgentRunSpend.TurnsTaken"/>); null for a machine step.
/// </param>
/// <param name="Tools">The tool calls the attempt made, by tool name, with how many failed and how many were denied; null for a machine step or where the agent called none.</param>
/// <param name="Compactions">How many times the agent's conversation was compacted; null where none.</param>
/// <param name="RetryAfter">The backoff the engine waited before the attempt ran again; null for the last or the only attempt.</param>
/// <param name="Exception">
/// Where the attempt ended in an error the engine did not expect - an exception out of a step runner, not a verdict - or
/// in a refusal that carries what caused it (<see cref="FlowStepResult.Thrown"/>, <see cref="FlowStepResult.Refused"/>):
/// its type, message, stack and causes, a refusal's cause a level below it (<see cref="Results.ExceptionRecord.Causes"/>);
/// null otherwise, a refusal that carries no cause among them.
/// </param>
/// <param name="Runs">Each run the attempt took - one, or one more for each answer that let it go on and each time its machine let its work start again - in order, the last open while it runs.</param>
/// <param name="Reports">
/// How many of its turns' usage reports were charged into it: what a resume after a crash completes from, charging only
/// the turns of its stored stream past these, so no turn is counted twice.
/// </param>
/// <param name="Parts">
/// Its spend by the model that served it and the price its turns were costed at - one part per model and price, in the
/// order they first served (<see cref="FlowStepPart"/>) - each with the provider and that price, copied as it was counted:
/// an attempt a fallback moved holds a part for each model, one whose conversation crossed the large-prompt set's bound a
/// part for each set, and a price changed in the configuration later never changes what a past part cost.
/// </param>
/// <param name="Legs">What a machine step's legs did in this attempt, each leg's phases with their times and its digest's counts; null for a step that runs no leg.</param>
/// <param name="FirstError">
/// The first error its digests read as it ended - the first of its step's red entries whose digest holds one, as a model
/// reads it, with its stack and its causes (<see cref="FirstErrorOf"/>), whatever the entry handed its reader - kept for
/// this attempt whichever attempt ends the step; null where none was read.
/// </param>
/// <param name="Question">
/// The id of the question raised of the step while this attempt was its own - its failure's, a bound's, its agent's
/// asking - the newest where it raised more than one, kept once the question is answered; null where it raised none.
/// </param>
/// <param name="GraphPages">
/// What the attempt asked of the codebase graph in pages past the first: how many, and the deepest page one answer
/// reached; null where it asked for none.
/// </param>
/// <param name="KeptNowhere">
/// What the attempt answered for the run's record of affected tests that is kept nowhere, and why - its result, where the
/// entry it kept its units in was taken out while it ran or the key holds another owner's units since; the units its
/// check named, where a stop's drain, its time limit or a plan update ended it in the place of their refusal;
/// or, where its runner did not end within the drain's bound of a stop or of its time limit, what its answer would keep
/// (<see cref="FlowStepRun.AnswerKeeps"/>), for no answer came - said beside its output and never in it, kept for this
/// attempt whichever attempt ends the step, each answer of it after the one before; null where everything it answered
/// is kept.
/// </param>
/// <param name="RedFirsts">
/// The first problem of each red entry of the output it gave its step, one line each in the output's order
/// (<see cref="Results.ResultDigest.FirstSaid"/>), each with which entry it is of; none for an entry whose digest holds none
/// or that has none, so it is empty where no entry has one: what the run's red lines say of each
/// (<see cref="FlowChecks.Red"/>), beside the output and never in it, for a reader handed the whole log alone reads the
/// first error there. Null where its output holds no red entry, or the step took none of it.
/// </param>
/// <param name="SpendOwed">
/// True where its question was on the disk and its record never said what it spent, for the process ended between the two, or
/// where its runner did not end within the drain's bound of its stop, until that runner answers, for a session that ends
/// meanwhile is told no turn after it:
/// what it spent past <paramref name="Reports"/> is charged from its stored stream at the next session's start, which takes
/// this back - kept in the record until then, whatever the question is answered meanwhile. Null otherwise.
/// </param>
/// <param name="Ran">
/// The seconds its runs that ended took, summed exactly as the engine counted each as it closed (<see cref="FlowStepRuns"/>)
/// and rounded once: what its runs' times, which a record says to the second, cannot say, so a reader and a resume read the
/// engine's run time from here, never from the times again. Null where no run of it ended.
/// </param>
/// <param name="Again">
/// Of an attempt that put right what kept its step from its verdict (<see cref="FlowStepResult.Again"/>), what the next one
/// does: <see cref="FlowStepAttempt.RunsAgain"/>, or <see cref="FlowStepAttempt.Writes"/>. Such an attempt is none of the
/// step's retries. Or, of a reasoning step's attempt an answer let go on, that no launch of its work began since that answer
/// (<see cref="FlowStepAttempt.GoesOn"/>), so this very attempt goes on whichever session runs it next: taken back once one
/// began, or once it ends otherwise. Null for every other.
/// </param>
/// <param name="Unanswered">
/// How many times in a row the machine did not answer this attempt before a launch of it began: what its next wait is read
/// by. Null once it answered, and where it always did.
/// </param>
/// <param name="Conversations">
/// The conversations a reasoning step's attempt held, in order, each begun from the compaction of the one before; null where
/// no launch of it began.
/// </param>
/// <param name="GoesOnFrom">
/// Of a reasoning step's attempt that took over the answer the one before it ended without a launch on
/// (<see cref="FlowStepMeasure.TakesUp"/>): the attempt that answer's conversation began in. Null for one whose conversation is its own.
/// </param>
public sealed record FlowStepAttempt(
    int N,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? StartedAt = null,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt = null,
    string? Outcome = null,
    int? Exit = null,
    string? Error = null,
    string? Cause = null,
    string? Provider = null,
    string? Model = null,
    string? Effort = null,
    string? FallbackFrom = null,
    string? FallbackReason = null,
    AgentUsage? Tokens = null,
    double? Usd = null,
    string? Uncounted = null,
    int? Turns = null,
    IReadOnlyList<FlowStepToolUse>? Tools = null,
    int? Compactions = null,
    double? RetryAfter = null,
    Results.ExceptionRecord? Exception = null,
    IReadOnlyList<FlowStepSpan>? Runs = null,
    int? Reports = null,
    IReadOnlyList<FlowStepPart>? Parts = null,
    IReadOnlyList<FlowStepLeg>? Legs = null,
    JsonObject? FirstError = null,
    string? Question = null,
    FlowStepGraphPages? GraphPages = null,
    string? KeptNowhere = null,
    IReadOnlyList<FlowStepRedFirst>? RedFirsts = null,
    bool? SpendOwed = null,
    double? Ran = null,
    string? Again = null,
    int? Unanswered = null,
    IReadOnlyList<FlowStepConversation>? Conversations = null,
    int? GoesOnFrom = null)
{
    /// <summary>What <see cref="Again"/> says where the next attempt works as any does.</summary>
    internal const string RunsAgain = "runs";

    /// <summary>What <see cref="Again"/> says where the next attempt writes into config.json, holding the main tree whole.</summary>
    internal const string Writes = "writes";

    /// <summary>
    /// What <see cref="Again"/> says of a reasoning step's attempt from the answer that let it go on until a launch of its
    /// work began since: whatever ends the session between the two - a wait, a pause, a stop, a crash - the attempt itself
    /// goes on, its conversation with it, for nothing touched that conversation since the answer.
    /// </summary>
    internal const string GoesOn = "goesOn";

    /// <summary>Whether it put right what kept its step from its verdict, so the next attempt is none of the step's retries.</summary>
    [JsonIgnore]
    public bool PutRight => Again is RunsAgain or Writes;

    /// <summary>This entry once a launch of its work began: it goes on itself no more, and the machine answered it.</summary>
    internal FlowStepAttempt Launched()
        => Again == GoesOn ? this with { Again = null, Unanswered = null } : this;

    /// <summary>The exact sum of the turns' dollars behind <see cref="Usd"/>, carried as they are charged (<see cref="Charged"/>).</summary>
    [JsonIgnore]
    internal ExactCarry UsdCarried { get; init; }

    /// <summary>Whether a run of it is open: it runs now, or ran when the engine's process ended.</summary>
    [JsonIgnore]
    public bool IsRunning => Runs is { Count: > 0 } runs && runs[^1].FinishedAt is null;

    /// <summary>
    /// Whether it has ended, as its outcome says - done, failed or stopped: how it ended is its own from there on, whatever
    /// then ends its step. One that says no outcome runs or was cut off, and one that stands paused asked and may go on.
    /// </summary>
    [JsonIgnore]
    public bool HasEnded => Outcome is not (null or nameof(FlowInstanceState.Paused));

    /// <summary>What is wrong with this attempt; null when nothing is.</summary>
    public string? Problem()
        => N < 1 ? $"its number is {N.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : FlowStepTotals.CostProblem("it", Usd) is { } usd ? usd
            : RetryAfter is < 0 ? $"it waited {RetryAfter?.ToString("0.0", CultureInfo.InvariantCulture)} seconds to run again"
            : Unanswered is < 1 ? $"the machine did not answer it {Unanswered?.ToString(CultureInfo.InvariantCulture)} times"
            : Reports is < 0 ? $"it was charged {Reports?.ToString(CultureInfo.InvariantCulture)} usage reports"
            : Runs is { } runs && runs.Take(runs.Count - 1).Any(run => run.FinishedAt is null) ? "a run of it before its last never ended"
            : Runs?.Any(run => run.FinishedAt is { } ended && ended < run.StartedAt) == true ? "a run of it ended before it began"
            : Ran is { } ran && !(ran >= 0 && double.IsFinite(ran)) ? $"its runs took {ran.ToString(CultureInfo.InvariantCulture)} seconds"
            : Tools?.Select(tool => tool.Problem()).FirstOrDefault(problem => problem is not null) is { } tool ? tool
            : Parts?.Select(part => part.Problem()).FirstOrDefault(problem => problem is not null) is { } part ? part
            : Legs?.Select(leg => leg.Problem()).FirstOrDefault(problem => problem is not null) is { } leg ? leg
            : GraphPages?.Problem() is { } pages ? pages
            : RedFirsts is { } firsts && firsts.Where((first, at) => first.Entry <= (at == 0 ? -1 : firsts[at - 1].Entry)).FirstOrDefault() is { } first
                ? $"the first error of its red entry {first.Entry.ToString(CultureInfo.InvariantCulture)} is out of the entries' order, which begins at 0"
            : null;

    /// <summary>
    /// This attempt with one turn's spend added - its tokens, its dollars and its uncounted reason folded into the
    /// attempt and into the part of the model that served it at the price the turn was costed at
    /// (<see cref="FlowStepPart"/>), and one more of its usage reports counted.
    /// </summary>
    /// <param name="turn">The turn's spend.</param>
    /// <remarks>
    /// The attempt's dollars and its part's are each the exact sum of their turns', rounded once (<see cref="ExactCarry"/>),
    /// never a running sum of doubles; one past the largest double is refused naming the prices the turn
    /// was counted at (<see cref="AgentPrices.Counted"/>), nothing charged.
    /// </remarks>
    /// <exception cref="Results.HarnessException">Where the attempt's dollars or its part's pass the largest double.</exception>
    public FlowStepAttempt Charged(FlowTurnSpend turn)
    {
        ArgumentNullException.ThrowIfNull(turn);

        var parts = new List<FlowStepPart>(Parts ?? []);
        var at = parts.FindIndex(part => string.Equals(part.Model, turn.Serving, StringComparison.Ordinal) && part.Price == turn.Price);
        var part = at >= 0 ? parts[at] : new FlowStepPart(turn.Serving, turn.Price?.Provider, Price: turn.Price);
        var turnUsd = ExactSum.Of(turn.Usd);
        var partSum = part.UsdCarried.Behind(part.Usd) + turnUsd;
        var sum = UsdCarried.Behind(Usd) + turnUsd;
        var number = N.ToString(CultureInfo.InvariantCulture);

        part = part with
        {
            Tokens = (part.Tokens ?? AgentUsage.None).Plus(turn.Usage),
            Usd = AgentPrices.Counted(partSum.Rounded, $"what the part of '{part.Model ?? "no model"}' of attempt {number} spent", turn.PricedAt),
            Uncounted = part.Uncounted ?? turn.Uncounted,
            UsdCarried = ExactCarry.Of(partSum),
        };

        if (at >= 0)
        {
            parts[at] = part;
        }
        else
        {
            parts.Add(part);
        }

        return this with
        {
            Tokens = (Tokens ?? AgentUsage.None).Plus(turn.Usage),
            Usd = AgentPrices.Counted(sum.Rounded, $"what attempt {number} spent", turn.PricedAt),
            UsdCarried = ExactCarry.Of(sum),
            Uncounted = Uncounted ?? turn.Uncounted,
            Model = (turn.Beside ? null : turn.Serving) ?? Model,
            Provider = (turn.Beside ? null : turn.Price?.Provider) ?? Provider,
            Reports = turn.Unreported ? Reports : (Reports ?? 0) + 1,
            Parts = [.. parts],
        };
    }

    /// <summary>
    /// This attempt with the account its runner gave of one run of it added: what served it - the provider, the model, the
    /// effort, where a fallback moved it from and why - and the turns, the tools and the compactions of that run, summed
    /// with the runs before it of the same attempt, and the legs it ran. Never its spend, which its turns alone charge.
    /// </summary>
    /// <param name="account">The run's account, as its runner gave it.</param>
    /// <param name="whole">
    /// Whether the account is of every run of the attempt - a crash's, read back from its whole stream - and stands in
    /// the place of the counts the entry held, rather than being added to them.
    /// </param>
    public FlowStepAttempt Accounted(FlowStepAttempt account, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(account);

        return this with
        {
            Provider = account.Provider ?? Provider,
            Model = account.Model ?? Model,
            Effort = account.Effort ?? Effort,
            FallbackFrom = FallbackFrom ?? account.FallbackFrom,
            FallbackReason = FallbackFrom is null ? account.FallbackReason : FallbackReason,
            Turns = whole ? account.Turns : Sum(Turns, account.Turns),
            Compactions = whole ? account.Compactions : Sum(Compactions, account.Compactions),
            Conversations = FlowStepConversation.Merged(Conversations, account.Conversations, whole),
            Tools = whole ? account.Tools : FlowStepToolUse.Merged(Tools, account.Tools),
            Legs = account.Legs ?? Legs,
            GraphPages = whole ? account.GraphPages : FlowStepGraphPages.Merged(GraphPages, account.GraphPages),
        };

        static int? Sum(int? held, int? more) => held is null && more is null ? null : (held ?? 0) + (more ?? 0);
    }

    /// <summary>
    /// The first error a step's red entries' digests read: the first problem of the first of them that holds one - a red
    /// leg's, a red check's - said whole as a model reads it (<see cref="Results.ResultDigest.FirstForAModel"/>); null where
    /// none does. Read from the typed digests, never from what an entry hands its reader, which may be the whole log alone.
    /// The one reading of it, which an attempt's ending keeps (<see cref="FirstError"/>).
    /// </summary>
    /// <param name="digests">The digest of each red entry, as its runner answered them (<see cref="FlowStepResult.RedDigests"/>).</param>
    public static JsonObject? FirstErrorOf(IReadOnlyList<Results.ResultDigest?> digests)
    {
        ArgumentNullException.ThrowIfNull(digests);

        return digests.Select(digest => digest?.FirstForAModel()).FirstOrDefault(first => first is not null);
    }

    /// <summary>
    /// This attempt with its open run, where one is, closed at <paramref name="at"/>, and the seconds its runs took with it
    /// (<see cref="Ran"/>): the one place a run of an attempt closes.
    /// </summary>
    /// <param name="at">When it stopped.</param>
    /// <param name="seconds">
    /// The seconds the run took, as the engine counted them where it closed it - what a hold the run's log says alone carries,
    /// for the record it is folded onto says the run's start to the second; null to count them from the run's times, exact
    /// in a record held in memory.
    /// </param>
    internal FlowStepAttempt Stopped(DateTimeOffset at, double? seconds = null)
    {
        if (!IsRunning)
        {
            return this;
        }

        var runs = FlowStepRuns.Of(Runs, Ran).ClosedAt(at, seconds);
        return this with { Runs = runs, Ran = runs.Ended > 0 ? runs.Seconds.Rounded : null };
    }

    /// <summary>The seconds its open run would take, closed at <paramref name="at"/>; null where none is open.</summary>
    /// <param name="at">When it would stop.</param>
    internal double? Closing(DateTimeOffset at)
        => IsRunning ? FlowStepRuns.Of(Runs, Ran).Closing(at) : null;
}

/// <summary>
/// One turn's spend as it reaches the engine - as its agent's count says it is reported (<see cref="IFlowRunEvents.Used"/>),
/// or as a resume replays a cut-off attempt's stored stream (<see cref="FlowCutAttempt.Turns"/>): its tokens by kind, its
/// cost at the price of the model that served it or why that could not be counted, the model, and the price it was costed
/// at, copied as it was counted.
/// </summary>
/// <param name="Usage">The turn's tokens, by kind.</param>
/// <param name="Usd">What the turn cost, as far as it could be counted; null where it could not.</param>
/// <param name="Uncounted">Why it could not be counted, or - beside a cost - why that is not all of it; null where it is.</param>
/// <param name="Serving">The model that served the turn - the last after any fallback; null where the caller does not know it.</param>
/// <param name="Price">The price it was costed at - the set of the serving model's prices that priced it, the large-prompt set's where that set did, as the configuration gave it, with its provider; null where no provider lists the model.</param>
/// <param name="Keys">
/// The keys of the model's entry that priced each kind it used, as the one choice of a price made them
/// (<see cref="AgentPrices.KeysOf(Configuration.AgentProviderConfig, Configuration.AgentModelConfig, AgentUsage)"/>) - a
/// large-prompt set's where the prompt was over its bound: part of the priced copy, given wherever <paramref name="Price"/>
/// is (<see cref="Priced"/>); null where it was priced by no entry.
/// </param>
/// <exception cref="ArgumentException"><paramref name="Price"/> is given without <paramref name="Keys"/>.</exception>
public sealed record FlowTurnSpend(AgentUsage Usage, double? Usd, string? Uncounted = null, string? Serving = null, FlowStepPrice? Price = null, IReadOnlyList<string>? Keys = null)
{
    /// <summary>Whether a client's program asked it of its model beside its agent: spent by the run, and no turn the model served, so the attempt's model stands.</summary>
    public bool Beside { get; init; }

    /// <summary>
    /// Whether the engine says it of itself, no usage report of the agent's stream holding it: it is none of the reports the attempt
    /// was charged with (<see cref="FlowStepAttempt.Reports"/>), past which a resume reads that stream.
    /// </summary>
    public bool Unreported { get; init; }

    /// <summary>The keys that priced the turn, given wherever its price is: a price copied without them is refused, so no refusal names keys that priced nothing of it.</summary>
    public IReadOnlyList<string>? Keys { get; init; } = Price is null || Keys is not null ? Keys : throw new ArgumentException("A turn's price is copied with the keys that priced it.", nameof(Keys));

    /// <summary>
    /// One turn priced by <paramref name="model"/> under <paramref name="provider"/>: its price copied as the configuration
    /// stands now, with the keys that priced each kind it used, both from the one choice of a price
    /// (<see cref="AgentPrices.KeysOf(Configuration.AgentProviderConfig, Configuration.AgentModelConfig, AgentUsage)"/>).
    /// </summary>
    /// <param name="usage">The turn's tokens, by kind.</param>
    /// <param name="usd">What it cost, where it could be counted.</param>
    /// <param name="uncounted">Why it could not be counted, where it could not.</param>
    /// <param name="serving">The model that served it.</param>
    /// <param name="provider">The model's provider.</param>
    /// <param name="model">The model's entry.</param>
    internal static FlowTurnSpend Priced(AgentUsage usage, double? usd, string? uncounted, string? serving, Configuration.AgentProviderConfig provider, Configuration.AgentModelConfig model)
        => new(usage, usd, uncounted, serving, FlowStepPrice.Of(provider, model, usage), AgentPrices.KeysOf(provider, model, usage));

    /// <summary>
    /// The prices the turn was counted at, as a refusal of a sum it passed names them
    /// (<see cref="AgentPrices.PricedAt(string?, string?, IReadOnlyList{string})"/>): its provider and model, and the key
    /// that priced each kind it used, as it kept them when it was priced - none where no entry priced it.
    /// </summary>
    internal string PricedAt() => AgentPrices.PricedAt(Price?.Provider, Serving ?? Price?.Model, Keys ?? []);
}

/// <summary>
/// The account a resume reads of an attempt a crash cut off before the engine read its answer: what its runner would have
/// said of it - what served it, its turns, its tools, its compactions - and every turn of its stored stream with its spend,
/// in the order they were reported, of which the engine charges only those past what its record holds charged - or why
/// its stream could not be read whole or priced, which leaves what it spent past its record not known.
/// </summary>
/// <param name="Account">What served it and what it called, over every run of it, as its runner accounts a run; its spend is not in it.</param>
/// <param name="Turns">Every turn its stream reported, in order, each priced as the configuration stands now.</param>
/// <param name="EndedAt">When its stream's last event was written: where the crash left it; null where it was not read.</param>
/// <param name="Unread">Why its stream could not be read whole or priced; null where it was.</param>
public sealed record FlowCutAttempt(FlowStepAttempt Account, IReadOnlyList<FlowTurnSpend> Turns, DateTimeOffset? EndedAt, string? Unread = null)
{
    /// <summary>
    /// When the newest launch of the attempt that began opened its session, by the one rule of which did
    /// (<see cref="AgentRunSpend.BeganAt"/>): its prompt, and the handoff in it, was given then - a launch passed over after
    /// it never moves it. Null where none began, or the stream was not read.
    /// </summary>
    public DateTimeOffset? LaunchBeganAt { get; init; }

    /// <summary>
    /// Whether the record it was read from names the attempt it is of, as a step's ledger does, so when that record was
    /// written has nothing to tell of whose it is; an agent's stream names none.
    /// </summary>
    public bool NamesItsAttempt { get; init; }

    /// <summary>
    /// What the engine posted to the attempt's agent, each by the id it was posted under, that its stream says reached it
    /// (<see cref="MessageTaken"/>): what the agent read. Empty where the stream does not say.
    /// </summary>
    public IReadOnlySet<string> MessagesRead { get; init; } = System.Collections.Immutable.ImmutableHashSet<string>.Empty;

    /// <summary>The account of a stream that could not be read whole or priced, saying why.</summary>
    /// <param name="why">Why, said whole.</param>
    public static FlowCutAttempt NotRead(string why) => new(new FlowStepAttempt(0), [], null, why);
}

/// <summary>
/// The part of an attempt's spend of one model at one price: the model, the provider that listed it, its turns' tokens and
/// dollars, why a part of its cost could not be counted, and the price every turn of it was costed at, copied as it was
/// counted. A model whose turns two prices priced - a conversation that crosses the large-prompt set's bound, either way, a
/// price edited in the configuration while the attempt ran, a turn that searched the web beside one that did not - has a
/// part for each, and the turns of it no entry priced one of their own, so a part's tokens are never said at a price that
/// did not price them; what sums a model's spend sums its parts (<see cref="FlowRunReport"/>).
/// </summary>
/// <param name="Model">The model; null where the turns that spent it named none.</param>
/// <param name="Provider">The provider that listed it; null where none did.</param>
/// <param name="Tokens">Its turns' tokens, by kind.</param>
/// <param name="Usd">What they cost, as far as each could be counted.</param>
/// <param name="Uncounted">Why a turn's cost could not be counted; null where every one's was.</param>
/// <param name="Price">The price each of its turns was costed at; null where no provider lists the model.</param>
public sealed record FlowStepPart(
    string? Model = null,
    string? Provider = null,
    AgentUsage? Tokens = null,
    double? Usd = null,
    string? Uncounted = null,
    FlowStepPrice? Price = null)
{
    /// <summary>The exact sum of the turns' dollars behind <see cref="Usd"/>, carried as they are charged (<see cref="FlowStepAttempt.Charged"/>).</summary>
    [JsonIgnore]
    internal ExactCarry UsdCarried { get; init; }

    /// <summary>What is wrong with this part; null when nothing is.</summary>
    public string? Problem()
        => FlowStepTotals.CostProblem($"the part of '{Model ?? "no model"}'", Usd) is { } usd ? usd
            : null;
}

/// <summary>What one leg of a machine step's attempt did: its verdict and time, how long its machine held it before it was let start, each phase's time, and its digest's counts.</summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Verdict">The verdict it reached, as a ledger's line says it.</param>
/// <param name="Seconds">Its wall time; null where it never ran.</param>
/// <param name="AdmittedAfter">How long its machine held it before it let it start; null where nothing admitted it.</param>
/// <param name="Phases">Each phase it ran, in order, with its time.</param>
/// <param name="Errors">The errors its failing phase's digest counted; null where it holds no digest.</param>
/// <param name="Warnings">The warnings its digest counted; null where it holds no digest.</param>
/// <param name="FailedTests">The tests its digest counted failed, errored, timed out or crashed; null where it holds no digest.</param>
/// <param name="Unparsed">
/// How many lines of its failing phase that look like errors no parser read, over the whole of what it printed - the
/// digest's count, never the last ones it keeps (<see cref="Results.ResultDigest.UnparsedCount"/>); null where it holds no
/// digest.
/// </param>
/// <param name="Shards">
/// Each shard its tests ran in, in order, with its time: its test phase took as long as at least one of them ran. Null
/// where they were not split.
/// </param>
/// <param name="NotRunIsolated">
/// What its runner was given to leave out as it ran inside the operating system's isolation, for each test it names starts one of its own
/// (<see cref="Execution.LegEntry.NotRunIsolated"/>): not run, whatever the leg came to. Null where nothing was left out for it.
/// </param>
public sealed record FlowStepLeg(
    string Leg,
    string Verdict,
    double? Seconds = null,
    double? AdmittedAfter = null,
    IReadOnlyList<FlowStepPhase>? Phases = null,
    int? Errors = null,
    int? Warnings = null,
    int? FailedTests = null,
    int? Unparsed = null,
    IReadOnlyList<FlowStepShard>? Shards = null,
    IReadOnlyList<string>? NotRunIsolated = null)
{
    /// <summary>What <paramref name="line"/>, a leg's line of its ledger, says the leg did - the one reading of it, live or read back.</summary>
    /// <param name="line">The leg's line.</param>
    public static FlowStepLeg Of(Execution.LedgerLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var digest = line.Digest;

        return new FlowStepLeg(
            line.Leg,
            Execution.Verdicts.Display(line.Verdict),
            line.Duration > TimeSpan.Zero ? line.Duration.TotalSeconds : null,
            line.Admission?.WaitedSeconds,
            line.Phases.Count == 0 ? null : [.. line.Phases.Select(phase => new FlowStepPhase(phase.Phase, phase.Duration.TotalSeconds))],
            digest?.Errors,
            digest?.Warnings,
            digest is null ? null : digest.Failed + digest.Errored + digest.TimedOut + digest.Crashed,
            digest?.UnparsedCount,
            line.Shards is { } shards ? [.. shards.Ran.Select(shard => new FlowStepShard(shard.Index, shard.Count, shard.Seconds, shard.Verdict, shard.Units))] : null,
            line.NotRunIsolated.Count > 0 ? line.NotRunIsolated : null);
    }

    /// <summary>Whether <paramref name="other"/> is the same leg's record: every member, its phases and its shards in order.</summary>
    /// <param name="other">The record, or <see langword="null"/>.</param>
    public bool Equals(FlowStepLeg? other)
        => other is not null
            && string.Equals(Leg, other.Leg, StringComparison.Ordinal)
            && string.Equals(Verdict, other.Verdict, StringComparison.Ordinal)
            && Seconds == other.Seconds
            && AdmittedAfter == other.AdmittedAfter
            && (Phases is null ? other.Phases is null : other.Phases is not null && Phases.SequenceEqual(other.Phases))
            && Errors == other.Errors
            && Warnings == other.Warnings
            && FailedTests == other.FailedTests
            && Unparsed == other.Unparsed
            && (Shards is null ? other.Shards is null : other.Shards is not null && Shards.SequenceEqual(other.Shards))
            && (NotRunIsolated is null ? other.NotRunIsolated is null : other.NotRunIsolated is not null && NotRunIsolated.SequenceEqual(other.NotRunIsolated, StringComparer.Ordinal));

    /// <summary>The record's hash, over every member, its phases and its shards in order.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Leg, StringComparer.Ordinal);
        hash.Add(Verdict, StringComparer.Ordinal);
        hash.Add(Seconds);
        hash.Add(AdmittedAfter);

        foreach (var phase in Phases ?? [])
        {
            hash.Add(phase);
        }

        hash.Add(Errors);
        hash.Add(Warnings);
        hash.Add(FailedTests);
        hash.Add(Unparsed);

        foreach (var shard in Shards ?? [])
        {
            hash.Add(shard);
        }

        foreach (var left in NotRunIsolated ?? [])
        {
            hash.Add(left, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <summary>What is wrong with this leg's record; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a leg names no leg"
            : Seconds is < 0 || AdmittedAfter is < 0 || Phases?.Any(phase => phase.Seconds < 0) == true || Shards?.Any(shard => shard.Seconds < 0) == true ? $"the leg '{Leg}' holds a negative time"
            : null;
}

/// <summary>One shard of a leg's tests, as its ledger keeps it (<see cref="Testing.Shards.LegShard"/>).</summary>
/// <param name="Index">Which it is, from one.</param>
/// <param name="Count">How many the leg's units were dealt to.</param>
/// <param name="Seconds">How long its runner worked.</param>
/// <param name="Verdict">What it came to.</param>
/// <param name="Units">How many units it was dealt.</param>
public sealed record FlowStepShard(int Index, int Count, double Seconds, string Verdict, int Units);

/// <summary>One phase of a leg, and its time.</summary>
/// <param name="Phase">The phase, as the leg's ledger names it.</param>
/// <param name="Seconds">Its time.</param>
public sealed record FlowStepPhase(string Phase, double Seconds);

/// <summary>
/// The price a turn's cost was counted at, as the configuration gave it when it was counted: the set of the model's
/// prices that priced it - the large-prompt set's where that set did - and its provider's price of a search where it made
/// one (<see cref="Of"/>).
/// </summary>
/// <param name="Provider">The provider.</param>
/// <param name="Model">The model.</param>
/// <param name="Currency">The currency the prices are in.</param>
/// <param name="ReadOn">When the numbers were read, as the configuration records it.</param>
/// <param name="InputMiss">Per million input tokens not read from the cache.</param>
/// <param name="InputHit">Per million input tokens read from the cache.</param>
/// <param name="Output">Per million output tokens.</param>
/// <param name="CacheWrite">Per million tokens written to the cache.</param>
/// <param name="CacheWrite1h">Per million tokens written to the one-hour cache.</param>
/// <param name="PerThousandSearches">Per thousand web searches; null where the turn made none, or its provider gives no price of one.</param>
public sealed record FlowStepPrice(
    string Provider,
    string Model,
    string Currency,
    string? ReadOn = null,
    double? InputMiss = null,
    double? InputHit = null,
    double? Output = null,
    double? CacheWrite = null,
    double? CacheWrite1h = null,
    double? PerThousandSearches = null)
{
    /// <summary>
    /// The price of <paramref name="model"/> under <paramref name="provider"/> that priced a turn of <paramref name="usage"/>,
    /// as the configuration gives it now: the prices the one choice of a price chose (<see cref="AgentPrices.SetOf"/>) - the
    /// large-prompt set where the turn's prompt was over its bound, the flat prices otherwise, and the provider's price of a
    /// search where the turn made one - so the copy an attempt's part keeps is the prices each of its turns was counted at
    /// (<see cref="FlowStepAttempt.Charged"/>).
    /// </summary>
    /// <param name="provider">The model's provider.</param>
    /// <param name="model">The model's entry.</param>
    /// <param name="usage">The turn's usage.</param>
    public static FlowStepPrice Of(Configuration.AgentProviderConfig provider, Configuration.AgentModelConfig model, AgentUsage usage)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);

        var set = AgentPrices.SetOf(provider, model, usage);

        return new FlowStepPrice(
            provider.Name,
            model.Code,
            provider.Currency is { Length: > 0 } currency ? currency : AgentPrices.BudgetCurrency,
            provider.ReadOn,
            set.InputMiss,
            set.InputHit,
            set.Output,
            set.CacheWrite,
            set.CacheWrite1h,
            set.PerThousandSearches);
    }
}

/// <summary>The tool calls one attempt made, by tool name.</summary>
/// <param name="Tool">The tool, as the agent named it.</param>
/// <param name="Calls">How many times the agent called it, each counted as it began.</param>
/// <param name="Failed">How many of its calls ran and failed, each counted as it ended - a denied one never among them.</param>
/// <param name="Denied">How many times a call of it was denied, by the policy or the client's own.</param>
public sealed record FlowStepToolUse(string Tool, int Calls, int Failed, int Denied = 0)
{
    /// <summary>What is wrong with this use; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Tool) ? "a tool use names no tool"
            : Calls < 0 || Failed < 0 || Denied < 0 || Failed > Calls ? $"the tool '{Tool}' was called {CallsSaid}, {Failed.ToString(CultureInfo.InvariantCulture)} of them failing and {Denied.ToString(CultureInfo.InvariantCulture)} denied"
            : null;

    /// <summary>
    /// How many times the tool was called, as a message says it (<see cref="ReportText.Times"/>); a count below one, which
    /// no call made, is said as the number the record holds, which no count's word says.
    /// </summary>
    private string CallsSaid => Calls < 1 ? $"{Calls.ToString(CultureInfo.InvariantCulture)} times" : ReportText.Times(Calls);

    /// <summary>Two lists of uses as one, each tool's counts summed, in the order of the tools' names; null where both are.</summary>
    /// <param name="held">The uses held.</param>
    /// <param name="more">The uses to add.</param>
    public static IReadOnlyList<FlowStepToolUse>? Merged(IReadOnlyList<FlowStepToolUse>? held, IReadOnlyList<FlowStepToolUse>? more)
        => held is null ? more
            : more is null ? held
            : [.. held.Concat(more)
                .GroupBy(use => use.Tool, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new FlowStepToolUse(group.Key, group.Sum(use => use.Calls), group.Sum(use => use.Failed), group.Sum(use => use.Denied)))];
}

/// <summary>What the attempts of one instance used, summed: every token, every dollar, the turns and the uncounted reasons.</summary>
/// <param name="Tokens">The tokens every attempt used, by kind; null where none was reported.</param>
/// <param name="Usd">
/// What they cost, as far as each part could be counted; null where nothing was counted. Summed exactly and rounded once
/// (<see cref="ExactSum"/>) by the entries that hold them (<see cref="FlowStepEntries"/>), so it is the same to the last bit
/// however the turns were charged and whoever sums it - a session as it charges, a resume, a reader of the attempts. The
/// run's spend is the exact sum of its steps' spends (<see cref="FlowStepMeasure.Spent"/>), never of these totals as each
/// is rounded.
/// </param>
/// <param name="Uncounted">Why the rest could not be counted; null where every part was.</param>
/// <param name="Turns">The turns every agent attempt made - the model's answers, one response each (<see cref="FlowStepAttempt.Turns"/>); null where the instance ran no agent.</param>
public sealed record FlowStepTotals(
    AgentUsage? Tokens = null,
    double? Usd = null,
    string? Uncounted = null,
    int? Turns = null)
{
    /// <summary>
    /// The totals of <paramref name="attempts"/>, as the record holds them: each member null where no attempt holds any of
    /// it - read from the entries that keep them (<see cref="FlowStepEntries.Totals"/>), the one owner of a step's totals.
    /// </summary>
    /// <param name="attempts">The attempts.</param>
    public static FlowStepTotals Of(IReadOnlyList<FlowStepAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        return FlowStepEntries.Of(attempts).Totals;
    }

    /// <summary>
    /// What is wrong with the dollars <paramref name="usd"/> <paramref name="what"/> cost, as a record holds them; null where
    /// nothing is: the one rule of an amount an attempt, a part of it or an advice cost. An amount is a finite number - it is
    /// summed exactly (<see cref="ExactSum"/>), which only a finite number is - and never below zero.
    /// </summary>
    /// <param name="what">What cost it, as the problem names it: "it" for an attempt.</param>
    /// <param name="usd">The amount, or null where none was counted.</param>
    internal static string? CostProblem(string what, double? usd)
        => usd is not { } amount ? null
            : !double.IsFinite(amount) ? $"{what} cost {amount.ToString(CultureInfo.InvariantCulture)} USD, which is not a finite number"
            : amount < 0 ? $"{what} cost {amount.ToString("0.0000", CultureInfo.InvariantCulture)} USD"
            : null;
}
