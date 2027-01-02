using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The words a step that has not started is said to wait on in its record where no step it depends on holds it: the
/// admission writes each from here, and every reader of a run's records reads each by its word here, so the walk that
/// decides and the facts a run is asked about read one wait one way. Each holds a space, and a step's name never does,
/// so none is ever read as a step of the same name.
/// </summary>
public static class FlowWaits
{
    /// <summary>A claim another step holds, or one a step before it in the walk waits for.</summary>
    public const string Claim = "a claim";

    /// <summary>The run to be quiet: an <c>alone</c> step running, or one waiting for nothing else to run.</summary>
    public const string Quiet = "the run to be quiet";

    /// <summary>
    /// Admission's first look: a ready step put in its queue - or in another, or among those asked one by one - since the
    /// last admission walk, which no walk has weighed there yet. A record made before the next walk says this of it, never
    /// a word of its queue that no walk said of it; the next walk's record says what that walk found.
    /// </summary>
    public const string NotWeighed = "not yet weighed";

    /// <summary>Room among the reasoning agents the run lets run at once.</summary>
    public const string ReasoningAgents = "reasoning agents";

    /// <summary>Room among the processes the run lets run at once.</summary>
    public const string ParallelProcesses = "parallel processes";

    /// <summary>Room among the agents the run lets be open at once.</summary>
    public const string OpenAgents = "open agents";

    /// <summary>The run's resume: a hard stop or a pause under way, or a step a stop left stopped.</summary>
    public const string Resume = "the resume";

    /// <summary>The always phase, which begins once the rest of the run is quiescent.</summary>
    public const string Always = "the always phase";

    /// <summary>A stop under way to end: a stopping run starts its always steps alone.</summary>
    public const string Stop = "the stop to end";

    /// <summary>
    /// An issue's triage or fix at work beside the always phase, which an always step starts after, so what it is told of
    /// the run's issues is true when it is told.
    /// </summary>
    public const string IssueWork = "an issue's triage or fix to end";

    /// <summary>
    /// Every issue met that was there before the run to be decided, by its triage or by a person, and its fix to end: what a
    /// step that takes the run's issues starts after.
    /// </summary>
    public const string IssuesDecided = "each older issue to be decided, and its fix to end";

    /// <summary>An issue that stops the step, which ended done, its triage or its fix still to come, or the step's own rerun after it.</summary>
    /// <param name="title">The issue, in one line.</param>
    /// <param name="triage">The spelling of its triage, as every line a person reads names it.</param>
    /// <param name="others">How many more issues it waits for so.</param>
    /// <param name="by">What fixes it for this step, where another's triage or a visit of the recovery does; null where neither is known yet.</param>
    public static string Issue(string title, string triage, int others, string? by = null)
        => $"the issue '{title}' ({triage}), which stops it{(by is null ? string.Empty : $" and which {by}")}{(others > 0 ? $", and {ReportText.Counted(others, "more issue")} that stop it" : string.Empty)}";

    /// <summary>A test red before both work items that name it, which the first of them mends for both: what the other's repair waits for.</summary>
    /// <param name="item">How the work item that mends it is said.</param>
    /// <param name="test">The test.</param>
    public static string MendedBy(string item, string test) => $"{item} to fold its work, which mends '{test}'";

    /// <summary>
    /// What a step an issue stopped waits for once that issue is settled by itself, while another that names it may still have it
    /// fixed: the run looks at that as it goes on, in this session or, where this one gives nothing more, in the next.
    /// </summary>
    /// <param name="title">The issue, in one line.</param>
    /// <param name="triage">The spelling of its triage.</param>
    /// <param name="others">How many more issues it waits for so.</param>
    public static string Settling(string title, string triage, int others)
        => $"the run to go on past the issue '{title}' ({triage}){(others > 0 ? $", and {ReportText.Counted(others, "more issue")}" : string.Empty)}, which stopped it";

    /// <summary>What a step a person had run again waits for once all that stopped it is settled: the attempt that answer gave it.</summary>
    public const string NextAttempt = "its next attempt, which the answer to its failure gave it";

    /// <summary>What a paused agent waits for where an issue stops a step: that step going on.</summary>
    /// <param name="step">The spelling of the step the issue stops.</param>
    /// <param name="waits">What that step waits for (<see cref="Issue"/>); null while its issues are still to be triaged.</param>
    public static string GoOn(string step, string? waits) => $"'{step}' to go on, which waits for {waits ?? "the older issues it met to be triaged"}";

    /// <summary>
    /// What a paused agent waits for that no stopped step works in, paused as an issue stopped a step of the work item, or the group, it
    /// was made in: as true while the step is stopped as once it goes on, so it is said once however many steps are stopped there in turn.
    /// </summary>
    /// <param name="group">The spelling of the work item, the round or the group.</param>
    public static string StepOf(string group) => $"a step of '{group}' to run in it, paused as an older issue stopped a step there";

    /// <summary>What a paused agent of a fix that is over waits for: nothing of the run's.</summary>
    /// <param name="visit">The spelling of the visit of the recovery it was made in.</param>
    public static string FixOver(string visit) => $"nothing, for the fix it was made for, '{visit}', is over: it is there to be looked at";

    /// <summary>What a paused agent waits for once nothing keeps its work standing still.</summary>
    public const string ASeat = "a seat of maxOpenAgents, as a step in it is to run";

    /// <summary>What an idle agent waits for that gave its seat up, as nothing in the run ran and a fix or an agent whose issue is settled waited for one.</summary>
    public const string SeatGivenUp = "a seat of maxOpenAgents, which it gave up while nothing ran, for work that was to go on first";

    /// <summary>An advice of the step's own question that was ended, or that weighs a person's words to change its answer, until the loop has read its end (<c>Advising.Ended</c>), or let go of it at the drain's bound.</summary>
    public const string Advice = "an advice to end";

    /// <summary>A triage of a small issue another's visit checks with its own (<see cref="FlowIssueGroup"/>).</summary>
    /// <param name="visit">That triage, by its whole spelling.</param>
    public static string CheckedIn(string visit) => $"'{visit}' to answer, whose visit checks its issue too";

    /// <summary>A triage judged in one visit with the issue a small mend is of, whose own is mended with it (<see cref="OlderIssueSize"/>).</summary>
    /// <param name="triage">That triage, by its whole spelling.</param>
    public static string MendedTogether(string triage) => $"'{triage}' to end, whose issue is mended with this one";

    /// <summary>A redirect not yet made, which will reset the step.</summary>
    public const string Redirect = "a redirect";

    /// <summary>
    /// A plan update under way, planned by <paramref name="planner"/>: nothing starts outside what its hold covers - the scope
    /// it is planned in and every other iteration of the loop that scope is one of - until its plan stands; and, inside an
    /// iteration whose loop's bound question was withdrawn for it, nothing after the deciding step starts until that step
    /// has decided anew.
    /// </summary>
    /// <param name="planner">The spelling of the step instance that plans the update, as every line a person reads names it.</param>
    public static string Hold(string planner) => $"hold {planner}";

    /// <summary>The step whose work the planning of an update goes on with, in flight or still to run: the planning starts once it has ended.</summary>
    /// <param name="first">The spelling of that step's instance, as every line a person reads names it.</param>
    public static string Resumes(string first) => $"resumes {first}";

    /// <summary>The run bringing the step's instance to rest for a plan update: nothing starts in it.</summary>
    /// <param name="update">The update's id.</param>
    public static string EndedForUpdate(string update) => $"ended for update {update}";

    /// <summary>
    /// The answer to a question another asked: a loop's that decides at a step of its own, at its bound, where nothing of the
    /// iteration starts until it says whether the loop goes on or ends; or one of a person's disagreement with a work item,
    /// which the run's end waits for.
    /// </summary>
    /// <param name="question">The question's id.</param>
    public static string Answer(string question) => $"{AnswerTo}{question}";

    /// <summary>
    /// The fix of an issue the recovery is making, which the step's work item needs or which holds files it owns: the item
    /// has not begun, and starts once the fix's visit has ended, so it builds on the tree the fix leaves
    /// (<see cref="FlowIssueHold"/>).
    /// </summary>
    /// <param name="title">The issue's title.</param>
    /// <param name="fixer">The spelling of what fixes it, as every line a person reads names it: the recovery's visit, or the triage that sent it while that visit waits to be made.</param>
    /// <param name="paths">The paths the issue holds that the item owns; none where it holds none of them.</param>
    /// <param name="needed">Whether the item names the issue among those whose fix it needs.</param>
    public static string Fix(string title, string fixer, IReadOnlyList<string> paths, bool needed = false)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var holds = paths.Count > 0 ? $"which holds {string.Join(", ", paths)}" : null;
        var why = (needed, holds) switch
        {
            (true, null) => "which it needs",
            (true, { } held) => $"which it needs and {held}",
            (false, { } held) => held,
            (false, null) => throw new ArgumentException("a fix holds the item for a need or for the paths it holds, and neither is given", nameof(paths)),
        };

        return $"the fix of '{title}' ({fixer}), {why}";
    }

    /// <summary>The step's codebase graph, before its agent begins: compared with the tree the step works in, and what changed there taken in.</summary>
    public const string CodebaseGraph = "its codebase graph to hold the tree as it stands";

    /// <summary>What the launch of a reason step's agent waits for at its client's gate, before it begins.</summary>
    /// <param name="why">What holds it, with the setting that says so, as the gate says it (<see cref="Agents.ClientGate"/>).</param>
    public static string Launch(string why) => $"its agent's launch: {why}";

    /// <summary>The machine a step's legs run on, its dispatch queue: every leg of the step still to run waits its turn there.</summary>
    public const string MachineQueue = "the machine's queue";

    /// <summary>The step whose fold ended part way in a session before, its write cut off: a step that takes the main tree as it stands starts once it has ended.</summary>
    /// <param name="fold">The spelling of that step's instance, as every line a person reads names it.</param>
    public static string RestOfFold(string fold) => $"the rest of the fold of {fold}, cut off as it wrote the main tree";

    /// <summary>The machine a step's legs run on, its memory in use: every leg of the step still to run waits for it to fall.</summary>
    public const string MachineMemory = "the machine's memory";

    /// <summary>The machine a step's legs run on, the room its builds need: every leg of the step still to run waits for it.</summary>
    public const string MachineRoom = "the machine's room";

    /// <summary>Room on the disk for the worktree the step makes for its agent: the step has none of <c>maxOpenAgents</c> meanwhile, and is asked again as anything of the run ends, and every little while beside.</summary>
    /// <param name="shortOf">What the worktree needs and what is free, as it was read when the wait began: who holds the rest of it said last, for <see cref="ForAModel"/> to leave out.</param>
    public static string Disk(Worktrees.TreeRoomShort shortOf)
    {
        ArgumentNullException.ThrowIfNull(shortOf);

        return $"{OnTheDisk}{shortOf.Unnamed}; an agent of a run deleted, a build ended or anything removed there frees it ('dssharness clean' says what can go)"
            + (shortOf.Unnamed == shortOf.Said ? string.Empty : $"{HeldBy}{string.Join("; ", shortOf.Holders)}");
    }

    /// <summary>Whether <paramref name="wait"/> is a wait for room on the disk (<see cref="Disk"/>).</summary>
    /// <param name="wait">One word of a record's <c>waitsOn</c>.</param>
    internal static bool IsOfTheDisk(string wait) => wait.StartsWith(OnTheDisk, StringComparison.Ordinal);

    /// <summary>
    /// <paramref name="wait"/> as a model is told it: a wait for room on the disk without the names of those that hold it, which are other trees' and may be
    /// other repositories'; every other as it stands.
    /// </summary>
    /// <param name="wait">What a step waits on, as its record says it.</param>
    public static string ForAModel(string wait)
    {
        ArgumentNullException.ThrowIfNull(wait);

        return wait.StartsWith(OnTheDisk, StringComparison.Ordinal) && wait.IndexOf(HeldBy, StringComparison.Ordinal) is >= 0 and var at ? wait[..at] : wait;
    }

    /// <summary>The words who holds the room is said after, last in a wait for it (<see cref="Disk"/>).</summary>
    private const string HeldBy = "; held by ";

    /// <summary>The words that begin a wait for room on the disk (<see cref="Disk"/>).</summary>
    private const string OnTheDisk = "room on the disk: ";

    /// <summary>Another run, which holds the tree or the build directory a step's legs work in: every leg of the step still to run waits for it to let go.</summary>
    public const string AnotherRun = "another run in its tree";

    /// <summary>
    /// Whether <paramref name="wait"/> is a wait for room - a claim, the run to be quiet, a counter of the run's limits,
    /// admission's first look (<see cref="NotWeighed"/>), or the machine its legs run on holding them in its queue, for its
    /// memory or for its room, room on the disk for a worktree, or another run holding what they work in - which only the run's or the machine's own pace ends, and whose length no step's time says.
    /// </summary>
    /// <param name="wait">One word of a record's <c>waitsOn</c>.</param>
    public static bool ForRoom(string wait)
        => wait is Claim or Quiet or NotWeighed or ReasoningAgents or ParallelProcesses or OpenAgents or MachineQueue or MachineMemory or MachineRoom or AnotherRun
            || wait.StartsWith(OnTheDisk, StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="wait"/> is a wait on a person: a question's own id, which the step that asked it waits on,
    /// or the answer to one another asked (<see cref="Answer"/>) - a wait a person ends, whether or not an engine
    /// runs while it is open.
    /// </summary>
    /// <param name="wait">One word of a record's <c>waitsOn</c>.</param>
    public static bool ForAPerson(string wait)
        => FlowQuestionIds.IsWellFormed(wait) || (wait.StartsWith(AnswerTo, StringComparison.Ordinal) && FlowQuestionIds.IsWellFormed(wait[AnswerTo.Length..]));

    /// <summary>The words that begin a wait on the answer to a question (<see cref="Answer"/>).</summary>
    private const string AnswerTo = "the answer to ";
}
