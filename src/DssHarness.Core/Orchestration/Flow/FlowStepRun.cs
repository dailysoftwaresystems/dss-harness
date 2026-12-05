using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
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

/// <summary>
/// One issue a reason step's answer reports having met that was there before the run's changes: it reports; it never
/// fixes one outside its own work. Each issue raises one instance of the step the reporting step's
/// <c>onPreExisting</c> names, which triages it - none where an instance of that step holds the same issue already.
/// </summary>
/// <param name="Title">What it is, in a line.</param>
/// <param name="Description">What it is, in the words the reporting agent gave.</param>
/// <param name="Where">The paths or the command it is in, as the repository spells them.</param>
/// <param name="Evidence">What the agent read or ran and saw: a file and line it quotes, a tool call and what it answered.</param>
/// <param name="Blocks">Whether the issue stops the reporting step's own work.</param>
public sealed record FlowPreExistingReport(string Title, string Description, string Where, string Evidence, bool Blocks)
{
    /// <summary>
    /// The issues a reason step's output reports under <c>preExisting</c>, in the order it gives them, each as the shipped
    /// schemas spell one - its <c>title</c>, <c>description</c>, <c>where</c> (the paths or the command, a list or one
    /// text), <c>evidence</c> and <c>blocks</c> - a member the output leaves out read as empty, or false. Empty where the
    /// output reports none; an entry that is no object holding a title names no issue, and is none.
    /// </summary>
    /// <param name="output">The step's output, as its schema held it; null where it gave none.</param>
    public static IReadOnlyList<FlowPreExistingReport> In(JsonNode? output)
    {
        if (output is not JsonObject answer || answer["preExisting"] is not JsonArray reported)
        {
            return [];
        }

        static string Text(JsonNode? node)
            => node switch
            {
                JsonValue value when value.TryGetValue<string>(out var text) => text,
                JsonArray list => string.Join(", ", list.OfType<JsonValue>().Select(item => item.TryGetValue<string>(out var text) ? text : null).OfType<string>()),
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
                    issue["blocks"] is JsonValue blocks && blocks.TryGetValue<bool>(out var stops) && stops)),
        ];
    }

    /// <summary>The tag the part of a reporting step's prompt that names the issues the run holds already is wrapped in, as the first user message wraps its own parts.</summary>
    public const string KnownTag = "pre-existing";

    /// <summary>
    /// The part a reason step that reports issues - its <c>onPreExisting</c> names a triage - is given at the end of
    /// its prompt: the issues that were there before the run which its steps reported already, each line one's id, what
    /// became of it, its title and where it is, so the step reports again only one that stops its own work, and a
    /// repeat worded differently raises no triage of its own. A triage is given those it may name - each taken before its
    /// own - with the ids of those it may join - being triaged, being fixed or fixed already - so it names the issue its
    /// own repeats in <c>duplicates</c>, or the one whose root cause its own shares in <c>joins</c>, by its id, and never
    /// one its answer would be refused for: told, as the engine settles it, that what becomes of the issue it repeats
    /// settles its own - its reporter running again once that issue's fix ends - and which of them were fixed before its
    /// issue was met, a fix that did not hold, whose repeat is fixed again rather than a duplicate. Null where the run
    /// holds none it may be told, and the prompt is as its template fills.
    /// </summary>
    /// <param name="held">Each issue the step may be told, as <c>{run.preExisting}</c> words it: its id, what became of it, then its title and where it is.</param>
    /// <param name="joinable">For a triage, the ids of the issues it may join; null for a step that reports issues.</param>
    /// <param name="fixedBefore">For a triage, the ids of the issues among those it is told whose fix was done before its issue was met; none for a step that reports issues.</param>
    public static string? Known(IReadOnlyList<string> held, IReadOnlyList<string>? joinable = null, IReadOnlyList<string>? fixedBefore = null)
        => held.Count == 0
            ? null
            : joinable is null
                ? $"\n\n<{KnownTag}>\nThe issues that were there before this run which its steps have reported already, each with its id, what became of it, its title and where it is:\n\n"
                    + string.Concat(held.Select(line => $"- {line}\n"))
                    + $"\nReport none of these again under preExisting, however you would word it, unless it stops your own work: a step of the run holds each one already.\n</{KnownTag}>\n"
                : $"\n\n<{KnownTag}>\nThe issues that were there before this run which it took before yours, each with its id, what became of it, its title and where it is - one taken after yours is triaged after it, and names yours where it repeats it:\n\n"
                    + string.Concat(held.Select(line => $"- {line}\n"))
                    + "\nWhere yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended. "
                    + (fixedBefore is not { Count: > 0 }
                        ? string.Empty
                        : $"The fix of {string.Join(", ", fixedBefore)} was done before yours was met: where yours is one of those, that fix did not hold, and the course is fix, never duplicate - the run fixes it again. ")
                    + (joinable.Count == 0
                        ? "No issue taken before yours is being triaged, being fixed or fixed, so yours joins none."
                        : $"Where yours is another issue whose root cause is that of one taken before it that is being triaged, being fixed or fixed - {string.Join(", ", joinable)} - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did.")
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

/// <summary>
/// What one step is asked to run: its definition, the instance of it that runs, the scope the instance sits in, and
/// the answers this visit's questions were given.
/// </summary>
/// <param name="Step">The step as it was declared.</param>
/// <param name="Instance">The instance's id, as <see cref="FlowInstanceId"/> spells it.</param>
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
    /// before its runner is asked; and a reason step's <c>classes</c>, where its prompt reads the classes of the work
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
/// reads it whole. Null where no update told this work, and for a step that carries a piece out, which its own prompt
/// reads as <c>{piece.*}</c>.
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
/// <param name="BudgetLeftUsd">
/// What is left of the run's budget in dollars before its reserve, as the attempt starts: a reason step's agent is held to
/// it where it is less than its own bound, or where it names none (<see cref="FlowRunBudget.Bound"/>), so one long attempt
/// cannot run through the reserve. Null where the run budgets no dollars.
/// </param>
/// <param name="Path">
/// The declaration's path among the flow, as the engine holds the instance's (<see cref="FlowInstance.Path"/>): a visit of
/// the recovery taken for a failure inside a group is declared at <c>recover.&lt;step&gt;</c> though its id nests in the
/// failing scope, so its id's path is no declaration's. Null for a run made outside the engine, whose id names its
/// declaration (<see cref="DeclarationPath"/>).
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
    double? BudgetLeftUsd = null,
    string? Path = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? PromptValues = null)
{
    /// <summary>
    /// Where the step is declared among the flow, which every reading of its declaration - the work it goes on with, the
    /// graphify steps upstream of it, a step a key of its names - starts from: <see cref="Path"/> as the engine gave it,
    /// else the path its id spells.
    /// </summary>
    public string DeclarationPath => Path ?? FlowInstanceId.PathOf(Instance);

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
    /// A reason step's: what its answer's output is held to beyond its schema, where a step of the flow reads it by rules
    /// of its own - a reviewer whose findings a <c>route-findings</c> step routes is held to the classes the item closes
    /// (<see cref="FindingRoutes.HeldTo"/>) - asked again in its own conversation where it does not hold. Null for every
    /// other step.
    /// </summary>
    public Func<JsonNode, IReadOnlyList<string>>? AnswerHolds { get; init; }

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
    public Func<JsonNode, Task<IReadOnlyList<string>>>? AnswerCorrections { get; init; }

    /// <summary>
    /// A test step's that runs the run's work items together (<c>filterFrom: items</c>): what they kept, read together leg by
    /// leg where the step started (<see cref="FlowAffectedTestsFile.Together"/>), each leg asked of as it runs. Null for
    /// every other step.
    /// </summary>
    public FlowAffectedTogether? Together { get; init; }

    /// <summary>
    /// A test step's whose units are its work item's changes' (<c>filterFrom: changes</c> or <c>both</c>): the units named for
    /// the item, each once - its filter's under both, then those a check named - which run beside what its changes affect,
    /// each leg's runner listing them. Empty for every other step.
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedNamed> Named { get; init; } = [];

    /// <summary>
    /// A test step's whose units are its work item's changes': what the item's changes affect, asked by the step's own runner
    /// before any of its legs runs and handed on to them. Null for every other step, and before the ask.
    /// </summary>
    public Testing.Affected.AffectedAsk? Asked { get; init; }
}

/// <summary>
/// A step of the flow that judges a reason step's answer - a plan check whose <c>items</c> read it, a class closure whose
/// <c>record</c> does - as the engine would run it at its own moment, as far as the run knows that moment where the reason
/// step starts: the check's run, its read holding everything the engine hands the check but what it reads of the answer,
/// and the members of the answer's output each key it reads of the answer names.
/// </summary>
/// <param name="Run">The check's run, its read without the keys the answer fills.</param>
/// <param name="Answered">
/// Each key of the check's read that reads the answer, with the names that lead to what it reads in the answer's output,
/// outermost first: a plan check's <c>items</c> under the plan's <c>items</c> and its <c>scope</c> under the plan's
/// <c>scope</c>; a class closure's <c>record</c> under the builder's <c>closure</c> and its <c>arms</c> under its
/// <c>arms</c>.
/// </param>
public sealed record FlowAnswerCheck(FlowStepRun Run, IReadOnlyDictionary<string, IReadOnlyList<string>> Answered)
{
    /// <summary>
    /// What the check reads where the answer's output is <paramref name="output"/>: its run's read, and each key the answer
    /// fills read from the output - Missing where the output holds nothing there.
    /// </summary>
    /// <param name="output">The answer's output, as its schema held it.</param>
    public IReadOnlyDictionary<string, FlowValue> ReadOf(JsonNode output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var read = new Dictionary<string, FlowValue>(Run.Read ?? new Dictionary<string, FlowValue>(), StringComparer.Ordinal);

        foreach (var (key, names) in Answered)
        {
            JsonNode? at = output;
            var there = true;

            foreach (var name in names)
            {
                if (at is JsonObject members && members.TryGetPropertyValue(name, out var member))
                {
                    at = member;
                }
                else
                {
                    there = false;
                    break;
                }
            }

            read[key] = there ? FlowValue.Of(at) : FlowValue.Missing;
        }

        return read;
    }
}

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
/// run is on now, and nothing posted to one is lost unsaid, for the channel of an ended attempt takes nothing.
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
    /// <param name="message">The message, whole.</param>
    /// <returns>Whether the attempt's conversation holds it now.</returns>
    public bool Post(int attempt, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return For(attempt) && Messages.Post(message);
    }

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
    /// </summary>
    /// <param name="on">What it waits on, as <see cref="FlowWaits"/> names each; empty where a leg of it runs.</param>
    /// <param name="ahead">Who stands ahead in the machine's queue, where it waits there; empty otherwise.</param>
    void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead);

    /// <summary>
    /// The prompt that holds this attempt's <see cref="FlowStepRun.Handoff"/> is written: the handoff is spent, and its
    /// file goes. Until it is said - or the attempt ends done - the step keeps it, so a crash between the two leaves it
    /// in one place or the other and never in neither.
    /// </summary>
    void HandoffTaken();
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

    /// <summary>The agent the step works on, as its questions name it; null where a test says none.</summary>
    public string? Agent { get; init; }

    /// <summary>The target a step of targets works on now, which its questions name beside the step; null for every other step.</summary>
    public string? Target { get; init; }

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
    /// <exception cref="ArgumentException">The dry run's standing could not be weighed: no question is asked of it.</exception>
    public static FlowDryRun Of(AgentVerbFacts dry, IReadOnlyList<string> outside, string agent, string? target)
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
    /// The issues a reason step's answer reports having met that were there before the run's changes: each raises one
    /// instance of the step its <c>onPreExisting</c> names, which triages it. Empty for every other step.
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
    /// What a work item's test step chose of its tests, leg by leg, for the run's record of affected tests: kept under the
    /// item whatever the step then ends with, merged into what the item kept before and never smaller
    /// (<see cref="FlowAffectedTests.With"/>). Its keeper and time, and each result's place in the record's own order
    /// (<see cref="FlowAffectedRan.Order"/>), are the engine's to say. <see langword="null"/> for every
    /// other result.
    /// </summary>
    public FlowAffectedTests? Affected { get; init; }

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
    /// step of no work item keeps them under itself, given every leg at the gate. Empty for every other result.
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedNamed> Named { get; init; } = [];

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
    /// The run must pause safely and this step runs again at the resume, never a failure: every account a reason step
    /// could use is at its limit, or its provider's service failed past the client's own tries - the run's own answer,
    /// for every model the step could move to would meet the same - or its agent spent what was left of the run's budget
    /// before its reserve. Holds why; null for every other result.
    /// </summary>
    public string? Pauses { get; init; }

    /// <summary>
    /// Who asks for the pause <see cref="Pauses"/> says, one of <see cref="FlowPauseRequest.Causes"/>: <c>limits</c> for
    /// the accounts or the service, <c>budget</c> where the run's own reserve ended the step - which then asks the run's
    /// budget question as the reserve does, never the step's own.
    /// </summary>
    public string PauseCause { get; init; } = "limits";

    /// <summary>
    /// What the step's agent assumed where a person could have told it - the envelope's own list, masked - kept for the
    /// step's record whatever else the attempt ended by; empty where it assumed nothing.
    /// </summary>
    public IReadOnlyList<Agents.AgentAssumption> Assumptions { get; init; } = [];

    /// <summary>
    /// Every skill the attempt's agent was given - its name, the place it was found, its <c>SKILL.md</c>, the SHA-256 of
    /// the file and of the folder, and where the folder was handed over - kept for the step's record whatever the attempt
    /// ended by; empty where its prompt named none, or its agent never started.
    /// </summary>
    public IReadOnlyList<Agents.AgentSkill> Skills { get; init; } = [];

    /// <summary>
    /// The attempt's own account, as its runner hands it back: what served it and what that cost - the provider, the
    /// model, the effort, where a fallback moved it from and why, and the price copied as its cost was counted - with
    /// the turns it took, the tools it called and how often its conversation was compacted - or, for a machine step, what
    /// each of its legs did. Its spend is not here: the engine counts that turn by turn as each was reported, the one
    /// place a token is counted. Null for a step that neither an agent served nor ran legs.
    /// </summary>
    public FlowStepAttempt? Attempt { get; init; }

    /// <summary>
    /// Where the attempt ended in an error the engine did not expect - an exception out of its runner, not a verdict:
    /// its record, with the harness's own stack trace and causes. Null for every other ending.
    /// </summary>
    public Results.ExceptionRecord? Thrown { get; init; }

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
    /// cause - a held lock, which the retry table waits out - and its words, or <paramref name="error"/> where the step says
    /// them itself. The one way a runner hands on a failed outcome, so none drops the cause the code alone cannot say.
    /// </summary>
    /// <param name="outcome">How the call ended.</param>
    /// <param name="error">The step's own words for it; null for the outcome's.</param>
    public static FlowStepResult Failed(CommandOutcome outcome, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return Ended(passed: false, outcome.ExitCode, error ?? outcome.Message) with { Cause = outcome.Cause };
    }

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

    /// <summary>
    /// A result for a reason step whose agent spent what was left of the run's budget before its reserve: the run pauses
    /// for its budget and resumes that very step once a person allows the budget once again - never the step's own limit,
    /// whose question asks for more of the step's bound.
    /// </summary>
    /// <param name="why">Why the step ended, as its agent's run said it.</param>
    public static FlowStepResult AtTheRunsReserve(string why)
        => SafelyPausing(why) with { PauseCause = "budget" };

    /// <summary>A result for a wait for checks that came to nothing it could end on.</summary>
    public static FlowStepResult Found(string checks, string? detail = null)
        => new() { Asked = null, Passed = false, Exit = HarnessExit.CommandFailed, Checks = checks, ChecksDetail = detail };
}

/// <summary>
/// One asking of the run's advisor: the question it recommends on, with every text its prompt reads - and nothing of the
/// run's budget, for an advice is held to its own definition's bounds alone, whatever the run has spent: a question raised
/// once the run is past its reserve, the budget's own among them, is recommended as any other is.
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
/// The asking step's instance id, as its records name it: the step the prompt's <c>{question.step}</c> reads, and the one
/// under whose own directory each advice keeps its records in <c>advice/&lt;n&gt;/</c>, numbered after those already there.
/// <see cref="FlowQuestions.RunsOwn"/> for the run's own question, its budget's, which no step asked - a name no step may
/// have, so its advices sit beside the steps' and never among one's.
/// </param>
/// <param name="Inputs">
/// The inputs of the workflow whose advisor is asked, as its prompt reads them by <c>{input.&lt;name&gt;}</c>: what the use
/// filled where a use that governs itself declares the advisor, and else the run's own, as its person gave them.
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
/// <param name="RunValues">The run as its own <c>run</c> root reads it, as the asking left it: its name, what it has checked and what it knows to be red among it; null where the asking was made from no run.</param>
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
    FlowRunPlace? Place = null,
    System.Text.Json.Nodes.JsonObject? RunValues = null);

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
public sealed record FlowAdvice(
    string? Answer,
    string? Why,
    string? Text,
    string? Model = null,
    string? Directory = null,
    string? NotObtained = null,
    double? Usd = null,
    long? Tokens = null,
    string? Uncounted = null)
{
    /// <summary>What the advice spent in dollars, as the run's budget folds it: nothing where no turn was reported.</summary>
    public FlowDollars Dollars => new(Usd ?? 0, Uncounted);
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
}

/// <summary>
/// One asking of a run about itself, as the two commands put it (<c>ask-orchestrator-status</c> and
/// <c>ask-orchestrator</c>): the run's facts, the person's question where one was typed, and where the attempt's own
/// records are kept - under the run's <c>asks/&lt;stamp&gt;/</c>, a directory the engine never reads.
/// </summary>
/// <param name="Run">The run's name.</param>
/// <param name="Workflow">The workflow's name, whose folder holds the reporter's agent and prompts.</param>
/// <param name="Reporter">The orchestrator's reporter block, as the definition declares it.</param>
/// <param name="Facts">The engine's facts, as text - what the status prompt and the ask prompt read as <c>{status.facts}</c>.</param>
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
    FlowRunPlace? Place = null);

/// <summary>
/// What one asking of a run about itself was answered with: the reporter's words, masked - or why no model worded it,
/// which <c>ask-orchestrator-status</c> still answers with the facts and <c>ask-orchestrator</c> is refused over - and
/// what the words cost, which is the person's and not the run's.
/// </summary>
/// <param name="Answer">The reporter's answer, masked; null where no model worded it.</param>
/// <param name="WhyNot">Why no model worded it; null where one did.</param>
/// <param name="ExitCode">
/// The code the asking ends with where no model worded it: the mapping every agent run answers by, and a failed
/// command's for a run that completed without a word - never a code that says it passed.
/// </param>
/// <param name="Model">The model that served the reporter, where one did.</param>
/// <param name="Usd">What the answer cost at the configuration's prices, as far as each turn could be counted (<see cref="AgentRunSpend.Spent"/>); null where no turn was reported.</param>
/// <param name="Tokens">Every token of every kind the reporter's run used (<see cref="AgentRunSpend.Spent"/>); null where none was reported.</param>
/// <param name="Uncounted">Why a turn's cost could not be counted, so the answer's dollars are not known past <paramref name="Usd"/>; null where every turn's was.</param>
public sealed record FlowReported(
    string? Answer,
    string? WhyNot = null,
    int? ExitCode = null,
    string? Model = null,
    double? Usd = null,
    long? Tokens = null,
    string? Uncounted = null)
{
    /// <summary>What the answer spent in dollars, as the one fold holds them: nothing where no turn was reported.</summary>
    public FlowDollars Dollars => new(Usd ?? 0, Uncounted);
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
/// One analysis of a run's report, asked of the run's analyst: the deterministic report it reads, whole, and where
/// the run's records are - the only things its prompt reads.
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
    FlowRunPlace? Place = null);

/// <summary>
/// What one analysis of a run's report was answered with: the analyst's answer, held to its schema and to the report's
/// own numbers - or why no model analysed it - and what the analysis cost, which is the person's and not the run's.
/// </summary>
/// <param name="Analysis">The analysis, where one was given; null where none was.</param>
/// <param name="WhyNot">Why no analysis was given; null where one was.</param>
/// <param name="ExitCode">The code the analysis ends with where none was given.</param>
/// <param name="Model">The model that served the analyst, where one did.</param>
/// <param name="Usd">What the analysis cost at the configuration's prices, as far as each turn could be counted (<see cref="AgentRunSpend.Spent"/>); null where no turn was reported.</param>
/// <param name="Tokens">Every token of every kind the analyst's run used; null where none was reported.</param>
/// <param name="Uncounted">Why a turn's cost could not be counted, so the analysis's dollars are not known past <paramref name="Usd"/>; null where every turn's was.</param>
public sealed record FlowAnalysed(
    FlowAnalysis? Analysis,
    string? WhyNot = null,
    int? ExitCode = null,
    string? Model = null,
    double? Usd = null,
    long? Tokens = null,
    string? Uncounted = null)
{
    /// <summary>What the analysis spent in dollars, as the one fold holds them: nothing where no turn was reported.</summary>
    public FlowDollars Dollars => new(Usd ?? 0, Uncounted);

    /// <summary>
    /// Whether an analyst's run was made: a model was asked and paid, whatever it answered - false where the analysis was
    /// refused before any was (no <c>reporting</c> tier, a key not there, a Claude Code not found).
    /// </summary>
    public bool Ran { get; init; }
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
