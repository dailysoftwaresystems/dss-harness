using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Small mends of issues that were there before the run (<see cref="OlderIssueSize"/>), made by the agent that found their cause: the visit of the recovery an issue is given to makes one work item of it, and of
/// every other its triage's visit judged small beside it, up to <see cref="FlowIssueGroup.Most"/>; no step diagnoses them again, and the step that builds the item goes on with the triage's own conversation
/// (<see cref="WorkflowStep.FromTriage"/>). One whose mend did not hold is diagnosed as any failure is.
/// </content>
public sealed partial class FlowCoordinator
{
    private bool? _mendsSmall;

    /// <summary>Whether the workflow has a step that goes on with a triage to mend what it judged small, so issues go by their size.</summary>
    private bool MendsSmall => _mendsSmall ??= _tree.OfType("reason").Any(placed => placed.Step.FromTriage is true);

    /// <summary>
    /// Has the issues one visit judged small mended together: each but the first the run took joins that one, whose fix then settles all. <paramref name="verdicts"/> are changed in place, before any of their triages
    /// ends, so the records keep them so. One that names another issue as its own, or that a person is asked about, goes by itself.
    /// </summary>
    /// <param name="verdicts">Each triage of the visit with its verdict, null for one that has none.</param>
    private void JoinTheSmall(IReadOnlyList<(FlowInstance Triage, JsonNode? Verdict)> verdicts)
    {
        if (!MendsSmall)
        {
            return;
        }

        var small = verdicts.Where(each => each.Verdict is JsonObject && IsSmallMend(each.Verdict) && DuplicateIn(each.Verdict) is null).OrderBy(each => each.Triage.MadeAt).ToList();

        foreach (var (_, verdict) in small.Skip(1))
        {
            verdict!["course"] = JoinCourse;
            verdict["joins"] = small[0].Triage.Spelling;
        }
    }

    private static bool IsSmallMend(JsonNode? answer) => OlderIssueSize.Of(answer) == OlderIssueSize.Small && OlderIssueSize.CourseOf(answer) == "fix";

    /// <summary>
    /// The one work item the visit <paramref name="raised"/> of the recovery builds of the small mends it was given: the issue of <paramref name="source"/> and each joined to it, by the same visit of its triage or another. What red tests they were told of its tests run and see pass by themselves (<see cref="RedToMendOf"/>). Empty for a failed
    /// step, an issue whose mend is not small or that a person decided on, and one a visit was given before, whose mend did not hold.
    /// </summary>
    /// <param name="source">What the visit was raised for.</param>
    /// <param name="raised">The visit; null where none is read for.</param>
    private JsonArray SmallMendsOf(FlowInstance source, FlowInstance? raised)
    {
        if (raised is null || !GoesOnFromItsTriage(source, raised))
        {
            return [];
        }

        var mended = SmallIn(source, raised);

        return
        [
            new JsonObject
            {
                ["name"] = $"small-{source.Visit.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                ["title"] = mended.Count == 1 ? TitleOf(source) : $"{ReportText.Counted(mended.Count, "small mend")} of older problems",
                ["instructions"] = string.Join("\n\n", mended.Select((triage, at) => $"{(at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}. {ReportText.Sentence(TitleOf(triage))} Its id: `{triage.Spelling}`. Where: {WhereOf(triage)}. {MendSaid(triage)}{(SitesOf(FoundOf(triage)).Count > 0 ? $" Every place of its kind: {SitesSaid(FoundOf(triage))}." : string.Empty)}")),
                ["done"] = string.Join('\n', mended.Select(triage => $"- What showed '{TitleOf(triage)}' shows it no more{(SitesOf(FoundOf(triage)).Count > 1 ? $", at each place of its kind - {SitesSaid(FoundOf(triage))} -" : string.Empty)}, and a test holds that where one can.")),
                ["ownedPaths"] = Texts(mended.SelectMany(triage => TextsOf(FoundOf(triage)?["size"]?["files"]))),
                ["forbiddenPaths"] = new JsonArray(),
                ["reuses"] = new JsonArray(),
                ["creates"] = new JsonArray(),
                ["replaces"] = new JsonArray(),
                ["tests"] = new JsonArray(),
                ["noTests"] = string.Empty,
                ["classes"] = new JsonArray(),
                ["noClass"] = "Each is one cause mended in one place, judged small by its triage.",
            },
        ];

        // One that shares the cause of another and was triaged elsewhere has no mend of its own: what showed it is said, to be gone with that cause.
        static string MendSaid(FlowInstance triage)
            => Says(FoundOf(triage)?["solution"]) ? $"Its mend: {TextOf(FoundOf(triage)!["solution"])}"
                : $"It has the cause of one above and goes with it: {TextOf(FoundOf(triage)?["description"]) ?? triage.Issue?.Description} What showed it: {triage.Issue?.Evidence}";

        static JsonArray Texts(IEnumerable<string> texts) => [.. texts.Distinct(StringComparer.Ordinal).Select(text => (JsonNode)text)];
    }

    /// <summary>
    /// The triages whose issues <paramref name="visit"/>, taken for <paramref name="source"/>, mends as small: each joined to it, and each its own triage's visit judged with it whose verdict joins it, though that one has not ended
    /// yet. The items of the visit are made as it begins, and the mend waits for those (<see cref="StillToJoin"/>). One of those that ends otherwise than done stays in the item its agent is given,
    /// but is not answered for: its issue is triaged again, and that triage finds it mended or mends it.
    /// </summary>
    private List<FlowInstance> SmallIn(FlowInstance source, FlowInstance visit)
        => [source, .. JudgedWith(source).Where(each => !HasEnded(each)).Concat(JoinedWith(visit)).OrderBy(each => each.MadeAt)];

    /// <summary>The triages of the visit that judged the issue of <paramref name="source"/> whose verdict joins it.</summary>
    private IEnumerable<FlowInstance> JudgedWith(FlowInstance source)
        => (source.CheckedIn is { } id ? _instances.GetValueOrDefault(id) : source) is not { } asked ? []
            : asked.ChecksToo.Select(_instances.GetValueOrDefault).OfType<FlowInstance>().Prepend(asked).Where(each => JoinsIn(FoundOf(each)) == source.Spelling && CourseIn(FoundOf(each)) == JoinCourse);

    /// <summary>What <paramref name="triage"/> found: its output, or, until it ends, the verdict its visit gave it.</summary>
    private static JsonNode? FoundOf(FlowInstance triage) => triage.Output ?? triage.Verdict;

    /// <summary>The member of a triage's output that says its small mend was not made, in the words its new triage is told: why the agent that was to make it left it.</summary>
    internal const string HandedBack = "handedBack";

    /// <summary>
    /// Whether the agent that was to make the small mend of <paramref name="triage"/>'s issue left it: the issue is then owed a triage of its own again (<see cref="OwesATriageOfItsOwn"/>), raised for the step that reported it,
    /// which holds it from there, and what comes of the visit that left it is no fix of it.
    /// </summary>
    internal static bool IsHandedBack(FlowInstance triage) => triage.Output is JsonObject output && output[HandedBack] is not null;

    /// <summary>
    /// The ids of the problems <paramref name="step"/> answers for as it ends (<see cref="FlowMendAnswers"/>): each its visit mends as small and that none before it left, where it builds them or goes on with the work of the
    /// step that does; none for every other step.
    /// </summary>
    private IReadOnlyList<string> MendsAskedOf(FlowInstance step)
        => MendsSmall && step.Step is { Type: "reason", Independent: not true } && RecoveryAround(step) is { RaisedBy: { } source } visit && GoesOnFromItsTriage(source, visit) && ResumeChain.RootOf(_tree, step.Place).FromTriage is true
            ? [.. SmallIn(source, visit).Where(triage => !IsHandedBack(triage)).Select(triage => triage.Spelling)]
            : [];

    /// <summary>
    /// Has each problem <paramref name="step"/> was to mend and left given back: said in its triage's record, from which it is triaged again on its own. One the step that builds them says nothing of counts as left, never as
    /// mended; one a later step of the same work says nothing of stands as it was answered before. The others of the item go on.
    /// </summary>
    /// <param name="step">A step that ends done.</param>
    private void HandBackWhatWasLeft(FlowInstance step)
    {
        if (MendsAskedOf(step) is not { Count: > 0 } asked)
        {
            return;
        }

        foreach (var id in asked)
        {
            var left = FlowMendAnswers.LeftIn(step.Output, id);

            if ((left is null && (step.Step.FromTriage is not true || FlowMendAnswers.SaysMended(step.Output, id))) || HeldBySpelling(id) is not { } triage)
            {
                continue;
            }

            var why = left is null ? "The agent that was to mend it as a small one did not say that it did."
                : $"The agent that was to mend it as a small one left it: {ReportText.Sentence(left.Why)} Its best solution, in {left.Days} working days: {ReportText.Sentence(left.Solution)}";
            triage.Output = With(triage.Output!, (HandedBack, $"{why} Its triage before, '{triage.Spelling}', proved it: {TextOf(triage.Output!["why"])}"));
            ChainsTurned(triage);
            WriteStepRecordOf(triage);
        }
    }

    /// <summary>
    /// Carries on with what the agent of <paramref name="failed"/>, a visit of the recovery that failed and is tried again, did not leave, where it left the issue of <paramref name="source"/>, which the visit was taken for:
    /// that one has a triage of its own, and is built by nothing here. The first of the others that says a solution has a fix of its own, and the rest that say one go with it; one that said none, for it shared the cause of the
    /// one left, is triaged again as any join whose issue was given up (<see cref="JoiningOf"/>). No visit is made where none is left to mend.
    /// </summary>
    private void MendWhatWasNotLeft(FlowInstance source, FlowInstance failed)
    {
        var rest = JoinedWith(failed).Where(joined => Says(joined.Output?["solution"])).ToList();

        Record(FlowChangeKind.Step, failed, detail: rest.Count == 0
            ? $"no visit is made in its place: the issue it was taken for, '{TitleOf(source)}', was left by its agent and is triaged on its own, and nothing else of it waits to be mended"
            : $"the issue it was taken for, '{TitleOf(source)}', was left by its agent and is triaged on its own; the {ReportText.Counted(rest.Count, "other")} it was to mend {(rest.Count == 1 ? "is" : "are")} given to the recovery again");
        WriteStepRecordOf(failed);

        if (rest.Count == 0)
        {
            return;
        }

        FixUnlessItStands(rest[0], $"the issue '{TitleOf(rest[0])}' is given a visit of its own: the visit that was to mend it failed, and what that one was taken for was left");

        foreach (var other in rest.Skip(1))
        {
            HasJoin(other, rest[0], alone: false);
        }
    }

    /// <summary>Whether <paramref name="visit"/> of the recovery mends the issue of <paramref name="source"/> as its triage found it: it judged the mend small, nobody was asked, and no visit was given it before.</summary>
    private bool GoesOnFromItsTriage(FlowInstance source, FlowInstance visit)
        => MendsSmall
            && IsRecovery(visit)
            && IsTriage(source)
            && source.State == FlowInstanceState.Done
            && IsSmallMend(source.Output)
            && source.Output![DecidedBy] is null
            && ReferenceEquals(_kept.FixingFor(source).FirstOrDefault(), visit)
            && IssueSentToFix(source) is { } issue
            && LastFixBefore(issue, visit) is null;

    /// <summary>
    /// The triage whose conversation <paramref name="instance"/>, a step that mends what one judged small, goes on with: the one whose visit checked the issue, or the one that judged the whole request small
    /// (<see cref="RequestTriageOf"/>); null for every other step.
    /// </summary>
    private FlowInstance? TriageGoneOnWith(FlowInstance instance)
        => instance.Step.FromTriage is true && RecoveryAround(instance) is null ? RequestTriageOf(instance)
            : instance.Step.FromTriage is true
            && RecoveryAround(instance) is { RaisedBy: { } source } visit
            && GoesOnFromItsTriage(source, visit)
                ? source.CheckedIn is { } id && _instances.GetValueOrDefault(id) is { } checkedIn ? checkedIn : source
                : null;

    /// <summary>
    /// The reason step that gave the work item <paramref name="instance"/> builds and judged that work small, so that the agent that found the cause mends it: the one step the check the item came through reads its
    /// items of (<see cref="OpeningCheckOf"/>), where its answer says <c>size.judged: small</c>. Null where the items may come of more than one step - a round's, a planner's or an audit's - or their step judged no size.
    /// </summary>
    private FlowInstance? RequestTriageOf(FlowInstance instance)
        => UseAt(instance.DeclaredScope) is { Parent: { } around, Group: { } use }
            && OpeningCheckOf(around, use)?.Items is { } items
            && PathsOf(items).SelectMany(path => StepsRead(_tree, path, around.Place)).ToList() is [{ Step.Type: "reason" } giver]
            && Locate(giver, around) is { State: FlowInstanceState.Done } triage
            && IsSmallRequest(triage.Output)
                ? triage
                : null;

    /// <summary>Whether <paramref name="answer"/> is a triage's that judged the whole request small, and gives the one item it goes on to build.</summary>
    /// <param name="answer">A reason step's answer.</param>
    internal static bool IsSmallRequest(JsonNode? answer) => answer is JsonObject && OlderIssueSize.Of(answer) == OlderIssueSize.Small && answer["items"] is JsonArray { Count: 1 };

    /// <summary>
    /// A triage whose issue was judged in the same visit as the one the visit of the recovery around <paramref name="instance"/> was given, and that has not ended yet with that verdict: the mend waits for it, so what
    /// joins it is mended with it and not after. Null where there is none.
    /// </summary>
    private FlowInstance? StillToJoin(FlowInstance instance)
    {
        return MendsSmall && RecoveryAround(instance) is { RaisedBy: { } source } visit && GoesOnFromItsTriage(source, visit)
            ? JudgedWith(source).FirstOrDefault(each => !HasEnded(each))
            : null;
    }
}
