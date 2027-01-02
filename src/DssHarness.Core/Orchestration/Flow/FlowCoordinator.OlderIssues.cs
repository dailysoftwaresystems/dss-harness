using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// An issue that was there before the run, that stops no step and is not critical: a person says whether the run fixes it by
/// the best solution, by a workaround where one was found, makes a plan of the fix, or ignores it; the answer holds nothing
/// but the run's end.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The course of a triage whose issue a person decides: it is asked of (<see cref="FlowQuestions.OlderIssue"/>), and the answer is the course it ends with.</summary>
    private const string AskCourse = "ask";

    /// <summary>The course of a triage whose issue a person, or the configuration, answered to ignore: kept in the run's list, saying who did.</summary>
    private const string IgnoreCourse = "ignore";

    /// <summary>The member of a triage's output that says who answered of its issue.</summary>
    private const string DecidedBy = "decidedBy";

    /// <summary>The member of a triage's output that holds the best solution, where what the run builds in its place is another.</summary>
    private const string Best = "best";

    /// <summary>The member of a triage's output that names the id what its workaround leaves is filed under.</summary>
    private const string FiledAs = "filedAs";

    /// <summary>What a step that takes the run's issues is filed under while one is undecided or being fixed: asked again as that turns.</summary>
    private static readonly object IssuesHold = new();

    /// <summary>The triages that turned, each for itself or for a visit of its fix, since what of them is undecided was last judged (<see cref="IssuesUndecided"/>).</summary>
    private readonly HashSet<FlowInstance> _undecidedTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The triages whose issue may yet be fixed (<see cref="MayStillFix"/>), as each was last judged.</summary>
    private readonly HashSet<FlowInstance> _undecided = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether an issue the run took is undecided, or its fix has not ended: triaged, asked of a person, waiting for its fix
    /// or being fixed (<see cref="MayStillFix"/>). Each triage is judged again only where what it reads turned
    /// (<see cref="NamedAround"/>), never every issue the run took.
    /// </summary>
    private bool IssuesUndecided()
    {
        if (_undecidedTurned.Count > 0)
        {
            var turned = NamedAround(_undecidedTurned);
            _undecidedTurned.Clear();

            // What a visit of the recovery was given turns with it (ChainsTurned), and that may be a failed step, which is no issue.
            foreach (var triage in Work.Each(turned).Where(IsTriage))
            {
                _ = ReferenceEquals(_instances.GetValueOrDefault(triage.Id), triage) && MayStillFix(triage) ? _undecided.Add(triage) : _undecided.Remove(triage);
            }
        }

        return _undecided.Count > 0;
    }

    /// <summary>Whether the last walk found an issue undecided (<see cref="IssuesUndecided"/>).</summary>
    private bool _issuesHeld;

    /// <summary>Has the steps that take the run's issues asked again where whether one is undecided turned since the last walk.</summary>
    private void RefreshIssuesHeld()
    {
        if (IssuesUndecided() is var held && held != _issuesHeld)
        {
            _issuesHeld = held;
            _holds.Release(IssuesHold);
        }
    }

    /// <summary><paramref name="answer"/> with each of <paramref name="members"/> in the place of what it says there: a new one, for what holds an instance's output is told of it as it is set.</summary>
    private static JsonObject With(JsonNode answer, params (string Name, JsonNode? Value)[] members)
    {
        var said = (JsonObject)answer.Copy();

        foreach (var (name, value) in members)
        {
            said[name] = value;
        }

        return said;
    }

    /// <summary>What a person could not be asked with of <paramref name="answer"/>, <paramref name="triage"/>'s that asks; null where the question can be made of it whole.</summary>
    private string? AskRefusal(FlowInstance triage, JsonNode? answer)
    {
        if (IssueOf(triage, answer).Problem() is { } unread)
        {
            return unread;
        }

        if (!Says(answer?["solution"]))
        {
            return "its solution says nothing";
        }

        var workaround = answer?[FlowQuestions.Workaround];

        return TextsOf(answer?["size"]?["files"]).Count == 0 ? "its size names no file the solution touches"
            : DaysOf(answer?["days"]) is null ? "its days are not more than none: they are what the solution costs a person, in working days"
            : Says(workaround?["does"]) && !Says(workaround?["leaves"]) ? "its workaround says not what it leaves unsolved"
            : Says(workaround?["does"]) && DaysOf(workaround?["days"]) is null ? "its workaround's days are not more than none: they are what it costs a person, in working days"
            : !Anchors.AnchorPriority.IsBand(TextOf(answer?["priority"]) ?? string.Empty) ? $"its priority is none of {string.Join(", ", Anchors.AnchorPriority.Bands)}"
            : null;
    }

    /// <summary>Whether <paramref name="node"/>, a member of a step's answer, is a text that says something.</summary>
    private static bool Says(JsonNode? node) => TextOf(node) is { } said && said.Any(char.IsLetterOrDigit);

    /// <summary>The working days <paramref name="node"/>, a member of a step's answer, says; null where it says none, or not more than none.</summary>
    internal static decimal? DaysOf(JsonNode? node)
        => node is JsonValue said
            && said.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && decimal.TryParse(said.ToText(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var days)
            && days > 0
                ? days
                : null;

    /// <summary>
    /// What the recovery could not begin with of <paramref name="given"/>, a triage's answer whose issue is fixed with nobody asked:
    /// the best solution and its days, which the diagnosis starts from and the person is told as the fix begins. Null where it
    /// can, for a repeat or a join that gives none and needs none (<see cref="GoesByTheNamedSolution"/>), and for the answer of an older copy of the workflow, whose
    /// schema asks for no solution of any issue.
    /// </summary>
    private string? FixRefusal(JsonNode? given)
        => given is not JsonObject answer || !answer.ContainsKey("days") ? null
            : !Says(answer["solution"]) ? GoesByTheNamedSolution(answer) ? null
                : NamedIdIn(answer) is { } named ? $"its solution says nothing, and '{named}', which it names, gives none"
                : "its solution says nothing"
            : DaysOf(answer["days"]) is null ? "its days are not more than none: they are what the solution costs a person, in working days"
            : null;

    /// <summary>
    /// Whether the issue <paramref name="naming"/> names, which its own repeats or shares the cause of, is fixed with no solution of <paramref name="naming"/>'s own: by the one
    /// the triage that holds it gives (<see cref="LongTermOf"/>) - its best solution where a workaround is built of it, or a person turned it down, put it off or
    /// has it planned -; where it is being triaged, by the one that triage gives, or by the diagnosis alone where that lists it without one; and where that proves nothing or breaks, by the triage its own is given then. A
    /// solution is asked of it only where nothing else would give one: the issue is of an earlier run, whose list keeps none, or was listed without one.
    /// </summary>
    /// <param name="naming">A triage's answer, whose issue it names may be named.</param>
    private bool GoesByTheNamedSolution(JsonNode naming)
    {
        var joining = CourseIn(naming) == JoinCourse;

        // A repeat may name a listed issue by the list's own id, which its answer keeps until it is taken.
        if ((joining ? JoinedBy(naming) : DuplicateIn(naming) is { } id ? StandsUnder(id) : null) is not { } named)
        {
            return false;
        }

        var holds = FixedBy(joining ? named : HolderNow(named) ?? named);

        return Says(OwnSolutionOf(holds))
            || holds.State != FlowInstanceState.Done
            || !(CourseOf(holds) is "list" or "next" or IgnoreCourse or FlowQuestions.Plan || IsWorkaround(holds) || RepeatsNothingHeld(holds));
    }

    /// <summary>
    /// Has <paramref name="joined"/>, whose answer gave no solution, for the fix it joined was to settle it, say the one of the issue it joined, with its days and its size, before it is given a fix of
    /// its own: what that visit is told of its source (<c>source.solution</c>). In the one record of it, so every session gives the same.
    /// </summary>
    /// <param name="joined">A join owed a fix of its own.</param>
    /// <param name="due">The triage whose fix was done without it.</param>
    private void TakesTheSolutionOf(FlowInstance joined, FlowInstance due)
    {
        if (Says(joined.Output?["solution"]) || LongTermOf(joined, due) is not ({ } solution, var days) || !Says(solution))
        {
            return;
        }

        joined.Output = With(joined.Output!, ("solution", solution), ("days", days?.Copy()), ("size", due.Output?["size"]?.Copy()));
        WriteStepRecordOf(joined);
    }

    /// <summary>
    /// Whether what a workaround leaves of an issue is filed by a step of the run once it is built: the repository keeps
    /// issues (<see cref="IFlowRunnerFacts.KeepsIssues"/>), and the workflow's step that takes them has not started. Where not,
    /// it is kept in the run's own list alone.
    /// </summary>
    private bool FilesIssues
        => _runnerFacts.KeepsIssues
            && _tree.OfType("create-agent").Any(placed => placed.Step.TakesIssues is true
                && _top.Members.GetValueOrDefault(placed.Step.Name)?.State is null or FlowInstanceState.NotStarted or FlowInstanceState.Stopped);

    /// <summary>
    /// Asks a person what becomes of the issue <paramref name="triage"/> answered <c>ask</c> for, in words made of its answer
    /// alone, with the solution it gave recommended and what that costs: the triage found the best one with the code before it, so no
    /// advisor is started to look for it again. The triage waits for the answer as a step whose own work asks does, holding nothing; the answer ends it
    /// (<see cref="AnswerOlderIssue"/>). A workaround is offered only where the triage gave one, said to be one, and a plan
    /// only where the workflow has a step that makes it (<see cref="HasPlanner"/>). Of one that stops a step only how it is mended is asked (<see cref="AskedHow"/>).
    /// </summary>
    /// <param name="triage">The triage, its answer read back (<see cref="TriageRefusal"/>).</param>
    private void AskOfTheIssue(FlowInstance triage)
    {
        var size = triage.Output?["size"] as JsonObject;
        var files = TextsOf(size?["files"]);
        var how = AskedHow(triage);
        var workaround = !how && Says(triage.Output?[FlowQuestions.Workaround]?["does"]) ? triage.Output![FlowQuestions.Workaround] : null;
        var other = Says(triage.Output?["other"]) ? TextOf(triage.Output!["other"]) : null;
        var first = new[]
        {
            TextOf(size?["build"]) is { Length: > 0 } build ? $"to build first: {build}" : null,
            TextsOf(size?["measureFirst"]) is { Count: > 0 } measured ? $"to measure first: {string.Join(", ", measured)}" : null,
        }.OfType<string>().ToList();

        // The step waits by its own report, whatever the triage found of the issue (Blocks): said as the run holds it.
        var waits = triage is { Issue.Blocks: true, RaisedBy: { WaitsForIssues: not null } reporter } ? reporter.Spelling : null;

        var problem = string.Join('\n', new[]
        {
            how ? "An older problem stops this work and has to be mended. How should it be?" : "An older problem was found beside this work. What should become of it?",
            $"What is wrong: {ReportText.Sentence(TextOf(triage.Output?["title"])!)} {ReportText.Sentence(TextOf(triage.Output?["description"])!)}",
            $"Where: {string.Join(", ", TextsOf(triage.Output?["where"]))}.",
            SitesOf(triage.Output) is { Count: > 1 } sites ? $"Every place of its kind, {sites.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} in all, which one answer settles: {SitesSaid(triage.Output)}." : null,
            $"Best long-term solution: {ReportText.Sentence(TextOf(triage.Output?["solution"])!)} Estimate: {FlowDays.Said(DaysOf(triage.Output?["days"])!.Value)}.",
            $"Size: {ReportText.Counted(files.Count, "file")} ({string.Join(", ", files)}){(first.Count == 0 ? string.Empty : $"; {string.Join("; ", first)}")}.{(TextOf(size?[OlderIssueSize.Why]) is { Length: > 0 } why ? $" Why you are asked: {ReportText.Sentence(why)}" : string.Empty)}",
            IsCritical(triage.Output) ? "It is critical: mending it is recommended." : null,
            other is null ? null : $"Another long-term solution: {ReportText.Sentence(other)} To have it built, or one of your own, answer fix with it as the text.",
            workaround is null
                ? null
                : $"A quick win, which is a workaround and not a solution: {ReportText.Sentence(TextOf(workaround["does"])!)} Estimate: {FlowDays.Said(DaysOf(workaround["days"])!.Value)}. It leaves unsolved: {ReportText.Sentence(TextOf(workaround["leaves"])!)}",
            FlowQuestion.WhatWaits(waits, more: 0),
        }.OfType<string>());

        var options = FlowQuestions.OptionsOf(FlowQuestions.OlderIssue, triage.Step)
            .Where(option => option switch
            {
                FlowQuestions.Workaround => workaround is not null,
                FlowQuestions.Plan => HasPlanner && !how,
                IgnoreCourse => !how,
                _ => true,
            })
            .ToList();

        _ = Ask(
            triage,
            FlowQuestions.OlderIssue,
            problem,
            options,
            recommendation: new FlowRecommendation(
                "given",
                "fix",
                Why: "it is the best long-term solution its triage found at the cause",
                By: "agent",
                Days: DaysOf(triage.Output?["days"])),
            means: FlowQuestion.WhatItMeans(waits, more: 0),
            held: [.. options.Select(option => option == FlowQuestions.Workaround
                ? new FlowQuestionOption(option, FlowAnswerDoes.Of(FlowQuestions.OlderIssue, option), Days: DaysOf(workaround!["days"]), Leaves: TextOf(workaround["leaves"]))
                : FlowQuestions.HeldOptionsOf(FlowQuestions.OlderIssue, triage.Step, [option])[0] is var kept && option == "fix" ? kept with { Days = DaysOf(triage.Output?["days"]) } : kept)]);
    }

    /// <summary>
    /// Carries out what a person, or the configuration, answered of an older issue: the triage ends with it as its course, and
    /// its output says who answered. The solution the run builds, or plans, is the text of the answer where it has one, and
    /// the workaround where that was chosen, the best solution kept beside it.
    /// </summary>
    /// <param name="triage">The triage that asked.</param>
    /// <param name="asked">The question.</param>
    /// <param name="answer"><c>fix</c>, <c>workaround</c>, <c>plan</c> or <c>ignore</c>.</param>
    /// <param name="text">The solution given with the answer; null where the one shown stands.</param>
    /// <param name="by">Who answered.</param>
    private void AnswerOlderIssue(FlowInstance triage, FlowQuestion asked, string answer, string? text, string by)
    {
        List<(string, JsonNode?)> members = [(DecidedBy, DeciderOf(by))];

        if (answer == FlowQuestions.Workaround)
        {
            members.AddRange([("chosen", FlowQuestions.Workaround), (Best, TextOf(triage.Output?["solution"])), ("solution", TextOf(triage.Output?[FlowQuestions.Workaround]?["does"]))]);
        }
        else if (text is { Length: > 0 })
        {
            members.AddRange([(Best, TextOf(triage.Output?["solution"])), ("solution", text)]);
        }

        switch (answer)
        {
            case FlowQuestions.Plan:
                RaisePlan(asked);
                EndTriageWith(triage, FlowQuestions.Plan, [.. members]);
                break;
            case IgnoreCourse:
                EndTriageWith(triage, IgnoreCourse, [.. members]);
                break;
            default:
                EndTriageWith(triage, "fix", [.. members, ("approved", true)]);
                break;
        }
    }

    /// <summary>
    /// Ends <paramref name="triage"/>, which failed - its agent gave no answer, or one the run refused - by the solution given to that failure's
    /// question: its issue is fixed by it, as one asked of a person is. No agent is asked of the issue again, for what it is to
    /// answer was just said, and one that gave the same refused answer once more would have the same question asked again without end.
    /// What its answer named goes with the answer, for a refused one says nothing of its issue (<see cref="SaidItRepeats"/>): only the issue it said
    /// its own is, where it may be, stands beside, so its visits of the recovery count with that one's where its fix did not hold.
    /// </summary>
    /// <param name="triage">The triage, whose failure was asked.</param>
    /// <param name="solution">The solution.</param>
    /// <param name="by">Who answered.</param>
    private void FixAsThePersonSays(FlowInstance triage, string solution, string by)
    {
        UndoTheEnding(triage, anew: false);
        var said = triage.Output as JsonObject ?? [];
        var output = With(said, ("blocks", said["blocks"]?.Copy() ?? triage.Issue!.Blocks));
        _ = output.Remove("joins");

        if (!SaidItRepeats(triage))
        {
            _ = output.Remove("duplicates");
        }

        triage.Output = output;
        EndTriageWith(triage, "fix", (DecidedBy, DeciderOf(by)), (Best, TextOf(said["solution"])), ("solution", solution), ("approved", true));
    }

    /// <summary>
    /// Whether the answer of <paramref name="triage"/>, which the run refused, says all the same which issue of this run its own is: by a course
    /// that can say so, and of one the run holds that was taken before it. A join says that its issue is another than the one it names, and one not
    /// proved nothing, so what either has in <c>duplicates</c> is no word of an issue: taken for one, the fix of this issue would settle that other,
    /// and withdraw what a person is asked of it.
    /// </summary>
    private bool SaidItRepeats(FlowInstance triage)
        => CourseOf(triage) is not (null or JoinCourse or "unproven")
            && DuplicateOf(triage) is { } id && !FlowEarlierIssue.IsId(id)
            && IssuesTaken.Naming(triage, id, joining: false) is not (TakenIssues.Named.Nowhere or TakenIssues.Named.TakenAfter);

    /// <summary>Who decided an issue, as its triage's output says it, by who answered its question.</summary>
    private static string DeciderOf(string by) => by == "person" ? "a person" : "the configuration";

    /// <summary>
    /// Ends <paramref name="triage"/>, whose issue was asked of a person, with <paramref name="course"/> in the place of
    /// <c>ask</c> in its output: what every reader of a triage's course, this session's and a resume's, goes by.
    /// </summary>
    /// <param name="triage">The triage.</param>
    /// <param name="course">What becomes of its issue.</param>
    /// <param name="members">What else its output says from here: who answered, and what the recovery then builds (<c>source.approved</c>, <c>source.solution</c>).</param>
    private void EndTriageWith(FlowInstance triage, string course, params (string Name, JsonNode? Value)[] members)
    {
        triage.Output = With(triage.Output!, [("course", course), .. members]);
        TriageOf(triage);
        End(triage, FlowInstanceState.Done, HarnessExit.Success, null);
        AfterTheTriage(triage);
    }

    /// <summary>Whether what the run builds, or built, of <paramref name="triage"/>'s issue is the workaround a person chose.</summary>
    private static bool IsWorkaround(FlowInstance triage) => CourseOf(triage) == "fix" && TextOf(triage.Output?["chosen"]) == FlowQuestions.Workaround;

    /// <summary>
    /// Keeps the plan made of the issue <paramref name="triage"/> holds: the issue is listed with it, saying who asked for it,
    /// and what takes the run's issues waits for it no more. Nothing where a repeat that stopped a step had the issue fixed meanwhile, or it is kept already. Whether it was kept now.
    /// </summary>
    /// <param name="triage">The triage, answered <c>plan</c>.</param>
    /// <param name="plan">The plan's file; null where none was made.</param>
    private bool AfterThePlanOf(FlowInstance triage, string? plan)
    {
        if (CourseOf(triage) != FlowQuestions.Plan || triage.Output![FlowQuestions.Plan] is not null)
        {
            return false;
        }

        triage.Output = With(triage.Output, (FlowQuestions.Plan, plan ?? string.Empty));
        var issue = IssueOf(triage);
        _issues = _issues.Put(issue);
        _keptAs[triage] = issue.Id;
        _tally[_tally.PlaceOf(triage)!.Value] = ListedTally(issue, triage);
        ChainsTurned(triage);
        WriteStepRecordOf(triage);
        return true;
    }

    /// <summary>
    /// Keeps in the run's list what the workaround built of <paramref name="triage"/>'s issue leaves unsolved, once: a later
    /// run finds it there still open. Nothing where what was built is the solution.
    /// </summary>
    /// <param name="triage">The triage whose fix is done.</param>
    private void ListWhatTheWorkaroundLeaves(FlowInstance triage)
    {
        if (!IsWorkaround(triage) || _keptAs.ContainsKey(triage))
        {
            return;
        }

        var issue = IssueOf(triage);
        _issues = _issues.Put(issue);
        _keptAs[triage] = issue.Id;
        _tally.FoundBy(triage, issue.Id);
        Record(FlowChangeKind.Step, triage, detail: $"what was built of its issue is a workaround, not a solution; what it leaves is kept as {issue.Id}: {issue.Decided!.Leaves}");
    }

    /// <summary>What a person, or the configuration, decided of the issue <paramref name="triage"/> holds, as the run's list keeps it; null where nobody was asked, or the best solution is built.</summary>
    private static PreExistingDecision? DecisionOf(FlowInstance triage)
        => DecisionOf(triage, IsWorkaround(triage) ? FlowQuestions.Workaround : CourseOf(triage));

    /// <summary>What was decided of the issue <paramref name="triage"/> holds where <paramref name="decided"/> - <c>ignore</c>, <c>plan</c> or <c>workaround</c> - is what became of it; null for anything else.</summary>
    private static PreExistingDecision? DecisionOf(FlowInstance triage, string? decided)
        => TextOf(triage.Output?[DecidedBy]) is not { } by ? null : decided switch
        {
            IgnoreCourse => new PreExistingDecision(IgnoreCourse, by),
            FlowQuestions.Plan => new PreExistingDecision(FlowQuestions.Plan, by, Plan: TextOf(triage.Output?[FlowQuestions.Plan]) is { Length: > 0 } file ? file : null),
            FlowQuestions.Workaround => new PreExistingDecision(FlowQuestions.Workaround, by, Leaves: TextOf(triage.Output?[FlowQuestions.Workaround]?["leaves"])),
            _ => null,
        };

    /// <summary>What <paramref name="entry"/>'s words say beside its state where what is built of its issue, by its own fix or the one it joined, is a workaround: that it is one, what it leaves, and the id that is filed under; empty otherwise.</summary>
    private string WorkaroundSaid(PreExistingTally entry)
        => entry.Triage is { } held && FixSourceOf(held).Source is { } triage && IsWorkaround(triage)
            ? $", by a workaround and not a solution; still open{(TextOf(triage.Output?[FiledAs]) is { } id ? $", filed as {id}" : string.Empty)}: {TextOf(triage.Output?[FlowQuestions.Workaround]?["leaves"])?.Trim()}"
            : string.Empty;

    /// <summary>
    /// What follows a triage's end: one that answered fix gives its issue to the recovery - not where the write of that end failed
    /// (<see cref="EndsHere"/>): it is then owed by the records, and the session that takes the run up decides it on what the disk
    /// holds. A step whose last stopping issue it settled runs again by its own rule (<see cref="RunTheReportersAgain"/>).
    /// </summary>
    private void AfterTheTriage(FlowInstance triage)
    {
        if (EndsHere)
        {
            return;
        }

        if (triage.State == FlowInstanceState.Done && CourseOf(triage) == "fix")
        {
            // A triage that answered fix gives its issue to the recovery, its end recorded.
            FixUnlessItStands(triage);
        }

        if (triage is { State: FlowInstanceState.Done, Issue.Blocks: true } && StandsJoined(triage) && RootOf(triage) is { } root)
        {
            // The visit it goes with mends one that stops a step from here, and so does each step made in it since.
            foreach (var visit in RecoveriesOf(root).Where(visit => !visit.MendsABlocker && FixAtWork(visit) && IsWith(triage, visit)))
            {
                visit.MendsABlocker = true;
                WriteStepRecordOf(visit);
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="triage"/> stands on what a person is asked of its issue: paused, its answer still <c>ask</c> -
    /// its question withdrawn, too, where the process ended before the triage did, so the fix it was withdrawn for is made.
    /// </summary>
    private static bool IsAsked(FlowInstance triage)
        => triage.State == FlowInstanceState.Paused && CourseOf(triage) == AskCourse;

    /// <summary>The open question that asks a person about the issue of <paramref name="triage"/>; null where none does.</summary>
    private string? OpenAskOf(FlowInstance triage)
        => triage.WaitingQuestion is { } question && QuestionOf(question) is { Kind: FlowQuestions.OlderIssue, State: "open" } ? question : null;

    /// <summary>
    /// Fixes the issue <paramref name="named"/> repeats or joins where <paramref name="named"/>'s own needs it
    /// (<see cref="ToFixFor"/>): one fix settles both. One a person was asked about is asked no more, its question withdrawn;
    /// one that ended listed, sent to the next round, ignored or planned is sent to fix after all; and one whose fix is a
    /// workaround is fixed by its solution, once the visit at work on that, if any, is over. Whether it did.
    /// </summary>
    /// <param name="named">A triage that ended done naming another's issue.</param>
    private bool FixTheIssueNamedBy(FlowInstance named)
        => ToFixFor(named) is { } taken && FixTheIssueFor(named, taken);

    /// <summary>Fixes the issue <paramref name="taken"/> holds for <paramref name="named"/> (<see cref="FixTheIssueNamedBy"/>), one of the same issue whatever it named (<see cref="SettleWhatStands"/>). Whether it did.</summary>
    /// <param name="named">A triage that ended done naming another's issue.</param>
    /// <param name="taken">The triage whose issue is fixed for it, which nothing has fixed (<see cref="NeedsAFix"/>).</param>
    private bool FixTheIssueFor(FlowInstance named, FlowInstance taken)
    {
        var worked = IsWorkaround(taken);
        var visits = worked ? RecoveriesOf(taken).ToList() : [];

        if (visits.Any(MayStillGoOn))
        {
            // Its end has this asked again: the solution is diagnosed on the tree the workaround left.
            return false;
        }

        if (IsAsked(taken))
        {
            if (OpenAskOf(taken) is { } question && BlockerOf(named) is { } blocks)
            {
                // Whoever has the question before them reads why it goes, and that it could not have waited.
                QuestionOf(question)!.SayItIsFixedNow(blocks);
            }

            WithdrawTheAskOf(taken, WhyItIsFixed(named, taken));
            EndTriageWith(taken, "fix", (FixedFor, named.Spelling));
            return true;
        }

        var at = _tally.PlaceOf(taken)!.Value;
        var entry = _tally[at];

        // A visit of the workaround given or asked for already is made for the solution instead; else the solution has a visit
        // of its own, after the last of the workaround's.
        var given = worked && (taken.WaitingQuestion is not null || _pendingFixes.Holds(taken));
        Record(FlowChangeKind.Step, taken, detail: $"its issue, {CourseOf(taken) switch { IgnoreCourse => "ignored", FlowQuestions.Plan => "answered with a plan", "next" => "sent to the next round", "duplicate" => "told as one ignored in an earlier run", "fix" => "given a workaround", _ => "listed" }} before, is fixed now: '{named.Spelling}' {(Urgent(named) ? "found the same cause in the way of a step, or critical" : "answered that it is to be fixed, and no person decided otherwise")}");

        var (solution, days) = LongTermOf(named, taken);
        var own = OwnSolutionOf(taken);

        if (worked && visits.Count > 0 && !given)
        {
            // Its solution was never tried: its visits are counted from here.
            LeaveOutTheWorkaroundOf(taken);
        }

        taken.Output = With(
            taken.Output!,
            ("course", "fix"),
            (FixedFor, named.Spelling),
            (WasCourse, worked ? FlowQuestions.Workaround : DecidedCourseOf(taken)),
            ("chosen", null),
            ("approved", false),
            (WorkaroundVisit, given ? null : visits.LastOrDefault()?.Id),

            // Its own alone, empty where it gave none: what the run's list keeps of it is told by that, whoever's is built.
            (Best, own ?? string.Empty),
            ("solution", solution ?? string.Empty),
            ("days", days?.Copy()));

        // Told as it is said, not as its fix is given: the records written between the two are written of an issue that is to be fixed.
        ChainsTurned(taken);

        if (_keptAs.GetValueOrDefault(taken) is { } keptAs && _issues.Of(keptAs) is { Decided: not null } listed)
        {
            _issues = _issues.Put(listed with { Decided = null });
        }

        if (_nextRound.Of(entry.Id) is { SettledBy: null } owed)
        {
            PutNextIssue(owed with { SettledBy = taken.Id });
        }

        _tally[at] = BeingFixedTally(taken);
        WriteStepRecordOf(taken);

        if (!EndsHere && !given)
        {
            // Else its fix is owed by its record, where that was written; and where not, the repeat's own has it settled again.
            FixOf(FixLeave.Unasked(taken, FixLeave.For.AnotherOfTheIssue));
        }

        return true;
    }

    /// <summary>The member of a triage's output that names the urgent repeat its issue, decided otherwise before, is fixed for.</summary>
    private const string FixedFor = "fixedFor";

    /// <summary>The member of such a triage's output that says the course it ended with first.</summary>
    private const string WasCourse = "was";

    /// <summary>The member of a triage's output that keeps what a person decided of its issue, or of the one it repeats - to ignore it, or a plan of it - once the step that met it went on for that (<see cref="KeepWhatTheyGoOnFor"/>).</summary>
    private const string DecidedFor = "decidedFor";

    /// <summary>
    /// Whether the step that reported the issue of <paramref name="triage"/> went on for what a person decided of it, or of the one it
    /// repeats: it is not run again for a fix another has made of it after all. Read of what is kept as the step goes on alone,
    /// never of what the triage had ended with (<see cref="WasCourse"/>): that is said as the decision is overruled, whether the step had
    /// gone on or waited for another issue still.
    /// </summary>
    /// <param name="triage">A triage of the run.</param>
    internal static bool WasDecidedByAPerson(FlowInstance triage) => triage.Output?[DecidedFor] is not null;

    /// <summary>The steps whose issues were looked at (<see cref="WaitForItsIssues"/>) since what a person decided of them was last kept (<see cref="KeepWhatTheyGoOnFor"/>).</summary>
    private readonly HashSet<FlowInstance> _goOnFor = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Has the record of each triage of an issue that stopped a step, and which a person ignored or had a plan made of - that issue, or the
    /// one it repeats without being urgent itself, or asked how -, keep what they decided, for each step looked at since this was last asked of whose
    /// issues nothing is left to settle and which is not to run again (<see cref="NothingIsLeftOfItsIssues"/>): it goes on for that decision, or
    /// had gone on before the decision came to stand for the issue. Should the issue be fixed for another after all, the step is not run
    /// again. Kept then and never as the fix is made, for a decision may be overruled before the step went on for it: in the very moment it
    /// comes to stand for an issue, by the triage of its own that finds it to be the one decided on, and urgent; or while the step waits
    /// for another issue. The step waits for the fix then. Nothing where a triage alone had listed the issue, or a person had its
    /// workaround built.
    /// <para>
    /// Never before what turned of the issues is settled (<see cref="SettlesFirst"/>): the steps are kept till it is, so whichever engine is
    /// at work keeps the same. Written before the run goes on past any of them (<see cref="GoOnPastTheSettled"/>). It turns nothing of the
    /// issues itself: each stands as it did.
    /// </para>
    /// </summary>
    private void KeepWhatTheyGoOnFor()
    {
        if (_goOnFor.Count == 0 || SettlesFirst || EndsHere)
        {
            return;
        }

        foreach (var step in Work.Each(_goOnFor).Where(NothingIsLeftOfItsIssues).OrderBy(step => step.MadeAt).ToList())
        {
            foreach (var triage in Work.Each(_kept.Stopping(step)).Where(triage => triage.State == FlowInstanceState.Done).ToList())
            {
                var decided = CourseOf(triage) != "duplicate" || RepeatsNothingHeld(triage) ? triage : Urgent(triage) || AskedHow(triage) ? null : RepeatSettledBy(triage);

                if (decided is { State: FlowInstanceState.Done } && !IsWorkaround(decided) && DecidedCourseOf(decided) is (IgnoreCourse or FlowQuestions.Plan) and { } course)
                {
                    triage.Output = With(triage.Output!, (DecidedFor, course));
                    WriteStepRecordOf(triage);
                }
            }
        }

        _goOnFor.Clear();
    }

    /// <summary>
    /// Whether nothing of the issues that stopped <paramref name="step"/>, done, is left to settle, and the step is not to run again: for a
    /// fix made of one, for a redirect that sends it back, or as a person had it after its wait was cut. Read of those, and not of
    /// whether it waits (<see cref="FlowInstance.WaitsForIssues"/>), for the hold of a plan update has a step of the planning wait for none
    /// while any of these stands.
    /// </summary>
    /// <param name="step">A step.</param>
    private bool NothingIsLeftOfItsIssues(FlowInstance step)
        => step is { State: FlowInstanceState.Done, StoppedByAnIssue: false } && _kept.Stopping(step).Count > 0 && UnsettledOf(step).Count == 0
            && !_redirects.SendsBack(step) && !IsToRunAgain(step) && RerunOwedFor(step) is null;

    /// <summary>The course <paramref name="triage"/> ended with, as it is kept once a fix settles its issue after all: one that named an issue ignored in an earlier run was ignored, and told its step to go on as any is.</summary>
    private static string? DecidedCourseOf(FlowInstance triage) => DuplicateOf(triage) is { } earlier && FlowEarlierIssue.IsId(earlier) ? IgnoreCourse : CourseOf(triage);

    /// <summary>The member of such a triage's output that names the last visit of the workaround built before its solution.</summary>
    private const string WorkaroundVisit = "workaroundVisit";

    /// <summary>Whether <paramref name="visit"/>, one <paramref name="triage"/> raised, built the workaround of its issue before its solution was asked for: no visit of the fix it answers for now.</summary>
    private bool IsOfTheWorkaround(FlowInstance triage, FlowInstance visit)
        => TextOf(triage.Output?[WorkaroundVisit]) is { } last && _instances.GetValueOrDefault(last) is { } made && visit.MadeAt <= made.MadeAt;

    /// <summary>Whether what the run builds, or built, for the issue <paramref name="holder"/>, a triage, holds is the workaround a person chose: its own, or that of the issue it repeats or joined.</summary>
    private bool WorkedAround(FlowInstance holder) => FixSourceOf(holder).Source is { } source && IsWorkaround(source);

    /// <summary>For each triage whose issue the run's list holds: the id it has there.</summary>
    private readonly Dictionary<FlowInstance, string> _keptAs = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The entry <paramref name="triage"/>'s issue had before it was fixed after all (<see cref="FixTheIssueNamedBy"/>), as a
    /// session reads the run back: put to say so where the process ended with the triage's record written and the entry's file,
    /// written after it, not - what was decided of it taken back, and the one owed the next round settled by this fix. Its id;
    /// null where it had none.
    /// </summary>
    /// <param name="triage">The triage.</param>
    /// <param name="listed">What is left of the run's list.</param>
    /// <param name="owed">What is left of the next round's.</param>
    private string? TakenBack(FlowInstance triage, KeptEntries<PreExistingIssue> listed, KeptEntries<FlowNextIssue> owed)
    {
        // One put off is looked for in the next round's alone, and any other in the list alone: a later triage of the same report,
        // whose words are the same, may have an entry in the other.
        if (TextOf(triage.Output![WasCourse]) == "next")
        {
            var next = owed.Take(NextIssueOf(triage));

            if (next is { SettledBy: null })
            {
                PutNextIssue(next with { SettledBy = triage.Id });
            }

            return next?.Id;
        }

        var issue = IssueOf(triage);

        if (listed.Take(issue) is { } open)
        {
            return open.Id;
        }

        if (DecisionOf(triage, TextOf(triage.Output![WasCourse])) is { } was && listed.Take(issue with { Decided = was }) is { } decided)
        {
            _issues = _issues.Put(decided with { Decided = null });
            return decided.Id;
        }

        return null;
    }

    /// <summary>The entries of one of the run's files as a session matches the triages' answers to them, each taken once and found in a look.</summary>
    /// <typeparam name="TEntry">The entry.</typeparam>
    private sealed class KeptEntries<TEntry>
        where TEntry : class
    {
        private readonly List<TEntry> _all;
        private readonly Dictionary<TEntry, Queue<TEntry>> _by;
        private readonly HashSet<TEntry> _taken = new(ReferenceEqualityComparer.Instance);

        /// <summary>The entries of a file, none taken.</summary>
        /// <param name="entries">The entries, in the file's order.</param>
        /// <param name="same">Whether two are one entry in all that a triage's answer says.</param>
        public KeptEntries(IEnumerable<TEntry> entries, IEqualityComparer<TEntry> same)
        {
            _all = [.. entries];
            _by = new(same);

            foreach (var entry in Core.Work.Each(_all))
            {
                (_by.TryGetValue(entry, out var held) ? held : _by[entry] = new()).Enqueue(entry);
            }
        }

        /// <summary>The first not taken that is the same as <paramref name="like"/>, taken; null for none.</summary>
        /// <param name="like">What a triage's answer makes of its issue.</param>
        public TEntry? Take(TEntry like)
        {
            Core.Work.Step();

            if (!_by.TryGetValue(like, out var held) || !held.TryDequeue(out var entry))
            {
                return null;
            }

            _ = _taken.Add(entry);
            return entry;
        }

        /// <summary>Those not taken, in the file's order.</summary>
        public IEnumerable<TEntry> Left => _all.Where(entry => !_taken.Contains(entry));
    }

    /// <summary>Two entries of the run's list are one where all but their id and when each was found is the same, for those are the list's own.</summary>
    private sealed class SameListed : IEqualityComparer<PreExistingIssue>
    {
        public static SameListed Instance { get; } = new();

        public bool Equals(PreExistingIssue? one, PreExistingIssue? other)
            => one is not null && other is not null
                && one with { Id = other.Id, FoundAt = other.FoundAt, Where = other.Where } == other
                && one.Where.SequenceEqual(other.Where, StringComparer.Ordinal);

        public int GetHashCode(PreExistingIssue issue) => HashCode.Combine(issue.Title, issue.Description, issue.FoundBy, issue.Why, issue.Decided);
    }

    /// <summary>Two entries of the next round are one where all but their id, when each was found and what settled it is the same.</summary>
    private sealed class SameOwed : IEqualityComparer<FlowNextIssue>
    {
        public static SameOwed Instance { get; } = new();

        public bool Equals(FlowNextIssue? one, FlowNextIssue? other)
            => one is not null && other is not null
                && one with { Id = other.Id, FoundAt = other.FoundAt, Where = other.Where, Files = other.Files, MeasureFirst = other.MeasureFirst, SettledBy = other.SettledBy } == other
                && one.Where.SequenceEqual(other.Where, StringComparer.Ordinal)
                && one.Files.SequenceEqual(other.Files, StringComparer.Ordinal)
                && one.MeasureFirst.SequenceEqual(other.MeasureFirst, StringComparer.Ordinal);

        public int GetHashCode(FlowNextIssue issue) => HashCode.Combine(issue.Title, issue.Description, issue.FoundBy);
    }

    /// <summary>What an issue sent to fix is in the run's tally until a visit of its fix is done.</summary>
    private static PreExistingTally BeingFixedTally(FlowInstance triage)
        => new(triage.Spelling, BeingFixed, $"{TitleOf(triage)} ({WhereOf(triage)})", triage);

    /// <summary>
    /// The top level's steps that send the run's work on - a commit, a push, a pull request - after the step that takes the
    /// run's issues, by name: each waits as that step does, so an issue met since it began is decided, and its fix folded,
    /// before the work goes. None where no step takes them.
    /// </summary>
    private HashSet<string> SendsAfterTheTaker => field ??= SendingAfterTheTaker(_definition.Steps);

    /// <inheritdoc cref="SendsAfterTheTaker"/>
    private static HashSet<string> SendingAfterTheTaker(IReadOnlyList<WorkflowStep> steps)
    {
        var after = new HashSet<string>(StringComparer.Ordinal);
        var next = steps.SelectMany(step => step.DependsOn.Select(on => (On: on, step.Name))).ToLookup(edge => edge.On, edge => edge.Name, StringComparer.Ordinal);
        var left = new Queue<string>(steps.Where(step => step.TakesIssues is true).Select(step => step.Name));

        while (left.TryDequeue(out var name))
        {
            foreach (var follower in next[name].Where(after.Add))
            {
                left.Enqueue(follower);
            }
        }

        return steps.Where(step => step.Type is "commit" or "push" or "pull-request" && after.Contains(step.Name)).Select(step => step.Name).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="step"/> starts only once each issue is decided and its fix ended: the one that takes the run's
    /// issues, and each that sends the work on after it (<see cref="SendsAfterTheTaker"/>) - never one that always runs, whose
    /// turn comes as the run ends.
    /// </summary>
    private bool WaitsForTheIssues(FlowInstance step)
        => step.Step.TakesIssues is true
            || (!step.IsAlways && ReferenceEquals(step.DeclaredScope, _top) && SendsAfterTheTaker.Contains(step.Step.Name));

    /// <summary>What the workarounds the run built leave of their issues that no step filed yet: what the step that takes the run's issues is handed. None where the repository keeps no issues: the run's own list holds them.</summary>
    private List<FlowIssueToFile> IssuesToFile()
        => !_runnerFacts.KeepsIssues ? [] : [.. Core.Work.Each(_tally)
            .Where(entry => entry.Triage is { } triage && IsWorkaround(triage) && Chains.StandingOf(triage).Done.Count > 0 && triage.Output![FiledAs] is null)
            .Select(entry => ToFileOf(entry.Id, entry.Triage!.Output!))];

    /// <summary>What the workaround <paramref name="answer"/>, a triage's, gives leaves of the issue <paramref name="id"/>, as it is filed.</summary>
    private static FlowIssueToFile ToFileOf(string id, JsonNode answer)
        => new(
            id,
            TextOf(answer["title"]) ?? string.Empty,
            $"{ReportText.Sentence(TextOf(answer["description"]) ?? string.Empty)} A workaround was built, not a solution: {ReportText.Sentence(TextOf(answer[FlowQuestions.Workaround]?["does"]) ?? string.Empty)} It leaves unsolved: {ReportText.Sentence(TextOf(answer[FlowQuestions.Workaround]?["leaves"]) ?? string.Empty)}",
            TextOf(answer[Best]) ?? TextOf(answer["solution"]) ?? string.Empty,
            TextOf(answer["priority"]) ?? string.Empty,
            TextsOf(answer["where"]));

    /// <summary>
    /// What <paramref name="triage"/>'s answer would have a step of the run file, were a person to choose its workaround: asked
    /// of the answer as it is given, so the triage puts right what could not be filed before the person is asked. Null for a
    /// step that is no triage, and where the run files no issue (<see cref="FilesIssues"/>).
    /// </summary>
    private Func<JsonNode, IReadOnlyList<(string? Member, FlowIssueToFile Issue)>>? MayFileOf(FlowInstance triage)
    {
        if (!IsTriage(triage) || !FilesIssues)
        {
            return null;
        }

        List<(string? Member, string Id, FlowPreExistingReport? Issue)> asked = BesideOf(triage) is { Count: > 0 } beside
            ? [.. beside.Prepend(triage).Select(each => ((string?)MemberOf(each), each.Spelling, each.Issue))]
            : [(null, triage.Spelling, triage.Issue)];

        return answer =>
        [
            .. asked
                .Select(each => (each.Member, each.Id, each.Issue, Answer: each.Member is { } member ? answer[member] : answer))
                .Where(each => each.Answer is { } given && TextOf(given["course"]) == AskCourse && !Urgent(given, each.Issue) && Says(given[FlowQuestions.Workaround]?["does"]))
                .Select(each => (each.Member, ToFileOf(each.Id, each.Answer!))),
        ];
    }

    /// <summary>
    /// Takes the ids <paramref name="taker"/>, a step that takes the run's issues, says it filed what their workarounds leave
    /// under: the triage of each says its own from here.
    /// </summary>
    /// <param name="taker">The step, ended done.</param>
    private void TakeWhatItFiled(FlowInstance taker)
    {
        foreach (var filed in (taker.Output?["filed"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (TextOf(filed["issue"]) is { } issue
                && TextOf(filed["id"]) is { } id
                && HeldBySpelling(issue) is { } triage
                && IsWorkaround(triage)
                && triage.Output![FiledAs] is null)
            {
                triage.Output = With(triage.Output, (FiledAs, id));
                WriteStepRecordOf(triage);
            }
        }
    }

    /// <summary>
    /// The issues earlier runs of the repository kept with what was decided of each, as <c>search_issues</c> gives them to a
    /// triage: by the id its answer may repeat an ignored one by, what was decided and by whom, and what was wrong then, so
    /// it can tell whether it has grown worse. Those whose line holds <paramref name="text"/>, case folded, where it is given -
    /// and each run whose list could not be read, whatever was asked: whether it holds the text is what could not be told.
    /// </summary>
    private IEnumerable<string> EarlierLines(string? text)
        => _runnerFacts.EarlierIssues()
            .Where(earlier => text is null || earlier.Issue is null || earlier.Said.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(earlier => earlier.Said);

    /// <summary>Why a triage may not say its issue repeats <paramref name="id"/>, an earlier run's: no earlier run kept one ignored under it; null where one did.</summary>
    private string? EarlierRefusal(string id)
        => _runnerFacts.EarlierIssue(id) is { Issue.Decided.Answer: IgnoreCourse }
            ? null
            : $"its answer's duplicates names '{id}', which no earlier run kept as ignored: an issue repeats only one ignored there, and any other is asked about again";

    /// <summary><paramref name="description"/> with the best solution <paramref name="answer"/>, a triage's, gives after it, where it gives one: what the run's list keeps of an issue a person was asked about.</summary>
    private static string WithItsSolution(JsonNode? answer, string description)
        => (TextOf(answer?[Best]) ?? TextOf(answer?["solution"])) is { } solution && solution.Any(char.IsLetterOrDigit)
            ? $"{ReportText.Sentence(description)} Best solution: {ReportText.Sentence(solution)}"
            : description;

    /// <summary>The texts of a list of a step's answer; none where it is no list.</summary>
    private static List<string> TextsOf(JsonNode? node)
        => [.. (node as JsonArray ?? []).Select(TextOf).OfType<string>()];
}
