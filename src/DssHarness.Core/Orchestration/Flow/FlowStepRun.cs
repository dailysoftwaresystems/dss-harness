using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One answer a question was given, and what it carried beside it.</summary>
/// <param name="Question">The question's id.</param>
/// <param name="Answer">The answer, as the question's options spell it.</param>
/// <param name="Text">The text given with the answer, where it takes one; null where none was.</param>
/// <param name="Kind">The question's kind, as the runner reads it to serve the answer; null where it was not said.</param>
/// <param name="Attempt">The attempt the answer was given to; null where it was not said. An answer that goes on with an attempt belongs to it alone, and a later attempt serves none of an earlier one's.</param>
public sealed record FlowAnswerGiven(string Question, string Answer, string? Text = null, string? Kind = null, int? Attempt = null);

/// <summary>One red test of an issue the engine reports (<see cref="FlowPreExistingReport.Shown"/>).</summary>
/// <param name="Leg">The leg it is red on.</param>
/// <param name="Test">The test, as the leg's run names it; null for a leg that is red and names none.</param>
/// <param name="Unit">The unit that holds it; null where its run named none.</param>
public sealed record FlowRedTest(string Leg, string? Test, string? Unit);

/// <summary>
/// One issue a step met that was there before the run's changes: a reason step's answer reports it, and never
/// fixes one outside its own work; the engine reports what a test step's proof shows (<see cref="FlowOlderFailure"/>, <see cref="OlderReds"/>). Each issue raises one instance of the step the reporting step's
/// <c>onPreExisting</c> names, which triages it - none where an instance of that step holds the same issue already.
/// </summary>
/// <param name="Title">What it is, in a line.</param>
/// <param name="Description">What it is, in the words the reporting agent gave.</param>
/// <param name="Where">The paths or the command it is in, as the repository spells them.</param>
/// <param name="Evidence">What showed it to the agent: the calls it made, each with what it asked and found, or the words it was shown.</param>
/// <param name="Blocks">Whether the issue stops the reporting step's own work.</param>
/// <param name="Reaches">What it reaches today, as the reporting step said it - one of <see cref="Nothing"/>, <see cref="Rare"/> and <c>more</c>; null where it said none.</param>
public sealed record FlowPreExistingReport(string Title, string Description, string Where, string Evidence, bool Blocks, string? Reaches = null)
{
    /// <summary><see cref="Reaches"/> of an issue nothing meets today.</summary>
    public const string Nothing = "nothing";

    /// <summary><see cref="Reaches"/> of an issue only a rare case meets.</summary>
    public const string Rare = "rare";

    /// <summary>
    /// Of an issue the engine itself reports, by its own proof of a test step's red (<see cref="FlowOlderFailure"/>): where in the run's
    /// own order the tree the tests ran in took the main tree in last - a fix that ended since is not in it, whenever the tests ran and
    /// whenever the step that reports it began. Null for one an agent reports.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? MetIn { get; init; }

    /// <summary>
    /// The red tests an issue the engine reports is the one cause of (<see cref="OlderReds"/>), each with its leg: a fix of it is seen by each of them passing. None for every other.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FlowRedTest>? Shown { get; init; }

    /// <summary>The id of the open problem of the run the reporting step says it is part of, the member <c>belongsTo</c> of its report; null where it says none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BelongsTo { get; init; }

    /// <summary>What a report says in <c>belongsTo</c> where its issue is part of no open problem.</summary>
    internal const string BelongsToNone = "none";

    /// <summary>
    /// The tests an issue an agent reports was red by, read of the records of the calls it cites (<see cref="ReportedReds.CitedIn"/>): the engine runs them on the run's base commit before
    /// the issue's triage asks a model anything. Null for one that cites none, and for one the engine reports.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FlowCitedRed>? Cited { get; init; }

    /// <summary>Whether all that shows it are calls this tool refused or the machine did not let run (<see cref="ReportedReds.RestsOnARefusal"/>): no triage is begun for it, so no record holds it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RestsOnARefusal { get; init; }

    /// <summary>Whether <paramref name="other"/> says the same, its red tests in the same order: a report read back of a record equals the one written.</summary>
    /// <param name="other">Another report.</param>
    public bool Equals(FlowPreExistingReport? other)
        => ReferenceEquals(this, other)
            || (other is not null
                && (Title, Description, Where, Evidence, Blocks, Reaches, MetIn, BelongsTo) == (other.Title, other.Description, other.Where, other.Evidence, other.Blocks, other.Reaches, other.MetIn, other.BelongsTo)
                && (Shown ?? []).SequenceEqual(other.Shown ?? [])
                && (Cited ?? []).SequenceEqual(other.Cited ?? []));

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Title, Description, Where, Evidence, Blocks, Reaches, HashCode.Combine(MetIn, Shown?.Count ?? 0, Cited?.Count ?? 0));

    /// <summary>Whether the engine's own runs proved it (<see cref="MetIn"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsProved => MetIn is not null;

    /// <summary>The member of <c>issue</c> that says the others a triage's visit checks beside its own.</summary>
    internal const string Beside = "beside";

    /// <summary>The member of <c>issue</c> that says, to the agent that triaged the problem it was reported as part of, what it is asked.</summary>
    internal const string PartOf = "partOf";

    /// <summary>
    /// Whether the issue is small, so a triage may check it in one visit with others (<see cref="FlowIssueGroup"/>): the step that
    /// reported it said nothing meets it today, or only a rare case, and that it stops none of its work, or the engine reports it of red tests its step went on past (<see cref="Shown"/>); one that cites red tests (<see cref="Cited"/>) is checked alone, for those alone may settle it. Read of what it said by
    /// member alone, never of its words; one it said nothing of is not.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSmall => !Blocks && Cited is null && (Reaches is Nothing or Rare || Shown is { Count: > 0 });

    /// <summary>
    /// The issue this report is of: its title at its place, as each was written - two reports are of one issue where their
    /// keys are equal, however else their words differ. The one reading of an issue's identity, which the engine compares,
    /// finds and indexes issues by; a method, so the record's own fields alone are written.
    /// </summary>
    public (string Title, string Where) Key() => (Title, Where);

    /// <summary>What <c>issue</c> holds: each member's name, its kind, and what it is of an issue - the one table the value and its typing are both made from.</summary>
    private static readonly IReadOnlyList<(string Name, string Kind, Func<FlowPreExistingReport, JsonNode?> Of)> Members =
    [
        ("title", "string", issue => issue.Title),
        ("description", "string", issue => issue.Description),
        ("where", "string", issue => issue.Where),
        ("evidence", "string", issue => issue.Evidence),
        ("blocks", "boolean", issue => issue.Blocks),
        ("reaches", "string", issue => issue.Reaches ?? "not said"),
    ];

    /// <summary>The issue as an expression and a template read it, by <c>issue</c>; a method, as <see cref="Key"/> is.</summary>
    /// <param name="beside">What a triage's prompt says of the others its visit checks (<see cref="Beside"/>); empty where there is none.</param>
    /// <param name="partOf">What it says of the problem the issue was reported as part of (<see cref="PartOf"/>); empty where there is none.</param>
    internal JsonObject Value(string beside, string partOf = "") => new([.. Members.Select(member => KeyValuePair.Create(member.Name, member.Of(this))), KeyValuePair.Create(Beside, (JsonNode?)beside), KeyValuePair.Create(PartOf, (JsonNode?)partOf)]);

    /// <summary>What <c>issue</c> is, as a read of it is typed: the members <see cref="Value"/> gives, and no other.</summary>
    internal static Schemas.JsonSchemaSubset.Reading ValueReading { get; } = Schemas.JsonSchemaSubset.Read(new JsonObject
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["properties"] = new JsonObject(Members.Select(member => (member.Name, member.Kind)).Append((Beside, "string")).Append((PartOf, "string")).Select(member => KeyValuePair.Create(member.Item1, (JsonNode?)new JsonObject { ["type"] = member.Item2 }))),
    });

    /// <summary>
    /// The issues a reason step's output reports under <c>preExisting</c>, in the order it gives them, each as the shipped
    /// schemas spell one - its <c>title</c>, <c>description</c>, <c>where</c> (the paths or the command, a list or one
    /// text), <c>evidence</c> (the calls that showed it, each as <see cref="Agents.AgentCitations.SaidOf"/> says it, or its words) <c>blocks</c>, <c>reaches</c> and <c>belongsTo</c> - a member the output leaves out read as empty, false, or not said. Empty where the
    /// output reports none; an entry that is no object holding a title names no issue, and is none.
    /// </summary>
    /// <param name="output">The step's output, as its schema held it; null where it gave none.</param>
    /// <param name="cited">The red tests an issue's evidence cites (<see cref="Cited"/>); null where that is not asked.</param>
    /// <param name="refused">Whether an issue's evidence rests on refused calls alone (<see cref="RestsOnARefusal"/>); null where that is not asked.</param>
    public static IReadOnlyList<FlowPreExistingReport> In(JsonNode? output, Func<JsonNode?, IReadOnlyList<FlowCitedRed>>? cited = null, Func<JsonNode?, bool>? refused = null)
    {
        if (output is not JsonObject answer || answer["preExisting"] is not JsonArray reported)
        {
            return [];
        }

        static string Text(JsonNode? node)
            => node switch
            {
                JsonValue value when value.TryGetValue<string>(out var text) => text,
                JsonArray list => string.Join(", ", list.Select(item => item is JsonValue said && said.TryGetValue<string>(out var text) ? text : Agents.AgentCitations.SaidOf(item)).OfType<string>()),
                _ => string.Empty,
            };

        return
        [
            .. reported.OfType<JsonObject>()
                .Where(issue => Text(issue["title"]).Length > 0)
                .Select(issue => new FlowPreExistingReport(
                    Text(issue["title"]),
                    Text(issue["description"]),
                    Text(issue["where"]),
                    Text(issue["evidence"]),
                    issue["blocks"] is JsonValue blocks && blocks.TryGetValue<bool>(out var stops) && stops,
                    Text(issue["reaches"]) is { Length: > 0 } reaches ? reaches : null)
                {
                    BelongsTo = Text(issue["belongsTo"]).Trim() is { Length: > 0 } of && of != BelongsToNone ? of : null,
                    Cited = cited?.Invoke(issue["evidence"]) is { Count: > 0 } reds ? reds : null,
                    RestsOnARefusal = refused?.Invoke(issue["evidence"]) == true,
                }),
        ];
    }

    /// <summary>The tag the part of a reporting step's or a triage's prompt that sends it to look up the issues the run holds is wrapped in, as the first user message wraps its own parts.</summary>
    public const string KnownTag = "pre-existing";

    /// <summary>
    /// The part a reason step that reports issues - its <c>onPreExisting</c> names a triage - or a triage is given at the
    /// end of its prompt where a look may find an issue the run holds: fixed words, the same however many issues the run
    /// holds, naming <c>search_issues</c>, with which it looks them up as it works - each one's id, what became of it, its
    /// title and where it is - and none of the issues themselves, so no prompt grows with the issues taken before it. A
    /// step that reports issues reports one again only where it stops its own work, so a repeat worded differently raises
    /// no triage of its own. A triage names the issue its own repeats in <c>duplicates</c>, or the one whose root cause its
    /// own shares in <c>joins</c>, by its id, told as the engine settles it that what becomes of the issue it repeats
    /// settles its own - its reporter running again once that issue's fix ends - that a line marked
    /// <c>[fixed before yours was met]</c> is a fix that did not hold, whose repeat is fixed again rather than a duplicate,
    /// that one marked <c>[worked around before yours was met]</c> is still open and its repeat a duplicate,
    /// that one only listed may be asked about after all, named so, and that it may join one marked <c>[may join]</c> alone: the marks the tool gives from the rules its answer is
    /// refused by, so it never names one its answer would be refused for.
    /// </summary>
    /// <param name="triage">Whether the step is a triage; false for a step that reports issues.</param>
    public static string Known(bool triage)
        => triage
            ? $"\n\n<{KnownTag}>\nThe issues that were there before this run which it took before yours are looked up with search_issues, each with its id, what became of it, its title and where it is - one taken after yours is not among them: it is triaged after yours, and names yours where it repeats it.\n\n"
                + "Where yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended - save one marked [fixed before yours was met]: its fix was done before yours was met, and where yours is that one, that fix did not hold, and the course is fix, never duplicate - the run fixes it again. One marked [worked around before yours was met] is still open, by a person's choice, and is no fix that failed: the course is duplicate, and what was decided stands - unless yours stops a step or is critical, where the answer says so and that one's long-term solution is built. One that is only listed was asked of nobody: where yours is that one, and blocks, is critical or is worth asking a person about, the course is fix, or ask where your task has you answer that, and duplicates names its id. "
                + "Where yours is another issue whose root cause is that of one marked [may join] - being triaged, being fixed or fixed - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did. Yours joins no other."
                + $"\n</{KnownTag}>\n"
            : $"\n\n<{KnownTag}>\nThe issues that were there before this run which its steps have reported already are looked up with search_issues, each with its id, what became of it, its title and where it is. "
                + "Report none of these again under preExisting, however you would word it, unless it stops your own work: a step of the run holds each one already."
                + $"\n</{KnownTag}>\n";
}

/// <summary>
/// The run a step belongs to: where it works, its name, the commit and the branch it started from and the workflow it
/// runs.
/// </summary>
/// <param name="Repository">The main checkout's root: where every service a step calls is asked from.</param>
/// <param name="Run">The run's name, which names its orchestrator.</param>
/// <param name="StartCommit">The commit the run started from; null where its records name none.</param>
/// <param name="Definition">The workflow the run runs, as it was frozen when the run began.</param>
/// <param name="Branch">
/// The branch the run started on, as its records keep it (<see cref="FlowRunContext.Branch"/>): the one its commits, its
/// pushes and its pull request work on (<see cref="OffItsBranch"/>); null where its records name none.
/// </param>
public sealed record FlowRunPlace(string Repository, string Run, string? StartCommit, WorkflowDefinition Definition, string? Branch = null)
{
    /// <summary>
    /// The directories of the tree of <see cref="StartCommit"/>, read once as the session began: the one tree every reader
    /// of the run's lists of a tree's own paths asks whether an entry names a directory - the plan's check, the holds of the
    /// issues being fixed, a step's <c>writes</c> and a fold's <c>within</c> - so the four agree for the whole run, whatever
    /// its folds make of the trees (<see cref="DssHarness.Core.Repository.TreeDirectories"/>). Null where no session read it: a place made
    /// for what reads none of those lists.
    /// </summary>
    public DssHarness.Core.Repository.TreeDirectories? StartTree { get; init; }

    /// <summary>The values the run was started with, by input name, as its records keep them: none for a place made for what reads none of them.</summary>
    public IReadOnlyDictionary<string, string> Inputs { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The directories every reader of the run's lists of paths asks (<see cref="StartTree"/>): those the session read, or,
    /// for a run that names no commit it started from, a tree that could not be read (<see cref="DssHarness.Core.Repository.TreeDirectories.NoCommit"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The run names a start commit and no session read its tree for this place.</exception>
    public DssHarness.Core.Repository.TreeDirectories Directories
        => StartTree ?? (StartCommit is null
            ? DssHarness.Core.Repository.TreeDirectories.NoCommit
            : throw new InvalidOperationException($"the place of run '{Run}' was made without the directories of its start commit '{StartCommit}', which every reader of its lists of paths asks"));

    /// <summary>
    /// Why a step that publishes the run's work - a commit, a push, a pull request - is refused with the main checkout on
    /// <paramref name="branch"/>: it is not the branch the run started on - a person checked another out while the run was
    /// paused - and the run's work would go onto that one. The one guard of the three; null where the checkout is on the
    /// run's branch, or where the run's records name none.
    /// </summary>
    /// <param name="instance">The step's instance, which the refusal names.</param>
    /// <param name="branch">The branch the main checkout is on now; null where its HEAD is detached.</param>
    /// <param name="untouched">What the step did not do, as the refusal's last sentence says it: <c>staged</c>, <c>pushed</c> or <c>opened</c>.</param>
    public string? OffItsBranch(string instance, string? branch, string untouched)
        => Branch is { } started && !string.Equals(branch, started, StringComparison.Ordinal)
            ? $"'{instance}' works on '{started}', the branch the run started on, and the main checkout {(branch is null ? "has its HEAD detached" : $"is on '{branch}'")} now: check out '{started}', then resume. Nothing was {untouched}."
            : null;
}

/// <summary>
/// The agent a step makes, as the engine named it before the step began: written to the step's record with the model
/// it is made for before anything makes it, so a step run again asks for the same agent whatever the configuration
/// says by then.
/// </summary>
/// <param name="Name">The agent's name, <c>a&lt;N&gt;</c>.</param>
/// <param name="Model">The model it is made for; null where none resolved for the step, which its runner refuses.</param>
public sealed record FlowMadeAgent(string Name, string? Model);

/// <summary>The round of a review before the one a <c>review-delta</c> step tells, as the run holds it.</summary>
/// <param name="Aspects">Each step of the review, in the order declared: its name, and the agent it read the change as in the round before, where it ended done there.</param>
/// <param name="Told">What the step answered in the round before; null in a first round.</param>
public sealed record FlowReviewBefore(IReadOnlyList<(string Aspect, string? Agent)> Aspects, System.Text.Json.Nodes.JsonObject? Told);

/// <summary>
/// What one step is asked to run: its definition, the instance of it that runs, the scope the instance sits in, and
/// the answers this visit's questions were given.
/// </summary>
/// <param name="Step">The step as it was declared.</param>
/// <param name="Instance">The instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="FlowInstanceTree"/>).</param>
/// <param name="Attempt">Which attempt of the visit this is: 1 for the first, one more for each retry.</param>
/// <param name="Item">The work item of the <c>forEach</c> this step is an instance of, or Missing outside every one.</param>
/// <param name="Index">The item's index, from 0, or <see langword="null"/> outside every <c>forEach</c>.</param>
/// <param name="Iteration">The iteration of the <c>repeat</c> this step is an instance of, from 1, or <see langword="null"/> outside every one.</param>
/// <param name="Answers">The answers the questions of this visit were given, in the order they were given.</param>
/// <param name="Events">What the step tells the coordinator as it runs, beside the result it ends with.</param>
/// <param name="Handoff">The handoff this attempt is given, where a stop cut the attempt before it off; null where it is given none.</param>
/// <param name="Issue">The pre-existing issue this instance is raised to triage, where it is one; null for every step the schedule starts.</param>
/// <param name="Visit">Which visit of the step this is: 1 for the first, one more for each time a redirect, a handler or the recovery sent the run back to it.</param>
/// <param name="Place">Where the run works; null for a run held in memory alone, which no step that calls a service can run in.</param>
    /// <param name="Read">
    /// What the engine read for the step where it starts, by key: a <c>validate-plan</c> step's <c>items</c> and
    /// <c>scope</c>, each where the step gives it; an <c>orient</c> step's <c>base</c>, the flow's <c>pull-request</c> step's
    /// base filled (<see cref="FlowTemplate.PullRequestBase"/>), where one names it; an anchor check's <c>rows</c> or
    /// <c>paths</c>, the names its expression yielded, none where it read nothing; a fold's or a deletion's <c>within</c>,
    /// <c>allow.new</c> and <c>allow.merge</c>, a refresh's <c>paths</c>, <c>except</c>, <c>stale</c> and <c>merge</c> and a
    /// rebase's <c>merge</c>, each the names its expression yielded, under its key - <c>allow.new</c> and <c>allow.merge</c>
    /// spelt so - and none where one that may read nothing did; a <c>ci-wait</c> step's <c>commit</c> where it names none,
    /// the commit the run last pushed; a <c>commit</c> step's <c>folds</c>, the instances of the fold and delete-agent steps
    /// upstream of it that fold; a <c>pull-request</c> step's <c>body</c>, the text of the file it names, filled; a
    /// <c>reason</c> step's <c>writes</c>, the names its expression yielded, narrowed as a written-out list narrows
    /// before its runner is asked; and a reason step's <c>classes</c>, where its prompt shows the classes of the work
    /// item it is an instance of (<c>{input.item.classes}</c>): the classes as the item declares them, for its pack to be
    /// seeded from (<see cref="FlowStepGraph"/>). Empty for every other step.
    /// </param>
/// <param name="Made">The agent a <c>create-agent</c> step makes, as the engine named it; null for every other step.</param>
    /// <param name="WorksIn">
    /// The agent the step works in or acts on - the one its <c>in</c> or <c>of</c> names, as that step's create-agent made
    /// it; a reason step that goes on with another's work, the agent that step works in; a reason step that names none,
    /// the engine's own read-only agent, named for it - whose worktree a leg step works in and whose directory keeps the
    /// step's records; null for a step that names none.
    /// </param>
/// <param name="Target">
/// The agent a step of targets (<see cref="WorkflowStep.WorksOnTargets"/>) - a refresh or a rebase of <c>others</c>, or of the
/// recovery's <c>source</c> - works on in this attempt: each of its targets in turn, one at a time,
/// each kept in the step's directory under <c>targets/&lt;agent&gt;/</c>; null for every other step.
/// </param>
/// <param name="WorkedFrom">
/// A reason step's: the instances whose working sets its context pack is seeded from (<see cref="FlowWorkingSets"/>), in
/// order - the step it goes on with, each reason step it depends on directly (a group by each one in it), then its own
/// earlier visits, newest first - each that began once and no other; none for every other step.
/// </param>
/// <param name="Telling">
/// How the engine tells the attempt's agent while it runs: what it posts into the conversation the attempt is in, and
/// the handoff it raises where a plan update ends the step in order. One per attempt - a telling of an attempt that is
/// over says nothing about the one the run is on now; null for every step but a reason one.
/// </param>
/// <param name="PlanTold">
/// What a plan update that told this work said, with what raised it: the part of its own (<c>&lt;plan-updates&gt;</c>)
/// that an attempt's first message holds, so a step that starts or goes on later in work a <c>told</c> piece named
/// reads it whole. Null where no update told this work, and for a step an update itself raised.
/// </param>
/// <param name="Prompts">
/// A reason step's <c>prompt</c> and <c>resumePrompt</c>, by key, each the text of the file it names filled with every
    /// name but a skill's (<see cref="FlowTemplate.FillAroundSkills(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{string, string?}?, out string?)"/>): its pieces as filled, each skill in its place, so its
/// runner hands each skill over and never reads filled text as a template again. Null for every other step, and for a
/// run held in memory alone, which reads no files.
/// </param>
/// <param name="PromptValues">
/// For each of a reason step's <see cref="Prompts"/>, by its key, the values its placeholders were filled with, in order
/// (<see cref="FlowTemplate.FillAroundSkills(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{string, string?}, ICollection{string}, out string?)"/>):
/// what the run handed the prompt - the request, the work item, the upstream outputs it reads - apart from the template's
/// own words, which every run of the workflow is given alike. What its context pack is seeded from. Null where
/// <see cref="Prompts"/> is.
/// </param>
/// <param name="Issues">
/// Looks up the issues that were there before the run which the run holds - for a triage, those taken before its own -
/// each as a line, those whose line holds the text given where one is: what a reason step that reports issues and a
/// triage hand their agent as <c>search_issues</c>. Null for every other step.
/// </param>
/// <param name="Declared">
/// The declared step it is a run of, as the engine holds the instance's (<see cref="FlowInstance.Place"/>): a visit of
/// the recovery taken for a failure inside a group is declared at <c>recover.&lt;step&gt;</c> though its id nests in the
/// failing scope, so its id names no declaration. Null for a run made outside the engine, whose id names its
/// declaration (<see cref="DeclaredIn"/>).
/// </param>
public sealed record FlowStepRun(
    WorkflowStep Step,
    string Instance,
    int Attempt,
    FlowValue Item,
    int? Index,
    int? Iteration,
    IReadOnlyList<FlowAnswerGiven> Answers,
    IFlowRunEvents Events,
    string? Handoff = null,
    FlowPreExistingReport? Issue = null,
    int Visit = 1,
    FlowRunPlace? Place = null,
    IReadOnlyDictionary<string, FlowValue>? Read = null,
    FlowMadeAgent? Made = null,
    string? WorksIn = null,
    string? Target = null,
    IReadOnlyList<FlowWorkedFrom>? WorkedFrom = null,
    FlowTelling? Telling = null,
    string? PlanTold = null,
    IReadOnlyDictionary<string, IReadOnlyList<FlowTemplate.Piece>>? Prompts = null,
    FlowScope.Placed? Declared = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? PromptValues = null,
    Func<string?, CancellationToken, Task<IReadOnlyList<string>>>? Issues = null)
{
    /// <summary>
    /// The agent a reason step works as, whose directory keeps its conversation's records: the one it works in
    /// (<see cref="WorksIn"/>), else the one the engine made for it (<see cref="Made"/>); null where neither is named.
    /// </summary>
    public string? WorksAs => WorksIn ?? Made?.Name;

    /// <summary>
    /// The attempt the conversation this one goes on with began in, where that is an earlier one: it ended before a launch began
    /// on its answer, which this one took over (<see cref="FlowStepAttempt.GoesOnFrom"/>). Null where this attempt's is its own.
    /// </summary>
    public int? GoesOnFrom { get; init; }

    /// <summary>Whether <paramref name="given"/> is an answer of the conversation this attempt goes on with: given to it, or to one whose answer it took over (<see cref="GoesOnFrom"/>).</summary>
    /// <param name="given">An answer this visit's questions were given.</param>
    public bool Holds(FlowAnswerGiven given)
    {
        ArgumentNullException.ThrowIfNull(given);

        return given.Attempt is { } attempt && attempt <= Attempt && attempt >= (GoesOnFrom ?? Attempt);
    }

    /// <summary>
    /// Whether the step writes the code of the work item it is a step of: its agent may send notes to another item's
    /// (<c>note_slice</c>), and is given those sent to its own. False for a reviewer and every other step that only reads.
    /// </summary>
    public bool WritesItsItem { get; init; }

    /// <summary>The submodules a person approved that the run changes, each with the repository the question named (<see cref="FlowApproves.By"/>): a step commits, pushes and opens a pull request in no other.</summary>
    public IReadOnlyList<FlowSubmodule> Approved { get; init; } = [];

    /// <summary>
    /// The steps that fold whose ending raised the groups this one is a step of - a visit of the recovery, a handler - from the
    /// nearest out, each by the instance of every visit it had: the folds it is there to put right, read as they are gone over.
    /// Empty for a step of none.
    /// </summary>
    public IEnumerable<string> Mends { get; init; } = [];

    /// <summary>What an agent whose conversation begins anew reads of the notes this work was given before (<see cref="FlowNote.Before"/>); null where there is none.</summary>
    public string? NotesBefore { get; init; }

    /// <summary>
    /// Where the step is declared in <paramref name="definition"/>, which every reading of its declaration - the work it goes
    /// on with, the graphify steps upstream of it, the use that governs it, a step a key of its names - starts from:
    /// <see cref="Declared"/> as the engine gave it, else the declaration its instance is of
    /// (<see cref="FlowInstanceTree.PathOf"/>). A place of another reading of the definition is found again in this one by its
    /// path, so what is kept by place for <paramref name="definition"/> is never asked for a place it does not hold. Null
    /// where the definition declares no such step.
    /// </summary>
    /// <param name="definition">The definition the run holds.</param>
    public FlowScope.Placed? DeclaredIn(WorkflowDefinition definition)
    {
        var tree = FlowScope.Of(definition);

        return Declared is not { } placed ? tree.At(Ids.PathOf(Instance))
            : tree.Holds(placed) ? placed
            : tree.At(placed.Path);
    }

    /// <summary>
    /// The run's instances as the engine holds them (<see cref="FlowInstanceTree"/>), the one owner every question of where
    /// <see cref="Instance"/> stands is asked of, and what spells it: no run of a step is made without them.
    /// </summary>
    public FlowInstanceTree Ids => Held.Items.Ids;

    /// <summary>
    /// Whether anything of the run is at work but steps that wait for room on the disk themselves, so may free some: asked by a step that waits for the room of a copy it makes
    /// (<see cref="StepCopyRoom"/>). Null for a run made outside the engine.
    /// </summary>
    public Func<bool>? OthersFreeTheDisk { get; init; }

    /// <summary>
    /// What the run holds of its own steps, as the engine holds it, which no runner reads the run's record of its steps for.
    /// Each time it is asked for it is one reading, whole, of what the run says then (<see cref="FlowRunHeld.Now"/>). A run made
    /// outside the engine is given what the run's record says (<see cref="FlowRunHeld.Of"/>), read by whoever makes it.
    /// </summary>
    public required FlowRunHeld Held { get => field.Now(); init; }

    /// <summary>Whether the attempt began to write, as its runner says it (<see cref="IFlowStepTypeRunner.TellsItsWrite"/>).</summary>
    public FlowStepWrite Write { get; init; } = new();

    /// <summary>Whether the attempt holds the main tree whole, to write into config.json (<see cref="FlowStepResult.ThenWrites"/>).</summary>
    public bool WritesConfig { get; init; }

    /// <summary>What each workaround the run built leaves of its issue that no step filed yet: what a step that takes the run's issues files; none for every other step.</summary>
    public IReadOnlyList<FlowIssueToFile> ToFile { get; init; } = [];

    /// <summary>The run's work items, and whose each agent's work is, as the run says it now (<see cref="Held"/>).</summary>
    public FlowItems Items => Held.Items;

    /// <summary>
    /// The instance's whole spelling, as every message, listing and answer names it (<see cref="FlowInstanceTree.Spelt"/>):
    /// <see cref="Instance"/> itself in a run an earlier release began, whose ids are their spellings; in a run this build
    /// began, whose ids are keys, made when asked, linear in the instance's depth.
    /// </summary>
    public string Spelling => Ids.Spelt(Instance);

    /// <summary>
    /// How many of the run's parallel processes the step holds while it runs: one, and for a test step in shards as many
    /// as its legs together may run at once.
    /// </summary>
    public int Processes { get; init; } = 1;

    /// <summary>
    /// A reason step's: the earlier work its conversation goes on with, in the order that work went, oldest first - the
    /// step its resume names, then its own earlier visits of the same work item (within the recovery, of visits for the
    /// same failure or issue), the newest last - each that began once and no other. The one owner of what a step goes on with: its continuation record is the record of this work, the
    /// last iterations of the newest of it word for word; its resume prompt is asked only where there is earlier work, this
    /// or an attempt of its own; and its graph tool reads the pages this work kept, the newest first, where its own keep
    /// none. Empty where the step resumes nothing - its conversation begins its own work, whatever it depends on - and for
    /// every other step. A subset of <see cref="WorkedFrom"/>, whose working sets seed its pack.
    /// </summary>
    public IReadOnlyList<FlowWorkedFrom> GoesOnWith { get; init; } = [];

    /// <summary>
    /// A reason step's own earlier visits of the same work item, oldest first, with what they left read once for the whole
    /// thread of its visits (<see cref="FlowEarlierVisits"/>): the tail of <see cref="WorkedFrom"/> and of
    /// <see cref="GoesOnWith"/>, so its pack's seeds, the pages its graph tool reads and its continuation record read no
    /// visit again that an earlier visit read. None for every other step.
    /// </summary>
    public FlowEarlierVisits Earlier { get; init; } = FlowEarlierVisits.None;

    /// <summary>
    /// A reason step's: the red entries its prompts hand, each by the id the prompt says, whatever step made it and whatever
    /// route brought it there, for its runner to keep each one's digest whole under its id before its agent is launched - as
    /// filled, and, once its runner has told them (<see cref="RedHands.Told(FlowStepRun)"/>), as told. Empty for every other step, and for a
    /// prompt that hands none, whatever else of a red step it reads.
    /// </summary>
    public IReadOnlyList<RedRead> RedReads { get; init; } = [];

    /// <summary>
    /// A reason step's: each of <see cref="Prompts"/> whose names read a red entry's log, by its key, with what they read and
    /// the entries whose logs those are, for its runner - which alone knows what the step's policy keeps it from - to fill it
    /// again with each entry as the step is told it (<see cref="RedLogs.Said"/>). Empty for every other step and prompt, which
    /// stand as filled.
    /// </summary>
    public IReadOnlyDictionary<string, FlowPromptFilled> PromptFills { get; init; } = new Dictionary<string, FlowPromptFilled>(StringComparer.Ordinal);

    /// <summary>
    /// A reason step's, set by its runner: of each prompt filled again (<see cref="PromptFills"/>), by its key, why a value is
    /// told as null for what the step is not told (<see cref="FlowOriginsTold.Untold"/>), a sentence each.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> PromptUntold { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>
    /// A reason step's: what its answer's output is held to beyond its schema, where a step of the flow reads it by rules
    /// of its own - a reviewer whose findings a <c>route-findings</c> step routes is held to the classes the item closes
    /// (<see cref="FindingRoutes.HeldTo"/>) - asked again in its own conversation where it does not hold. Null for every
    /// other step.
    /// </summary>
    public Func<JsonNode, IReadOnlyList<string>>? AnswerHolds { get; init; }

    /// <summary>
    /// The step's that plans an update of a person's disagreement with a work item: whether its answer turns the person's way
    /// down, so nothing of the plan beside it is read and none of <see cref="AnswerChecks"/> judges it. Null for every other
    /// step.
    /// </summary>
    public Func<JsonNode, bool>? AnswerTurnsDown { get; init; }

    /// <summary>
    /// A triage's: the issue its answer would have a step of the run file, were a person it asks to choose its workaround, judged
    /// by the registries' own door at the answer (<see cref="Agents.IAgentIssues.RefusalsAsync"/>) and handed back with what it
    /// finds, so nobody is asked about an issue that could not be filed; with the member of the answer it stands under, where that answers
    /// for several (<see cref="Checks"/>); none of an answer that asks nobody. Null for every
    /// other step, and where the run files no issue.
    /// </summary>
    public Func<JsonNode, IReadOnlyList<(string? Member, FlowIssueToFile Issue)>>? MayFile { get; init; }

    /// <summary>
    /// A triage's, and a step's that makes a plan a person asked for: why the run could not act on an answer, by the rules the
    /// step's end refuses it by, read of the run as it stands as the answer is given - a course that says no solution where one
    /// is built, an id that names no issue its own may repeat. Handed back to the agent in its own conversation, so a person is
    /// asked only about what it does not put right. Null for every other step.
    /// </summary>
    public Func<JsonNode, CancellationToken, Task<IReadOnlyList<string>>>? AnswerRefused { get; init; }

    /// <summary>
    /// A triage's whose visit checks several small issues: the member of its answer each verdict stands under, its own first
    /// (<see cref="FlowIssueGroup"/>). Empty for every other step, whose answer its schema alone says.
    /// </summary>
    public IReadOnlyList<string> Checks { get; init; } = [];

    /// <summary>
    /// A step's that makes small mends of older problems, the one that builds them or one that goes on with its work: the id of each it is still to answer for, in a member of its answer the engine adds
    /// (<see cref="FlowMendAnswers"/>). Empty for every other step.
    /// </summary>
    public IReadOnlyList<string> SmallMends { get; init; } = [];

    /// <summary>
    /// A reason step's: the checks of the flow that will judge its answer - each step declared beside it of a type that
    /// judges one (<see cref="WorkflowStepTypes.StepType.JudgesAnswer"/>), a plan check whose <c>items</c> or a class closure
    /// whose <c>record</c> read its output - each run as the engine would run it, the run as it stands where this step
    /// starts, save what it reads of the answer. What a check alone can know at its own moment - an issue owed meanwhile,
    /// whether its <c>when</c> reads this answer at all, the run's history a home audit is asked for - stays with that check.
    /// Empty for every other step.
    /// </summary>
    public IReadOnlyList<FlowAnswerCheck> AnswerChecks { get; init; } = [];

    /// <summary>
    /// A reason step's: what <see cref="AnswerChecks"/> find wrong with an output that reads, each asked of its own type's
    /// runner at the answer (<see cref="IFlowAnswerCheckRunner"/>) - handed back to the agent in its own conversation until
    /// it answers clean or gives an output it gave before, saying it cannot put right what is left, and never a failure of
    /// the step (<see cref="Agents.AgentOutput.Corrections"/>). Null where no check judges the answer.
    /// </summary>
    public Func<Agents.AgentOutputJudged, Task<IReadOnlyList<string>>>? AnswerCorrections { get; init; }

    /// <summary>A reason step's: whether one of <see cref="AnswerChecks"/> judges a member of an output, by its name (<see cref="Agents.AgentOutput.JudgedAfter"/>). Null where no check judges the answer.</summary>
    public Func<System.Text.Json.Nodes.JsonNode, string, bool>? AnswerJudgedAfter { get; init; }

    /// <summary>
    /// A test step's that runs the run's work items together (<c>filterFrom: items</c>): what they kept, read together leg by
    /// leg where the step started (<see cref="FlowAffectedTestsFile.Together"/>), each leg asked of as it runs. And one's
    /// whose filter yielded that which tests it reads is not known, as an entry of the record says it: each leg whole for it
    /// (<see cref="FlowAffectedTestsFile.WholeFor"/>). Null for every other step.
    /// </summary>
    public FlowAffectedTogether? Together { get; init; }

    /// <summary>
    /// A test step's whose units are its work item's changes' (<c>filterFrom: changes</c> or <c>both</c>): the units named for
    /// the item, each once - its filter's expression's names under both, then those a check named - which run beside what
    /// its changes affect, each leg's runner listing them; a filter as a person wrote it - written out as a list, or read
    /// back from the run's record by its expression - is carried by the ask as written
    /// (<see cref="Testing.Affected.AffectedAsk.Filters"/>). Empty for every other step.
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedNamed> Named { get; init; } = [];

    /// <summary>
    /// A remedy's test step's: what its visit of the recovery is there to mend, each run whatever the remedy's changes choose and told of in its output
    /// (<see cref="FlowOlderFailure.Mended"/>). Empty for every other step.
    /// </summary>
    public IReadOnlyList<FlowRedToMend> ToMend { get; init; } = [];

    /// <summary>
    /// The legs of <see cref="ToMend"/> the step's own <c>legs</c> leave out, as its runner reads them of the configuration: each runs beside them, for what the step is there to mend there
    /// and nothing else. Empty for a step that names no legs, which runs every one.
    /// </summary>
    public IReadOnlyList<string> MendsBeside { get; init; } = [];

    /// <summary>
    /// A test step's whose filter is an expression under <c>filterFrom: named</c>: the names it read where the step started -
    /// an agent's, a plan's or a builder's - each once, each found in each leg's listing as the gate finds a name given every
    /// leg (<see cref="Testing.Affected.AffectedTogether.Given"/>), never handed to a runner as its filter. Empty for every
    /// other step: a filter as a person wrote it - out as a list, or read back from the run's record by an expression - is the
    /// step's <see cref="WorkflowStep.Filter"/>, given as written: beside these names, each leg is given it with them.
    /// </summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>
    /// A test step's whose units are its work item's changes': what the item's changes affect, asked by the step's own runner
    /// before any of its legs runs and handed on to them. Null for every other step, and before the ask.
    /// </summary>
    public Testing.Affected.AffectedAsk? Asked { get; init; }

    /// <summary>
    /// The key of the entry of the run's record of affected tests a work item's test step's runner answers how what it was
    /// given came out under, as the engine says it, which kept that entry as the step started: for one given its filter's
    /// units (<c>filterFrom: named</c>) its <c>affected</c>, as the engine filled it, whatever it ran of them - what it was
    /// given, or every leg whole where which tests its filter read is not known
    /// (<see cref="FlowAffectedTestsFile.WholeFor"/>, which it is handed as <see cref="Together"/>); for one whose units are
    /// its item's changes' given none - its filterWhen read false, so every test of its legs runs - the item, under which
    /// each leg it ran is kept as that leg's whole choice (<see cref="FlowAffectedTests.Unfiltered"/>), as a step given no
    /// filter keeps them under its key. Null for every other step, for which no such entry was kept: one that asks what its
    /// item's changes reach keeps its choice under the item, one whose units are its item's changes' that runs every leg
    /// whole for what its filter read as not known asks nothing and leaves its item's choice owed, one of no work item keeps no result
    /// of its own, and one that runs what the run's work items kept (<c>filterFrom: items</c>) keeps nothing. Never worked
    /// out again from the step, which is handed on as given its units by name where it asks nothing: read by the step's runner
    /// as it keeps them and by the engine as it tells what the step's answer keeps (<see cref="AnswerKeeps"/>).
    /// </summary>
    public string? KeptUnder { get; init; }

    /// <summary>
    /// Whether this run asks what its work item's changes reach - a step whose units are its item's changes'
    /// (<c>filterFrom: changes</c> or <c>both</c>) of a step that has changes of its own to ask of
    /// (<see cref="ItemChanges.HasOwn"/>), which one of no work item has not. The one rule of it, read by a test step's
    /// runner as what it asks by (<see cref="TestStepRunner"/>) and by the engine as it tells what the step's answer keeps
    /// (<see cref="AnswerKeeps"/>).
    /// </summary>
    public bool AsksItsChanges => Step.FiltersByChanges && ItemChanges.HasOwn(Ids, Instance);

    /// <summary>What a work item's test step that asks its item's changes answers for the run's record of affected tests, as a reader is told it is kept nowhere.</summary>
    public const string ChoiceKept = "what it chose of its work item's tests";

    /// <summary>What a test step that keeps its filter's units under a key answers for the run's record of affected tests, as a reader is told it is kept nowhere.</summary>
    public const string OutcomeKept = "how the units it was given came out";

    /// <summary>What the round of the review before the one a <c>review-delta</c> step tells was; null for a step of any other type.</summary>
    public FlowReviewBefore? ReviewBefore { get; init; }

    /// <summary>What a <c>route-findings</c> step answers for the run's record of affected tests - the units its check names - as a reader is told it is kept nowhere.</summary>
    public const string NamesKept = "whatever its check names";

    /// <summary>
    /// What this run's answer keeps in the run's record of affected tests, as the attempt's own entry says it where it is
    /// kept nowhere: the choice of a work item's test step whose units are its item's changes' (<see cref="ChoiceKept"/>,
    /// where it asks them, <see cref="AsksItsChanges"/>) - one of no work item has no changes of its own to ask of, and
    /// keeps nothing - how the units a step keeps under a key
    /// came out (<see cref="OutcomeKept"/>, <see cref="KeptUnder"/>), every leg a step under <c>changes</c> or <c>both</c>
    /// whose filterWhen read false ran whole among them, for it is handed as given no filter, and whatever a
    /// <c>route-findings</c> step's check names (<see cref="NamesKept"/>); null where its answer keeps nothing there. Where
    /// the runner never answers - it does not end within the drain's bound of a stop or of its time limit - the attempt's
    /// own entry says this is kept nowhere.
    /// </summary>
    public string? AnswerKeeps
        => Step.Type == "route-findings" ? NamesKept
            : Step.Type != "test" ? null
            : KeptUnder is not null ? OutcomeKept
            : AsksItsChanges ? ChoiceKept
            : null;
}

/// <summary>
/// A step of the flow that judges a reason step's answer - a plan check whose <c>items</c> read it, a class closure whose
/// <c>record</c> does - as the engine would run it at its own moment, as far as the run knows that moment where the reason
/// step starts: the check's run, its read holding everything the engine hands the check but what it reads of the answer,
/// and each key it reads of the answer, to be read of the answer's output once it is given.
/// </summary>
/// <param name="Run">The check's run, its read without the keys the answer fills.</param>
/// <param name="Answered">
/// Each key of the check's read that reads the answer: a plan check's <c>items</c> and its <c>scope</c>, a class closure's
/// <c>record</c> and its <c>arms</c>, a shard form's <c>form</c>.
/// </param>
public sealed record FlowAnswerCheck(FlowStepRun Run, IReadOnlyList<FlowAnswerRead> Answered)
{
    /// <summary>
    /// What the check reads where the answer's output is <paramref name="output"/>: its run's read, and each key the answer
    /// fills, as the check's own start will read it (<see cref="FlowAnswerRead.Of"/>). Null where the answer does not decide
    /// one of them, or a member that does not read has a part in one: the check is then left to its own moment, never judged on a part of what it will read.
    /// </summary>
    /// <param name="output">The answer's output, as its schema held it.</param>
    /// <param name="unread">The members of it that do not read; null for none.</param>
    public IReadOnlyDictionary<string, FlowValue>? ReadOf(JsonNode output, IReadOnlySet<string>? unread = null)
    {
        ArgumentNullException.ThrowIfNull(output);

        var read = new Dictionary<string, FlowValue>(Run.Read ?? new Dictionary<string, FlowValue>(), StringComparer.Ordinal);

        foreach (var key in Answered)
        {
            if (key.Of(output, unread ?? new HashSet<string>()) is not { } value)
            {
                return null;
            }

            read[key.Key] = value;
        }

        return read;
    }

    /// <summary>Whether the check reads the member <paramref name="member"/> of <paramref name="output"/>: one that did not read would leave a key of its read undecided.</summary>
    /// <param name="output">The answer's output, as its schema held it.</param>
    /// <param name="member">The member's name.</param>
    public bool Reads(JsonNode output, string member)
        => ReadOf(output) is not null && ReadOf(output, new HashSet<string>([member], StringComparer.Ordinal)) is null;
}

/// <summary>One key a check reads of the answer it judges.</summary>
/// <param name="Key">The key, as the check's runner reads it.</param>
/// <param name="Of">
/// What the key reads where the answer's output is the one given: its own expression, evaluated as the check's start
/// evaluates it, over the output, and the members of that which do not read. Null where it reads anything the answer does not decide, one of those members or the output whole beside
/// one, or cannot be read.
/// </param>
public sealed record FlowAnswerRead(string Key, Func<JsonNode, IReadOnlySet<string>, FlowValue?> Of);

/// <summary>
/// The one who runs a step: the code a step type calls - a machine step's service, a reason step's client runner - asked
/// as a task, one instance at a time. The engine owns the graph; this owns the work, and answers with
/// <see cref="FlowStepResult"/>, posting the events of its legs to <see cref="IFlowRunEvents"/> as it runs.
/// </summary>
public interface IFlowStepRunner
{
    /// <summary>Runs one instance of a step of a run.</summary>
    /// <param name="run">The step, the instance, the scope it sits in, and the answers its questions were given.</param>
    /// <param name="cancellationToken">Stops the work: a safe pause that stops machine steps and a hard stop cancel it; nothing of the run is changed by a cancellation.</param>
    Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken);

    /// <summary>
    /// The handoff turn of a reason step a safe pause stopped: the agent's account of what it did, what is left and
    /// what it was in the middle of. Answer <see langword="null"/> where the agent gave none - its client had ended,
    /// its turn passed its bound, its answer was empty - and the engine writes the handoff itself.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the turn: a hard stop, or the bound the engine applies, ends it.</param>
    Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken);
}

/// <summary>
/// How the engine tells the agent of a reason step that runs: the messages it posts into the conversation the attempt
/// is in - landing when the agent's calls have finished, never cutting its turn - and the handoff it raises where a
/// safe pause or a plan update ends the step in order, a plan update's lead telling the piece before the agent is asked
/// where the work stands.
/// Made where the attempt starts, one per attempt: a telling of an attempt that is over says nothing about the one the
/// run is on now, and nothing posted to one is lost unsaid, for the channel of an ended attempt takes nothing, and what
/// its run never took is handed back and named (<see cref="Untold"/>).
/// </summary>
public sealed class FlowTelling(int attempt, TimeSpan handoffBound)
{
    /// <summary>The attempt this telling belongs to, from one.</summary>
    public int Attempt { get; } = attempt;

    /// <summary>Where the engine posts what it has to tell the agent while it works.</summary>
    public Agents.AgentMessages Messages { get; } = new();

    /// <summary>The handoff signal the engine raises where a safe pause or a plan update ends the step in order.</summary>
    public Agents.AgentHandoffSignal Handoff { get; } = new(handoffBound);

    /// <summary>Why the handoff was raised and what the agent was told before it was asked, where it was; null where it was not.</summary>
    public Agents.AgentHandoffAsked? Asked { get; private set; }

    /// <summary>Whether this is the telling of <paramref name="attempt"/>: one of an attempt that is over is spoken to no more.</summary>
    /// <param name="attempt">The attempt the engine would tell.</param>
    public bool For(int attempt) => Attempt == attempt;

    /// <summary>
    /// Posts <paramref name="message"/> into the conversation the attempt is in, where this is the attempt's telling:
    /// the client gives it to the agent when the calls it is running have finished, and its turn is not cut for it.
    /// </summary>
    /// <param name="attempt">The attempt the engine would tell.</param>
    /// <param name="update">The plan update, or the note, the message tells, by its id.</param>
    /// <param name="message">The message, whole.</param>
    /// <param name="kind">What the message is.</param>
    /// <returns>Whether the attempt's conversation holds it now.</returns>
    public bool Post(int attempt, string update, string message, Agents.AgentMessageKind kind = Agents.AgentMessageKind.PlanUpdate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(update);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        // Posted under the update's id, kept with the message to the end, so what was never taken names its update itself.
        return For(attempt) && Messages.Post(message, update, kind);
    }

    /// <summary>
    /// The plan updates and the notes whose messages the attempt's run handed back untaken (<see cref="Agents.AgentMessages.Untaken"/>),
    /// in the order posted, each by the id it was posted under: none reached the agent, so an update is told in a later prompt,
    /// never by a message, and a note waits for the next step that can take it.
    /// </summary>
    public IReadOnlyList<string> Untold() => [.. Messages.Untaken.Select(message => message.Id).OfType<string>()];

    /// <summary>
    /// Raises the handoff for the attempt's own agent - its turn ended where it stands, one more asked of it, the
    /// handoff turn, with <paramref name="lead"/> told before the question - where this is the attempt's telling and
    /// none was raised before.
    /// </summary>
    /// <param name="attempt">The attempt the engine would tell.</param>
    /// <param name="why">Why the step is ended in order, as the record says it.</param>
    /// <param name="lead">What the agent is told first - the piece that names its work, whole - or null where the question stands alone, as a safe pause asks it.</param>
    /// <returns>Whether the handoff was raised for a live attempt of the step.</returns>
    public bool Ask(int attempt, string why, string? lead)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        if (!For(attempt) || Asked is not null)
        {
            return false;
        }

        Handoff.Ask(why, lead);
        Asked = new Agents.AgentHandoffAsked(why, lead);
        return true;
    }
}

/// <summary>
/// What a step tells the coordinator while it runs, beside the result it ends with: where each of its legs works, and
/// when each one's copy is made and each one's work in the tree itself has ended, and what its reasoning spent. The
/// engine owns the claims and the budget; these events are how the runner says what the leg services and the clients
/// know.
/// </summary>
public interface IFlowRunEvents
{
    /// <summary>
    /// One leg of this step works in a copy of its own (<paramref name="inACopy"/> true), and not in the tree itself
    /// (false): the step's claim of run on the tree ends when every leg is placed (<see cref="EveryLegPlaced"/>), every
    /// copy is made and every leg in the tree itself has ended, and not before.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    /// <param name="inACopy">Whether the leg works in a copy of its own.</param>
    void LegPlaced(string leg, bool inACopy);

    /// <summary>
    /// Every leg this attempt runs is placed: <see cref="LegPlaced"/> was said of each. Until it is said the step holds
    /// its tree whatever the legs placed so far did, for a leg placed later may work in the tree itself.
    /// </summary>
    void EveryLegPlaced();

    /// <summary>The copy the leg <paramref name="leg"/> works in is made: the tree is let go, for this leg.</summary>
    /// <param name="leg">The leg's name.</param>
    void LegCopyMade(string leg);

    /// <summary>
    /// The leg <paramref name="leg"/> has ended: whatever of the tree it was to read, it has read. A leg that works in the
    /// tree itself holds it to this, and one placed in a copy whose copy was never made - its sync refused or failed -
    /// lets it go here too.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    void LegEnded(string leg);

    /// <summary>
    /// What one turn of a reason step's conversation spent as it ran: its tokens by kind and its dollars, charged into the
    /// attempt's own measure and against the run's budget at once - a cost that could not be counted leaving the run's
    /// dollars not known past what was (<see cref="FlowDollars"/>), never charged as nothing.
    /// </summary>
    /// <param name="turn">The turn's spend, with the model that served it and the price it was costed at.</param>
    void Used(FlowTurnSpend turn);

    /// <summary>
    /// The machine this step's legs run on holds every leg of it still to run back - for its dispatch queue, its memory, its
    /// room (<paramref name="on"/>) - or, where <paramref name="on"/> is empty, lets one start: the time it holds them is
    /// the step's wait on those causes, never its run. Where the queue is among the causes, <paramref name="ahead"/> says
    /// who stands ahead in it - each class of it with its tenants, joined over every unit of the step's legs waiting there.
    /// A reason step says so what keeps its agent from beginning: its codebase graph being compared with its tree
    /// (<see cref="FlowWaits.CodebaseGraph"/>), and its client's gate (<see cref="FlowWaits.Launch"/>).
    /// </summary>
    /// <param name="on">What it waits on, as <see cref="FlowWaits"/> names each; empty where a leg of it runs.</param>
    /// <param name="ahead">Who stands ahead in the machine's queue, where it waits there; empty otherwise.</param>
    void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead);

    /// <summary>
    /// The prompt that holds this attempt's <see cref="FlowStepRun.Handoff"/> is written and was given to its agent: the
    /// handoff is spent, and its file goes - said of every such attempt, whether its run answered or raised. Until it is
    /// said - or the attempt ends done - the step keeps it, so a crash between the two leaves it in one place or the other
    /// and never in neither.
    /// </summary>
    void HandoffTaken();

    /// <summary>
    /// The prompt that holds this attempt's <see cref="FlowStepRun.PlanTold"/> was given to its agent: a launch of its run
    /// began on it - said of every such attempt, whether its run answered or raised, as <see cref="HandoffTaken"/> is - so the
    /// plan updates it holds are recorded as told the step in a prompt. A run no launch of which began - refused before its
    /// agent, its providers unresolved, stopped at its client's gate - never says it, for no prompt was sent.
    /// </summary>
    void PlanToldTaken();

    /// <summary>
    /// A message posted to the attempt under an id (<see cref="FlowTelling.Post"/>) is written to its agent, as its client writes
    /// it: a note is given from then on, and not while it waits - a launch that has not said what it runs as is written nothing.
    /// </summary>
    /// <param name="id">The id it was posted under.</param>
    void MessageWritten(string id)
    {
    }

    /// <summary>
    /// Whether a launch of this run of the attempt has begun, said each time that turns - a session opened, or one that
    /// turned out to be none its agent began in - on the thread it turns on: what tells an attempt whose conversation nothing
    /// touched since the answer it goes on with from one whose was (<see cref="FlowStepAttempt.GoesOn"/>).
    /// </summary>
    /// <param name="began">Whether one has begun.</param>
    void LaunchBegan(bool began)
    {
    }
}

/// <summary>
/// The events of an agent run that tells the engine nothing while it works - the advisor's, the reporter's and the
/// analyst's, whose answer is all they say and whose spend their own count keeps.
/// </summary>
public sealed class FlowRunEvents : IFlowRunEvents
{
    /// <summary>The one such run's events.</summary>
    public static IFlowRunEvents None { get; } = new FlowRunEvents();

    private FlowRunEvents()
    {
    }

    /// <inheritdoc/>
    public void LegPlaced(string leg, bool inACopy)
    {
    }

    /// <inheritdoc/>
    public void EveryLegPlaced()
    {
    }

    /// <inheritdoc/>
    public void LegCopyMade(string leg)
    {
    }

    /// <inheritdoc/>
    public void LegEnded(string leg)
    {
    }

    /// <inheritdoc/>
    public void Used(FlowTurnSpend turn)
    {
    }

    /// <inheritdoc/>
    public void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead)
    {
    }

    /// <inheritdoc/>
    public void HandoffTaken()
    {
    }

    /// <inheritdoc/>
    public void PlanToldTaken()
    {
    }
}

/// <summary>What one consent a fold family step's dry run lacks is about: its kind, and the rows, the cells or the paths it names.</summary>
/// <param name="Kind">The consent.</param>
/// <param name="Named">What it is about, as the dry run's plan names it.</param>
public sealed record FlowNamed(ConsentKind Kind, IReadOnlyList<string> Named);

/// <summary>
/// What a fold family step's dry run stood, as its runner reports it over the verbs' own facts: the consents it lacks
/// by kind with what each is about, the paths it would write that the step's <c>within</c> leaves out, or its refusal -
/// for paths whose three-way merge conflicts alone, or with anything else among its reasons, which fails the step.
/// </summary>
/// <param name="Standing">What the dry run wants of its caller.</param>
/// <param name="Consents">Each consent the request lacks, by kind, in the order the dry run named them.</param>
/// <param name="Named">What each consent it lacks is about, by its kind.</param>
/// <param name="Refusals">Each reason the request stands refused for, by kind, where it stands refused.</param>
/// <param name="Summary">The dry run's own summary, the line it ended on.</param>
public sealed record FlowDryRun(
    RequestStanding Standing,
    IReadOnlyList<ConsentKind> Consents,
    IReadOnlyList<FlowNamed> Named,
    IReadOnlyList<RefusalKind> Refusals,
    string Summary)
{
    /// <summary>The paths both trees changed whose three-way merge conflicts, as its plan names them.</summary>
    public IReadOnlyList<string> Conflicting { get; init; } = [];

    /// <summary>The paths it would write that the step's <c>within</c> leaves out; empty where the step names none, or it writes none.</summary>
    public IReadOnlyList<string> Outside { get; init; } = [];

    /// <summary>
    /// What the entries of the step's <c>within</c> say of how to write what they once meant, where a path it leaves out lies
    /// where an entry reached before the reading from the root (<see cref="FoldWithin.Said"/>); null where they say nothing.
    /// </summary>
    public string? OutsideSaid { get; init; }

    /// <summary>The lines its dry run said under its summary.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>What it says of itself: its summary, and beneath it its lines (<see cref="FlowStepResult.Said"/>).</summary>
    public string Said => FlowStepResult.Said(Summary, Lines);

    /// <summary>The agent the step works on, as its questions name it; null where a test says none.</summary>
    public string? Agent { get; init; }

    /// <summary>The target a step of targets works on now, which its questions name beside the step; null for every other step.</summary>
    public string? Target { get; init; }

    /// <summary>
    /// Whether it stands refused for what the agent's own change holds - a path, a row or a closing record of it, as the plan weighed them - which work
    /// on that change puts right. False for a refusal of the agent's state, of an option, or of what a deletion's removal meets, which a person puts right.
    /// </summary>
    public bool OfItsChange { get; init; }

    /// <summary>What the consent of <paramref name="kind"/> is about; nothing where the dry run lacks no such consent.</summary>
    /// <param name="kind">The consent.</param>
    public IReadOnlyList<string> NamedOf(ConsentKind kind) => Named.FirstOrDefault(named => named.Kind == kind)?.Named ?? [];

    /// <summary>
    /// What a fold family step's dry run stood, read from the verb's own facts: its standing, each consent it lacks with
    /// what its plan names it is about, its refusals, the paths its merges conflict on and its lines - and
    /// <paramref name="outside"/>, the paths the step's <c>within</c> leaves out, which the verb never sees.
    /// </summary>
    /// <param name="dry">What the dry run answered with; its standing weighed.</param>
    /// <param name="outside">The paths it would write that the step's <c>within</c> leaves out.</param>
    /// <param name="agent">The agent the step works on.</param>
    /// <param name="target">The target a step of targets works on now; null for every other step.</param>
    /// <param name="deletes">Whether the verb removes the agent: what refuses that removal, and not its fold, is none of the agent's change.</param>
    /// <exception cref="ArgumentException">The dry run's standing could not be weighed: no question is asked of it.</exception>
    public static FlowDryRun Of(AgentVerbFacts dry, IReadOnlyList<string> outside, string agent, string? target, bool deletes)
    {
        ArgumentNullException.ThrowIfNull(dry);

        return new FlowDryRun(
            dry.Standing ?? throw new ArgumentException("a dry run whose standing could not be weighed raises no question", nameof(dry)),
            dry.Needs,
            [.. dry.Needs.Select(kind => new FlowNamed(kind, dry.Planned?.Named(kind) ?? []))],
            dry.Refusals,
            dry.Summary)
        {
            Conflicting = dry.Planned?.Conflicting ?? [],
            Outside = outside,
            OfItsChange = dry is { Standing: RequestStanding.Refused, Planned: not null } && (!deletes || dry.Refusals.Any(reason => reason is not RefusalKind.Other)),
            Lines = dry.Lines,
            Agent = agent,
            Target = target,
        };
    }
}

/// <summary>How one step's run ended, as its runner reports it to the coordinator.</summary>
/// <remarks>
/// A leg step reports each leg's verdict on its own, and never the command's own exit code as the verdicts: the
/// coordinator reads the verdicts and says what the step ends with. A step that asks returns with its question and no
/// ending; when the question is answered the runner is asked again, with the answers among what it is given.
/// </remarks>
public sealed record FlowStepResult
{
    /// <summary>The step asks this question and no ending has come: its visit pauses on the answer.</summary>
    public required FlowQuestion? Asked { get; init; }

    /// <summary>The step's work ended: it passed, whatever <c>failOn</c> says of what it found.</summary>
    public required bool Passed { get; init; }

    /// <summary>
    /// The code the step's own work ended with - for a leg step, the worst of what its legs' verdicts say, and never the
    /// command's own code.
    /// </summary>
    public required int Exit { get; init; }

    /// <summary>Why the step ended as it did, where the code alone cannot say.</summary>
    public string? Error { get; init; }

    /// <summary>The step's output, as the run keeps it and later steps read it; <see langword="null"/> where it wrote none.</summary>
    public JsonNode? Output { get; init; }

    /// <summary>
    /// The typed digest of each entry of <see cref="Output"/>'s <c>red</c>, one for each in its order, null for one none was
    /// read of: what the entry's own text was made from (<see cref="ResultDigest.Handed"/>), so what the engine says of a
    /// red entry - its attempt's first error (<see cref="FlowStepAttempt.FirstErrorOf"/>), its line of what is red
    /// (<see cref="FlowStepAttempt.RedFirsts"/>) - is read from the digest whatever the entry hands its reader, the root or
    /// the whole log alone. Empty where the output holds no red entry.
    /// </summary>
    public IReadOnlyList<ResultDigest?> RedDigests { get; init; } = [];

    /// <summary>
    /// The issues a reason step's answer reports having met that were there before the run's changes, and those a work item's test step's proof
    /// shows and that do not block the item (<see cref="OlderReds"/>): each raises one instance of the step its <c>onPreExisting</c> names, which triages it. Empty for every other step.
    /// </summary>
    public IReadOnlyList<FlowPreExistingReport> PreExisting { get; init; } = [];

    /// <summary>Every leg the step ran, with each one's own verdict; the steps that run no legs give none.</summary>
    public IReadOnlyList<FlowLeg> Legs { get; init; } = [];

    /// <summary>
    /// A check that runs no legs - an anchor check, a CI read, a wait for checks - reached its verdict, and it is red:
    /// under <c>failOn: red</c> the step fails with <see cref="Exit"/>, the code its check gives what it found; under
    /// <c>never</c> it is done, and the steps after it read <c>passed</c>. <see cref="Passed"/> says the check did its
    /// work. A step that runs legs says red by their verdicts, and never sets it.
    /// </summary>
    public bool Red { get; init; }

    /// <summary>The typed cause, where the exit code alone cannot say which kind of refusal it was.</summary>
    public OutcomeCause Cause { get; init; }

    /// <summary>
    /// The step found it had nothing to run and ended skipped, saying why - a work item's test step whose changes reach no
    /// test and leave nothing in doubt, and whose item is named no unit - as a filter that reads no unit ends one. Never set
    /// together with an ending; <see langword="null"/> for every other result.
    /// </summary>
    public string? Skipped { get; init; }

    /// <summary>
    /// What a work item's test step chose of its tests, leg by leg, under the item; or how the units a step of a work item
    /// was given by its filter came out, under the key it kept them in as it started: for the run's record of affected
    /// tests, whatever the step then ends with, merged into what the key kept before and never smaller
    /// (<see cref="FlowAffectedTests.With"/>). Its keeper, its work item and its time, and each result's place in the
    /// record's own order (<see cref="FlowAffectedRan.Order"/>), are the engine's to say. Where it is kept nowhere - the
    /// entry taken out while the step ran, or the key another owner's since - the attempt's own entry says so and why
    /// (<see cref="FlowStepAttempt.KeptNowhere"/>), beside <see cref="Output"/> and never in it, whatever ends the step once
    /// its runner has answered: skipped, drained by a stop, past its time limit or brought to rest by a plan update among
    /// them. A runner that does not end within the drain's bound gives none: the entry says what it would keep is kept
    /// nowhere (<see cref="FlowStepRun.AnswerKeeps"/>), and an answer it gives later is not read.
    /// <see langword="null"/> for every other result.
    /// </summary>
    public FlowAffectedTests? Affected { get; init; }

    /// <summary>
    /// Of a test step that ran what the run's work items kept (<c>filterFrom: items</c>), the units a check named that its legs ran, by the name, and of those the name alone chose whether
    /// one came out red (<see cref="FlowNamedRan.Of"/>): kept with each item a check named it for (<see cref="FlowAffectedTests.NamedRan"/>). Null for every other result.
    /// </summary>
    public IReadOnlyDictionary<string, bool?>? NamedRan { get; init; }

    /// <summary>
    /// What a test step's red legs were proved of - who broke each red test (<see cref="RedProof"/>) - read by the one owner
    /// of a step's ending from its legs, and by nothing else for it: a leg whose every red test is red without the work
    /// item's own changes too (<see cref="FlowProof.HeldOnly"/>) does not fail the step. <see langword="null"/> where no
    /// proof was made, and every red leg is read as it stands.
    /// </summary>
    public FlowProof? Proof { get; init; }

    /// <summary>
    /// The units a check named for the work item the step is of - each test a review's finding names - kept in the run's
    /// record of affected tests under the item, whatever the step then ends with: each runs in the item's next test step
    /// that chooses by its changes, and at the run's gate, every leg given it (<see cref="FlowAffectedTests.Naming"/>). A
    /// step of no work item keeps them under itself, given every leg at the gate. Where that key holds another owner's
    /// entry none is kept, and the step fails 12 saying so, whatever it answered - or, where a plan update, a stop's drain
    /// or its time limit ends it in their own words, the attempt's own entry says it beside them
    /// (<see cref="FlowStepAttempt.KeptNowhere"/>). Empty for every other result.
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedNamed> Named { get; init; } = [];

    /// <summary>
    /// The step put right what kept it from its verdict - a value of the configuration it filled in and committed - and says
    /// so here: its attempt ends failed saying it, and the step runs again at once as a new attempt, whatever its retries.
    /// <see langword="null"/> for every other result.
    /// </summary>
    public string? Again { get; init; }

    /// <summary>
    /// Whether the attempt <see cref="Again"/> makes writes into config.json: it is admitted holding the main tree whole, as a
    /// commit step is, for a leg reading the tree meanwhile would end <c>inputs-moved</c>.
    /// </summary>
    public bool ThenWrites { get; init; }

    /// <summary>
    /// Whose launch, of another process, the step's git was not run for (<see cref="Git.LaunchHold"/>): the step waits for
    /// that to end (<c>FlowCoordinator.LaunchWaits.cs</c>) instead of failing. Null for every other result.
    /// </summary>
    public Git.LaunchHold? HeldBy { get; init; }

    /// <summary>
    /// The instances of other steps that asked what <see cref="Asked"/> would: this step waits with the one whose question is
    /// open still, and its answer is theirs both. The question is the step's own where none is - each withdrawn, or answered.
    /// </summary>
    public IReadOnlyList<string> AskedBy { get; init; } = [];

    /// <summary>
    /// The step's dry run stood short of applying: it lacks a consent, or it stands refused for conflicting merges
    /// alone, and the coordinator raises the question for it. Never set together with an ending.
    /// </summary>
    public FlowDryRun? DryRun { get; init; }

    /// <summary>
    /// A reason step reached a limit of its own - <c>turns</c>, <c>budget</c>, <c>truncated</c> or <c>context</c> -
    /// which asks and is no failure; <see langword="null"/> for every other result. Never set together with an ending.
    /// </summary>
    public string? Limit { get; init; }

    /// <summary>What the limit's question says was spent against it, where the runner reports one.</summary>
    public string? LimitDetail { get; init; }

    /// <summary>What the step's agent left as its conversation came near what its model's context holds, for whoever goes on with its work; null where it reached no such limit, or left nothing.</summary>
    public string? LimitHandoff { get; init; }

    /// <summary>
    /// A wait for checks found none (<c>none</c>), found them still running (<c>pending</c>) or found one that ended
    /// neither green nor red (<c>unsettled</c>): each asks and is no failure; <see langword="null"/> for every other
    /// result. Never set together with an ending.
    /// </summary>
    public string? Checks { get; init; }

    /// <summary>What the wait's question says of what it found, where the runner reports it.</summary>
    public string? ChecksDetail { get; init; }

    /// <summary>
    /// A <c>create-agent</c> step's name is spent: the agent the engine named for it was deleted, and can never be made
    /// again under that name, so the step's next attempt is named anew. False for every other result.
    /// </summary>
    public bool NameSpent { get; init; }

    /// <summary>
    /// Whether the machine did not answer what the step asked it for itself (<see cref="Results.HarnessException.NotAnswered"/>):
    /// read by a runner that tries again. False for every other result.
    /// </summary>
    public bool NotAnswered { get; init; }

    /// <summary>
    /// Nothing of a reasoning step's work had begun as it ended - no launch of its attempt ever began, not before an answer
    /// it goes on with either - said by its runner alone, so the retry table runs it again as a new attempt. False for every
    /// other result.
    /// </summary>
    public bool NothingBegan { get; init; }

    /// <summary>
    /// The machine did not answer a reasoning step that goes on with an answer, before a launch of its work began since that
    /// answer: said by its runner alone, so the engine waits as the retry table waits and runs the same attempt again, its
    /// conversation kept (<see cref="FlowStepAttempt.GoesOn"/>). False for every other result.
    /// </summary>
    public bool GoesOn { get; init; }

    /// <summary>
    /// A reasoning step that goes on with an answer failed before a launch of its work began since that answer, by nothing of
    /// its conversation: said by its runner, or by the engine of one its time limit ended, so whatever runs the step again goes on with the answer
    /// (<see cref="FlowStepMeasure.TakesUp"/>). False where that conversation's own records did not read, for only an attempt
    /// that begins anew is no more held up by them, and for every other result.
    /// </summary>
    public bool KeepsItsAnswer { get; init; }

    /// <summary>
    /// The run must pause safely and this step runs again at the resume, never a failure: every account a reason step
    /// could use is at its limit, or its provider's service failed past the client's own tries - the run's own answer,
    /// for every model the step could move to would meet the same. Holds why; null for every other result.
    /// </summary>
    public string? Pauses { get; init; }

    /// <summary>
    /// What the step's agent assumed where a person could have told it - the envelope's own list, masked - kept for the
    /// step's record whatever else the attempt ended by; empty where it assumed nothing.
    /// </summary>
    public IReadOnlyList<Agents.AgentAssumption> Assumptions { get; init; } = [];

    /// <summary>
    /// Every skill the attempt's agent was given - its name, the place it was found, its <c>SKILL.md</c>, the SHA-256 of
    /// the file and of the folder, and where the folder was handed over - kept for the step's record whatever the attempt
    /// ended by, what its run raised - a stop, its time limit - among it; empty where its prompt named none, or its agent
    /// never started.
    /// </summary>
    public IReadOnlyList<Agents.AgentSkill> Skills { get; init; } = [];

    /// <summary>
    /// The attempt's own account, as its runner hands it back: what served it and what that cost - the provider, the
    /// model, the effort, where a fallback moved it from and why, and the price copied as its cost was counted - with
    /// the turns it took, the tools it called and how often its conversation was compacted - or, for a machine step, what
    /// each of its legs did - handed back whatever the attempt ended by, what its run raised among it. Its spend is not
    /// here: the engine counts that turn by turn as each was reported, the one place a token is counted. Null for a step
    /// that neither an agent served nor ran legs.
    /// </summary>
    public FlowStepAttempt? Attempt { get; init; }

    /// <summary>
    /// Where the attempt ended in an error the engine did not expect - an exception out of its runner, not a verdict
    /// (<see cref="Crashed"/>) - or in a refusal that carries what caused it (<see cref="Refused"/>): its record, with the
    /// harness's own stack trace and causes, a refusal's cause a level below it (<see cref="Results.ExceptionRecord.Causes"/>).
    /// Null for every other ending, a refusal that
    /// carries no cause among them.
    /// </summary>
    public Results.ExceptionRecord? Thrown { get; init; }

    /// <summary>
    /// What a stop that ended the attempt said it left - of the work's own making and not taken away, or undone
    /// (<see cref="Results.StoppedLeavingException.Said"/>), the stop raised or carried inside a refusal or a defect raised
    /// beside it (<see cref="Results.StoppedLeavingException.SaidOf"/>), or carried beside the place an answer in the stop's
    /// own words was made from (<see cref="CommandOutcome.StopLeft"/>, carried on by <see cref="Failed"/>) - which the step's
    /// end says after its own words where the stop drains it, its time limit passes or a handoff ended it (<see cref="EndedByTheStop"/>); null
    /// where no such stop ended it.
    /// </summary>
    public string? StopLeft { get; init; }

    /// <summary>
    /// Whether the attempt answered the stop that ended it, in the stop's own words: by what its runner says the answer is -
    /// a reason step whose agent's run the stop or a pause's handoff ended, answered incomplete so it runs again - and an
    /// answer that failed in the stop's own code (<see cref="Results.HarnessExit.Cancelled"/>), whatever runner made it. The
    /// one reading of a stop's own answer, for what an end that replaces the answer says beside its own words
    /// (<see cref="BesideTheStop"/>) and what of the stop an answer made from an outcome carries on (<see cref="Failed"/>):
    /// such an answer's words are the stop's, said by the end that replaces them, never again as something met beside it;
    /// what the stop left is said once, after them (<see cref="StopLeft"/>).
    /// </summary>
    public bool AnswersTheStop
    {
        get => _answersTheStop || (!Passed && Exit == Results.HarnessExit.Cancelled);
        init => _answersTheStop = value;
    }

    /// <summary>Whether the runner said its answer is the stop's own, whatever its code (<see cref="AnswersTheStop"/>).</summary>
    private readonly bool _answersTheStop;

    /// <summary>
    /// The place the walk could not see past that stopped the step's work part way, where the outcome the answer was made
    /// from carries one (<see cref="CommandOutcome.Untold"/>, carried on by <see cref="Failed"/>): so it is found as a place
    /// however the answer was worded, never only in its words - above all an answer in the stop's own code
    /// (<see cref="Results.HarnessExit.Cancelled"/>), whose words are the stop's and whose place is said apart from them
    /// (<see cref="BesideTheStop"/>). Null where it carries none.
    /// </summary>
    public UntoldPathException? Untold { get; init; }

    /// <summary>What the step is said to have done where it reached a limit of its own, with what was spent against it where its runner says it, as its question and an end that takes the question's place say it; null where it reached none.</summary>
    public string? LimitSaid => Limit is null ? null : $"reached its {Limit}{(LimitDetail is { } detail ? $" ({detail})" : string.Empty)}";

    /// <summary>What the step is said to have found where its wait for checks came to nothing it could end on, as its question and an end that takes the question's place say it; null for every other answer.</summary>
    public string? ChecksSaid => Checks is null ? null : $"found what it cannot end on: {ChecksDetail ?? Checks}";

    /// <summary>
    /// The words the answer ended in, whichever way it ended: its error; the question it asked; why the run pauses for it; the
    /// limit of its own it reached; what its wait for checks found; what its dry run, stood short of applying, said. The one
    /// owner of which words an answer has, for an end that takes its place (<see cref="BesideTheStop"/>) and one that says
    /// what was met after it; null where it ended saying nothing.
    /// </summary>
    public string? EndedIn => Error ?? Asked?.Problem ?? Pauses ?? LimitSaid ?? ChecksSaid ?? DryRun?.Summary;

    /// <summary>
    /// What the attempt answered apart from a stop that ended it, in its own words: a failure its runner met beside the stop
    /// on its way out - a refusal of a place the walk could not see past above all - read off what it raised
    /// (<see cref="Results.KnownCauses.ApartFromTheStop"/>); a refusal or a defect it raised of its own, whole; the words it
    /// answered in - a failure's, a question's, a pause's, a limit's (<see cref="EndedIn"/>) - where it did not pass, answering
    /// anything but the stop (<see cref="AnswersTheStop"/>); and where it answered
    /// the stop, whose words are the stop's, the place it carries (<see cref="Untold"/>), said as the place
    /// (<see cref="Results.KnownCauses.Meaning"/>), never taken for the stop's own words. Said after the step's end where a
    /// stop drains the attempt, its time limit passes or a handoff ended it (<see cref="EndedByTheStop"/>), for that end replaces the answer;
    /// null where it answered nothing but the stop, or passed.
    /// </summary>
    public string? BesideTheStop
    {
        get => _besideTold ? _beside
            : Passed ? null
            : !AnswersTheStop ? EndedIn
            : Untold is { } place ? Results.KnownCauses.Meaning(place).Message : null;
        init => (_beside, _besideTold) = (value, true);
    }

    /// <summary>What <see cref="BesideTheStop"/> was told, where the answer was raised rather than answered.</summary>
    private readonly string? _beside;

    /// <summary>Whether <see cref="BesideTheStop"/> was told, rather than read off the answer's code and error.</summary>
    private readonly bool _besideTold;

    /// <summary>
    /// <paramref name="words"/>, the step's own end where a stop drained the attempt, its time limit passed or a handoff ended
    /// it - an end that replaces what the attempt answered - with what the stop left after them (<see cref="StopLeft"/>,
    /// <see cref="Results.StoppedLeavingException.Told(string, string?)"/>), then what the attempt answered apart from the
    /// stop (<see cref="BesideTheStop"/>), as every end and what was met beside it are said
    /// (<see cref="Results.KnownCauses.Then"/>): the one saying of such an end, so neither is dropped with the answer it
    /// replaces, nor said twice; the words as they are where the answer gives neither.
    /// </summary>
    /// <param name="words">The step's own end.</param>
    public string EndedByTheStop(string words)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(words);

        var said = Results.StoppedLeavingException.Told(words, StopLeft);

        return BesideTheStop is { } beside ? Results.KnownCauses.Then(said, beside) : said;
    }

    /// <summary>
    /// What the step's codebase graph gave and what it saved, as its <c>step.json</c> holds it: its mode, its view, what
    /// the map and the pack - or the changes a conversation gone on with was told - its last launch was given cost, what
    /// the tool served, and what the agent still read whole; null where the step was given no graph, or its agent never
    /// started. Its working set is written beside its output where it has one.
    /// </summary>
    public JsonNode? Graph { get; init; }

    /// <summary>
    /// Whether a stored conversation of this attempt can be handed to a client - which is where the answer
    /// <c>more</c> is offered, for more of the same conversation could not help elsewhere.
    /// </summary>
    public bool StoredConversation { get; init; }

    /// <summary>A result for a step that ended: passed or not, with its code.</summary>
    public static FlowStepResult Ended(bool passed, int exit, string? error = null, JsonNode? output = null, IReadOnlyList<FlowPreExistingReport>? preExisting = null)
        => new() { Asked = null, Passed = passed, Exit = exit, Error = error, Output = output, PreExisting = preExisting ?? [] };

    /// <summary>
    /// A result for a step whose call of a service ended as <paramref name="outcome"/> did, short of success: its code, its
    /// cause - a held lock, which the retry table waits out - its words, or <paramref name="error"/> where the step says
    /// them itself, the place it carries (<see cref="Untold"/>), and, where it answers the stop (<see cref="AnswersTheStop"/>),
    /// what a stop beside that place left (<see cref="CommandOutcome.StopLeft"/>, <see cref="StopLeft"/>): an end that
    /// replaces the stop's words says it after its own. An answer in words of its own, any other code, says it in those
    /// words, once - the stop's words its maker gave it say it - so it is carried on there alone. The one way a runner hands
    /// on a failed outcome, so none drops the cause the code alone cannot say, nor the place or what the stop left its words
    /// alone would - nor the lines the call said beneath its words (<see cref="Said"/>), which name what it is about: each path
    /// a fold was refused for, each run that holds a tree.
    /// </summary>
    /// <param name="outcome">How the call ended.</param>
    /// <param name="error">The step's own words for it; null for the outcome's.</param>
    public static FlowStepResult Failed(CommandOutcome outcome, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var failed = Ended(passed: false, outcome.ExitCode, Said(error ?? outcome.Message, outcome.Details)) with { Cause = outcome.Cause, Untold = outcome.Untold, HeldBy = outcome.GitHeldBy };

        return failed.AnswersTheStop ? failed with { StopLeft = outcome.StopLeft } : failed;
    }

    /// <summary>
    /// The words a step fails with, and beneath them the lines whoever refused it said: the one form of both, so the step's
    /// record, the question a person is asked of it, the prompt of the step that recovers it and the run's report each name
    /// what the failure is about, and nobody has to run the command again to learn it.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="lines">The lines beneath them; none where null.</param>
    public static string Said(string words, IReadOnlyList<string>? lines)
        => lines is { Count: > 0 } ? $"{words}\n{string.Join('\n', lines)}" : words;

    /// <summary>
    /// A result for a step a refusal ended, <paramref name="refused"/>: its code and its words - or <paramref name="error"/>
    /// where the step says them itself - and, where the refusal carries what caused it, its record with that cause a level
    /// below it (<see cref="Thrown"/>), as a crash keeps its own, so the cause reaches whoever reads the attempt's record.
    /// The one way a runner, or the engine, hands on a refusal raised, so none drops the cause the words alone cannot say -
    /// nor, where it was raised beside a stop, what the stop left (<see cref="StopLeft"/>) and what was met beside it
    /// (<see cref="BesideTheStop"/>), for an end that replaces the answer to say.
    /// </summary>
    /// <param name="refused">The refusal.</param>
    /// <param name="error">The step's own words for it; null for the refusal's.</param>
    /// <param name="output">What the step leaves of itself beside the refusal; null for nothing.</param>
    public static FlowStepResult Refused(Results.HarnessException refused, string? error = null, JsonNode? output = null)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return Ended(passed: false, refused.ExitCode, error ?? refused.Message, output) with
        {
            Thrown = refused.InnerException is null ? null : Results.ExceptionRecord.Of(refused),
            StopLeft = Results.StoppedLeavingException.SaidOf(refused),
            BesideTheStop = error ?? Results.KnownCauses.ApartFromTheStop(refused),
            NotAnswered = refused.NotAnswered,
            Cause = EndMends.CauseOf(EndMends.Of(refused)),
            HeldBy = Git.LaunchHold.Of(refused),
        };
    }

    /// <summary>
    /// A result for a step whose work raised <paramref name="raised"/>: a refusal's (<see cref="Refused"/>) where it is one -
    /// never an end of this tool's raised in a defect's code (70), which the one reader of an end reads as the defect it is
    /// wherever it is raised (<see cref="Results.KnownCauses.Meaning"/>), so its record is kept as every defect's is -
    /// or the place the walk could not see past, which is no fault of the engine's, refused as every untold path is
    /// (<see cref="Results.KnownCauses.Refusal"/>); else what it means, read by the one reader of what was raised, by itself
    /// or together with more (<see cref="Results.KnownCauses.MeaningAmong"/>): a defect's (<see cref="Crashed"/>) where it is
    /// one, and anything else a refusal in the code it means, in its own words, kept as the cause
    /// (<see cref="Results.KnownCauses.InOtherWords"/>) - a stop's own, a program's that could not start, and a failure no
    /// place made in the code its one owner gives it (<see cref="Results.KnownCauses.UnplacedCode"/>: a file's
    /// <see cref="Results.HarnessExit.FileFailed"/>, a child's unread output's <see cref="Execution.LegExit.InputsMoved"/>),
    /// never a defect of the engine's. The one reading of what a
    /// step's work raised, for the engine, which ends the step with what its runner raised, and for a runner that answers it
    /// itself, with what the attempt made before it.
    /// </summary>
    /// <param name="raised">What the step's work raised.</param>
    public static FlowStepResult Raised(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return raised switch
        {
            Results.HarnessException refused when Results.KnownCauses.Answerable(refused) => Refused(refused),
            UntoldPathException untold => Refused(Results.KnownCauses.Refusal(untold)),
            _ when !Results.KnownCauses.MeaningAmong(raised).Defect => Refused(Results.KnownCauses.InOtherWords(raised, said => said)),
            _ => Crashed(raised),
        };
    }

    /// <summary>
    /// A result for a step whose runner raised <paramref name="raised"/>, which no runner answers - the engine's own fault,
    /// ended <see cref="Results.HarnessExit.InternalError"/> in its words, its record kept (<see cref="Thrown"/>) - and, where
    /// it is a stop or carries one, what the stop left (<see cref="StopLeft"/>) and what was met beside it
    /// (<see cref="BesideTheStop"/>), for an end that replaces the answer to say.
    /// </summary>
    /// <param name="raised">What the runner raised.</param>
    private static FlowStepResult Crashed(Exception raised)
        => Ended(passed: false, Results.HarnessExit.InternalError, raised.Message) with
        {
            Thrown = Results.ExceptionRecord.Of(raised),
            StopLeft = Results.StoppedLeavingException.SaidOf(raised),
            BesideTheStop = Results.KnownCauses.ApartFromTheStop(raised),
        };

    /// <summary>
    /// A result for a step that found it had nothing to run (<see cref="Skipped"/>): it ends skipped, saying
    /// <paramref name="why"/>, with what a work item's test step chose for the run's record.
    /// </summary>
    /// <param name="why">Why it ran nothing, whole.</param>
    /// <param name="affected">What a work item's test step chose; <see langword="null"/> for every other step.</param>
    public static FlowStepResult SkippedFor(string why, FlowAffectedTests? affected = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new() { Asked = null, Passed = true, Exit = HarnessExit.Success, Skipped = why, Affected = affected };
    }

    /// <summary>
    /// Why a test step that runs no test ends skipped: what it read none of, <paramref name="none"/>, and its <c>noTests</c>
    /// where it fills to something, else that none of its legs' tests ran - the one wording of every such skip, the
    /// engine's where a filter reads no unit and its runner's where an ask selects nothing.
    /// </summary>
    /// <param name="none">What it read none of, as a clause.</param>
    /// <param name="noTests">Its <c>noTests</c>, filled; <see langword="null"/> where it gives none.</param>
    public static string NoTestsReason(string none, string? noTests)
        => noTests is { Length: > 0 } ? $"{none}: {noTests}" : $"{none}, so none of its legs' tests ran";

    /// <summary>A result for a step that asks: no ending, the question open.</summary>
    public static FlowStepResult Asking(FlowQuestion question)
        => new() { Asked = question, Passed = false, Exit = HarnessExit.Incomplete };

    /// <summary>A result for a fold family step whose dry run stood short of applying.</summary>
    public static FlowStepResult Standing(FlowDryRun dryRun)
        => new() { Asked = null, Passed = false, Exit = HarnessExit.Refused, DryRun = dryRun };

    /// <summary>A result for a reason step at a limit of its own.</summary>
    public static FlowStepResult AtLimit(string limit, string? detail = null)
        => new() { Asked = null, Passed = false, Exit = HarnessExit.CommandFailed, Limit = limit, LimitDetail = detail };

    /// <summary>
    /// A result for a reason step the run pauses safely for and resumes at that very step: never a failure, never a
    /// question, for every model it could move to would meet the same.
    /// </summary>
    /// <param name="why">Why the run pauses: what every account or the provider's service did.</param>
    public static FlowStepResult SafelyPausing(string why)
        => new() { Asked = null, Passed = false, Exit = HarnessExit.Incomplete, Pauses = why };

    /// <summary>A result for a wait for checks that came to nothing it could end on.</summary>
    public static FlowStepResult Found(string checks, string? detail = null)
        => new() { Asked = null, Passed = false, Exit = HarnessExit.CommandFailed, Checks = checks, ChecksDetail = detail };
}

/// <summary>
/// One asking of the run's advisor: the question it recommends on, with every text its prompt reads - and nothing of the
/// run's budget, for an advice is held to its own definition's bounds alone, whatever the run has spent. None is
/// begun once the run is past its reserve until a person allows it more, but of an idea a person types.
/// </summary>
/// <param name="Advisor">The orchestrator's advisor block, as the definition declares it.</param>
/// <param name="Run">The orchestrator run's name.</param>
/// <param name="Workflow">The workflow's name, whose folder holds the advisor's agent and prompt.</param>
/// <param name="QuestionId">The question's id.</param>
/// <param name="Kind">The question's kind.</param>
/// <param name="Problem">The problem as the engine states it.</param>
/// <param name="Tried">What the run tried before it asked.</param>
/// <param name="Means">What the answer changes; null where the run has not said.</param>
/// <param name="Answers">The answers it takes, each with what it does and whether it takes a text.</param>
/// <param name="Agent">The agent the asking step works as, whose directory and workspace the advice shares; null where it names none, and for the run's own question.</param>
/// <param name="Instance">
/// The asking step's instance id, as its records name it - said, in the prompt's <c>{question.step}</c> and everywhere
/// else, by its spelling (<see cref="Spelling"/>): the step under whose own directory each advice keeps its records in
/// <c>advice/&lt;n&gt;/</c>, numbered after those already there.
/// <see cref="FlowQuestions.RunsOwn"/> for the run's own question, its budget's, which no step asked - a name no step may
/// have, so its advices sit beside the steps' and never among one's.
/// </param>
/// <param name="Inputs">
/// The inputs of the workflow whose advisor is asked, as its prompt reads them by <c>{input.&lt;name&gt;}</c>: what the use
/// filled where a use that governs itself declares the advisor, and else the run's own, as its person gave them; none where
/// the prompt reads no input, for none is made for it.
/// </param>
/// <param name="Record">What the run stored of the asking step, rendered as a continuation record renders a step - for the run's own question, the run's facts; null where the advisor's runner renders it.</param>
/// <param name="Bar">The repository's bar for a recommendation, read where the question was raised.</param>
/// <param name="Texts">
/// The texts the advisor's prompt reads by <c>{text.&lt;name&gt;}</c>, each by its name with the workflow whose directory
/// holds it - as a step of the advisor's own workflow sees them: that used workflow's first, where a use that governs
/// itself declares the advisor, then the uses' around it, and the run's last. Null where none are declared, and a name
/// it holds none of is refused, naming the workflow.
/// </param>
/// <param name="Place">Where the run works; null for a run held in memory alone.</param>
public sealed record FlowAdvisorCall(
    FlowAdvisor Advisor,
    string Run,
    string Workflow,
    string QuestionId,
    string Kind,
    string Problem,
    string? Tried,
    string? Means,
    IReadOnlyList<FlowQuestionOption> Answers,
    string? Agent,
    string Instance,
    System.Text.Json.Nodes.JsonObject Inputs,
    string? Record,
    string Bar,
    IReadOnlyDictionary<string, FlowAdvisorText>? Texts = null,
    FlowRunPlace? Place = null)
{
    /// <summary>
    /// The advisor's prompt as the asking read it where the question was raised, and the run's own values it reads, made
    /// there as the asking left the run (<see cref="FlowAdvisorPrompt"/>, made by <see cref="FlowRunValues.KeptFor"/> alone):
    /// no asking is made without them.
    /// </summary>
    public required FlowAdvisorPrompt Prompt { get; init; }

    /// <summary>The person's idea the advisor weighs; null where it is asked for the question's recommendation.</summary>
    public FlowIdeaAsked? Idea { get; init; }

    /// <summary>
    /// Told what the advisor waits for before it can go on, as the wait begins and as it turns, and null as it ends, from the asking's own thread: said in the question until it is
    /// recommended. Null where nothing says it.
    /// </summary>
    public Action<string?>? Waits { get; init; }

    /// <summary>The questions an agent or a step's output wrote into this one, which a person's idea answers; empty for the engine's own.</summary>
    public IReadOnlyList<Agents.AgentQuestion> AgentQuestions { get; init; } = [];

    /// <summary>The answers that can carry a quick win out beside the solution (<see cref="FlowQuestions.CarriesAWorkaround"/>); empty where none is asked for.</summary>
    public IReadOnlyList<string> Workarounds { get; init; } = [];

    /// <summary>The directory of every asking of the question's that the question says already, with its cost (<see cref="FlowAsking"/>).</summary>
    public IReadOnlyList<string> Charged { get; init; } = [];

    /// <summary>The advices the run's steps hold, as the engine that asks knows them (<see cref="FlowAdvicesLeft"/>).</summary>
    internal FlowAdvicesLeft Left { get; init; } = new();

    /// <summary>Where the words of <see cref="Problem"/> came from, where they read a red entry's log or a part of one - a pause step's question alone; null for every other.</summary>
    internal FlowOrigin? ProblemFrom { get; init; }

    /// <summary>Where each of <see cref="Inputs"/> came from that read a red entry's log or a part of one, by its name; null where none did.</summary>
    internal IReadOnlyDictionary<string, FlowOrigin>? InputsFrom { get; init; }

    /// <summary>
    /// The red entries the problem, the inputs and what the loops left name, by a log or by an id, for the advisor's runner to
    /// say each as the advisor's own policy lets it be told, and to keep its digest where the advisor reads it, as a reason
    /// step's prompt is (<see cref="RedHands"/>).
    /// </summary>
    public IReadOnlyList<RedRead> Reds { get; init; } = [];

    /// <summary>
    /// The run's instances as the engine holds them (<see cref="FlowInstanceTree"/>), which spell <see cref="Instance"/>: no
    /// asking is made without them.
    /// </summary>
    public required FlowInstanceTree Ids { get; init; }

    /// <summary>
    /// The asking step's whole spelling, as the prompt's <c>{question.step}</c> and its record read it
    /// (<see cref="FlowInstanceTree.Spelt"/>): <see cref="Instance"/> itself for the run's own question and in a run an
    /// earlier release began; made when asked, linear in its depth, in a run this build began.
    /// </summary>
    public string Spelling => Instance == FlowQuestions.RunsOwn ? Instance : Ids.Spelt(Instance);
}

/// <summary>One text an advisor's prompt reads by its name: the workflow whose directory holds it, and its file there.</summary>
/// <param name="Workflow">The workflow that declares the text, by its name.</param>
/// <param name="File">The text's markdown file, under that workflow's directory.</param>
public sealed record FlowAdvisorText(string Workflow, string File);

/// <summary>
/// The advice one question of the run's was given: the answer its advisor recommends with why and a text where the
/// answer takes one, or - where none was obtained - why, said as the question's own recommendation says it.
/// </summary>
/// <param name="Answer">The answer recommended, one of the question's; null where none was obtained.</param>
/// <param name="Why">Why that answer, by the bar the advisor was given; null where none was obtained.</param>
/// <param name="Text">The text recommended with it, where the answer takes one; null otherwise.</param>
/// <param name="Model">The model that served the advisor, where one did.</param>
/// <param name="Directory">Where the advisor's own records are, under the asking step; null where none were kept.</param>
/// <param name="NotObtained">Why no recommendation was obtained, where it was sought and not had; null otherwise.</param>
/// <param name="Usd">What the advice's turns cost at the configuration's prices, as far as each could be counted, counted as they were reported - an asking ended part way among them (<see cref="AgentRunSpend.Spent"/>); null where none was reported.</param>
/// <param name="Tokens">Every token its turns used, of every kind; null where none was reported.</param>
/// <param name="Uncounted">Why a turn's cost could not be counted, so the advice's dollars are not known past <paramref name="Usd"/>; null where every turn's was.</param>
/// <param name="Days">What the answer takes, in a person's working days; null where it makes no work.</param>
/// <param name="Workaround">A quick win beside it; null where none is sensible.</param>
public sealed record FlowAdvice(
    string? Answer,
    string? Why,
    string? Text,
    string? Model = null,
    string? Directory = null,
    string? NotObtained = null,
    double? Usd = null,
    long? Tokens = null,
    string? Uncounted = null,
    decimal? Days = null,
    FlowWorkaround? Workaround = null)
{
    /// <summary>What the advisor says of the person's idea it weighed; null where it weighed none, or gave no answer.</summary>
    public FlowIdeaWeighed? Idea { get; init; }

    /// <summary>The tests it ran, by the harness's own records of them (<see cref="AdvisorTests.Ran"/>): empty where it ran none, and null where it could run none.</summary>
    public IReadOnlyList<FlowAdviceTest>? Tests { get; init; }

    /// <summary>What is to be known of what it read: that it read no file of the repository and why, or that the main checkout it read changed meanwhile; null where there is nothing.</summary>
    public string? Reading { get; init; }

    /// <summary>
    /// Why no advice was obtained where the asking was ended before its advisor answered - a person answered, or the run
    /// stopped - which the stop that ended it says what it left after (<see cref="StoppedNotObtained"/>).
    /// </summary>
    public const string AskingEnded = "the asking was ended before the advisor answered";

    /// <summary>
    /// <see cref="AskingEnded"/>, with what was met beside <paramref name="stopped"/>, the stop that ended the asking, after it
    /// (<see cref="KnownCauses.StopWords"/>), and what the stop says it left of the asking's making after that
    /// (<see cref="StoppedLeavingException.Told(string, Exception)"/>) - the one saying of an asking a stop ended, for the
    /// advisor that answers it and for the engine that reads an asking whose runner raised its stop.
    /// </summary>
    /// <param name="stopped">The stop, as it was caught: one <see cref="KnownCauses.Stopped"/> answers is a stop.</param>
    public static string StoppedNotObtained(Exception stopped) => StoppedLeavingException.Told(KnownCauses.StopWords(AskingEnded, stopped), stopped);

    /// <summary>
    /// The advice of an asking a stop that is no defect ended (<see cref="KnownCauses.StoppedWithoutDefect"/>): none
    /// obtained, said as <see cref="StoppedNotObtained"/> says it - what was met beside the stop, then what the stop left -
    /// and a place met beside the stop carried (<see cref="KnownCauses.PlaceAmong"/>, <see cref="Untold"/>), for the engine
    /// to raise once the asking is recorded. The one maker of it, for the advisor that answers its own stop
    /// (<see cref="AdvisorRunner"/>) and for the engine that reads an asking whose runner raised it
    /// (<see cref="FlowCoordinator"/>).
    /// </summary>
    /// <param name="stopped">The stop, as it was caught.</param>
    /// <param name="directory">Where the asking's records are; null where none were kept.</param>
    public static FlowAdvice OfStop(Exception stopped, string? directory)
        => new(Answer: null, Why: null, Text: null, Directory: directory, NotObtained: StoppedNotObtained(stopped)) { Untold = KnownCauses.PlaceAmong(stopped) };

    /// <summary>
    /// The advice of an asking that failed - a refusal, a failure of a file, a place it could not see past, raised as it
    /// came, carried by a refusal or beside another - read by the one reader of what was met (<see cref="KnownCauses.MeaningAmong"/>):
    /// none obtained, said in what failed alone (<see cref="HarnessException.CauseOf"/>), for the run goes on past it - never
    /// what a refusal says became of the command it would have ended - and the first place among it carried
    /// (<see cref="Untold"/>), for the engine to raise once the asking is recorded; <see langword="null"/> where what was met
    /// is a defect of this tool's, or memory that ran out, which no run goes on past (<see cref="KnownCauses.EndsTheWork"/>): raised as it is, the session ending 70, or 16. The one reader of a failed asking, for
    /// the advisor (<see cref="AdvisorRunner"/>) and the engine (<see cref="FlowCoordinator"/>) alike.
    /// </summary>
    /// <param name="failed">What the asking met.</param>
    /// <param name="directory">Where the asking's records are; null where none were kept.</param>
    public static FlowAdvice? OfFailure(Exception failed, string? directory)
        => KnownCauses.EndsTheWork(failed)
            ? null
            : new(Answer: null, Why: null, Text: null, Directory: directory, NotObtained: HarnessException.CauseOf(failed)) { Untold = KnownCauses.MeaningAmong(failed).Untold };

    /// <summary>Whether <see cref="Uncounted"/> says of nothing but an answer cut before all it used was said, each turn's cost counted as far as it was.</summary>
    public bool CutShort { get; init; }

    /// <summary>What the advice spent in dollars, as the run's budget folds it: nothing where no turn was reported.</summary>
    public FlowDollars Dollars => new(Usd ?? 0, Uncounted);

    /// <summary>
    /// A place the asking could not see past, where one stopped it or was met beside the stop that ended it: carried beside
    /// what it spent, so the engine charges the call and records the asking before it raises the place, ending the session 13
    /// naming it; null otherwise.
    /// </summary>
    public UntoldPathException? Untold { get; init; }
}

/// <summary>
/// The engine's advisor: one reason step that only reads, run for every question the engine raises before a person is
/// asked it. Never between a person and an answer - the caller raises the question at once, and an answer ends the
/// asking, its record kept.
/// </summary>
public interface IFlowAdvisorRunner
{
    /// <summary>
    /// Recommends an answer to the question <paramref name="call"/> names, or says why none was obtained - an asking the
    /// token ended among them, answered with what it had spent by then, for that was spent.
    /// </summary>
    /// <param name="call">The asking: the question, its texts, and the asking step's place.</param>
    /// <param name="cancellationToken">Ends the asking: a person answered, or the run stopped.</param>
    Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken);

    /// <summary>
    /// What each asking kept under <paramref name="steps"/> cost that no question says: one a crash cut its session off from,
    /// whatever became of its question since. None where the runner keeps no records of its askings.
    /// </summary>
    /// <param name="place">Where the run works; null for a run held in memory alone.</param>
    /// <param name="steps">Each step that was asked about, with the agent whose tree its advices worked in.</param>
    /// <param name="said">The directory of every asking the questions say.</param>
    /// <param name="left">The advices the steps hold, as the engine that asks knows them.</param>
    /// <param name="cancellationToken">Stops the session's start.</param>
    internal Task<IReadOnlyList<FlowAskingLeft>> LeftAsync(FlowRunPlace? place, IReadOnlyList<(string Instance, string? Agent)> steps, IReadOnlySet<string> said, FlowAdvicesLeft left, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<FlowAskingLeft>>([]);
}

/// <summary>An asking found on the disk that no question says (<see cref="IFlowAdvisorRunner.LeftAsync"/>).</summary>
/// <param name="Instance">The step it was asked about; the run's own name for the run's own question.</param>
/// <param name="Question">The question it was asked for; null where its records do not say.</param>
/// <param name="Asking">What it cost.</param>
internal sealed record FlowAskingLeft(string Instance, string? Question, FlowAsking Asking);

/// <summary>
/// One asking of a run about itself, as the two commands put it (<c>ask-orchestrator-status</c> and
/// <c>ask-orchestrator</c>): the run's facts, the person's question where one was typed, and where the attempt's own
/// records are kept - under the run's <c>asks/&lt;stamp&gt;/</c>, a directory the engine never reads.
/// </summary>
/// <param name="Run">The run's name.</param>
/// <param name="Workflow">The workflow's name, whose folder holds the reporter's agent and prompts.</param>
/// <param name="Reporter">The orchestrator's reporter block, as the definition declares it.</param>
/// <param name="Facts">The engine's facts, as text, as the person reads them - what the call keeps (<c>facts.md</c>) and answers in <c>--json</c>; the reporter is given them with <see cref="Keys"/> after them (<see cref="Given"/>).</param>
/// <param name="Question">The person's question; null for the status, the tool's own.</param>
/// <param name="Records">Where the run's records are, as <c>{status.records}</c> reads it: the run's directory, and the only place the reporter may read.</param>
/// <param name="Stamp">The call's own stamp: the name of its directory under the run's <c>asks/</c>.</param>
/// <param name="Place">Where the run works.</param>
public sealed record FlowReporterCall(
    string Run,
    string Workflow,
    FlowReporter Reporter,
    string Facts,
    string? Question,
    string Records,
    string Stamp,
    FlowRunPlace? Place = null)
{
    /// <summary>
    /// Gives the hold of the call's own place, made once and held made from inside the ask's one door before any model
    /// (<see cref="FileSystem.IFileSystem.MadeOnce"/>), which the reporter's runner lets go as its work ends: every call gives
    /// it, so no writer of the reporter's run makes its place or the run's directory again, and no door is entered between
    /// the ask's facts and its model.
    /// </summary>
    public required Func<IDisposable> Placed { get; init; }

    /// <summary>
    /// Each step of the run by the path of the directory its records are kept in, from the run's, whatever release began the run, with its
    /// name after it, one line each (<see cref="FlowStatus.Keys"/>): given to the reporter after the facts, and
    /// never to the person, whose facts hold no key; empty where the run holds no step.
    /// </summary>
    public required string Keys { get; init; }

    /// <summary>
    /// What the status prompt and the ask prompt read as <c>{status.facts}</c>: the facts, then the keys row where it has a
    /// line - the one text the reporter is given them in.
    /// </summary>
    public string Given => Keys.Length == 0 ? Facts : $"{Facts}\n{Keys}";
}

/// <summary>
/// What one run of an agent over a run's records - the reporter's, the analyst's - cost the person who asked it, read from
/// that run's spend alone: the one reading of such a spend into a cost. A run was made only where a launch of it began
/// (<see cref="AgentRunSpend.Began"/>, its session started) - one refused before, stopped before its launch, or whose own
/// end says it never started asked no model and spent nothing - and only then is a model said to have served it, the one
/// its spend's own account names (<see cref="AgentRunSpend.Account"/>), or a cost of it said: what the turns it reported
/// came to, none where none was reported.
/// </summary>
public sealed record FlowAskedCost
{
    /// <summary>The cost of the run whose spend is <paramref name="spend"/>.</summary>
    /// <param name="spend">What the run spent, as its turns were reported; null where no run of it was begun.</param>
    public FlowAskedCost(AgentRunSpend? spend)
    {
        var made = spend is { Began: true } ? spend : null;

        Ran = made is not null;
        Model = made?.Account().Model;
        Usd = made?.Spent?.Dollars.Counted;
        Tokens = made?.Spent?.Tokens;
        Uncounted = made?.Spent?.Dollars.Uncounted;
    }

    /// <summary>
    /// Whether the run was made: a launch of it began, a model was asked and paid, whatever it answered - false where it
    /// was refused before any was (no tier to run on, a key not there, a Claude Code not found) or never started.
    /// </summary>
    public bool Ran { get; }

    /// <summary>The model that served the run, as its spend's own account says; null where no run was made.</summary>
    public string? Model { get; }

    /// <summary>What the run cost at the configuration's prices, as far as each turn could be counted (<see cref="AgentRunSpend.Spent"/>); null where no turn was reported.</summary>
    public double? Usd { get; }

    /// <summary>Every token of every kind the run used; null where none was reported.</summary>
    public long? Tokens { get; }

    /// <summary>Why a turn's cost could not be counted, so the run's dollars are not known past <see cref="Usd"/>; null where every turn's was.</summary>
    public string? Uncounted { get; }

    /// <summary>What the run spent in dollars, as the one fold holds them: nothing where no turn was reported.</summary>
    public FlowDollars Dollars => new(Usd ?? 0, Uncounted);

    /// <summary>What the run spent as an answer says it - its dollars and every token - or null where no turn was reported.</summary>
    public (FlowDollars Dollars, long Tokens)? Spent => Tokens is { } used ? (Dollars, used) : null;
}

/// <summary>
/// What one asking of a run about itself was answered with: the reporter's words, masked - or why no model worded it,
/// which <c>ask-orchestrator-status</c> still answers with the facts and <c>ask-orchestrator</c> is refused over, never
/// both, each made by its one factory (<see cref="Worded"/>, <see cref="Unworded"/>) - and what the words cost, which is
/// the person's and not the run's: read from the reporter's spend alone (<see cref="FlowAskedCost"/>).
/// </summary>
public sealed record FlowReported
{
    private FlowReported(string? answer, string? whyNot, int? exitCode, AgentRunSpend? spend)
    {
        Answer = answer;
        WhyNot = whyNot;
        ExitCode = exitCode;
        Cost = new FlowAskedCost(spend);
    }

    /// <summary>The reporter's answer, masked; null where no model worded it.</summary>
    public string? Answer { get; }

    /// <summary>Why no model worded it; null where one did.</summary>
    public string? WhyNot { get; }

    /// <summary>
    /// The code the asking ends with where no model worded it: the mapping every agent run answers by, and a failed
    /// command's for a run that completed without a word - never a code that says it passed; null where a model worded it.
    /// </summary>
    public int? ExitCode { get; }

    /// <summary>What the reporter's run cost, and whether one was made, read from its spend (<see cref="FlowAskedCost"/>).</summary>
    public FlowAskedCost Cost { get; }

    /// <summary>
    /// Memory that ran out, which ended the reporter's call (<see cref="KnownCauses.OutOfMemory(Exception)"/>): raised by whoever asked
    /// once the call's record is kept, for no answer stands on it, the facts' own among them. Null for every other end.
    /// </summary>
    public Exception? OutOfMemory { get; init; }

    /// <summary>The model that served the reporter, where a run of it was made.</summary>
    public string? Model => Cost.Model;

    /// <summary>The reporter's words, masked, with what its run cost: no reason and no code beside them.</summary>
    /// <param name="answer">The reporter's answer, masked.</param>
    /// <param name="spend">What the reporter's run spent, as its turns were reported; null where none was begun.</param>
    public static FlowReported Worded(string answer, AgentRunSpend? spend)
    {
        ArgumentException.ThrowIfNullOrEmpty(answer);
        return new(answer, whyNot: null, exitCode: null, spend);
    }

    /// <summary>Why no model worded the asking and the code it ends with, with what the reporter's run cost where one was made: no answer beside them.</summary>
    /// <param name="whyNot">Why no model worded it.</param>
    /// <param name="exitCode">The code the asking ends with - never one that says it passed.</param>
    /// <param name="spend">What the reporter's run spent, as its turns were reported; null where none was begun.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exitCode"/> says it passed (<see cref="HarnessExit.Success"/>).</exception>
    public static FlowReported Unworded(string whyNot, int exitCode, AgentRunSpend? spend)
    {
        ArgumentNullException.ThrowIfNull(whyNot);
        ArgumentOutOfRangeException.ThrowIfEqual(exitCode, HarnessExit.Success);
        return new(answer: null, whyNot, exitCode, spend);
    }
}

/// <summary>
/// The run's reporter: one reason step that only reads, worked wherever the run's records are and nowhere else, run for
/// a person who asks - it changes nothing of the run, and what it costs is the person's, never the run's.
/// </summary>
public interface IFlowReporterRunner
{
    /// <summary>Words what the call asks of the run, or why no model worded it.</summary>
    /// <param name="call">The asking: the run's facts, the person's question where one was typed, and where its records are.</param>
    /// <param name="cancellationToken">Ends the asking.</param>
    Task<FlowReported> ReportAsync(FlowReporterCall call, CancellationToken cancellationToken);
}

/// <summary>
/// One analysis of a run's report, asked of the run's analyst: the deterministic report it reads, whole, each step's
/// directory with its name, and where the run's records are - the only things its prompt reads.
/// </summary>
/// <param name="Run">The run's name.</param>
/// <param name="Report">The report it reads, as the builder answered it.</param>
/// <param name="Records">Where the run's records are: the analyst's reads are narrowed to it.</param>
/// <param name="Stamp">The analysis's own stamp, its directory under the run's <c>analysis/</c>.</param>
/// <param name="Place">The run's place, for loading its repository's context; null where it was made by no workflow.</param>
public sealed record FlowAnalystCall(
    string Run,
    System.Text.Json.Nodes.JsonNode Report,
    string Records,
    string Stamp,
    FlowRunPlace? Place = null)
{
    /// <summary>
    /// Makes the analysis's own place once through the door of the run it lies in, and holds it made while the analyst
    /// works (<see cref="FileSystem.IFileSystem.MadeOnce"/>): every call gives it, so no writer of the analyst's run makes
    /// its place or the run's directory again.
    /// </summary>
    public required Func<IDisposable> Placed { get; init; }

    /// <summary>
    /// Each step of the run by the path of the directory its records are kept in, from the run's, whatever release began the run, with its
    /// name after it, one line each (<see cref="FlowStatus.Keys"/>), as <c>{analysis.keys}</c> reads it - given
    /// beside the report, whose rows name each step by its name alone whatever form the run's records name it in; empty
    /// where the run holds no step. Every call gives it.
    /// </summary>
    public required string Keys { get; init; }
}

/// <summary>
/// What one analysis of a run's report was answered with: the analyst's answer, held to its schema and to the report's
/// own numbers - or why no model analysed it and the code that ends with, never both, each made by its one factory
/// (<see cref="Given"/>, <see cref="Ungiven"/>) - and what the analysis cost, which is the person's and not the run's:
/// whether a run was made, the model that served it and its cost, read from the run's spend each factory is handed
/// (<see cref="FlowAskedCost"/>).
/// </summary>
public sealed record FlowAnalysed
{
    private FlowAnalysed(FlowAnalysis? analysis, string? whyNot, int exitCode, AgentRunSpend? spend)
    {
        Analysis = analysis;
        WhyNot = whyNot;
        ExitCode = exitCode;
        Cost = new FlowAskedCost(spend);
    }

    /// <summary>The analysis, where one was given; null where none was.</summary>
    public FlowAnalysis? Analysis { get; }

    /// <summary>Why no analysis was given; null where one was.</summary>
    public string? WhyNot { get; }

    /// <summary>The code the analysis ends with: <see cref="HarnessExit.Success"/> where one was given, and never that where none was.</summary>
    public int ExitCode { get; }

    /// <summary>What the analyst's run cost, and whether one was made, read from its spend (<see cref="FlowAskedCost"/>).</summary>
    public FlowAskedCost Cost { get; }

    /// <summary>
    /// The analysis the analyst gave, held to its schema and the report, with what its run cost: no reason beside it, and the
    /// code that says it passed. An analysis given is always a run made, so its spend is always one whose launch began.
    /// </summary>
    /// <param name="analysis">The analysis.</param>
    /// <param name="spend">What the analyst's run spent, as its turns were reported.</param>
    /// <exception cref="ArgumentException">No launch of the run <paramref name="spend"/> counts began.</exception>
    public static FlowAnalysed Given(FlowAnalysis analysis, AgentRunSpend spend)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(spend);

        if (!spend.Began)
        {
            throw new ArgumentException("An analysis given is a run made, and no launch of this one began.", nameof(spend));
        }

        return new(analysis, whyNot: null, HarnessExit.Success, spend);
    }

    /// <summary>Why no analysis was given and the code that ends with, with what the analyst's run cost where one was made: no analysis beside them.</summary>
    /// <param name="whyNot">Why no analysis was given.</param>
    /// <param name="exitCode">The code the analysis ends with - never one that says it passed.</param>
    /// <param name="spend">What the analyst's run spent, as its turns were reported; null where none was begun.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="exitCode"/> says it passed (<see cref="HarnessExit.Success"/>).</exception>
    public static FlowAnalysed Ungiven(string whyNot, int exitCode, AgentRunSpend? spend)
    {
        ArgumentNullException.ThrowIfNull(whyNot);
        ArgumentOutOfRangeException.ThrowIfEqual(exitCode, HarnessExit.Success);
        return new(analysis: null, whyNot, exitCode, spend);
    }
}

/// <summary>
/// The run's analyst: one reason step that only reads, worked wherever the run's records are and nowhere else, run
/// only when a person calls <c>analyze-orchestrator-report</c> - no run, session end or view starts one - over the
/// run's deterministic report. It changes nothing of the run, and what it costs is the person's, never the run's.
/// </summary>
public interface IFlowAnalystRunner
{
    /// <summary>Analyses the report the call holds, or why no model did.</summary>
    /// <param name="call">The analysis asked: the report, and where the run's records are.</param>
    /// <param name="cancellationToken">Ends the analysis.</param>
    Task<FlowAnalysed> AnalyzeAsync(FlowAnalystCall call, CancellationToken cancellationToken);
}

/// <summary>What a workaround the run built leaves of an issue that was there before it, as the issue's triage gave it: what a step of the run files.</summary>
/// <param name="Issue">Its id in the run: its triage's spelling.</param>
/// <param name="Title">It in one line.</param>
/// <param name="Problem">What is wrong, what the workaround does and what it leaves.</param>
/// <param name="Solution">The best solution of it.</param>
/// <param name="Priority">How much it matters, one of <see cref="Anchors.AnchorPriority.Bands"/>.</param>
/// <param name="Places">Where it is.</param>
public sealed record FlowIssueToFile(string Issue, string Title, string Problem, string Solution, string Priority, IReadOnlyList<string> Places)
{
    /// <summary>It as an agent files it (<see cref="Agents.IAgentIssues.FileAsync"/>).</summary>
    public Agents.AgentIssueFields Filed => new()
    {
        Title = Title,
        Problem = Problem,
        Remaining = Solution,
        Priority = Priority,
        WasThereBefore = true,
        Places = Places,
    };

    /// <summary>What the run knows of it, added to the issue the repository keeps of its title, opened again where that one is closed.</summary>
    /// <param name="closed">Whether that one is closed.</param>
    public Agents.AgentIssueFields Added(bool closed)
        => Filed with { Title = null, Priority = null, OpenAgain = closed ? "it was found again, and what was built of it is a workaround, which leaves the rest open" : null };
}

/// <summary>
/// Whether one attempt of a step began to write what it was asked to: a push once its git runs, a fold once its verb
/// applies. Until then a machine that did not answer it cost nothing, and the step is run again; from then on what the
/// step's runner says of its end stands (<see cref="FlowStepRunners"/>).
/// </summary>
public sealed class FlowStepWrite
{
    private volatile bool _begun;

    /// <summary>Whether it began.</summary>
    public bool Begun => _begun;

    /// <summary>The write begins: said right before anything is written, or as the program that writes runs.</summary>
    public void Begins() => _begun = true;
}
