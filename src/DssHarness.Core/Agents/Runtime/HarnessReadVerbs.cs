using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Anchors;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>What a member of a verb <c>harness_read</c> serves is, as JSON and on the verb's command line.</summary>
public enum HarnessReadKind
{
    /// <summary>A flag: true gives the option, false leaves it out.</summary>
    Flag,

    /// <summary>One text.</summary>
    Text,

    /// <summary>A list of texts, each given as the option's own value.</summary>
    Texts,

    /// <summary>A whole number, as its option holds one.</summary>
    Number,

    /// <summary>
    /// A commit the verb hands git - its option's or argument's help name is <see cref="GitRefName.CommitHelpName"/> -
    /// named as an agent names every commit (<see cref="AgentCommit"/>) and resolved by the harness to its id before the
    /// verb runs: the id alone is on the verb's command line, no word of git's revision grammar.
    /// </summary>
    Commit,
}

/// <summary>
/// One member of a verb <c>harness_read</c> serves: one of the verb's options, named as the option without its dashes in
/// snake_case, or its argument, named as the argument is.
/// </summary>
/// <param name="Name">The member's name.</param>
/// <param name="Kind">What it is, as JSON and on the command line.</param>
/// <param name="Option">The option it gives, as the verb spells it; null for the verb's argument.</param>
/// <param name="Needed">Whether the verb needs it.</param>
/// <param name="Says">What it says, for the model.</param>
/// <param name="Choices">The values a text of it is one of, which the schema lists; null where it is no choice.</param>
/// <param name="Rule">
/// Why a text of it names nothing it may name, by the rule of what it names, held by that thing's own owner - a run's
/// name, a step instance's id, an anchor's id, a leg's or a workflow's name - whose listing gives the names; null where it
/// is a choice.
/// </param>
public sealed record HarnessReadMember(string Name, HarnessReadKind Kind, string? Option, bool Needed, string Says, IReadOnlyList<string>? Choices = null, Func<string, string?>? Rule = null)
{
    /// <summary>What it is, as JSON and on the command line; fixed where it is made, so a least stays a whole number's.</summary>
    public HarnessReadKind Kind { get; } = Kind;

    /// <summary>
    /// The least a whole number of it may be, as the verb's own rule of it says - its schema's <c>minimum</c>, the most an
    /// int holds its <c>maximum</c>; null for no least but an int's. Only a whole number has one: it is set by
    /// <see cref="WholeNumber"/> alone, which makes a <see cref="HarnessReadKind.Number"/>, so a least on any other kind
    /// cannot be built.
    /// </summary>
    public int? Least { get; private init; }

    /// <summary>A whole number no less than <paramref name="least"/>.</summary>
    /// <param name="name">The member's name.</param>
    /// <param name="option">The option it gives, as the verb spells it; null for the verb's argument.</param>
    /// <param name="needed">Whether the verb needs it.</param>
    /// <param name="says">What it says, for the model.</param>
    /// <param name="least">The least it may be, as the verb's own rule of it says.</param>
    public static HarnessReadMember WholeNumber(string name, string? option, bool needed, string says, int least)
        => new(name, HarnessReadKind.Number, option, needed, says) { Least = least };
}

/// <summary>What a verb <c>harness_read</c> serves answers an agent in.</summary>
public enum HarnessReadForm
{
    /// <summary>Its text: it has no document.</summary>
    Text,

    /// <summary>Its JSON document (<c>--json</c>), given always.</summary>
    Document,

    /// <summary>
    /// Its text, or its JSON document where the call's <c>json</c> asks it: a verb whose text says what an agent
    /// looks for in a small part of the room. What the document holds beyond it - the paths and times of each record, every step of
    /// a plan, a plan update's own words - the member itself names, so an agent that needs it knows where it is.
    /// </summary>
    Either,
}

/// <summary>A verb <c>harness_read</c> serves, with what it answers in and the members it takes.</summary>
/// <param name="Name">The verb, as the tool's command line names it.</param>
/// <param name="Form">What it answers in.</param>
/// <param name="Members">The members it takes, each one of its options or its argument.</param>
/// <param name="Withheld">Each option of the verb's that is not given, with why.</param>
public sealed record HarnessReadVerb(string Name, HarnessReadForm Form, IReadOnlyList<HarnessReadMember> Members, IReadOnlyList<(string Option, string Why)> Withheld)
{
    /// <summary>Whether <paramref name="input"/>, a call of it with no problem, is answered in its JSON document.</summary>
    /// <param name="input">The call's input.</param>
    public bool InDocument(JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return Form == HarnessReadForm.Document || (Form == HarnessReadForm.Either && input[HarnessReadVerbs.JsonMember]?.GetValue<bool>() == true);
    }
}

/// <summary>
/// <c>harness_read</c>'s one table: this tool's own verbs that read local state alone, each with the members it takes -
/// written from each command's own options, a test holding the two equal - and every other verb of the tool's with why it
/// is not served. The runtime runs a served verb as a child of this tool, with <c>--json</c> where the verb answers in a
/// document (<see cref="AgentToolRuntime"/>).
/// </summary>
public static class HarnessReadVerbs
{
    /// <summary>The member that asks a verb with both forms (<see cref="HarnessReadForm.Either"/>) for its JSON document.</summary>
    public const string JsonMember = "json";

    /// <summary>Why the verbs that write the tree are left out.</summary>
    private const string WritesTheTree = "it writes the tree, which the file tools do";

    /// <summary>Why a verb that reads a credential slot or writes this tool's own state is left out.</summary>
    private const string SlotOrState = "it reads a credential slot or writes this tool's own state or install, which a person runs";

    /// <summary>Every verb served, in the order the tool says them, each with what it answers in and the members it takes.</summary>
    public static IReadOnlyList<HarnessReadVerb> Served { get; } =
    [
        new(QueueReports.CommandName, HarnessReadForm.Document, [], []),
        new(
            FlowService.ReadReportCommand,
            HarnessReadForm.Document,
            [
                Argument("orchestrator", HarnessReadKind.Text, needed: true, "the run whose report is read, by its name as list-orchestrator lists it", rule: OrchestrationRules.NameProblem),
                Option("--steps", HarnessReadKind.Texts, "the step instances whose rows alone the steps table keeps, by their spellings as list-orchestrator's steps lists them", rule: FlowInstanceId.Problem),
                Option("--by", HarnessReadKind.Text, "what the totals' dollars are grouped by", choices: FlowRunReport.Groupings),
                WholeOption("--top", "how many of the slowest, the most expensive and the most retried steps the signals name", FlowReportThresholds.LeastTop),
            ],
            [("--markdown", "it is a person's form of the report, and the verb answers in its JSON document")]),
        new(
            OrchestratorStateService.CommandName,
            HarnessReadForm.Either,
            [
                Argument("orchestrator", HarnessReadKind.Text, needed: true, "the run whose state is read, by its name as list-orchestrator lists it", rule: OrchestrationRules.NameProblem),
                Option("--steps", HarnessReadKind.Texts, "the step instances told, ended ones among them, by their spellings as list-orchestrator's steps lists them; each that runs or waits where it is left out; with raw events, those whose events alone are given; with a step's own record raw, the one step whose it is", rule: FlowInstanceId.Problem),
                Option("--all", HarnessReadKind.Flag, "every step instance, whatever its state"),
                Option("--raw", HarnessReadKind.Text, $"a record as it is written, in place of the state: the run's status, plan, steps or events, or one step's own; one of {string.Join(", ", OrchestratorStateService.RawNames)}", choices: OrchestratorStateService.RawNames),
                Option("--from", HarnessReadKind.Text, $"with raw {string.Join(", ", OrchestratorStateService.RawLogs)}, where to read on from: the next an earlier reading of the same log answered; the log's start where it is left out", rule: CursorProblem),
                WholeOption("--lines", "with raw of a log, the most lines read, those of steps not asked for counted; every one there is where it is left out", 1),
                InJson("the plan step by step, those not begun among them, and of each step its directory, when it started and finished, and the file and length of what it keeps"),
            ],
            [
                ("--item", "it is a person's look at one work item, and reads the worktree of the agent that builds it; steps and raw tell what each of its steps did"),
                ("--transcript", "it is a person's form of the streams raw stream gives, a step at a time"),
                ("--follow", "it goes on until the work item ends, for a person who watches"),
                ("--diff", "it reads another agent's worktree, and the credential slot whose secrets it masks"),
            ]),
        new(
            Runs.RunStateService.CommandName,
            HarnessReadForm.Either,
            [
                Argument("run", HarnessReadKind.Text, needed: true, "the build, test, run or mutation sweep that is read, as it runs or after, by its id alone, which its first line names after the word run", rule: RunProblem),
                Option("--legs", HarnessReadKind.Texts, "the legs whose state, or whose tests chosen, alone are told", rule: Legs.LegSelection.NameProblem),
                Option("--raw", HarnessReadKind.Text, "a record as it was written, in place of the state: run, the run's own; log, the log of the phase named beside it; affected, the tests each leg chose for its changes, each with the changed member that brought it", choices: Runs.RunStateService.RawChoices),
                Option("--phase", HarnessReadKind.Text, "with raw log, the phase whose log is read, as <leg>/<phase>", rule: PhaseProblem),
                Option("--from", HarnessReadKind.Text, "with raw, where to read on from: the next an earlier reading of the same file answered; the file's start where it is left out", rule: CursorProblem),
                WholeOption("--lines", "with raw, the most lines read; every one there is where it is left out", 1),
                InJson("each phase's log, that of one that passed among them, the phase that runs a test running now, how many tests a phase said it would run, and with raw affected the unit that runs each test named"),
            ],
            [("--hosts", "it asks each declared host over ssh, with the person's own access")]),
        new(
            "read-anchor",
            HarnessReadForm.Document,
            [
                Argument("ids", HarnessReadKind.Texts, needed: true, "the anchor ids, matched exactly, as read-anchors lists them", rule: AnchorRowCell.IdProblem),
                Option("--pending", HarnessReadKind.Flag, "the pending registry alone"),
                Option("--done", HarnessReadKind.Flag, "the done registry alone"),
            ],
            []),
        new(
            "read-anchors",
            HarnessReadForm.Document,
            [
                Option("--pending", HarnessReadKind.Flag, "the pending registry alone"),
                Option("--done", HarnessReadKind.Flag, "the done registry alone"),
                Option("--band", HarnessReadKind.Texts, "these priorities alone", choices: AnchorPriority.Bands),
                Option("--open", HarnessReadKind.Flag, "the anchors not closed alone"),
                Option("--closed", HarnessReadKind.Flag, "the closed anchors alone"),
                Option("--lint", HarnessReadKind.Flag, "both registries checked in full instead of listed - malformed rows, misfiled anchors, duplicate ids - beside none of the listing's other members"),
            ],
            []),
        new(
            "check-anchor-balance",
            HarnessReadForm.Document,
            [Option("--base", HarnessReadKind.Commit, "the commit compared with, HEAD where it is left out; where it has moved on, the change is measured from where HEAD left it")],
            []),
        new(AnchorArmsService.CommandName, HarnessReadForm.Document, [Option("--legs", HarnessReadKind.Texts, "these legs or leg sets alone, as config.json declares them", rule: Legs.LegSelection.NameProblem)], []),
        new(
            "check-anchor-citations",
            HarnessReadForm.Document,
            [
                Option("--current-commit", HarnessReadKind.Flag, "the files as HEAD holds them, as where neither is given"),
                Option("--current-tree", HarnessReadKind.Flag, "the files on disk, those not committed among them"),
            ],
            [("--current-pr", "it reaches GitHub with the person's own credential")]),
        new(
            WorkflowValidationService.CommandName,
            HarnessReadForm.Document,
            [Argument("workflow", HarnessReadKind.Text, needed: false, "the workflow, as workflows in config.json declares it; every declared one where it is left out", rule: WorkflowName.Problem)],
            []),
        new(RootLitterService.CommandName, HarnessReadForm.Text, [], []),
        new(WorktreeService.ListCommand, HarnessReadForm.Document, [], [("--hosts", "it asks each declared host over ssh, with the person's own access")]),
        new(
            OrchestratorService.ListCommand,
            HarnessReadForm.Either,
            [
                Argument("orchestrator", HarnessReadKind.Text, needed: false, "the orchestrator, by its name; every one where it is left out", rule: OrchestrationRules.NameProblem),
                Option("--steps", HarnessReadKind.Flag, "for a run, each step instance with its state, its visit, its attempt, its agent and its own directory"),
                Option("--questions", HarnessReadKind.Flag, "for a run, every question it raised and what became of it"),
                InJson("when the run was made, its session, directory and log; of each agent its model, its times and the paths of its records; and of each plan update its takenAt, amendment, through, question, fromAnswer, toAnswer, text, idea, because, check, problems, step, then, told, notConcerned, notDelivered and disagreement, and each of its pieces that ended"),
            ],
            []),
        new(SideTaskService.ListCommand, HarnessReadForm.Document, [], []),
        new("verify-git", HarnessReadForm.Text, [], []),
        new("help", HarnessReadForm.Text, [Argument("topic", HarnessReadKind.Text, needed: false, "the topic; the overview where it is left out", choices: HelpTopicNames.All)], []),
    ];

    /// <summary>
    /// The tool's verbs that read no credential slot and write none of its own state, left out all the same, each with why.
    /// </summary>
    public static IReadOnlyList<(string Verb, string Why)> LeftOut { get; } =
    [
        ("write-anchor", WritesTheTree),
        ("set-anchor", WritesTheTree),
        ("fix-line-endings", WritesTheTree),
        (WorkflowExportService.CommandName, "it writes a file"),
        (CodebaseGraphQueryService.CommandName, "the graph tool answers it"),
        (CheckService.CommandName, "it asks a remote and GitHub with the person's own credential, for a run a person starts"),
        (FollowSubmodulesService.CommandName, "it commits and pushes, with the person's own credential"),
        ("check-ci-legs", "it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI"),
        (Ci.CiFailuresService.CommandName, "it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI"),
    ];

    /// <summary>
    /// This tool's verbs that read a credential slot or write the tool's own state or install, which a person runs and no
    /// agent, a side-task's as well as a step's: each would read what no agent may, or change what the tool runs by. None
    /// is served (<see cref="WhyNot"/>); every verb of the tool's is served, left out (<see cref="LeftOut"/>), one of these,
    /// or <c>run-side-task</c>, its tests holding the lists to the tool's own commands. Each is the command's own name, as
    /// the service that serves it declares it.
    /// </summary>
    public static IReadOnlyList<string> SlotOrStateVerbs { get; } =
    [
        Commands.InitService.CommandName, Worktrees.WorktreeService.CreateCommand, Worktrees.WorktreeService.DeleteCommand,
        OrchestratorService.CreateCommand, OrchestratorService.DeleteCommand, AgentProvidersService.ListCommand,
        FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand, FlowService.AmendCommand, FlowService.NoteCommand,
        FlowService.PauseCommand, FlowService.StopCommand, FlowService.AskStatusCommand, FlowService.AskCommand,
        FlowService.AnalyzeReportCommand,
        AgentService.CreateCommand, AgentService.SeedCommand, AgentService.RefreshCommand, AgentService.RebaseCommand,
        AgentService.FoldCommand, AgentService.DeleteCommand, Legs.LegsService.CommandName, Tools.ToolProvisionService.CommandName, Packages.PackageLook.CommandName,
        Hosts.ToolUpdateService.CommandName, Sync.SyncService.CommandName, Build.BuildService.CommandName, Testing.TestService.CommandName,
        Runners.RunnerRunService.CommandName, Mutations.MutationService.CommandName, Mutations.AffectedProof.CommandName, Runs.RunStopService.CommandName,
        Runs.CleanService.CommandName, Space.FreeDiskService.CommandName, Hosts.HostExecService.CommandName, SetUps.SetUpService.UpCommand, SetUps.SetUpService.DownCommand,
        Hosts.HostAgentProtocol.CommandName, Sync.SyncServe.CommandName, HoldAwakeService.CommandName, Hosts.HostAgentProtocol.KeeperCommandName,
        Processes.ContainExec.CommandName,
        Processes.MxcProcessContainer.CommandName, Codebase.CodeGraphReadingChildren.CommandName, WorkflowCacheService.CommandName,
    ];

    /// <summary>
    /// Why <paramref name="verb"/> is not served: its reason among <see cref="LeftOut"/>, or that it reads a slot or writes
    /// the tool's state (<see cref="SlotOrStateVerbs"/>), or that no agent starts a side-task; null for a
    /// verb served, or one the tool lacks.
    /// </summary>
    /// <param name="verb">A verb, as the tool's command line names it.</param>
    public static string? WhyNot(string verb)
    {
        ArgumentNullException.ThrowIfNull(verb);

        if (LeftOut.FirstOrDefault(left => left.Verb == verb) is { Why: { } why })
        {
            return why;
        }

        return verb == SideTaskService.RunCommand ? SideTaskService.NoAgentStartsOne
            : SlotOrStateVerbs.Contains(verb, StringComparer.Ordinal) ? SlotOrState
            : null;
    }

    /// <summary>What the model is told the tool does: every verb served, with its members, and what is left out, with why.</summary>
    public static string Description { get; } =
        "Runs one of this harness's own verbs that read local state alone, as a child of the harness in your working directory, and answers with what the verb answers: "
        + $"its JSON document ({Named(HarnessReadForm.Text)} answer in text; {Named(HarnessReadForm.Either)} in text too, and with {JsonMember} in their document, many times as long), a verb that exits other than 0 answered as a failed call with its exit and what it answered. "
        + "verb is the verb; every other member is one of the verb's options, named without its dashes in snake_case, or its argument: "
        + string.Join("; ", Served.Select(verb => verb.Members.Count == 0
            ? verb.Name
            : $"{verb.Name} - {string.Join(", ", verb.Members.Select(member => member.Needed ? $"{member.Name} (needed)" : member.Name))}"))
        + ". Each value reaches the verb as one word with its option (--opt=value), its argument after --, so the verb reads no value as an option; "
        + "a choice is one of those its member lists, and a name is held to the rule of what it names, given as the verb that lists those names gives it. "
        + string.Join(", ", Served.SelectMany(verb => verb.Members.Where(member => member.Kind == HarnessReadKind.Commit).Select(member => $"{verb.Name}'s {member.Name}")))
        + $" names a commit, {AgentCommit.Named}: the harness resolves it to its id before the verb runs, and no member takes git's revision grammar. "
        + "Left out: "
        + ReportText.Clauses([
            string.Join("; ", LeftOut.Select(left => $"{left.Verb}, for {left.Why}"))
                + "; "
                + string.Join("; ", Served.SelectMany(verb => verb.Withheld.Select(withheld => $"{verb.Name}'s {Snake(withheld.Option)}, for {withheld.Why}")))
                + $"; {SideTaskService.RunCommand}, for {SideTaskService.NoAgentStartsOne}",
            "every verb that reads a credential slot or writes this tool's own state or install, which a person runs"])
        + ". "
        + AgentTools.PagedAnswer;

    /// <summary>
    /// The schema of its input: <c>verb</c> one of the served, and every member any of them takes, optional, typed as its
    /// verbs take it - a member two verbs take as two kinds is either - nothing else taken.
    /// </summary>
    public static string Schema { get; } = SchemaOf();

    /// <summary>
    /// Why <paramref name="input"/>, which may not yet hold to the schema, is refused before the schema reads it, in the
    /// tool's own words: its verb one of the tool's that is not served, a member named as an option of the verb's that is
    /// not given - each with why - or a member the served verb does not take, named with those it takes, which the schema,
    /// every verb's members in one, would read as another verb's (<see cref="NotTaken"/>); null where it is none.
    /// </summary>
    /// <param name="input">The call's input, as it was read.</param>
    public static string? Refusal(JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input["verb"] is not JsonValue named || !named.TryGetValue<string>(out var name))
        {
            return null;
        }

        if (Served.FirstOrDefault(verb => verb.Name == name) is not { } served)
        {
            return WhyNot(name) is { } why
                ? $"'{name}' is not served: {why}; it serves {string.Join(", ", Served.Select(verb => verb.Name))}"
                : null;
        }

        return served.Withheld.FirstOrDefault(withheld => input.ContainsKey(Snake(withheld.Option))) is { Option: { } option, Why: { } given }
            ? $"{name}'s {Snake(option)} is not given: {given}"
            : NotTaken(served, input);
    }

    /// <summary>
    /// Why <paramref name="input"/> is no call of <paramref name="verb"/> by its first member the verb does not take, named
    /// with the members it takes; null where it takes each. The one rule of a verb's own members, read before the schema
    /// (<see cref="Refusal"/>) and by <see cref="Problem"/> alike.
    /// </summary>
    private static string? NotTaken(HarnessReadVerb verb, JsonObject input)
        => input.Select(each => each.Key).FirstOrDefault(name => name != "verb" && verb.Members.All(member => member.Name != name)) is { } other
            ? $"{verb.Name} does not take {other}: it {Takes(verb)}"
            : null;

    /// <summary>The members <paramref name="verb"/> takes, said.</summary>
    private static string Takes(HarnessReadVerb verb)
        => verb.Members.Count == 0 ? "takes no other member" : $"takes {string.Join(", ", verb.Members.Select(member => member.Name))}";

    /// <summary>
    /// Why <paramref name="input"/>, held to the schema, is no call of <paramref name="verb"/>: a member it does not take,
    /// or takes as another kind, a needed one left out, a list given empty, a text that is empty or holds a control
    /// character, a choice none of its member's, or a name its own rule refuses (<see cref="HarnessReadMember.Rule"/>) -
    /// each named with the members it takes, or a whole number below this verb's own least; null where it is one. A
    /// number's bounds are the schema's, which holds the call first, a name two verbs take as a number to the lesser of
    /// their leasts, and each verb to its own here (<see cref="HarnessReadMember.Least"/>). A text that begins
    /// with <c>-</c> or <c>@</c> is that text: <see cref="Line"/> gives no value where the verb reads an option, and the
    /// tool's parser reads no file of words.
    /// </summary>
    /// <param name="verb">The verb served the call names.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    public static string? Problem(HarnessReadVerb verb, JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(verb);
        ArgumentNullException.ThrowIfNull(input);

        if (NotTaken(verb, input) is { } other)
        {
            return other;
        }

        foreach (var (name, node) in input)
        {
            if (name != "verb" && ValueProblem(verb.Members.First(member => member.Name == name), node!) is { } wrong)
            {
                return $"{verb.Name}'s {wrong}";
            }
        }

        return verb.Members.FirstOrDefault(member => member.Needed && !input.ContainsKey(member.Name)) is { } missing
            ? $"{verb.Name} needs {missing.Name}: it {Takes(verb)}"
            : null;
    }

    /// <summary>
    /// The command line <paramref name="input"/> runs <paramref name="verb"/> with, after the program: the verb; each
    /// option given, a flag by itself and every other one word with its value (<see cref="Hosts.ToolCommandLine.Valued"/>) -
    /// a commit's the id the harness resolved it to; <c>--json</c> where the verb answers in its document always; then, after
    /// <c>--</c>, its argument. So no value is read as an option, whatever it begins with.
    /// </summary>
    /// <param name="verb">The verb served the call names.</param>
    /// <param name="input">The call's input, with no <see cref="Problem"/>.</param>
    /// <param name="commits">The id each commit's member given resolved to (<see cref="AgentCommit.ResolveAsync"/>), by the member's name.</param>
    public static IReadOnlyList<string> Line(HarnessReadVerb verb, JsonObject input, IReadOnlyDictionary<string, string> commits)
    {
        ArgumentNullException.ThrowIfNull(verb);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(commits);

        var line = new List<string> { verb.Name };

        foreach (var member in verb.Members.Where(member => member.Option is not null && input.ContainsKey(member.Name)))
        {
            var node = input[member.Name]!;

            switch (member.Kind)
            {
                case HarnessReadKind.Flag when node.GetValue<bool>():
                    line.Add(member.Option!);
                    break;
                case HarnessReadKind.Text:
                    line.AddRange(Hosts.ToolCommandLine.Valued(member.Option!, node.GetValue<string>()));
                    break;
                case HarnessReadKind.Commit:
                    line.AddRange(Hosts.ToolCommandLine.Valued(member.Option!, commits.TryGetValue(member.Name, out var id) ? id : throw new InvalidOperationException($"{verb.Name}'s {member.Name} was given, but no id it resolved to")));
                    break;
                case HarnessReadKind.Texts:
                    line.AddRange(node.AsArray().SelectMany(item => Hosts.ToolCommandLine.Valued(member.Option!, item!.GetValue<string>())));
                    break;
                case HarnessReadKind.Number:
                    line.AddRange(Hosts.ToolCommandLine.Valued(member.Option!, AgentTools.WholeOf(node).ToString(CultureInfo.InvariantCulture)));
                    break;
            }
        }

        // A verb with both forms is given it as the call's own option above.
        if (verb.Form == HarnessReadForm.Document)
        {
            line.Add("--json");
        }

        var arguments = verb.Members.Where(member => member.Option is null && input.ContainsKey(member.Name)).ToList();

        // After --, every word is the verb's argument, never an option.
        if (arguments.Count > 0)
        {
            line.Add("--");
        }

        foreach (var member in arguments)
        {
            var node = input[member.Name]!;

            line.AddRange(member.Kind == HarnessReadKind.Texts ? node.AsArray().Select(item => item!.GetValue<string>()) : [node.GetValue<string>()]);
        }

        return line;
    }

    /// <summary>An option's member name: the option without its dashes, each inner dash an underscore.</summary>
    /// <param name="option">The option, as the verb spells it.</param>
    public static string Snake(string option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return option.TrimStart('-').Replace('-', '_');
    }

    /// <summary>
    /// Why <paramref name="node"/> is no value of <paramref name="member"/>, said with its name; null where it is one. What
    /// the schema took for another verb taking the member's name - as another kind, or as a whole number from a lesser
    /// least - is held to this verb's own here: its kind (<see cref="KindProblem"/>), and a whole number to its own least,
    /// where it says one - only a whole number can (<see cref="HarnessReadMember.WholeNumber"/>) - by the schema's own check of the schema its kind writes (<see cref="TypeOf"/>), in the schema's
    /// words; one that says none adds nothing to what the schema held, whose least where none is said is the schema's alone.
    /// </summary>
    private static string? ValueProblem(HarnessReadMember member, JsonNode node)
    {
        if (KindProblem(member, node) is { } wrong)
        {
            return $"{member.Name} {wrong}";
        }

        return member.Least is { } least
            && Schemas.JsonSchemaSubset.Problems(TypeOf(HarnessReadKind.Number, null, least), node, member.Name) is [var bound, ..]
            ? bound
            : null;
    }

    /// <summary>
    /// Why <paramref name="node"/> is no value of <paramref name="member"/>'s kind, said after its name; null where it is
    /// one - a whole number by the one reading of one the schema's <c>integer</c> reads by
    /// (<see cref="Schemas.JsonSchemaSubset.IsWholeNumber"/>), never by a second test of whole.
    /// </summary>
    private static string? KindProblem(HarnessReadMember member, JsonNode node)
    {
        switch (member.Kind)
        {
            case HarnessReadKind.Flag:
                return node is JsonValue flag && flag.TryGetValue<bool>(out _) ? null : "is a flag, true or false";
            case HarnessReadKind.Number:
                return Schemas.JsonSchemaSubset.IsWholeNumber(node) ? null : "is a whole number";
            case HarnessReadKind.Text:
                return node is JsonValue text && text.TryGetValue<string>(out var said) ? TextProblem(member, said) : "is a text";
            case HarnessReadKind.Commit:
                return node is JsonObject commit ? AgentCommit.Problem(commit) : $"names a commit by {AgentCommit.Named}";
            default:
                if (node is not JsonArray list || list.Any(item => item is not JsonValue each || !each.TryGetValue<string>(out _)))
                {
                    return "is a list of texts";
                }

                return list.Count == 0
                    ? "is empty: name one at least, or leave it out"
                    : list.Select(item => TextProblem(member, item!.GetValue<string>())).FirstOrDefault(problem => problem is not null);
        }
    }

    /// <summary>
    /// Why <paramref name="text"/> is no value of <paramref name="member"/>'s: empty, holding a control character, none of
    /// its choices, or a name its rule refuses.
    /// </summary>
    private static string? TextProblem(HarnessReadMember member, string text)
        => text.Length == 0 ? "is empty"
            : text.Any(char.IsControl) ? "holds a control character"
            : member.Choices is { } choices && !choices.Contains(text, StringComparer.Ordinal) ? $"'{text}' is none of {string.Join(", ", choices)}"
            : member.Rule?.Invoke(text) is { } refused ? $"'{text}' names none it may: {refused}"
            : null;

    /// <summary>Why <paramref name="run"/> names no run of a build, a test, a runner or a sweep; null where it may.</summary>
    private static string? RunProblem(string run) => RunId.TryParse(run, out _) ? null : Runs.RunStopService.RunNamed;

    /// <summary>Why <paramref name="phase"/> names no phase of a leg; null where it may: which ones a run has its record says.</summary>
    private static string? PhaseProblem(string phase)
        => phase.IndexOf('/', StringComparison.Ordinal) is var slash && slash > 0 && slash < phase.Length - 1 ? null : "a phase is named with its leg, <leg>/<phase>";

    /// <summary>Why <paramref name="from"/> is no place a reading of a log goes on from; null where it is one.</summary>
    private static string? CursorProblem(string from)
        => FileSystem.LogCursor.TryParse(from, out _) ? null : "a place to read on from is the next an earlier reading of the same file answered";

    /// <summary>A member that gives <paramref name="option"/>, named for it.</summary>
    private static HarnessReadMember Option(string option, HarnessReadKind kind, string says, IReadOnlyList<string>? choices = null, Func<string, string?>? rule = null)
        => new(Snake(option), kind, option, Needed: false, says, choices, rule);

    /// <summary>The flag that asks a verb with both forms for its JSON document, which holds <paramref name="more"/>.</summary>
    private static HarnessReadMember InJson(string more)
        => Option("--json", HarnessReadKind.Flag, $"its JSON document in place of its text: for a member the text does not say - {more}");

    /// <summary>The verbs served that answer in <paramref name="form"/>, in the order they are served.</summary>
    private static string Named(HarnessReadForm form) => string.Join(", ", Served.Where(verb => verb.Form == form).Select(verb => verb.Name));

    /// <summary>A whole number that gives <paramref name="option"/>, named for it, no less than <paramref name="least"/>.</summary>
    private static HarnessReadMember WholeOption(string option, string says, int least)
        => HarnessReadMember.WholeNumber(Snake(option), option, needed: false, says, least);

    /// <summary>A member that gives the verb's argument <paramref name="name"/>.</summary>
    private static HarnessReadMember Argument(string name, HarnessReadKind kind, bool needed, string says, IReadOnlyList<string>? choices = null, Func<string, string?>? rule = null)
        => new(name, kind, null, needed, says, choices, rule);

    /// <summary>The schema, built from the table: each member once, in the order the verbs first name it.</summary>
    private static string SchemaOf()
    {
        var properties = new JsonObject
        {
            ["verb"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray([.. Served.Select(verb => (JsonNode)verb.Name)]),
                ["description"] = "The verb run.",
            },
        };

        foreach (var name in Served.SelectMany(verb => verb.Members).Select(member => member.Name).Distinct(StringComparer.Ordinal))
        {
            var taking = Served.SelectMany(verb => verb.Members.Where(member => member.Name == name).Select(member => (Verb: verb.Name, Member: member))).ToList();

            // A schema for each kind the name is taken as: one of the choices the members taking it so list, where each lists
            // its own, each verb's held by Problem; any text where one of them takes any. A whole number's least is the
            // least any member taking it so says: a verb whose own is more refuses the rest itself (ValueProblem).
            var kinds = taking.GroupBy(taken => taken.Member.Kind)
                .Select(kind => TypeOf(
                    kind.Key,
                    kind.All(taken => taken.Member.Choices is not null) ? [.. kind.SelectMany(taken => taken.Member.Choices!).Distinct(StringComparer.Ordinal)] : null,
                    kind.Min(taken => taken.Member.Least ?? int.MinValue)))
                .ToList();
            var description = string.Join("; ", taking.Select(taken => $"{taken.Verb}: {taken.Member.Says}{(taken.Member.Needed ? " (needed)" : string.Empty)}")) + ".";

            var property = kinds.Count == 1
                ? kinds[0]
                : new JsonObject { ["anyOf"] = new JsonArray([.. kinds.Select(kind => (JsonNode)kind)]) };

            property["description"] = description;
            properties[name] = property;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray("verb"),
            ["additionalProperties"] = false,
        }.ToText(AgentEnvelope.Written);
    }

    /// <summary>
    /// The schema of a value of <paramref name="kind"/>: a text, or each of a list's, one of <paramref name="choices"/> where
    /// they are given; a whole number from <paramref name="least"/> to the most an int holds, which its option holds.
    /// </summary>
    private static JsonObject TypeOf(HarnessReadKind kind, IReadOnlyList<string>? choices, int least) => kind switch
    {
        HarnessReadKind.Flag => new JsonObject { ["type"] = "boolean" },
        HarnessReadKind.Text => Text(choices),
        HarnessReadKind.Commit => AgentCommit.Schema(),
        HarnessReadKind.Number => AgentTools.WholeNumber(null, least, int.MaxValue),
        _ => new JsonObject { ["type"] = "array", ["items"] = Text(choices) },
    };

    /// <summary>The schema of one text: one of <paramref name="choices"/>, where they are given.</summary>
    private static JsonObject Text(IReadOnlyList<string>? choices)
        => choices is null
            ? new JsonObject { ["type"] = "string" }
            : new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. choices.Select(choice => (JsonNode)choice)]) };
}
