using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Anchors;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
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
    /// A commit's name the verb hands git as a revision - its option's or argument's help name is
    /// <see cref="GitRefName.CommitHelpName"/> - held to <see cref="GitRefName.CommitProblem"/>, the one check of every name
    /// a tool hands git as a revision: a ref's name or a hash with steps to an ancestor, and no more of git's revision
    /// grammar.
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
public sealed record HarnessReadMember(string Name, HarnessReadKind Kind, string? Option, bool Needed, string Says);

/// <summary>A verb <c>harness_read</c> serves, with what it answers in and the members it takes.</summary>
/// <param name="Name">The verb, as the tool's command line names it.</param>
/// <param name="Json">Whether the verb answers in a JSON document of its own (<c>--json</c>), given always where it does; else in its text.</param>
/// <param name="Members">The members it takes, each one of its options or its argument.</param>
/// <param name="Withheld">Each option of the verb's that is not given, with why.</param>
public sealed record HarnessReadVerb(string Name, bool Json, IReadOnlyList<HarnessReadMember> Members, IReadOnlyList<(string Option, string Why)> Withheld);

/// <summary>
/// <c>harness_read</c>'s one table: this tool's own verbs that read local state alone, each with the members it takes -
/// written from each command's own options, a test holding the two equal - and every other verb of the tool's with why it
/// is not served. The runtime runs a served verb as a child of this tool, with <c>--json</c> where the verb answers in a
/// document (<see cref="AgentToolRuntime"/>).
/// </summary>
public static class HarnessReadVerbs
{
    /// <summary>Why the verbs that write the tree are left out.</summary>
    private const string WritesTheTree = "it writes the tree, which the file tools do";

    /// <summary>Why a verb that reads a credential slot or writes this tool's own state is left out.</summary>
    private const string SlotOrState = "it reads a credential slot or writes this tool's own state or install, which a person runs";

    /// <summary>Why a value that begins with <c>-</c> or <c>@</c> is refused.</summary>
    private const string ReadAsAnOption = "the verb would read a word that begins with '-' as an option, and one that begins with '@' as a file of words to read";

    /// <summary>Every verb served, in the order the tool says them, each with what it answers in and the members it takes.</summary>
    public static IReadOnlyList<HarnessReadVerb> Served { get; } =
    [
        new(QueueReports.CommandName, Json: true, [], []),
        new(
            FlowService.ReadReportCommand,
            Json: true,
            [
                Argument("orchestrator", HarnessReadKind.Text, needed: true, "the run whose report is read"),
                Option("--steps", HarnessReadKind.Texts, "the step instances whose rows alone the steps table keeps, by their instance ids"),
                Option("--by", HarnessReadKind.Text, $"what the totals' dollars are grouped by: {string.Join(", ", FlowRunReport.Groupings)}"),
                Option("--top", HarnessReadKind.Number, "how many of the slowest, the most expensive and the most retried steps the signals name"),
            ],
            [("--markdown", "it is a person's form of the report, and the verb answers in its JSON document")]),
        new(
            "read-anchor",
            Json: true,
            [
                Argument("ids", HarnessReadKind.Texts, needed: true, "the anchor ids, matched exactly"),
                Option("--pending", HarnessReadKind.Flag, "the pending registry alone"),
                Option("--done", HarnessReadKind.Flag, "the done registry alone"),
            ],
            []),
        new(
            "read-anchors",
            Json: true,
            [
                Option("--pending", HarnessReadKind.Flag, "the pending registry alone"),
                Option("--done", HarnessReadKind.Flag, "the done registry alone"),
                Option("--band", HarnessReadKind.Texts, "these priorities alone, such as P0"),
                Option("--open", HarnessReadKind.Flag, "the anchors not closed alone"),
                Option("--closed", HarnessReadKind.Flag, "the closed anchors alone"),
                Option("--lint", HarnessReadKind.Flag, "both registries checked in full instead of listed - malformed rows, misfiled anchors, duplicate ids - beside none of the listing's other members"),
            ],
            []),
        new(
            "check-anchor-balance",
            Json: true,
            [Option("--base", HarnessReadKind.Commit, $"the commit compared with, {GitRefName.CommitNamed}; where it has moved on, the change is measured from where HEAD left it")],
            []),
        new(AnchorArmsService.CommandName, Json: true, [Option("--legs", HarnessReadKind.Texts, "these legs or leg sets alone")], []),
        new(
            "check-anchor-citations",
            Json: true,
            [
                Option("--current-commit", HarnessReadKind.Flag, "the files as HEAD holds them, as where neither is given"),
                Option("--current-tree", HarnessReadKind.Flag, "the files on disk, those not committed among them"),
            ],
            [("--current-pr", "it reaches GitHub with the person's own credential")]),
        new(
            WorkflowValidationService.CommandName,
            Json: true,
            [Argument("workflow", HarnessReadKind.Text, needed: false, "the workflow, as workflows in config.json declares it; every declared one where it is left out")],
            []),
        new(RootLitterService.CommandName, Json: false, [], []),
        new(WorktreeService.ListCommand, Json: true, [], [("--hosts", "it asks each declared host over ssh, with the person's own access")]),
        new(
            OrchestratorService.ListCommand,
            Json: true,
            [
                Argument("orchestrator", HarnessReadKind.Text, needed: false, "the orchestrator; every one where it is left out"),
                Option("--steps", HarnessReadKind.Flag, "for a run, each step instance with its state, its visit, its attempt, its agent and its own directory"),
                Option("--questions", HarnessReadKind.Flag, "for a run, every question it raised and what became of it"),
            ],
            []),
        new(SideTaskService.ListCommand, Json: true, [], []),
        new("verify-git", Json: false, [], []),
        new("help", Json: false, [Argument("topic", HarnessReadKind.Text, needed: false, "the topic; the overview where it is left out")], []),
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
        ("check-ci-legs", "it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI"),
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
        FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand, FlowService.AmendCommand,
        FlowService.PauseCommand, FlowService.StopCommand, FlowService.AskStatusCommand, FlowService.AskCommand,
        FlowService.AnalyzeReportCommand,
        AgentService.CreateCommand, AgentService.SeedCommand, AgentService.RefreshCommand, AgentService.RebaseCommand,
        AgentService.FoldCommand, AgentService.DeleteCommand, Legs.LegsService.CommandName, Tools.ToolProvisionService.CommandName,
        Hosts.ToolUpdateService.CommandName, Sync.SyncService.CommandName, Build.BuildService.CommandName, Testing.TestService.CommandName,
        Runners.RunnerRunService.CommandName, Mutations.MutationService.CommandName, Mutations.AffectedProof.CommandName, Runs.RunStopService.CommandName,
        Runs.CleanService.CommandName, Hosts.HostExecService.CommandName, SetUps.SetUpService.UpCommand, SetUps.SetUpService.DownCommand,
        Hosts.HostAgentProtocol.CommandName, Sync.SyncServe.CommandName, HoldAwakeService.CommandName, Processes.ContainExec.CommandName,
        Processes.MxcProcessContainer.CommandName, WorkflowCacheService.CommandName,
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
        + $"its JSON document ({string.Join(", ", Served.Where(verb => !verb.Json).Select(verb => verb.Name))} answer in text), a verb that exits other than 0 answered as a failed call with its exit and what it answered. "
        + "verb is the verb; every other member is one of the verb's options, named without its dashes in snake_case, or its argument: "
        + string.Join("; ", Served.Select(verb => verb.Members.Count == 0
            ? verb.Name
            : $"{verb.Name} - {string.Join(", ", verb.Members.Select(member => member.Needed ? $"{member.Name} (needed)" : member.Name))}"))
        + $". A text, and each of a list's, never begins with '-' or '@': {ReadAsAnOption}. "
        + string.Join(", ", Served.SelectMany(verb => verb.Members.Where(member => member.Kind == HarnessReadKind.Commit).Select(member => $"{verb.Name}'s {member.Name}")))
        + $" names a commit, {GitRefName.CommitNamed}, and no more of git's revision grammar. "
        + "Left out: "
        + string.Join("; ", LeftOut.Select(left => $"{left.Verb}, for {left.Why}"))
        + "; "
        + string.Join("; ", Served.SelectMany(verb => verb.Withheld.Select(withheld => $"{verb.Name}'s {Snake(withheld.Option)}, for {withheld.Why}")))
        + $"; {SideTaskService.RunCommand}, for {SideTaskService.NoAgentStartsOne}; and every verb that reads a credential slot or writes this tool's own state or install, which a person runs. "
        + AgentTools.PagedAnswer;

    /// <summary>
    /// The schema of its input: <c>verb</c> one of the served, and every member any of them takes, optional, typed as its
    /// verbs take it - a member two verbs take as two kinds is either - nothing else taken.
    /// </summary>
    public static string Schema { get; } = SchemaOf();

    /// <summary>
    /// Why <paramref name="input"/>, which may not yet hold to the schema, is refused before the schema reads it, in the
    /// tool's own words: its verb one of the tool's that is not served, or a member named as an option of the verb's that is
    /// not given - each with why; null where it is neither.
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
            : null;
    }

    /// <summary>
    /// Why <paramref name="input"/>, held to the schema, is no call of <paramref name="verb"/>: a member it does not take,
    /// or takes as another kind, a needed one left out, a list given empty, a text that is empty, holds a control
    /// character, or begins with what the verb would read as an option or a file of words, or a number past what its
    /// option holds - each named with the members it takes; null where it is one.
    /// </summary>
    /// <param name="verb">The verb served the call names.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    public static string? Problem(HarnessReadVerb verb, JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(verb);
        ArgumentNullException.ThrowIfNull(input);

        var takes = verb.Members.Count == 0 ? "takes no other member" : $"takes {string.Join(", ", verb.Members.Select(member => member.Name))}";

        foreach (var (name, node) in input)
        {
            if (name == "verb")
            {
                continue;
            }

            if (verb.Members.FirstOrDefault(member => member.Name == name) is not { } member)
            {
                return $"{verb.Name} does not take {name}: it {takes}";
            }

            if (ValueProblem(member, node!) is { } wrong)
            {
                return $"{verb.Name}'s {name} {wrong}";
            }
        }

        return verb.Members.FirstOrDefault(member => member.Needed && !input.ContainsKey(member.Name)) is { } missing
            ? $"{verb.Name} needs {missing.Name}: it {takes}"
            : null;
    }

    /// <summary>
    /// The command line <paramref name="input"/> runs <paramref name="verb"/> with, after the program: the verb, each
    /// option given, <c>--json</c> where the verb answers in a document, then its argument.
    /// </summary>
    /// <param name="verb">The verb served the call names.</param>
    /// <param name="input">The call's input, with no <see cref="Problem"/>.</param>
    public static IReadOnlyList<string> Line(HarnessReadVerb verb, JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(verb);
        ArgumentNullException.ThrowIfNull(input);

        var line = new List<string> { verb.Name };

        foreach (var member in verb.Members.Where(member => member.Option is not null && input.ContainsKey(member.Name)))
        {
            var node = input[member.Name]!;

            switch (member.Kind)
            {
                case HarnessReadKind.Flag when node.GetValue<bool>():
                    line.Add(member.Option!);
                    break;
                case HarnessReadKind.Text or HarnessReadKind.Commit:
                    line.AddRange([member.Option!, node.GetValue<string>()]);
                    break;
                case HarnessReadKind.Texts:
                    line.AddRange(node.AsArray().SelectMany(item => (IEnumerable<string>)[member.Option!, item!.GetValue<string>()]));
                    break;
                case HarnessReadKind.Number:
                    line.AddRange([member.Option!, ((long)node.GetValue<double>()).ToString(CultureInfo.InvariantCulture)]);
                    break;
            }
        }

        if (verb.Json)
        {
            line.Add("--json");
        }

        foreach (var member in verb.Members.Where(member => member.Option is null && input.ContainsKey(member.Name)))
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

    /// <summary>Why <paramref name="node"/> is no value of <paramref name="member"/>, said after its name; null where it is one.</summary>
    private static string? ValueProblem(HarnessReadMember member, JsonNode node)
    {
        switch (member.Kind)
        {
            case HarnessReadKind.Flag:
                return node is JsonValue flag && flag.TryGetValue<bool>(out _) ? null : "is a flag, true or false";
            case HarnessReadKind.Number:
                return node is JsonValue number && number.TryGetValue<double>(out var value)
                    ? value is >= int.MinValue and <= int.MaxValue ? null : $"is {value.ToString(CultureInfo.InvariantCulture)}, past the whole number its option holds"
                    : "is a whole number";
            case HarnessReadKind.Text:
                return node is JsonValue text && text.TryGetValue<string>(out var said) ? TextProblem(said) : "is a text";
            case HarnessReadKind.Commit:
                return node is JsonValue commit && commit.TryGetValue<string>(out var named)
                    ? TextProblem(named) ?? (GitRefName.CommitProblem(named) is { } problem ? $"'{named}' is no commit's name: {problem}; name {GitRefName.CommitNamed}" : null)
                    : "is a text";
            default:
                if (node is not JsonArray list || list.Any(item => item is not JsonValue each || !each.TryGetValue<string>(out _)))
                {
                    return "is a list of texts";
                }

                return list.Count == 0
                    ? "is empty: name one at least, or leave it out"
                    : list.Select(item => TextProblem(item!.GetValue<string>())).FirstOrDefault(problem => problem is not null);
        }
    }

    /// <summary>Why <paramref name="text"/> is no word of a verb's: empty, holding a control character, or read as an option or a file of words.</summary>
    private static string? TextProblem(string text)
        => text.Length == 0 ? "is empty"
            : text.Any(char.IsControl) ? "holds a control character"
            : text[0] is '-' or '@' ? $"'{text}' begins with '{text[0]}': {ReadAsAnOption}"
            : null;

    /// <summary>A member that gives <paramref name="option"/>, named for it.</summary>
    private static HarnessReadMember Option(string option, HarnessReadKind kind, string says) => new(Snake(option), kind, option, Needed: false, says);

    /// <summary>A member that gives the verb's argument <paramref name="name"/>.</summary>
    private static HarnessReadMember Argument(string name, HarnessReadKind kind, bool needed, string says) => new(name, kind, null, needed, says);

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
            var kinds = taking.Select(taken => taken.Member.Kind).Distinct().ToList();
            var description = string.Join("; ", taking.Select(taken => $"{taken.Verb}: {taken.Member.Says}{(taken.Member.Needed ? " (needed)" : string.Empty)}")) + ".";

            var property = kinds.Count == 1
                ? TypeOf(kinds[0])
                : new JsonObject { ["anyOf"] = new JsonArray([.. kinds.Select(kind => (JsonNode)TypeOf(kind))]) };

            property["description"] = description;
            properties[name] = property;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray("verb"),
            ["additionalProperties"] = false,
        }.ToJsonString(AgentEnvelope.Written);
    }

    /// <summary>The schema of a value of <paramref name="kind"/>.</summary>
    private static JsonObject TypeOf(HarnessReadKind kind) => kind switch
    {
        HarnessReadKind.Flag => new JsonObject { ["type"] = "boolean" },
        HarnessReadKind.Text or HarnessReadKind.Commit => new JsonObject { ["type"] = "string" },
        HarnessReadKind.Number => new JsonObject { ["type"] = "integer" },
        _ => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
    };
}
