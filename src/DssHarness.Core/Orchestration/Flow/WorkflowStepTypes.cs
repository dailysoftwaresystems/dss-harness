using DssHarness.Core.Configuration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The step types a workflow's <c>type</c> key names, and the keys each takes: the one owner of
/// required keys, allowed keys and which keys are templates, read by the parser, the validator and
/// <c>help workflows</c> alike.
/// </summary>
/// <remarks>
/// <para>
/// A key no table here lists is refused where the file is read, as an unknown key is; a key listed
/// for a type the step is not is refused with the type that takes it. Nothing reads a key that no
/// parser reads, and nothing documents a key that no file may hold.
/// </para>
/// <para>
/// Which of a type's string keys are templates - text handed on, to a command, to git, to the forge,
/// to a person, and so filled from the run's own names - is said here and nowhere else, by the rule
/// that a key whose value is text handed on is a template and a key that names something of the
/// definition (a step, an agent, a leg, a runner, a file, a remote) is not.
/// </para>
/// </remarks>
public static class WorkflowStepTypes
{
    /// <summary>The type of the step that keeps a shard form shown to hold (<see cref="ShardFormStepRunner"/>).</summary>
    public const string ShardForm = "shard-form";

    /// <summary>One step type: its own keys, beyond the common ones, and its rules.</summary>
    /// <param name="Type">The type, as a step's <c>type</c> key spells it.</param>
    /// <param name="Keys">
    /// The keys this type takes beyond the common ones, each marked where the step must name it: the parser refuses a
    /// step without one, and <c>help workflows</c> says so, from this one list.
    /// </param>
    /// <param name="TemplateKeys">
    /// Which of the type's keys are templates, filled from the run's own names: a scalar key by its
    /// whole value, a list key by each member, a map key by each value.
    /// </param>
    /// <param name="FailOnDefault">
    /// The default of the type's <c>failOn</c> key - <c>red</c> or <c>never</c> - for the types that
    /// check something; <see langword="null"/> for the types that check nothing.
    /// </param>
    /// <param name="Calls">The runner of the type and the services it calls, as the plan's table names them: read by nothing at run time; a test pins each.</param>
    /// <param name="Claims">What a step of the type holds while it runs, as the plan's table names each.</param>
    /// <param name="CountsAgainst">The limit a step of the type counts against, or what its slot does; <see langword="null"/> where it counts against nothing.</param>
    /// <param name="Output">
    /// The type's built-in output schema, in the subset <see cref="Schemas.JsonSchemaSubset"/> reads, which a path into a
    /// step of the type is typed by when the definition is loaded; <see langword="null"/> where the type has none - a
    /// reason step's is the schema file it names, and a type the plan lists no output for has none, so a read of one is
    /// refused.
    /// </param>
    /// <param name="Asks">
    /// Whether a step of the type only asks a person and runs nothing: it takes none of <see cref="Running"/>, for there is
    /// nothing of its own to bound.
    /// </param>
    public sealed record StepType(
        string Type,
        IReadOnlyList<KeyDescription> Keys,
        IReadOnlyList<string> TemplateKeys,
        string? FailOnDefault,
        string Calls = "",
        IReadOnlyList<string>? Claims = null,
        string? CountsAgainst = null,
        string? Output = null,
        bool Asks = false)
    {
        /// <summary>Whether the type checks something, so that its verdicts can be red.</summary>
        public bool IsCheck => FailOnDefault is not null;

        /// <summary>
        /// The key whose expression reads what a step of the type judges, where that is a reason step's answer - a plan
        /// check's <c>items</c>, a class closure's <c>record</c>, a shard form step's <c>form</c>: a reason step declared
        /// beside such a step, whose answer that key reads, is handed the step as its answer's check, so what the step would find is put right in the
        /// agent's own conversation (<see cref="FlowStepRun.AnswerChecks"/>). Null for a type that judges no answer.
        /// </summary>
        public string? JudgesAnswer { get; init; }

        /// <summary>
        /// Whether the type checks something it answers in its output and never as a failure, so it takes no <c>failOn</c>:
        /// <c>validate-plan</c>. A check all the same, which <see cref="Checks"/> counts.
        /// </summary>
        public bool ChecksAsOutput { get; init; }

        /// <summary>
        /// Whether the type is one the plan's <c>Checks</c> column marks: what a run's texts of what it checked, did not
        /// check and knows to be red count (<see cref="FlowChecks"/>), whatever a step of it is named.
        /// </summary>
        public bool Checks => IsCheck || ChecksAsOutput;

        /// <summary>Which of the type's own keys the step must name: those <see cref="Keys"/> marks required.</summary>
        public IReadOnlyList<string> Required => [.. Keys.Where(key => key.Required).Select(key => key.Name)];

        /// <summary>What a step of the type holds while it runs; empty where it holds nothing.</summary>
        public IReadOnlyList<string> ClaimsOf => Claims ?? [];

        /// <summary>
        /// What the type's <c>failOn</c> key takes, where it takes one: a check's <c>red</c> or <c>never</c>, unless the type
        /// says its own - a graph, which is no check, fails on what it could not read.
        /// </summary>
        public IReadOnlyList<string> FailOnValues { get; init; } = ["red", "never"];

        /// <summary>
        /// The time limit of a step of the type that says no <c>timeoutMinutes</c>, in minutes; <see langword="null"/> where
        /// such a step has none.
        /// </summary>
        public int? DefaultTimeoutMinutes { get; init; }

        /// <summary>
        /// Whether a step of the type only reads what it judges or tells of: it changes no tree, no agent and no record of the
        /// run's, so one the machine did not answer part way (<see cref="Results.Unanswered"/>) has done nothing, and is run
        /// again whole (<see cref="FlowStepRunners.RunAsync"/>). A type that writes says itself how far it came.
        /// </summary>
        public bool OnlyReads { get; init; }

        /// <summary>
        /// Whether a step of the type answers the legs it ran - each leg's verdict and its red entries, as the engine writes
        /// them (<see cref="LegStepRunner"/>) and no model does: what a red entry names, its log among it, is
        /// the engine's own.
        /// </summary>
        public bool AnswersLegs => Output is { } output && (output == LegsOutput(arms: false) || output == LegsOutput(arms: true) || output == LegsOutput(arms: false, proved: true));
    }

    /// <summary>The keys every step takes, group or typed step alike.</summary>
    public static IReadOnlyList<KeyDescription> Common =>
    [
        new("name", "names the step; what dependsOn, on, resume and expressions read") { Required = true },
        new("description", "what the step is for"),
        new("type", "what runs: one of the types 'help workflows' lists; absent, the step is a group"),
        new("dependsOn", "steps this one waits for, by name, each declared before it among its siblings"),
        new("when", "an expression that says whether the step runs at all") { Reading = KeyReading.Expression },
        new("onFailure", "what a failure nothing handles does: stop, pause, continue, or recover - give it to the workflow's recover; absent, its group's, and at the top pause where the run's workflow declares a recover, else stop; never back to the step itself, which says retries"),
        new("retries", "retries the step is given where it ends incomplete - a reasoning step also on each model it may use - its launch begun anew where the agent failed, its answer sent back where it does not read or is no better, in one count; absent, maxRetries"),
        new("always", "run even where the dependencies did not reach this step - in a run a failure ended, whatever it left unfinished of them - once a session after the rest of it - one in a group's visit that has ended once in that visit - its when read then, never at a session's start or at an answer, so one whose failure ended the run is decided anew by the next session's run of it, and one whose failure asks is run once by a retry answered; one whose question is open - of its failure, or of its ending at a handler's or the recovery's bound - is left to its answer, drawn again by no session beside it"),
        new("alone", "run with nothing beside it: it waits until no step is at work, a reasoning step that changes no code among them, whose agent may still build, and none starts until it ends"),
        new("skippable", "a question about the step's failure offers skip, which ends it skipped and lets what depends on it go on"),
        new("answers", "answers this step gives to question kinds, beforehand") { Keys = AnswerKeys },
        new("on", "the ending of another step that raises this one; it is never started by the schedule") { Keys = OnKeys },
        new("then", "the step the run goes back to once this handler is done"),
        new("maxVisits", "how often this handler may be raised in the scope its loop goes round in - its own, or, where its then sends the run back over a group around it, the scope that then goes back to - from 1 to 20; absent, 3; past it the run asks"),
    ];

    /// <summary>
    /// The keys every step that runs takes, beyond the common ones: every typed step but one whose type only asks
    /// (<see cref="StepType.Asks"/>). A group runs nothing of its own, and takes none of them either.
    /// </summary>
    public static IReadOnlyList<KeyDescription> Running =>
    [
        new(
            "timeoutMinutes",
            $"the longest one attempt of the step may take, in whole minutes from 1 to {WorkflowStep.MostTimeoutMinutes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}; absent, its type's own where the type says one beside its name, and none otherwise; how it is counted and how a step past it ends is the time limit's paragraph above"),
    ];

    /// <summary>
    /// The keys a group takes, beyond the common ones: it names no type. Its <c>steps</c> hold its own kind again, and say
    /// so as the configuration's key guard does (<see cref="ConfigKeys.TakesKeysOf"/>): what a step takes is listed once.
    /// </summary>
    public static IReadOnlyList<KeyDescription> Group =>
    [
        new("steps", $"the group's own steps; each {ConfigKeys.TakesKeysOf(typeof(WorkflowStep))} - a step that says 'use' takes none, for the workflow it uses brings its own"),
        new("use", "the workflow this step is: a path to its yml file, relative to the calling workflow's directory and resolving inside the workflows root - inside the directory a remote workflow was fetched as, for a use inside one - or a remote workflow, owner/repo/path/workflow.yml@ref or the same under a GitHub Enterprise host the configuration names, fetched into the workflow cache and read from it; the step takes the workflow's steps as its own, and its recovery and its declared outputs with them"),
        new("with", "the values the used workflow's inputs are filled with, each read as the input it fills declares: an expression for a value, a template for a text, a path into the used workflow's directory for a file, and a name its steps say in onFailure or then for a step"),
        new("useParentLimits", "which run's settings govern the used workflow's steps: true (the default) the calling run's, with each run-level key the used workflow declares said as not applied, or false the used workflow's own, key by key - a key is governed by the nearest such use around a step that declares it, and one none declares stays the run's - its budget and reporter carried and not applied, its pushCheckpoints and recommendations, a run's own, said as not applied too, and an amend refused, for an amend is a run's own"),
        new("forEach", "an expression yielding the work items the group runs its steps for, once each") { Reading = KeyReading.Expression },
        new("repeat", "the group's bound: when its iterations end, and what is left") { Keys = RepeatKeys },
        new("gather", "members gathered from the group's steps into one list, named as its members read them; of a use run for each work item, what it gives for every one"),
    ];

    /// <summary>Every type, in the order <c>help workflows</c> lists them.</summary>
    public static IReadOnlyList<StepType> All { get; } =
    [
        new("orient", [], [], null, "OrientRunner: FlowCheckout over IGitClient and GitRemotes, LegSelection.Resolve, TestInvocationResolver, UnshardedLegs, AnchorCitationService.RootsOf, CiSettings.Unset, MutationService.Declares, OrchestrationRules.OpenAgents, TreeHolders", ["read main"], null, Output: OrientOutput) { OnlyReads = true },
        new(
            "graphify-codebase",
            [
                new("in", "the create-agent step whose agent's worktree it syncs the view of, held against the base - the base synced first where the run has none; an agent that only reads has the base for its view"),
                new("rebuild", "extract every file of the tree it syncs again, reusing no extract and nothing the tools that bind a language kept"),
                new("failOn", "what a graph with files it could not read does: never (the default), the step ends done and lists them, or incomplete, it fails"),
            ],
            [],
            null,
            "GraphifyCodebaseRunner: ICodebaseGraphService.SyncAsync over IGitClient, CodeGraphExtractors and CodeGraphLinker, through OrchestrationStore",
            ["read main", "read the agent's tree where in names one"],
            null,
            GraphifyOutput)
        {
            FailOnValues = [GraphIncomplete, "never"],
            DefaultTimeoutMinutes = 30,
        },
        new(
            "reason",
            [
                new("agent", "the agent definition, as agents/<name>.md in the workflow's directory; absent, the agent of the step it resumes"),
                new("tier", "a name for a class of model: one of the configuration's tierConfig, its models in the order they are tried"),
                new("model", "the model outright, whose provider, key and client follow from it"),
                new("effort", "the effort the model is asked for: one level for every model the step may run on, or a map of all and models' codes giving each its own"),
                new("client", "the client, where the provider is reached two ways"),
                new("prompt", "the prompt file the step is asked with") { Required = true },
                new("resumePrompt", "the prompt file a step that goes on with its own work (resume names itself) is asked with when it runs again, in place of prompt"),
                new("outputs", "the JSON schema file the step's answer is held to") { Required = true },
                new("access", "read (the default), or write: in an agent's worktree, with 'in' naming it"),
                new("in", "the create-agent step whose agent's worktree the step works in, which it waits for through dependsOn; required where access is write"),
                new("commit", "the commit the tree of a step that only reads starts at, in place of the main checkout's HEAD: a template filled as the step starts - '{orient.startCommit}', the commit the run began on, for one - whose value must name a commit of the repository, or the step fails with nothing changed; of the main checkout such a step reads the run's records and its legs' logs alone, and its own tree holds the submodules that commit records, so a fold goes on beside it; HEAD names the main checkout's as the step starts; never on a step that writes or works in an agent's worktree"),
                new("resume", "the reason step whose work this one goes on with"),
                new("independent", "never given the author's work to go on with"),
                new("restrictions", "restrictions the agent works under, beyond the workflow's own"),
                new("search", "the sources of agentWebSearch the step's web_search asks, by name or tag, in the order its answer gives them; absent, agentWebSearch.defaults"),
                new("graph", $"the step's use of the run's codebase graph: off, map (the run's repository map and its context pack pushed into its first message, its one way to see the graph) or tools (the graph tool, whose map and pack serve their pages when asked, from page 1 - nothing pushed unless graphPromptTokens says a size); absent, tools where a graph is made upstream and its agent reads - for a step of the recovery, where one of the run has ended done - map where one is and its agent does not, off where none is; a step that goes on with another's work uses that step's"),
                new("graphFrom", $"where the step's context pack starts from: {WorkflowStep.GraphFromTask} (the default: what its task names, and the working sets of the work the run holds for it), {WorkflowStep.GraphFromChanges} (what its work item changed itself, or for a step of no item what its tree holds differently from its base), or the reason step - of its own scope or one around it - whose working set seeds it, its instance in the step's own work item and iteration; a step named {ReportText.Listed(WorkflowStep.GraphFromWords, "or")} cannot be named as a seed; a step that goes on with another's work may say it, for its pack is its own"),
                new("graphPromptTokens", $"the size of the first page of the step's context pack pushed into its first message, in estimated tokens, from 0 (none pushed) to {WorkflowStep.MostGraphPromptTokens}; absent, {WorkflowStep.DefaultGraphPromptTokens} for a step at graph: map and 0 for one at tools, which asks the graph tool's pack for its pages from page 1, {WorkflowStep.DefaultGraphPromptTokens} a page where it pushes none; 0 on a step at map gives it no pack; nothing the pack reaches is left out: what passes the first page is on the pages after it, which the graph tool's pack operation reads by page; a step that goes on with another's work may say its own"),
                new("graphReads", "whether the step's reads are narrowed to the graph: narrow (the default) or guide; the narrowing holds only a step given the tool (graph: tools)"),
                new("writes", "the paths a writing step may write, each read from its worktree's root as a work item's ownedPaths are: a path names that one path, and what is beneath it only where it names a directory - one the run's start tree holds, or one ending in a separator - and a pattern is anchored at the root, ** for any depth; a write refused beneath an entry that names a file, or at a depth an entry of one name no longer reaches, says how to write what it meant") { Reading = KeyReading.ListOrExpression },
                new("ask", "the step may put its questions to a person; one that may not writes its assumptions down"),
                new("askRounds", "how often a step that asks may ask before it goes on with what it has, from 1 to 5; absent, 2"),
                new("backoffSeconds", $"seconds the step waits before it is tried again after its agent failed, twice as long before each later try, at most {WorkflowStep.MostBackoffSeconds}; absent, the workflow's backoffSeconds"),
                OnPreExistingKey,
                new("fromTriage", "in a visit of the recovery that mends older issues whose triage judged the mend small, the step goes on with that triage's conversation, so the agent that found the cause mends it; where the run's own triage judged the request small, that of the triage; anywhere else it begins its own work; it takes access: write and no resume"),
                new("filesIssues", "the step's agent files, changes and closes the issues the repository keeps for later, with file_issue, amend_issue and close_issue, and search_issues gives it those too; it takes access: write, a step that goes on with this one's work is given the same and names it not, and where the repository keeps no anchor registry with citationRoots nothing is given"),
                new("namesTests", $"which audit the step is, whose answer names tests for the run's work items in a list, {FlowTestNames.TestsMember}, of {{ {FlowTestNames.ItemMember}, {FlowTestNames.TestsMember} }}, that its schema requires: {Testing.Affected.AffectedNamers.PlanAudit}, before an item is built, whose names run in the item's test steps and at the gate; or {Testing.Affected.AffectedNamers.SelfAudit}, of what was built, whose names run at the next gate. One no change chose and that fails is told as one the code graph missed, with who named it"),
                new("raised", $"{WorkflowStep.RaisedByPreExisting}: the step is raised once for each issue a step reports as there before the run, and never scheduled; {WorkflowStep.RaisedByPlan}: it is raised once for each question answered {FlowQuestions.Plan}, and its answer - a title, days and a plan - is written to a file the person is given"),
                new("onAddress", $"{WorkflowStep.Recover}: an issue the step decides to fix is given to the workflow's recover, which fixes it at its root; required beside raised: {WorkflowStep.RaisedByPreExisting}"),
            ],
            ["commit"],
            null,
            "IAgentClient; a read-only one that begins work first makes its agent (IAgentService.CreateAsync, a tree of its own), and each brings that tree to the main checkout's HEAD, or to the commit it names (IAgentService.ReadyAsync)",
            ["read main where it only reads and names no commit", "write the tree of the agent it works in"],
            "maxReasoningAgents"),
        new("build", [.. LegKeys, KeepGoingKey], [], "red", "BuildStepRunner: IBuildLegs over LegRunService, IAgentIsolation.ForExecutionAsync", ["run(tree)"], "maxParallelProcesses", LegsOutput(arms: false)),
        new("test", [.. LegKeys, .. TestKeys, KeepGoingKey, OnPreExistingKey], ["exclude", "labels", "filterFrom", "affected", "noTests"], "red", "TestStepRunner: ITestLegs over LegRunService, IAgentIsolation.ForExecutionAsync, RedProof over ItemChanges, RerunTree and IBuildLegs", ["run(tree)"], "maxParallelProcesses", LegsOutput(arms: false, proved: true)),
        new("run", [.. LegKeys, new("runner", "the predefined runner the step runs") { Required = true }, RunInputs, KeepGoingKey], ["inputs"], "red", "RunStepRunner: IRunnerLegs over LegRunService, HarnessConfig.WritingRunners, IAgentIsolation.ForExecutionAsync", ["run(tree)", "write(tree) where its runner says writesTree"], "maxParallelProcesses", LegsOutput(arms: false)),
        new(
            "check-mutations",
            [
                .. LegKeys,
                new("arms", "the arms it runs, by id, written out or as an expression yielding them - the item's own, from the record its builder answered; absent, every arm") { Reading = KeyReading.ListOrExpression },
                new("pending", "drive only the arms with no recorded passed that still holds"),
                new("base", "the commit whose copy the sweep runs on, other items folding into the main tree as it moves: a template naming one, or 'item', the newest commit the run's ledger gives the item of the forEach that holds the step; absent, the tree the step works in"),
            ],
            ["base"],
            "red",
            "SweepStepRunner: IMutationLegs through MutationService, over LegRunService, IAgentIsolation.ForExecutionAsync",
            ["run(tree) where base names no commit"],
            "maxParallelProcesses",
            LegsOutput(arms: true)),
        new(
            ShardForm,
            [
                new("in", "the create-agent step whose agent's worktree holds the config.json the form is written into, and its legs run in, which it waits for through dependsOn") { Required = true },
                new(ShardFormStepRunner.LegKey, "an expression yielding the leg whose tests the form splits; it is written for every leg that would use it, and shown to hold on each") { Required = true, Reading = KeyReading.Expression },
                new(ShardSplit.ShardsKey, $"an expression yielding how many shards its legs' tests are run in, {ShardSplit.CountAllowed} and more than {ShardDealer.Fewest}, as a number or a text; where a test step of the workflow asks more of one of them, the most any does. The step takes as many of the run's maxParallelProcesses as it yields, as a test step with {ShardSplit.ShardsKey} does") { Required = true, Reading = KeyReading.Expression },
                new(ShardFormStepRunner.FormKey, "an expression yielding the form an agent answered, its env a list of names and values, or null where it found none, which fails the step; a reason step beside this one whose answer it reads is told at that answer what is wrong with its form") { Required = true, Reading = KeyReading.Expression },
                new("failOn", "what a red leg does: red (the default) or never; either way the form is kept only where it was shown to hold on every leg it is for"),
            ],
            [],
            "red",
            "ShardFormStepRunner: ITestLegs over LegRunService, FlowShards, ShardForms, IConfigStore, IAgentIsolation.ForExecutionAsync",
            ["write the agent's tree"],
            "maxParallelProcesses",
            LegsOutput(arms: false)) { JudgesAnswer = ShardFormStepRunner.FormKey },
        new(
            "create-agent",
            [new("agent", "the agent definition, as agents/<name>.md in the workflow's directory") { Required = true }, new("empty", "make the agent with nothing handed to it"), new("takesIssues", "the step starts once each issue met that was there before the run is decided, by its triage or by a person, and its fix has ended; the agent it makes then holds, to be folded, each a person answered to file, and the step's filed says each by its issue and the id it is filed under. A step of the flow's top level, in a workflow with a step raised by pre-existing issues")],
            [],
            null,
            "CreateAgentRunner: IAgentService.CreateAsync, SeedAsync and DeleteAsync, FlowIssues",
            ["write main"],
            "an open-agent slot"),
        new("fold", FoldKeys, [], null, "FoldStepRunner: IAgentService.FoldAsync held to its dry run, FoldLedger, FoldWithin, ItemChanges", ["write main", "write the agent's tree"], null, FoldOutput),
        new(
            "delete-agent",
            [.. FoldKeys, new("discardUncommitted", "discard what is not committed rather than folding it; it then folds nothing, and takes no allow and no within")],
            [],
            null,
            "DeleteAgentStepRunner: IAgentService.DeleteAsync held to its dry run, FoldLedger, FoldWithin, ItemChanges, RerunTree.TakeAwayAsync",
            ["write main", "write the agent's tree"],
            "releases the open-agent slot",
            FoldOutput),
        new(
            "refresh",
            [
                new("of", "the create-agent step whose agent the step works on, which it waits for through dependsOn; or, in the recovery, source: the step is then raised for each step the run is sent back to, never scheduled, and works on that step's agent"),
                new("others", "a create-agent step: the step works on every other live agent of the run that has a worktree, each on its own"),
                new("paths", "the paths it weighs; absent, what its of and its keys say") { Reading = KeyReading.ListOrExpression },
                new("all", "weigh every path the main tree moved, in place of paths"),
                new("except", "paths the agent changed, left as it changed them") { Reading = KeyReading.ListOrExpression },
                new("stale", "paths whose copy in the agent is not its work, handed the main tree's copy") { Reading = KeyReading.ListOrExpression },
                new("merge", "paths both trees changed whose clean three-way merge it takes") { Reading = KeyReading.ListOrExpression },
            ],
            [],
            null,
            "RefreshStepRunner: IAgentService.RefreshAsync, ItemChanges",
            ["read main", "write its target"],
            null),
        new(
            "rebase",
            [
                new("of", "the create-agent step whose agent the step works on, which it waits for through dependsOn; or, in the recovery, source: the step is then raised for each step the run is sent back to, never scheduled, and works on that step's agent"),
                new("others", "a create-agent step: the step works on every other live agent of the run that has a worktree, each on its own"),
                new("settled", "paths reconciled by hand: written out only, a person's answer"),
                new("merge", "paths both trees changed whose clean three-way merge it takes") { Reading = KeyReading.ListOrExpression },
            ],
            [],
            null,
            "RebaseStepRunner: IAgentService.RebaseAsync, ItemChanges",
            ["write its target"],
            null),
        new(
            "validate-plan",
            [new("items", "an expression yielding the work items to check") { Required = true, Reading = KeyReading.Expression }, new("scope", "an expression yielding the pieces of a plan update, checked with them") { Reading = KeyReading.Expression }],
            [],
            null,
            "PlanCheckRunner: PlanValidator with FlowRunPaths over IPathBudget.Check and CopyPathBudget, PlanSubmodules",
            ["read main"],
            null,
            ObjectOf(("ok", Flag), ("problems", ListOf(Text)), ("items", UntypedList), ("existingTests", ListOf(Text)), ("submodules", ListOf(ObjectOf(("path", Text), ("repository", TextOrNull)))))) { ChecksAsOutput = true, JudgesAnswer = "items", OnlyReads = true },
        new(
            "anchor-balance",
            [new("base", "the commit it measures from"), new("rows", "the row ids it is held to; absent, the whole tree") { Reading = KeyReading.ListOrExpression }, new("letWaiting", "whether an anchor opened that says what is in the way of doing it now and what would lift it counts against nothing, as an issue an agent files with both does; absent, every one opened counts, as check-anchor-balance counts it"), new("failOn", "what a red finding does: red (the default) or never")],
            ["base"],
            "red",
            "AnchorBalanceStepRunner: IAnchorBalanceService.CheckAsync, AnchorBalanceReport.HeldTo, AnchorBalanceReport.LettingWaiting, AnchorReports.BalanceFindings",
            ["read main"],
            null,
            AnchorOutput) { OnlyReads = true },
        new(
            "anchor-citations",
            [new("subject", "what it judges: currentTree (the default), currentCommit or currentPullRequest"), new("paths", "the files it is held to; absent, the whole tree") { Reading = KeyReading.ListOrExpression }, new("failOn", "what a red finding does: red (the default) or never")],
            [],
            "red",
            "AnchorCitationsStepRunner: IAnchorCitationService.CheckAsync, AnchorCitationReport.HeldTo, AnchorCitationReports.Line",
            ["read main"],
            null,
            AnchorOutput) { OnlyReads = true },
        new(
            "class-closure",
            [
                new("in", "the create-agent step whose agent's work it judges - its worktree, its stored streams, its fold - which it waits for through dependsOn") { Required = true },
                new("classes", "an expression yielding the classes the item's plan declares") { Required = true, Reading = KeyReading.Expression },
                new("record", "an expression yielding the closing record the builder answered") { Required = true, Reading = KeyReading.Expression },
                new("testsChanged", "an expression yielding what the builder answered of the tests its change took out, had skipped or took an assertion of: each such test the change shows, against the commit base names, and the answer does not name as asked for by its work item is a problem of the record; absent, the tests are not looked at") { Reading = KeyReading.Expression },
                new("arms", "the arms the item's own sweep runs, by id, written out or as an expression yielding them - held to the arms the record names, each class's own") { Reading = KeyReading.ListOrExpression },
                new("base", "the commit the home's touches are counted from"),
                new("touches", $"how many touches of a home by other work require a home audit; {DefaultTouches} where the file says nothing"),
                new("hotspot", $"how many touches name a home a hotspot; {DefaultHotspot} where the file says nothing"),
                new("failOn", "what a red finding does: red (the default) or never"),
            ],
            ["base"],
            "red",
            "ClassClosureStepRunner: ClassClosureRules over IAgentService.FoldAsync (dry), FoldLedger, AgentStreamCalls, AgentMeasureSupport.RecordOf, CodebaseGraphService.ReadOnlyAsync, ArmListingReader.DeclaredArmsAsync, IGitClient.CountTouchesAsync, AgentValuePlaces.In",
            ["read main", "read the agent's tree where in names one"],
            null,
            ClassClosureOutput) { JudgesAnswer = "record", OnlyReads = true },
        new(
            "route-findings",
            [
                new("in", "the create-agent step whose agent's item the closure ledger is of, which it waits for through dependsOn") { Required = true },
                new("findings", "an expression yielding the review's findings, each classed introduced or reopened") { Required = true, Reading = KeyReading.Expression },
                new("classes", "an expression yielding the classes the item's plan declares, whose ids a reopened finding names") { Required = true, Reading = KeyReading.Expression },
                new("record", "an expression yielding the closing record the builder answered, whose classes a reopened finding may name too") { Required = true, Reading = KeyReading.Expression },
            ],
            [],
            null,
            "RouteFindingsStepRunner: FlowClosureLedgerFile over OrchestrationStore",
            ["read main"],
            null,
            RouteOutput),
        new(
            ReviewDeltaStepRunner.StepType,
            [
                new("review", "the group beside it whose steps are the review's aspects, each step named as the findings name its aspect; the group waits for this step") { Required = true },
                new("within", "the paths of the work, written out or as an expression yielding them") { Required = true, Reading = KeyReading.ListOrExpression },
                new("findings", "an expression yielding the findings of the round before, each naming its aspect; it reads nothing in a first round") { Required = true, Reading = KeyReading.Expression },
                new("classes", "an expression yielding the classes the work's plan declares, whose homes and sites the closure aspect is asked for") { Required = true, Reading = KeyReading.Expression },
                new("record", "an expression yielding the closing record its builder answered, whose homes and sites the closure aspect is asked for too") { Required = true, Reading = KeyReading.Expression },
            ],
            [],
            null,
            "ReviewDeltaStepRunner: IGitClient.ListNamesChangedBetweenAsync, ICodebaseGraphService.CompareAsync, OrchestrationStore.ReadAgent",
            ["read main"],
            null,
            ReviewDeltaOutput) { OnlyReads = true },
        new(
            "ci-read",
            [new("branch", "the branch it reads"), new("limit", "how many of the branch's runs it looks at"), new("failOn", "what a red leg does: never (the default) or red")],
            ["branch"],
            "never",
            "CiReadStepRunner: ICiLegsService.CheckAsync over GhCiJobSource and GhProcess",
            [],
            null,
            ObjectOf(("passed", Flag), ("branch", Text), ("matrixRan", Flag), ("legs", UntypedList), ("red", UntypedList))) { OnlyReads = true },
        new(
            "ci-wait",
            [
                new("commit", "the commit whose checks it waits for; absent, the commit this run last pushed"),
                new("appearSeconds", "how long it waits for the first check to appear"),
                new("waitMinutes", $"how long it waits, from its start, for every check to end; absent, {WorkflowStep.DefaultWaitMinutes}"),
                new("pollSeconds", "how often it reads the checks while it waits"),
                new("ignore", "checks it does not count, by name: a job's own, as its workflow names it, or a status's context"),
               new("failOn", "what a red check does: red (the default) or never"),
            ],
            ["commit"],
            "red",
            "CiWaitStepRunner: ICiChecksService over GhCiJobSource and GhProcess, ICiLegsService.ClassifyRunAsync",
            [],
            null,
            CiWaitOutput) { OnlyReads = true },
        new(
            "commit",
            [new("message", "the commit message it writes; required where the config declares no commit.template, and not used where it declares one"), new("variables", "the values the message template reads")],
            ["message", "variables"],
            null,
            "CommitStepRunner: FoldLedger.Owed, CommitTemplate, IGitPublisher over IGitClient.RunWithinAsync and RunWithHooksAsync, IAgentIsolation.ForExecutionAsync",
            ["write main"],
            null,
            ObjectOf(("committed", Flag), ("sha", TextOrNull), ("paths", ListOf(Text)), ("ignored", ListOf(Text)), ("submodules", ListOf(ObjectOf(("path", Text), ("sha", Text), ("branch", Text)))), ("isolation", IsolationOutput))),
        new(
            "push",
            [new("remote", "the remote it pushes to; absent, the one the run's branch goes to"), new("checkpoint", "a push made before the run's end, which runs only where the workflow says pushCheckpoints")],
            [],
            null,
            "PushStepRunner: FlowCheckout, OrchestrationStore.ReadFolds, IGitPublisher.PushAsync over IGitClient.RunWithHooksAsync, IAgentIsolation.ForExecutionAsync",
            ["the remote resource"],
            null,
            ObjectOf(("pushed", Flag), ("remote", Text), ("branch", Text), ("sha", Text), ("submodules", ListOf(ObjectOf(("path", Text), ("pushed", Flag), ("remote", Text), ("branch", Text), ("sha", Text)))), ("isolation", IsolationOutput))),
        new(
            "pull-request",
            [
                new("title", "the pull request's title") { Required = true },
                new("body", "the file holding the pull request's body") { Required = true },
                new("base", "the branch it goes to; absent, the remote's default branch"),
                new("draft", "open it as a draft"),
           ],
            ["title", "base"],
            null,
            "PullRequestStepRunner: FlowCheckout, IGitPublisher over GhProcess",
            ["the remote resource"],
            null,
            ObjectOf(("number", WholeNumber), ("url", Text), ("created", Flag), ("submodules", UntypedList))),
        new(
            "pause",
            [
                new("question", "the question it puts to a person") { Required = true },
                new("questionType", "yesNo where it is answered yes or no, how where it is answered by one of its options; absent, how"),
                new("options", "the answers it offers"),
                new("text", "the options that need a text with them"),
                new("person", "only a person may answer, and no configuration answers beforehand"),
                new("anotherRound", "the options that have the loop around the step go round once more, past its bound too; only with person: true"),
                new("endsTheLoop", "the options that end the loop the step is directly in as it stands, though its until reads false: what its leftover names is what it left"),
                new("approves", "the options that let the run change the submodules its submodules yields, where a person gives one: a run commits, pushes and opens a pull request in no submodule a person did not approve"),
                new("submodules", "an expression yielding the submodules approves is of, as a plan's check answers them; the question ends with each and the repository it is") { Reading = KeyReading.Expression },
                new("questions", "an expression yielding a list of questions to show under the step's own") { Reading = KeyReading.Expression },
                new("preAnswer", "answers the person gave beforehand with the run's input") { Keys = PreAnswerKeys },
            ],
            ["question"],
            null,
            "the engine itself",
            [],
            null,
            ObjectOf(("answer", Text), ("text", Text)),
            Asks: true),
    ];

    /// <summary>
    /// The keys of a step whose value is an expression, by their path in the step - a <c>repeat</c>'s and a
    /// pre-answer's under theirs: read by the grammar, never filled as a template. A test step's <c>shards</c>, a whole
    /// number, holds no text to fill either. Each is a key whose own declaration says so (<see cref="KeyReading.Expression"/>).
    /// </summary>
    public static IReadOnlyList<string> ExpressionKeys { get; } = KeysRead(KeyReading.Expression);

    /// <summary>
    /// The keys of a step that take a list written out, or an expression that yields one: an expression where the value
    /// is a single one, and a list of names where it is a list. Each is a key whose own declaration says so
    /// (<see cref="KeyReading.ListOrExpression"/>).
    /// </summary>
    public static IReadOnlyList<string> ListOrExpressionKeys { get; } = KeysRead(KeyReading.ListOrExpression);

    /// <summary>
    /// The types whose steps run legs (<see cref="StepType.AnswersLegs"/>): those a run's parallel processes are counted of,
    /// and the path budget of its trees is reckoned from.
    /// </summary>
    public static IReadOnlySet<string> LegSteps { get; } = All.Where(type => type.AnswersLegs).Select(type => type.Type).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Whether a step of <paramref name="type"/> may write the files of the agent's tree it runs in, as what it holds while it
    /// runs says (<see cref="StepType.ClaimsOf"/>). A build or a test writes what it makes and no file of the work. A reason
    /// step's writes are its calls', and a fold writes there only what it merged, which its ledger says: neither is told by this.
    /// </summary>
    /// <param name="type">The step type.</param>
    internal static bool WritesItsAgentsTree(string type) => TreeWriters.Contains(type);

    private static readonly IReadOnlySet<string> TreeWriters = All
        .Where(type => type.Type is not ("reason" or "fold" or "delete-agent") && type.ClaimsOf.Any(claim => claim.StartsWith("write(tree)", StringComparison.Ordinal) || claim is "write the agent's tree" or "write its target"))
        .Select(type => type.Type)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>The <c>failOn</c> a <c>graphify-codebase</c> step fails under where its graph has files it could not read.</summary>
    public const string GraphIncomplete = "incomplete";

    /// <summary>
    /// The time limit of one attempt of <paramref name="step"/>, in minutes: its own <c>timeoutMinutes</c>, else its type's
    /// (<see cref="StepType.DefaultTimeoutMinutes"/>); <see langword="null"/> where it has none.
    /// </summary>
    /// <param name="step">A step of a workflow.</param>
    public static int? TimeLimitOf(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.TimeoutMinutes ?? (step.Type is { } type ? Find(type)?.DefaultTimeoutMinutes : null);
    }

    /// <summary>
    /// The time limit each git or <c>gh</c> command of <paramref name="step"/> is given: the step's own
    /// (<see cref="TimeLimitOf"/>) where it has one; <see langword="null"/> where it has none, and each command then takes
    /// its own (<see cref="Git.PublisherCommands"/>, <see cref="Ci.GhProcess.Limit"/>).
    /// </summary>
    /// <param name="step">A step of a workflow.</param>
    public static TimeSpan? CommandLimitOf(WorkflowStep step)
        => TimeLimitOf(step) is { } minutes ? TimeSpan.FromMinutes(minutes) : null;

    /// <summary>Whether a red finding of <paramref name="step"/> fails it: what its <c>failOn</c> says, else its type's own.</summary>
    /// <param name="step">The step.</param>
    public static bool FailsOnRed(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return (step.FailOn ?? Find(step.Type ?? string.Empty)?.FailOnDefault) == "red";
    }

    /// <summary>The type <paramref name="type"/> names, or <see langword="null"/> where none does.</summary>
    /// <param name="type">The value of a step's <c>type</c> key.</param>
    /// <remarks>
    /// Compared exactly, as an action's <c>uses</c> is: the file is tracked, so a spelling that only
    /// differs by case is a typo, and accepting it would make two files that read differently run
    /// the same step.
    /// </remarks>
    public static StepType? Find(string type) => All.FirstOrDefault(known => string.Equals(known.Type, type, StringComparison.Ordinal));

    /// <summary>
    /// Whether <paramref name="step"/> folds an agent's work into the main tree, as written: a <c>fold</c>, and a
    /// <c>delete-agent</c> that does not discard it. The one rule the definition's check asks a fold's questions of it by
    /// and its runner folds through the run's ledger by; the runner leaves out, besides, a deletion of an agent whose
    /// deletion already began, which folds nothing more.
    /// </summary>
    /// <param name="step">A step of a workflow.</param>
    public static bool Folds(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Type == "fold" || (step.Type == "delete-agent" && step.DiscardUncommitted is not true);
    }

    /// <summary>
    /// Whether <paramref name="step"/> makes an agent when it runs, which the run names itself
    /// (<see cref="OrchestrationRules.GeneratedAgentPrefix"/> and a number): a create-agent step, and a reason step that
    /// reads and begins work of its own. A reason step that writes works in the agent its <c>in</c> names, and one that
    /// goes on with another's work in that step's agent.
    /// </summary>
    /// <param name="step">A step of a workflow.</param>
    public static bool MakesAgent(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Type == "create-agent"
            || (step.Type == "reason"
                && step.Access != "write"
                && (step.Resume is null || ResumeChain.ResumesItself(step)));
    }

    /// <summary>
    /// The keys <paramref name="type"/>'s steps take beyond the common ones, spelled as the file spells them: its own, and
    /// <see cref="Running"/>'s where it runs.
    /// </summary>
    /// <param name="type">A step type.</param>
    public static IReadOnlyList<string> KeysOf(StepType type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return type.Asks ? KeyDescription.Names(type.Keys) : [.. KeyDescription.Names(type.Keys), .. KeyDescription.Names(Running)];
    }

    /// <summary>Every key any step type takes, flattened and each once: the list a step's unknown keys are refused against.</summary>
    public static IReadOnlyList<string> AllKeys { get; } = [.. All.SelectMany(KeysOf).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Every key a step may take that it reads as <paramref name="reading"/> says - the common keys, the running ones, a
    /// group's and each type's, and the keys nested under any of them - by its path in the step, a nested key's the names
    /// of the keys that hold it and its own joined by dots: each once, in the order help lists them.
    /// </summary>
    /// <remarks>Walked on a stack of its own, so a key nested however deep is reached and no level of it is recursed through.</remarks>
    /// <param name="reading">How the keys are read.</param>
    private static IReadOnlyList<string> KeysRead(KeyReading reading)
    {
        IReadOnlyList<KeyDescription> declared = [.. Common, .. Running, .. Group, .. All.SelectMany(type => type.Keys)];
        var waiting = new Stack<(string? Holder, KeyDescription Key)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var read = new List<string>();

        for (var index = declared.Count - 1; index >= 0; index--)
        {
            waiting.Push((null, declared[index]));
        }

        while (waiting.TryPop(out var next))
        {
            var path = next.Holder is null ? next.Key.Name : $"{next.Holder}.{next.Key.Name}";

            if (next.Key.Reading == reading && seen.Add(path))
            {
                read.Add(path);
            }

            for (var index = next.Key.Keys.Count - 1; index >= 0; index--)
            {
                waiting.Push((path, next.Key.Keys[index]));
            }
        }

        return read;
    }

    /// <summary>
    /// The keys a leg step that chooses its legs takes, shared by <c>build</c>, <c>test</c>, <c>run</c> and
    /// <c>check-mutations</c>: a <c>shard-form</c> step's are those its form is for.
    /// </summary>
    private static IReadOnlyList<KeyDescription> LegKeys =>
    [
        new("legs", "the legs or leg sets it runs, by name; absent, every declared leg"),
        new("in", "the create-agent step whose agent's worktree it works in, which it waits for through dependsOn"),
        new("failOn", "what a red leg does: red (the default) or never"),
    ];

    /// <summary>The key that names where the issues a step meets go: a reasoning step's, and a test step's.</summary>
    private static KeyDescription OnPreExistingKey => new(
        "onPreExisting",
        $"the step of the flow's top level that triages each issue this step meets as there before the run - those a reasoning step reports, and the red tests of a work item's test step proved red without its changes, by no other work item found to need them, one issue for each cause; one that says raised: {WorkflowStep.RaisedByPreExisting}");

    /// <summary>The keys only a <c>test</c> takes, beyond the leg keys.</summary>
    private static IReadOnlyList<KeyDescription> TestKeys =>
    [
        new("filter", "the test units it runs, read by who wrote them: written out as a list, a person's, each a value its legs' runner's filter option takes - a test class, a test name, a ctest name pattern - given it as written, the tests any of them names run, the units joined by the test invocation's filterJoin - by '|' for ctest, dotnet test, dart test and each other runner 'help config' names, and ':' for GoogleTest, where it declares none - each after a filterArg of its own where nothing joins them; or an expression read where the step starts, whose names - an agent's - are each found as written in what each leg's runner lists after its build, a unit's name or a test's, never read as a pattern nor given to the runner as text; a filter that reads no unit runs no test, and the step ends skipped, saying so; absent, every test of its legs runs") { Reading = KeyReading.ListOrExpression },
        new("filterWhen", "an expression that says whether the filter is given - or, beside a filterFrom other than named, whether the units it says are chosen: where it reads false, every test of the step's legs runs; absent, the filter is given") { Reading = KeyReading.Expression },
        new("filterFrom", "where the step's units come from, a template filled where it starts to one word. named: its filter - a list as written, given each leg's runner, or the names its expression yields, found in each leg's listing - and none where it says none - the default. changes: what the work item its in names changed itself, found by the engine from the run's codebase graph and matched to what each leg's runner lists, what could not be told said and choosing none, kept under the item in the run's record of affected tests, merged and never shrunk, the step failing 12 where another owner's step filled that key. both: the two together, a list as written given each leg's runner in a listing of its own, whose units run beside what the changes chose. items: what every work item of the run kept there, together, leg by leg - a leg any item ran whole runs whole, and so does one an item that chose leg by leg holds no choice for, its line saying which item and why. Absent, named, so a flow that says nothing runs as it did before"),
        new("affected", "the key of the run's record of affected tests (affected-tests.jsonl) the step keeps its filter's units under, a template: written before its legs run, joined to what the key kept before - where its filterWhen read false, or it gives no filter, saying that it ran every test of its legs, so the gate runs every leg whole for it - and removed where the step is skipped by its when, its own entry alone - a key another work item's entry holds, or one a step of no work item kept where the step is of a work item, or the reverse, failing the step 12, naming both, whichever came first, for an entry holds one owner's units - its owner the work item it was kept for is one with as the run's steps read them now - kept for a work item a plan update takes back too, whose undo is still its change - and how each came out on each leg kept there as a step of a work item ends, which the gate reads as the item's own result, the attempt's own entry of the step's record saying keptNowhere, with why, beside its output and never in it, where its entry was taken out while it ran or the key is another owner's since; beside filterFrom changes or both, the step keeps what it chose under its work item instead - where its filterWhen read false, that it ran every test of its legs, each leg it ran kept as that leg's whole choice - merged and never shrunk, even for an item a plan update takes back, whose undo is still its change, and the key names the entry for a reader; run.affectedTests reads every unit kept, each once, a name as its text and a filter a person wrote as {\"filter\": text}, and of an entry whose step ran every test of its legs, why which tests it selects is not known as {\"unknown\": text}, every one the record said kept for the run's whole life, so a step's filter that reads one runs every leg whole though the entry is removed since; given only beside filter or filterFrom changes or both"),
        new("noTests", "why the step runs no test where its filter reads no unit - or its item's changes reach no test, after the engine's own sentence of what they reached, or the run's items kept nothing - a template: its record says it as the step ends skipped; given only beside filter or a filterFrom other than named"),
        new("exclude", "tests it leaves out, by name"),
        new("labels", "labels it selects its tests by"),
        new("skipBuild", "skip the build and test what is there"),
        new(ShardSplit.ShardsKey, $"how many shards each of its legs' tests are split into, {ShardSplit.CountAllowed}, or {ShardSplit.Auto}, as many as the maxParallelProcesses the step counts against, each a process of its own beside the others: absent or 1, one process; a leg whose tests make fewer units runs one for each. The step takes as many of the run's maxParallelProcesses as it has shards, of those free as it starts and at least one, and its legs together run no more shards at once than it took; see 'dssharness help shards'") { Reading = KeyReading.Expression },
        new(ShardSplit.IsolatedKey, $"reserved, beside {ShardSplit.ShardsKey} alone, and refused whatever it says: it {ShardSplit.IsolatedUnsupported}"),
    ];

    /// <summary>The run step's <c>inputs</c> map, each given by what its template reads (<see cref="WorkflowValidator.AgentMadeInputs"/>).</summary>
    private static KeyDescription RunInputs => new(
        "inputs",
        "the values it hands its runner's inputs, each a template; one that reads what an agent may have produced - a step's output, the work item of a forEach over one or of the work-item group, a used workflow's input filled from one, the run's record of affected tests or its texts - is held as an agent's run_runner call's value is: given only to an input that declares a kind, never over a value the runner's .env or secrets supply, each path it names held to the places an agent's own call's are in the tree its legs run in - inside the tree is not enough. One that reads only text it writes, the run's inputs, params, name, standing and counts, its later filterFrom (run.laterFilterFrom) and the run facts is held as a person's --input is");

    /// <summary>The key a step that builds its legs takes - <c>build</c>, <c>test</c> and <c>run</c> - as their commands take <c>--keep-going</c>.</summary>
    private static KeyDescription KeepGoingKey => new("keepGoing", "its builds of its legs go on past the units that fail to build, as --keep-going has them, so each red leg's entry in the step's red names, in failedUnits, every unit its build failed - by source and step, with what its line said of them - and {run.red} says that line's words");

    /// <summary>The keys the fold family takes, shared by <c>fold</c> and <c>delete-agent</c>.</summary>
    private static IReadOnlyList<KeyDescription> FoldKeys =>
    [
        new("of", "the create-agent step whose agent the step works on, which it waits for through dependsOn") { Required = true },
        new("allow", "what it may carry, member for member the fold command's options") { Keys = AllowKeys },
        new("within", "the paths its fold may write or delete in the main tree, each read from its root as a reason step's writes are, against the run's start tree; a path outside them asks foldOutside, saying how to write what an entry meant where the reading from the root changed it, and the registries its rows change are never held to it") { Reading = KeyReading.ListOrExpression },
    ];

    /// <summary>What one <c>on</c> block takes.</summary>
    public static IReadOnlyList<KeyDescription> OnKeys =>
    [
        new("step", "the step whose ending raises this one") { Required = true },
        new("outcome", "the ending that raises it: failure, success or end") { Required = true },
        new("codes", "the exit codes a failure answers to; absent, every one"),
    ];

    /// <summary>What one <c>repeat</c> block takes.</summary>
    public static IReadOnlyList<KeyDescription> RepeatKeys =>
    [
        new("until", "the expression every iteration is followed by while it is false") { Required = true, Reading = KeyReading.Expression },
        new("maxIterations", "the most iterations, however until reads, from 1 to 20"),
        new("rounds", "the rounds in which every false until is followed, from 1 to 20; given with blocking, not with maxIterations"),
        new("blocking", "the expression that says, past the rounds, whether what is left must still be dealt with") { Reading = KeyReading.Expression },
        new("blockersLimitRounds", "further rounds past rounds while blocking holds, from 1 to 20 (absent, 3); false, none but the workflow's budget"),
        new("leftover", "where what the loop left is written") { Reading = KeyReading.Expression },
        new("decideAfter", "the step of each iteration the loop decides at: where its newest visit ends done, the loop's until, blocking and bound are read there and kept in the iteration's record, and what follows it in the iteration starts only where the loop goes on; where it ends any other way they are read at the iteration's end"),
    ];

    /// <summary>What one <c>allow</c> block takes.</summary>
    public static IReadOnlyList<KeyDescription> AllowKeys =>
    [
        new("settled", "paths reconciled by hand: written out only, a person's answer"),
        new("new", "the new rows named, of those the agent filed") { Reading = KeyReading.ListOrExpression },
        new("acceptLost", "cells whose stored text the fold would not keep, '<id>:<cell>': written out only, a person's answer"),
        new("merge", "paths both trees changed whose clean three-way merge it takes") { Reading = KeyReading.ListOrExpression },
        new("acceptOver", "cells both the agent and the registries changed since the last fold, '<id>:<cell>': written out only, a person's answer"),
    ];

    /// <summary>What one <c>preAnswer</c> entry takes.</summary>
    public static IReadOnlyList<KeyDescription> PreAnswerKeys =>
    [
        new("when", "the expression that says whether this answer is the person's") { Required = true, Reading = KeyReading.Expression },
        new("answer", "the answer it gives") { Required = true },
        new("text", "a text the answer carries, where the question's option takes one"),
        new("quote", "words looked for in the run's input before the answer counts") { Keys = QuoteKeys },
    ];

    /// <summary>What one <c>quote</c> block takes.</summary>
    public static IReadOnlyList<KeyDescription> QuoteKeys =>
    [
        new("text", "an expression yielding the words to look for") { Required = true, Reading = KeyReading.Expression },
        new("input", "the input to look in, one the workflow declares") { Required = true },
    ];

    /// <summary>
    /// What an <c>orient</c> step answers: the run's branch and the one its pull request goes to, the commit it started
    /// on, and what the repository has - a remote and whether it is on a forge, legs, what each is for and how each tests, those whose tests
    /// the workflow runs in shards and nothing says how to split, anchors and how the run's agents change them, CI, mutation arms - with what is dirty, which
    /// agents are open and what is in flight.
    /// </summary>
    private static string OrientOutput => ObjectOf(
        ("branch", Text),
        ("baseBranch", TextOrNull),
        ("startCommit", Text),
        ("hasRemote", Flag),
        ("onForge", Flag),
        ("hasLegs", Flag),
        ("legCount", WholeNumber),
        ("anchors", Flag),
        ("issueTools", Text),
        ("ciConfigured", Flag),
        ("hasMutations", Flag),
        ("legs", ListOf(ObjectOf(("name", Text), ("os", Text), ("processor", Text), ("config", Text), ("sanitizer", TextOrNull), ("project", TextOrNull), ("toolchain", Text)))),
        ("tests", ListOf(ObjectOf(("name", Text), ("program", Text), ("filterArg", TextOrNull), ("exclude", ListOf(Text)), ("remoteExcludes", ListOf(Text))))),
        ("unsharded", ListOf(ObjectOf(("leg", Text), ("legs", ListOf(Text)), ("program", Text), ("shards", WholeNumber)))),
        ("dirtyPaths", ListOf(Text)),
        ("openAgents", UntypedList),
        ("inFlight", UntypedList),
        ("itemSizes", ListOf(Text)));

    /// <summary>
    /// What a step that runs legs answers - <c>build</c>, <c>test</c>, <c>run</c>, <c>shard-form</c> and, naming each red
    /// entry's <paramref name="arms"/>, <c>check-mutations</c>: whether it passed, the command's exit code, each leg's verdict,
    /// the red legs alone with the digest of the phase that did not pass - where one was read - and the phase's
    /// last lines as the tail, empty where the digest holds a typed error or failure and the phase's log is one read away, the
    /// lines no parser held rows of its root then - the whole log alone as the tail, no digest, where the digest
    /// was read from it alone and it costs a model less - beside a digest, the id a conversation handed the entry reads each
    /// item of it by (<c>read</c>) - and the log the phase wrote where this machine holds it,
    /// whose lines the digest's ranges number, and where the run's records are; and, only of a red leg whose tests ran in
    /// shards, each shard that did not pass, and its whole command where they did and were not shown to run what it does.
    /// A test step's, which <paramref name="proved"/> its red legs, says of each red entry each red test with its verdict, its
    /// owner, why, whether it is red only in the combined code, each work item that selected it with how it came out in its
    /// own run, and how the run's red results say it, and why the leg's run may have failed beyond the tests it named, where
    /// it may; how many red tests each verdict holds, with where the proof is kept; and the older failures that block its work item,
    /// each with the work items whose folded changes broke it, and whether they are all that fails it (<see cref="RedProof.Tell"/>).
    /// </summary>
    private static string LegsOutput(bool arms, bool proved = false) => ObjectOf(
        [
            ("passed", Flag),
            ("exitCode", WholeNumber),
            ("verdicts", ListOf(ObjectOf(("leg", Text), ("verdict", Text)))),
            ("red", ListOf(ObjectOf(
            [
                ("leg", Text), ("verdict", Text), ("phase", TextOrNull), ("detail", Text), ("tail", ListOf(Text)), ("digest", DigestOutput), ("read", Text), ("log", TextOrNull),
                .. arms ? new[] { ("arm", TextOrNull) } : [("failedUnits", FailedUnitsOutput), ("shards", ShardsOutput), (LegWhole.Name, WholeOutput)],
                .. proved ? new[] { ("beyond", TextOrNull), ("olderTests", WholeNumber), ("tests", ProvedTestsOutput) } : [],
            ]))),
            ("runDirectory", TextOrNull),
            ("isolation", IsolationOutput),
            .. proved ? new[] { (FlowOlderFailure.Member, ListOf(ObjectOf(("title", Text), ("where", Text), ("description", Text), ("evidence", Text), ("brokenBy", ListOf(Text)), ("test", TextOrNull), ("legs", ListOf(Text))))), (FlowOlderFailure.Only, Flag), ("proof", ObjectOrNullOf([.. FlowProofVerdicts.All.Select(verdict => (verdict, WholeNumber)), ("record", Text)])) } : [],

            // A sweep's alone: what it says where its arms named none and nothing was swept, and the copy of a commit
            // it ran on, with what of it could not be taken away.
            .. arms ? new[] { ("swept", Text), ("copy", ObjectOrNullOf(("path", Text), ("left", TextOrNull))) } : [],
        ]);

    /// <summary>
    /// What a red entry's digest holds, as a model reads it - its root: the counts by severity and outcome over the whole
    /// output, the first problem said whole - the declaration enclosing its place where the tree's graph holds one (<c>symbol</c>), its
    /// stack rendered to its frames in the tree with its causes under it, its log range one read away, named by its item's id - and one short row for every other item the digest holds, none left out: its id, its kind, its one
    /// line, the place of its level 0 where a failure names no file, and its log range (<see cref="Results.ResultDigest.ItemIds"/>);
    /// each fact once, in one member - a row's line saying no
    /// kind again, the first problem's message its own member -
    /// and a member that says nothing - a count of none, an empty list, a null - left out. Null where the phase's output was
    /// never digested.
    /// </summary>
    private static string DigestOutput => ObjectOrNullOf(
        ("errors", WholeNumber),
        ("warnings", WholeNumber),
        ("notes", WholeNumber),
        ("failed", WholeNumber),
        ("errored", WholeNumber),
        ("timedOut", WholeNumber),
        ("crashed", WholeNumber),
        ("older", WholeNumber),
        ("first", ObjectOrNullOf(("item", Text), ("kind", Text), ("tool", TextOrNull), ("framework", TextOrNull), ("id", TextOrNull), ("outcome", TextOrNull), ("code", TextOrNull), ("severity", TextOrNull), ("file", TextOrNull), ("line", WholeNumberOrNull), ("column", WholeNumberOrNull), ("symbol", TextOrNull), ("count", WholeNumber), ("log", WholeNumbersOrNull), ("stack", ListOf(Text)), ("message", Text))),
        ("items", ListOf(ObjectOf(("id", Text), ("kind", Text), ("said", Text), ("at", Text), ("log", WholeNumbersOrNull)))));

    /// <summary>
    /// What a step that runs the agents' work answers of the operating system's isolation it ran under: the mode, and the
    /// mechanism and its version, what it leaves reached and what its anchors cost, or why none, and what of the Windows
    /// machine's hidden files could be read all the same (<see cref="Agents.Isolation.AgentIsolationRecord.ToOutput"/>) - each
    /// key left out where it holds nothing.
    /// </summary>
    private static string IsolationOutput => ObjectOf(("mode", Text), ("mechanism", Text), ("version", Text), ("leaves", Text), ("anchorCost", Text), ("none", Text), ("readable", ListOf(Text)));

    /// <summary>What a fold and a deletion answer: the paths written and deleted, the registries changed, the ids of the rows applied, and the lines the agent's own change added and took out, a line only moved counting for none - null where a side of it could not be read.</summary>
    private static string FoldOutput => ObjectOf(("written", ListOf(Text)), ("deleted", ListOf(Text)), ("registries", ListOf(Text)), ("rows", ListOf(Text)), ("lines", ObjectOrNullOf(("added", WholeNumber), ("removed", WholeNumber))));

    /// <summary>
    /// What a sync of the codebase graph answers: the graph's directory, the view it synced and the commit and dirtiness
    /// of its tree, how many files it keeps, read, reused and removed, the nodes and edges, the edges of each kind, each
    /// implementation's part, every file it holds no declaration of with its state and why, what its
    /// sync did whole though it was told its change, with why - none of a step's, whose sync lists the whole tree and is told no change -
    /// and how long it took.
    /// </summary>
    private static string GraphifyOutput => ObjectOf(
        ("graph", Text),
        ("view", Text),
        ("commit", TextOrNull),
        ("dirty", Flag),
        ("files", WholeNumber),
        ("extracted", WholeNumber),
        ("reused", WholeNumber),
        ("removed", WholeNumber),
        ("nodes", WholeNumber),
        ("edges", WholeNumber),
        ("edgeKinds", ListOf(ObjectOf(("kind", Text), ("count", WholeNumber)))),
        ("languages", ListOf(ObjectOf(("language", Text), ("files", WholeNumber), ("nodes", WholeNumber)))),
        ("skipped", ListOf(ObjectOf(("path", Text), ("state", Text), ("why", TextOrNull)))),
        ("notes", ListOf(Text)),
        ("seconds", Number));

    /// <summary>What an anchor check answers: whether it passed, and each finding as a line the check prints.</summary>
    private static string AnchorOutput => ObjectOf(("passed", Flag), ("findings", ListOf(Text)));

    /// <summary>
    /// What a class-closure check answers: whether every class of the item is closed by its record, each problem as a
    /// line, the hotspots among its homes, each home's touches, what the record's searches could not tell, and the record it judged, as it read it - what the run's
    /// words and its report gather of the item (<see cref="FlowClosureRecords"/>).
    /// </summary>
    private static string ClassClosureOutput => ObjectOf(
        ("passed", Flag),
        ("problems", ListOf(Text)),
        ("hotspots", ListOf(ObjectOf(("class", Text), ("path", Text), ("touches", WholeNumber)))),
        ("touches", ListOf(ObjectOf(("class", Text), ("path", Text), ("byOthers", WholeNumber), ("all", WholeNumber)))),
        ("untold", ListOf(Text)),
        ("testsChanged", ListOf(Text)),
        ("record", UntypedList));

    /// <summary>
    /// What routing the review's findings answers: the send-backs - every introduced finding as the review gave it, and one
    /// whole class a first reopening, named by its own member - the classes reopened twice or more, whose send-back asks for
    /// a home audit, and how many rounds reopened each class. <c>rework</c> is a list nothing types: its introduced
    /// findings hold whatever members the repository's review schema gives a finding, which a closed shape here could not
    /// name; a send-back among them is told apart by <see cref="FindingRoutes.SendBackMember"/>.
    /// </summary>
    private static string RouteOutput => ObjectOf(
        ("rework", UntypedList),
        ("homeAudit", ListOf(SendBackOutput)),
        ("reopened", ListOf(ObjectOf((FindingRoutes.ClassMember, Text), (FindingRoutes.RoundsMember, WholeNumber)))));

    /// <summary>
    /// What telling a round of a review what it reads answers: whether it is the first, the commit it was told at, the aspects
    /// it needs, what each of those is asked, why each other is not, each change nothing tells the aspect of, and the commit
    /// each aspect last read.
    /// </summary>
    private static string ReviewDeltaOutput => ObjectOf(
        ("first", Flag),
        ("commit", Text),
        ("aspects", ListOf(Text)),
        ("asks", ListOf(ObjectOf(("aspect", Text), ("why", ListOf(Text)), ("since", TextOrNull), ("findings", UntypedList)))),
        ("left", ListOf(ObjectOf(("aspect", Text), ("why", Text)))),
        ("untold", ListOf(Text)),
        ("read", ListOf(ObjectOf(("aspect", Text), ("commit", Text)))));

    /// <summary>One class sent back by the route: the class, how many rounds reopened it, the worst severity of its findings, and its findings.</summary>
    private static string SendBackOutput => ObjectOf((FindingRoutes.SendBackMember, Text), (FindingRoutes.RoundsMember, WholeNumber), ("severity", Text), ("findings", UntypedList));

    /// <summary>How many touches of a home by other work require a home audit, where a workflow says nothing.</summary>
    public const int DefaultTouches = 1;

    /// <summary>How many touches name a home a hotspot, where a workflow says nothing.</summary>
    public const int DefaultHotspot = 5;

    /// <summary>What a wait for the checks answers: whether they passed, the commit, each check, the red ones with their logs and, beside a digest, the id a conversation handed the entry reads its items by, and those still pending or unsettled.</summary>
    private static string CiWaitOutput => ObjectOf(
        ("passed", Flag),
        ("commit", Text),
        ("checks", ListOf(ObjectOf(("name", Text), ("state", Text), ("conclusion", TextOrNull), ("url", Text)))),
        ("red", ListOf(ObjectOf(("name", Text), ("job", TextOrNull), ("workflow", TextOrNull), ("step", TextOrNull), ("leg", TextOrNull), ("overran", Flag), ("url", Text), ("failing", ListOf(Text)), ("log", TextOrNull), ("lines", WholeNumberOrNull), ("digest", DigestOutput), ("read", Text), ("conclusion", TextOrNull), ("description", TextOrNull), ("unread", TextOrNull)))),
        ("pending", UntypedList),
        ("unsettled", UntypedList));

    /// <summary>A schema of a text.</summary>
    private static string Text => """{"type":"string"}""";

    /// <summary>A schema of a text, or null where there is none.</summary>
    private static string TextOrNull => """{"type":["string","null"]}""";

    /// <summary>A schema of a boolean.</summary>
    private static string Flag => """{"type":"boolean"}""";

    /// <summary>A schema of a whole number.</summary>
    private static string WholeNumber => """{"type":"integer"}""";

    /// <summary>A schema of a whole number, or null.</summary>
    private static string WholeNumberOrNull => """{"type":["integer","null"]}""";

    /// <summary>A list of whole numbers, or null where there is none.</summary>
    private static string WholeNumbersOrNull => """{"type":["array","null"],"items":{"type":"integer"}}""";

    /// <summary>A schema of a number, whole or not.</summary>
    private static string Number => """{"type":"number"}""";

    /// <summary>A schema of a list whose items nothing types.</summary>
    private static string UntypedList => """{"type":"array"}""";

    /// <summary>A schema of a list whose items are each <paramref name="items"/>.</summary>
    private static string ListOf(string items) => $$"""{"type":"array","items":{{items}}}""";

    /// <summary>
    /// What a red leg's entry carries of each shard of its tests that did not pass: which it is, its verdict and why, every
    /// unit it was dealt and did not report whole, every test it reported and was not dealt, with the shard that was, and
    /// its log where this machine holds it.
    /// </summary>
    private static string ShardsOutput
        => ListOf(ObjectOf(("shard", Text), ("verdict", Text), ("detail", Text), ("unreported", ListOf(Text)), ("undealt", ListOf(Text)), ("log", TextOrNull)));

    /// <summary>
    /// What a red leg's entry carries of its whole command where its shards passed and were not shown to run what that
    /// does: its verdict and why, every test it reported that they did not, every one they reported that it did not, and
    /// its log where this machine holds it.
    /// </summary>
    private static string WholeOutput
        => ObjectOf(("verdict", Text), ("detail", TextOrNull), ("missed", ListOf(Text)), ("added", ListOf(Text)), ("log", TextOrNull));

    /// <summary>
    /// What a red leg's entry carries of the units its build failed (<see cref="Build.FailedUnitsDocument"/>), or null where
    /// its own tool failed no build of it: each member as the ledger's <c>--json</c> says it, left out where it holds nothing.
    /// </summary>
    private static string FailedUnitsOutput => ObjectOrNullOf(
        ("tool", Text),
        ("count", WholeNumber),
        ("units", ListOf(ObjectOf(("source", Text), ("step", Text)))),
        ("unread", Text),
        ("keptGoing", Flag),
        ("stopsAtFirst", Flag),
        ("stepsRun", WholeNumber),
        ("stepsPlanned", WholeNumber),
        ("unattributed", WholeNumber),
        ("said", Text));

    /// <summary>
    /// What a test step's red entry says of each red test its proof judged (<see cref="RedProof.Tell"/>): the test, its
    /// unit, verdict, owner and why, whether it is red only in the combined code, whether it is an older failure that blocks the step's work item, what failed, by the words an older failure is known by, with
    /// what a build showed in its place without the item's changes, the older problem it is of, by its title and place (<see cref="OlderReds"/>), null for none, each work item that selected it with what
    /// selected it and how it came out in its own run - and why that is not known, where it is not - and what the run's red
    /// results say of it.
    /// </summary>
    private static string ProvedTestsOutput => ListOf(ObjectOf(
        ("test", Text),
        ("unit", TextOrNull),
        ("verdict", Text),
        ("owner", TextOrNull),
        ("why", Text),
        ("combinedOnly", Flag),
        ("blocks", Flag),
        ("failure", ObjectOf(("title", Text), ("where", Text), ("insteadOf", TextOrNull))),
        (OlderReds.CauseMember, ObjectOrNullOf(("title", Text), ("where", Text))),
        ("selectedBy", ListOf(ObjectOf(("item", Text), ("name", Text), ("source", Text), ("path", ListOf(Text)), ("came", TextOrNull), ("verdict", TextOrNull), ("why", TextOrNull)))),
        ("said", Text)));

    /// <summary>A schema of an object holding exactly <paramref name="properties"/>, each named and none other, as the subset closes every object.</summary>
    private static string ObjectOf(params (string Name, string Schema)[] properties) => Closed("\"object\"", properties);

    /// <summary>A schema of what <see cref="ObjectOf"/> says of <paramref name="properties"/>, or null.</summary>
    private static string ObjectOrNullOf(params (string Name, string Schema)[] properties) => Closed("""["object","null"]""", properties);

    /// <summary>A schema of a closed object of the <paramref name="type"/> given, holding exactly <paramref name="properties"/>.</summary>
    private static string Closed(string type, (string Name, string Schema)[] properties)
        => $$$"""{"type":{{{type}}},"additionalProperties":false,"properties":{{{{string.Join(",", properties.Select(property => $"\"{property.Name}\":{property.Schema}"))}}}}}""";

    /// <summary>What one answer of an <c>answers</c> map takes.</summary>
    public static IReadOnlyList<KeyDescription> AnswerKeys =>
    [
        new("answer", "the answer, spelled as the question's options spell it") { Required = true },
        new("times", $"how often {string.Join(", ", WorkflowValidator.GoesOn.SkipLast(1))} or {WorkflowValidator.GoesOn[^1]} is given at one bound, from 1 to 20, before the question is asked of a person - or answered then; a handler's is counted over all its visits, whatever instance of its source asks"),
        new("while", $"{StepProgress.Word}, on contextLimit answered compact, in the place of times: the conversation is compacted as long as the last one came further than those before it - its tree is one none of them began on, or it read lines of a file or a symbol none before it had - and the first that did not is asked of a person, or answered then"),
        new("then", "the answer given once times are spent, or the work comes no further, one that ends the matter: accept, allow, merge, no, skip, fail or abort"),
    ];
}
