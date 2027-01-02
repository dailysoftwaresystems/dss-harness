using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One instance of a check, as the texts of what a run checked read it from the run's records.</summary>
/// <param name="Instance">The instance's id.</param>
/// <param name="Kind">What check it is: its step's type, or <c>independent</c> for a reason step that is one.</param>
/// <param name="WorksIn">The agent whose worktree it worked in; null where it worked in the main tree, or in none.</param>
/// <param name="State">How it stands.</param>
/// <param name="Output">What it answered; null where it answered nothing.</param>
/// <param name="Exit">The code its work ended with; null where it never ran.</param>
/// <param name="Why">Why it ended as it did, where its state alone cannot say: why it was skipped or not run, or what failed it.</param>
/// <param name="PassedOver">Whether the run passed its failure over.</param>
/// <param name="HandledBy">The handler that took its failure, where one did.</param>
/// <param name="EndedAt">When it ended; null while it has not.</param>
/// <param name="Work">
/// What it checks where its id alone does not say: within a visit of the recovery, what that visit puts right - the
/// failure, or the issue, whichever step reported it and whatever visit of it this is, by the one reading of the thread a
/// diagnostician's work goes on in - for visits for different issues hold steps of one id but for the visit, so a later
/// visit's green stands for this check only where it checks the same; null outside every visit.
/// </param>
/// <param name="RedFirsts">
/// The first problem of each red entry <paramref name="Output"/> names that has one, as its attempt keeps them
/// (<see cref="FlowStepMeasure.RedFirsts"/>); null where none was kept - no entry red, or a run an earlier release kept.
/// </param>
public sealed record FlowCheck(
    string Instance,
    string Kind,
    string? WorksIn,
    FlowInstanceState State,
    JsonNode? Output,
    int? Exit,
    string? Why,
    bool PassedOver,
    string? HandledBy,
    DateTimeOffset? EndedAt,
    string? Work = null,
    IReadOnlyList<FlowStepRedFirst>? RedFirsts = null);

/// <summary>
/// What a run checked, did not check and knows to be red, in words: <c>{run.ran}</c>, <c>{run.notRun}</c> and
/// <c>{run.red}</c> of the whole run so far, and <c>{carried.ran}</c>, <c>{carried.notRun}</c> and <c>{carried.red}</c>
/// of what one commit carries - the same three texts, of the checks the engine hands them.
/// A check is a step of a type the plan's <c>Checks</c> column marks (<see cref="WorkflowStepTypes.StepType.Checks"/>) or
/// a reason step marked <c>independent</c>, whatever it is named. Each text is a line a check, <c>none</c> where there is
/// none; pure, over the records it is handed, so every reader of the same records says the same.
/// </summary>
public static class FlowChecks
{
    /// <summary>What a run's text for a template says where it names nothing: each of these, and what its loops left, the issues it found there before and what its agents assumed.</summary>
    public const string None = "none";

    /// <summary>What a reason step that checks is called in the texts: its type says only that it reasons.</summary>
    public const string Independent = "independent";

    /// <summary>Whether a step of <paramref name="step"/> is a check.</summary>
    /// <param name="step">The step, as it was declared.</param>
    public static bool IsCheck(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Type is { } type && (WorkflowStepTypes.Find(type)?.Checks == true || (type == "reason" && step.Independent == true));
    }

    /// <summary>What check a step of <paramref name="step"/> is: its type, or <see cref="Independent"/> for a reason step.</summary>
    /// <param name="step">The step, a check.</param>
    public static string KindOf(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Type == "reason" ? Independent : step.Type ?? string.Empty;
    }

    /// <summary>
    /// Every check of <paramref name="checks"/> that ended, a line each in the order they ended: the instance, what check it
    /// is, where it ran - the main tree, an agent's worktree, or CI - and its verdict, each leg's for a step that runs legs.
    /// </summary>
    /// <param name="ids">The run's instances, which say each check's instance (<see cref="FlowInstanceTree.Spelt"/>).</param>
    /// <param name="checks">The checks the text is of.</param>
    public static string Ran(FlowInstanceTree ids, IEnumerable<FlowCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(checks);

        return Lines(checks.Where(Ended).OrderBy(check => check.EndedAt).Select(check => $"{Named(ids, check)}: {Verdict(check)}"));
    }

    /// <summary>
    /// Every check of <paramref name="checks"/> that did not check - skipped, or never reached, each with its reason, and
    /// where <paramref name="passedOver"/> says so, each whose failure was passed over - then each of
    /// <paramref name="pending"/>, a check of the definition that has not run yet, by its step's name.
    /// </summary>
    /// <param name="ids">The run's instances, which say each check's instance (<see cref="FlowInstanceTree.Spelt"/>).</param>
    /// <param name="checks">The checks the text is of.</param>
    /// <param name="pending">Each check that has not run yet, as <c>step (kind)</c>.</param>
    /// <param name="passedOver">Whether a check whose failure was passed over is one that did not check.</param>
    public static string NotRun(FlowInstanceTree ids, IEnumerable<FlowCheck> checks, IEnumerable<string> pending, bool passedOver)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(pending);

        var lines = checks
            .OrderBy(check => check.EndedAt)
            .Select(check => check switch
            {
                { State: FlowInstanceState.Skipped } => $"{Named(ids, check)}: skipped{Because(check.Why)}",
                { State: FlowInstanceState.NotRun } => $"{Named(ids, check)}: not run{Because(check.Why)}",
                { PassedOver: true } when passedOver => $"{Named(ids, check)}: failed and passed over{Because(check.Why)}",
                _ => null,
            })
            .OfType<string>();

        return Lines(lines.Concat(pending));
    }

    /// <summary>
    /// Every red result of <paramref name="checks"/> not seen green since - a later visit or iteration of the same step
    /// of the same work item that ended green, checking the same (<see cref="FlowCheck.Work"/>): a visit of the recovery
    /// for another issue checks another - a line each: each red leg of a step that runs legs, followed by each red test a
    /// test step's proof judged and what it made of it (<see cref="FlowProofTest.Said"/>), each red check of a wait for CI,
    /// the findings of an anchor check, the problems of a plan, and a failure that says no more.
    /// </summary>
    /// <param name="ids">The run's instances, which say which step each check is a visit of (<see cref="FlowInstanceTree.StepVisitedBy"/>) and each check's instance.</param>
    /// <param name="checks">The checks the text is of.</param>
    /// <param name="reads">
    /// Whether the text is a conversation's to read, whose line of a red entry that hands a root says the id its
    /// <c>read_result</c> reads each item of it by; a commit's message and every other text say none, for nothing reads by it
    /// there.
    /// </param>
    public static string Red(FlowInstanceTree ids, IEnumerable<FlowCheck> checks, bool reads = false)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(checks);

        return Lines(StillRed(ids, checks).SelectMany(check => RedLines(ids, check, reads)));
    }

    /// <summary>
    /// The log of each red result <see cref="Red"/> says, a line each - a leg's own, and those of its shards - as the step's
    /// records name it; none where no red result names one.
    /// </summary>
    /// <param name="ids">As <see cref="Red"/> takes them.</param>
    /// <param name="checks">The checks the text is of.</param>
    public static string RedLogs(FlowInstanceTree ids, IEnumerable<FlowCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(checks);

        return Lines(StillRed(ids, checks).SelectMany(check => LegRedEntry.ReadsIn(check.Output, check.Instance, check.WorksIn)
            .SelectMany(red => red.Beside.Prepend(red.Log).OfType<string>().Distinct(StringComparer.Ordinal).Select(log => $"{Named(ids, check)}{(red.Leg is { } leg ? $": {leg}" : string.Empty)}: {log}"))));
    }

    /// <summary>The red checks of <paramref name="checks"/> not seen green since (<see cref="Red"/>), in the order they ended.</summary>
    private static IEnumerable<FlowCheck> StillRed(FlowInstanceTree ids, IEnumerable<FlowCheck> checks)
    {
        var ended = checks.Where(Ended).OrderBy(check => check.EndedAt).ToList();
        var green = new HashSet<(object Step, string? Work)>();
        var red = new Stack<FlowCheck>();

        // From the last that ended back, each read once: what was seen green since is known as a check is met.
        for (var at = ended.Count - 1; at >= 0; at--)
        {
            Work.Step();

            var check = ended[at];
            var checking = (ids.StepVisitedBy(check.Instance), check.Work);

            if (Passed(check) != false)
            {
                green.Add(checking);
            }
            else if (!green.Contains(checking))
            {
                red.Push(check);
            }
        }

        return red;
    }

    /// <summary>Whether <paramref name="check"/> ended: done, or failed.</summary>
    private static bool Ended(FlowCheck check) => check.State is FlowInstanceState.Done or FlowInstanceState.Failed;

    /// <summary>
    /// Whether <paramref name="check"/> passed: false where it failed or answered that it did not pass, true where it
    /// answered that it did, and null for a check that answers no verdict of its own - a reason step's.
    /// </summary>
    private static bool? Passed(FlowCheck check)
        => check.State == FlowInstanceState.Failed ? false
            : Flag(check.Output, "passed") ?? Flag(check.Output, "ok");

    /// <summary>
    /// The instance, what check it is and where it ran: an agent's worktree, the main tree, or - a type that holds no tree,
    /// which reads the forge - CI.
    /// </summary>
    private static string Named(FlowInstanceTree ids, FlowCheck check)
        => $"{ids.Spelt(check.Instance)} ({check.Kind}) {(check.WorksIn is { } agent ? $"in {agent}'s worktree" : WorkflowStepTypes.Find(check.Kind) is { ClaimsOf.Count: 0 } ? "on CI" : "in the main tree")}";

    /// <summary>A check's verdict in words, each leg's after it for a step that runs legs, and what became of a failure.</summary>
    private static string Verdict(FlowCheck check)
    {
        var said = check.State == FlowInstanceState.Failed
            ? $"failed ({(check.Exit ?? HarnessExit.InternalError).ToString(CultureInfo.InvariantCulture)}){(check.Why is { } why ? $": {why}" : string.Empty)}"
            : Passed(check) switch { true => "passed", false => "red", null => "done" };
        var legs = Each(check.Output, "verdicts").Select(verdict => $"{Text(verdict, "leg")} {Text(verdict, "verdict")}").ToList();

        return said
            + (legs.Count > 0 ? $" - {string.Join(", ", legs)}" : string.Empty)
            + (check.PassedOver ? "; passed over" : check.HandledBy is { } handler ? $"; handled by {handler}" : string.Empty);
    }

    /// <summary>The lines a red check says: each red entry its output names, else its findings or problems counted, else its verdict.</summary>
    private static IEnumerable<string> RedLines(FlowInstanceTree ids, FlowCheck check, bool reads)
    {
        var red = Each(check.Output, "red").ToList();

        if (red.Count > 0)
        {
            var firsts = (check.RedFirsts ?? []).ToDictionary(first => first.Entry, first => first.Said);

            // A red leg whose build its own tool failed says what its line said of the units, which its entry names each of,
            // and whose digest holds an error says it - the first, where the tool met it, so a reader starts there and not
            // at the tail, read beside the output, for the entry may hand its reader the whole log and no digest; an entry an
            // earlier release kept says it in its digest. Where its run may have failed beyond the red tests it named, its line says why, for its step's proof
            // held it red whatever they were proved. Each red test its step proved follows its leg, a line each, as the proof
            // says it: whose it is. To a conversation, the id its entry's items are read by ends the line.
            return red.SelectMany((entry, at) => Enumerable.Repeat(
                    $"{Named(ids, check)}: {Text(entry, "leg") ?? Text(entry, "name")} {Text(entry, "verdict") ?? Text(entry, "conclusion") ?? "red"}"
                    + (Text(entry, "phase") is { } phase ? $" at {phase}" : string.Empty)
                    + (Text((entry as JsonObject)?["failedUnits"], "said") is { } units ? $" - {units}" : string.Empty)
                    + ((firsts.GetValueOrDefault(at) ?? Text((entry as JsonObject)?["digest"]?["first"], "said")) is { } first ? $" - {first}" : string.Empty)
                    + (Text(entry, "beyond") is { } beyond ? $" - {beyond}" : string.Empty)
                    + (Number(entry, "olderTests") is > 0 and var older ? $" - {ReportText.Counted(older, "test")} red without the item's changes too{(Text((check.Output as JsonObject)?["proof"], "record") is { } record ? $", each named in {record}" : string.Empty)}" : string.Empty)
                    + (reads && Text(entry, "read") is { } read ? $" - its items, whole: {Agents.Runtime.AgentTools.ReadResult} with id '{read}'" : string.Empty),
                    1)
                .Concat(Each(entry, "tests").Select(test => $"{Named(ids, check)}: {Text(entry, "leg")} - {Text(test, "test")}: {Text(test, "said")}")));
        }

        var findings = Each(check.Output, "findings").Count();
        var problems = Each(check.Output, "problems").Count();

        return [findings > 0 ? $"{Named(ids, check)}: {ReportText.Counted(findings, "finding")}"
            : problems > 0 ? $"{Named(ids, check)}: {ReportText.Counted(problems, "problem")}"
            : $"{Named(ids, check)}: {Verdict(check)}"];
    }

    /// <summary>Lines joined, or <see cref="None"/> where there is none.</summary>
    private static string Lines(IEnumerable<string> lines)
    {
        var said = lines.ToList();
        return said.Count == 0 ? None : string.Join("\n", said);
    }

    /// <summary>Why, after a dash; nothing where there is no why.</summary>
    private static string Because(string? why) => why is null ? string.Empty : $" - {why}";

    /// <summary>The truth <paramref name="output"/> holds under <paramref name="name"/>; null where it holds none.</summary>
    private static bool? Flag(JsonNode? output, string name)
        => output is JsonObject found && found[name] is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? value.GetValue<bool>() : null;

    /// <summary>The whole number <paramref name="entry"/> holds under <paramref name="name"/>; null where it holds none.</summary>
    private static int? Number(JsonNode? entry, string name)
        => (entry as JsonObject)?[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    /// <summary>The text <paramref name="entry"/> holds under <paramref name="name"/>; null where it holds none.</summary>
    private static string? Text(JsonNode? entry, string name)
        => entry is JsonObject found && found[name] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>The members of the list <paramref name="output"/> holds under <paramref name="name"/>; none where it holds none.</summary>
    private static IEnumerable<JsonNode?> Each(JsonNode? output, string name)
        => output is JsonObject found && found[name] is JsonArray list ? list : [];
}
