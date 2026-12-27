namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// One ask for a safe pause: who asked (an <c>interrupt</c> typed at the terminal, the <c>command</c>
/// <c>pause-orchestrator</c>, a <c>frontEnd</c>, the engine itself for the <c>budget</c>, a reason step whose every
/// account is at its limit or whose provider's service failed - <c>limits</c> - or the engine's own poller, which can no
/// longer read what is asked of the engine - <c>poller</c>), and whether the machine steps in progress are stopped too.
/// </summary>
/// <param name="Cause">Who asked for the pause.</param>
/// <param name="All">Whether the machine steps in progress are stopped as well as left to finish.</param>
public sealed record FlowPauseRequest(string Cause, bool All)
{
    /// <summary>
    /// The cause of a pause the engine's poller asks for itself, where it can no longer read what is asked of the engine:
    /// its own, never a person's - so a session reads whether a place the poller met paused the run from this alone, never
    /// from a cause a person's pause carries too.
    /// </summary>
    public const string Poller = "poller";

    /// <summary>Every cause a pause is asked by, as the run's state names it.</summary>
    public static readonly IReadOnlyList<string> Causes = ["interrupt", "command", "frontEnd", "budget", "limits", Poller];
}

/// <summary>
/// The handoff a reason step stopped while reasoning leaves: its text - the agent's own account where it answered,
/// the engine's from what it holds where it did not - who wrote it, and why the engine wrote one where it did.
/// </summary>
/// <param name="Text">The handoff's text, as the step's next attempt is given it.</param>
/// <param name="By">Who wrote it: <c>agent</c> or <c>engine</c>.</param>
/// <param name="Why">Why the engine wrote it, where it did: the bound the handoff turn was given, the run stopped, or the engine's process ended.</param>
public sealed record FlowHandoff(string Text, string By, string? Why = null)
{
    /// <summary>
    /// The handoff the engine writes where the agent gave none - the one way it writes one: its first line says so and
    /// why (<see cref="FlowHandoffRecord.EngineMark"/>), the rest is what it holds. Why is said on that one line, its
    /// breaks and its closing stop taken out, so what <see cref="FlowHandoffRecord.Of"/> reads back from the text is the
    /// record this handoff is written with.
    /// </summary>
    /// <param name="why">Why the engine wrote it: the bound passed, the turn failed and with what, the run stopped, the engine's process ended.</param>
    /// <param name="body">What it holds beyond why, on the lines after; null where nothing.</param>
    public static FlowHandoff ByEngine(string why, string? body = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        var said = string.Join(' ', why.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');

        return new FlowHandoff($"{FlowHandoffRecord.EngineMark}{said}.{(body is null ? string.Empty : "\n" + body)}", "engine", said);
    }
}

/// <summary>
/// What a run's reasoning has spent against its budget: what the clients reported in tokens and dollars, and the time
/// reason steps ran - each counted for reason steps alone, an advice among them. Its dollars are the one fold of what
/// the engine's agents spend (<see cref="FlowDollars"/>): a part whose cost could not be counted leaves them not known
/// past what was, never charged as nothing. Its tokens and dollars are the sum of the run's instances' measures and the
/// run's own (<see cref="RunsOwn"/>), charged with each part where the part is charged to its instance or the run and
/// summed from them again at a resume - with what a build that kept no measures recorded before them
/// (<see cref="Unmeasured"/>) - never a count of their own.
/// </summary>
public sealed class FlowBudgetSpent
{
    /// <summary>
    /// What the run spent before its steps' measures were kept - recorded by a build that kept the run's spend alone - which
    /// no instance's measure holds and the run's total carries whole; null where every part was measured.
    /// </summary>
    public FlowUnmeasuredSpend? Unmeasured { get; internal set; }

    /// <summary>
    /// The run's own measure: what the advisor spent recommending on the run's own question - its budget's - which no
    /// step asked, so no instance's measure holds it; its <see cref="FlowStepMeasure.Advice"/> alone is ever set, and
    /// <c>flow.json</c> keeps it beside the steps' (<see cref="FlowBudgetRecord.Advice"/>). Null where none was spent.
    /// </summary>
    public FlowStepMeasure? RunsOwn { get; internal set; }

    /// <summary>What the reason steps cost, as far as each part's cost could be counted, and why the rest is not known where it is not.</summary>
    public FlowDollars Dollars { get; internal set; }

    /// <summary>What the reason steps cost, in United States dollars, as far as each part's cost could be counted.</summary>
    public double Usd => Dollars.Counted;

    /// <summary>Why a part's cost could not be counted - the first such part's - so the dollars are not known past <see cref="Usd"/>; null where every part's was.</summary>
    public string? Uncounted => Dollars.Uncounted;

    /// <summary>Every token the clients reported: input, cache write, cache read and output.</summary>
    public long Tokens { get; internal set; }

    /// <summary>The time reason steps ran, in minutes: two that reason at once count twice.</summary>
    public double Minutes { get; internal set; }

    /// <summary>
    /// The grant of the budget under which the run's dollars reached its reserve whatever their count says - a launch the
    /// run's share ended, or a part whose cost could not be counted in a run budgeted in dollars - kept with what was spent
    /// so the change that met it writes it, and a resume reads it back; null where none did.
    /// </summary>
    public int? ReserveMetAt { get; internal set; }

    /// <summary>
    /// What was spent as it stands now, as <c>flow.json</c> holds it: a value, so a snapshot taken now and written later -
    /// held while a session's start is - says the run as it stood when it was taken, never what was spent since.
    /// </summary>
    public FlowBudgetRecord Recorded() => new(Usd, Tokens, Minutes, Uncounted, ReserveMetAt, Unmeasured, RunsOwn?.Advice);

    /// <summary>
    /// What a build that kept no measures recorded of the run's spend, as <paramref name="file"/> holds it: its own
    /// <c>spent.unmeasured</c>, or - where an earlier build wrote none and no step of it holds a measure - what its
    /// <c>spent</c> says, carried whole; null where every part was measured. Read by the resume and the report alike.
    /// </summary>
    /// <param name="file">The run's state.</param>
    internal static FlowUnmeasuredSpend? UnmeasuredOf(FlowFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return file.Spent.Unmeasured
            ?? (file.Steps.All(step => step.Measure is null) && (file.Spent.Usd > 0 || file.Spent.Tokens > 0 || file.Spent.Uncounted is not null)
                ? new FlowUnmeasuredSpend(file.Spent.Usd, file.Spent.Tokens, file.Spent.Uncounted)
                : null);
    }

    /// <summary>
    /// The one fold of the run's spend from what holds it: every instance's measure (<see cref="FlowStepMeasure.Spent"/>), the
    /// run's own advice (<see cref="RunsOwn"/>) and what a build that kept no measures recorded (<see cref="Unmeasured"/>),
    /// the dollars summed exactly and rounded once - so a resume's sum and a report's are the same to the bit, and the same as
    /// the session's charges made them. A sum past the largest double is refused
    /// (<see cref="Agents.AgentPrices.Counted"/>).
    /// </summary>
    /// <param name="measures">The instances' measures; a null one holds nothing.</param>
    /// <param name="runsOwn">What the advisor spent on the run's own question; null where nothing was.</param>
    /// <param name="unmeasured">What a build that kept no measures recorded; null where every part was measured.</param>
    internal static (FlowDollars Dollars, long Tokens) Summed(IEnumerable<FlowStepMeasure?> measures, FlowStepAdvice? runsOwn, FlowUnmeasuredSpend? unmeasured)
    {
        ArgumentNullException.ThrowIfNull(measures);

        var dollars = unmeasured is { } before ? new FlowDollars(before.Usd, before.Uncounted) : default;
        var tokens = unmeasured?.Tokens ?? 0;

        foreach (var measure in measures.Append(runsOwn is { } own ? new FlowStepMeasure(Advice: own) : null).OfType<FlowStepMeasure>())
        {
            var spent = measure.Spent;
            dollars = dollars.Plus(spent.Dollars);
            tokens += spent.Tokens;
        }

        _ = Agents.AgentPrices.Counted(dollars.Counted, "what the run spent", () => "its steps, as their records hold them");
        return (dollars, tokens);
    }

    /// <summary>
    /// Charges one part of the run's reasoning - a turn of a reason step, an advice - by the
    /// one fold of its dollars; where the run's dollars with it pass the largest double, the charge is
    /// refused naming <paramref name="pricedAt"/> (<see cref="Agents.AgentPrices.Counted"/>), nothing charged.
    /// </summary>
    /// <param name="tokens">The tokens it used.</param>
    /// <param name="dollars">What it cost, or why that could not be counted.</param>
    /// <param name="pricedAt">The prices it was counted at, as the refusal names them.</param>
    internal void Charge(long tokens, FlowDollars dollars, Func<string> pricedAt)
    {
        var sum = Dollars.Plus(dollars);
        _ = Agents.AgentPrices.Counted(sum.Counted, "what the run spent", pricedAt);

        Tokens += tokens;
        Dollars = sum;
    }

    /// <summary>
    /// Charges one change of a measure's spend - a turn charged into a step's attempt, an advice kept on a step or on the
    /// run's own measure - by what it moved that spend (<see cref="FlowDollars.Moved"/>): the one place the run's dollars
    /// grow, so they are always the exact sum of its measures' to the bit, however each attempt's or advice's own dollars
    /// were rounded as its parts were added, and the sum a resume makes of them again is the same.
    /// </summary>
    /// <param name="before">The measure before the change.</param>
    /// <param name="after">The measure after it.</param>
    /// <param name="tokens">The tokens the part used.</param>
    /// <param name="part">What the part cost, or why that could not be counted.</param>
    /// <param name="pricedAt">The prices the part was counted at, as a refusal of a sum past the largest double names them.</param>
    /// <returns>The dollars charged, with the part's reason where it gives one.</returns>
    internal FlowDollars Charged(FlowStepMeasure before, FlowStepMeasure after, long tokens, FlowDollars part, Func<string> pricedAt)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var dollars = FlowDollars.Moved(before.Spent.Dollars, after.Spent.Dollars, part);
        Charge(tokens, dollars, pricedAt);
        return dollars;
    }
}

/// <summary>
/// The bound in dollars a reason step's agent is held to: its own, or what is left of the run's budget before its
/// reserve where that is less - the one place the two meet - so one long launch cannot spend through the reserve, which
/// is what the handoffs are written in. The advisor is never held to it: an advice is bounded by its own definition
/// alone (<see cref="AdvisorRunner"/>), and none is begun once the reserve is reached until a person allows the run more.
/// </summary>
public static class FlowRunBudget
{
    /// <summary>
    /// The bound the agent is held to; null where neither its own definition nor the run bounds it. A share past the largest
    /// number a cost is counted in is refused (12, <see cref="ShareProblem"/>) - the engine refuses the step it would hold
    /// before any runner is asked - never cast past a decimal's range.
    /// </summary>
    /// <param name="own">The agent's own bound, as its definition says it; null where it says none.</param>
    /// <param name="left">What is left of the run's budget in dollars before its reserve; null where the run budgets no dollars.</param>
    /// <exception cref="Results.HarnessException">Where the run's share is past the largest number a cost is counted in.</exception>
    public static decimal? Bound(decimal? own, double? left)
        => left is not { } run ? own
            : ShareProblem(run) is { } past ? throw new Results.HarnessException(Results.HarnessExit.ConfigInvalid, past)
            : Agents.AgentPrices.Decimal(Math.Round(Math.Max(0, run), 6, MidpointRounding.ToZero)) is var share && (own is not { } mine || share < mine) ? share
            : own;

    /// <summary>
    /// What is wrong with <paramref name="left"/>, what is left of the run's dollars before its reserve, as a share an agent
    /// is held to; null where nothing is. <c>budget.usd</c> is held within the largest number a cost is counted in where the
    /// workflow is checked, but each grant of more allows it once again, so the share may pass it: such a share holds an
    /// agent to no bound a cost can be counted against, and the step it would hold is refused, naming the key - the one rule
    /// of the share's range (<see cref="Agents.AgentPrices.PastCountingProblem"/>), read by the engine before a reason
    /// step's runner is asked and by <see cref="Bound"/>.
    /// </summary>
    /// <param name="left">What is left of the run's budget in dollars before its reserve.</param>
    public static string? ShareProblem(double left)
        => Agents.AgentPrices.PastCountingProblem("what is left of budget.usd before its reserve, the amount allowed once again by each grant of more,", left) is { } past
            ? $"{past}; a reason step is held to no share no cost can be counted against: start the run again with a smaller budget.usd; where it still stands, stop it or answer its open question with abort first"
            : null;

    /// <summary>
    /// Whether the run's share, and not the agent's own bound, is what ended an agent at its budget: where the run's is
    /// less than its own, or the agent has none - so the run pauses for its budget rather than asking the step's own
    /// question.
    /// </summary>
    /// <param name="own">The agent's own bound, as its definition says it; null where it says none.</param>
    /// <param name="left">What is left of the run's budget in dollars before its reserve; null where the run budgets no dollars.</param>
    public static bool RunsShareBinds(decimal? own, double? left)
        => left is not null && Bound(own, left) != own;
}

/// <summary>
/// A safe pause the run is under or was ended by: what asked for it, when it began, whether the machine steps were
/// stopped too, and every handoff it wrote.
/// </summary>
public sealed class FlowPauseState
{
    /// <summary>Who asked for the pause, one of <see cref="FlowPauseRequest.Causes"/>.</summary>
    public string Cause { get; internal init; }

    /// <summary>
    /// Whether the machine steps in progress were stopped too - by the pause's own request, or by a later request
    /// that said <c>all</c> after one that did not.
    /// </summary>
    public bool All { get; internal set; }

    /// <summary>When the pause began.</summary>
    public DateTimeOffset BeganAt { get; internal init; }

    /// <summary>When the pause completed - its last handoff written and everything it left running recorded; null while it records.</summary>
    public DateTimeOffset? CompletedAt { get; internal set; }

    /// <summary>Every step that handed off, in the order the handoffs were written, by instance id.</summary>
    public IReadOnlyList<string> Handoffs => _handoffs;

    internal readonly List<string> _handoffs = [];

    internal FlowPauseState(string cause, bool all, DateTimeOffset beganAt)
    {
        Cause = cause;
        All = all;
        BeganAt = beganAt;
    }

    /// <summary>
    /// The pause as it stands now, as <c>flow.json</c> holds it: a value, so a snapshot taken now and written later says
    /// the pause as it stood when it was taken, never a handoff written or a completion since.
    /// </summary>
    public FlowPauseRecord Recorded() => new(Cause, All, BeganAt, [.. _handoffs], CompletedAt);
}
