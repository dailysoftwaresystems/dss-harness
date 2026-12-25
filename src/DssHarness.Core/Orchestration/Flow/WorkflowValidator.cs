using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Anchors;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Schemas;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The structural rules a workflow's definition must hold, checked on the parsed definition alone:
/// that every name a step, an expression or a template reads is declared, and that every key means
/// what its step can do with it.
/// </summary>
/// <remarks>
/// <para>
/// Run by <c>validate-workflow</c> on a repository's definition, and on the definition this build ships by
/// <see cref="WorkflowTemplates.ShippedDefinition"/>, which <c>export-workflow --shipped</c> reads it through; the engine
/// will run it at the start of a run. Never run by the configuration reader, which reads no files. Every problem is
/// collected and reported together, because a definition usually goes wrong in the same way several times over.
/// </para>
/// <para>
/// What this checks is what a definition <em>says</em>: that a step it names exists, that an input
/// it reads is declared, that a group's bounds are whole. What a definition <em>does</em> - whether
/// an expression is true, whether a step's answer holds to its schema - is the engine's, when it
/// runs; and that a file the definition names is there is the validation service's, which reads
/// files.
/// </para>
/// </remarks>
public static class WorkflowValidator
{
    /// <summary>The question kinds there are, and how each is spelled.</summary>
    public static readonly IReadOnlyList<string> QuestionKinds =
    [
        "loopBound", "visitBound", "recoveryBound", "openAgents",
        "foldNewRows", "foldLostRows", "foldOverCells", "foldTwoChanges", "foldConflicts", "foldOutside",
        "turnLimit", "truncated", "stepBudget", "contextLimit", "runBudget",
        "noChecks", "checksUnsettled", "checksPending",
        "failure", "pause", "ask", FlowQuestions.BuildOutputs, FlowQuestions.CompilerId, FlowQuestions.OlderIssue, FlowQuestions.Disagreement,
    ];

    /// <summary>
    /// The answers each kind offers, which a configuration may give it beforehand; a kind absent here takes no
    /// configured answer at all - a person's (<c>foldLostRows</c>, <c>foldOverCells</c>, <c>buildOutputs</c>, <c>compilerId</c>, <c>disagreement</c>), or one its own key
    /// answers (<c>failure</c> by <c>onFailure</c>, <c>ask</c> by <c>ask</c>) - and <c>pause</c> offers the step's
    /// own options.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> AnswersOf = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["loopBound"] = [FlowQuestions.Fix, "more", "accept", "abort"],
        ["visitBound"] = [FlowQuestions.Fix, "more", "accept", "fail", "abort"],
        ["recoveryBound"] = [FlowQuestions.Fix, "more", "skip", "abort"],
        ["openAgents"] = [FlowQuestions.Yes, FlowQuestions.No, "abort"],
        ["foldNewRows"] = [FlowQuestions.Fix, "allow", "retry", "fail", "abort"],
        ["foldTwoChanges"] = [FlowQuestions.Fix, "merge", "retry", "fail", "abort"],
        ["foldConflicts"] = [FlowQuestions.Fix, "retry", "fail", "abort"],
        ["foldOutside"] = [FlowQuestions.Fix, "allow", "retry", "fail", "abort"],
        ["turnLimit"] = ["retry", "more", "skip", "fail", "abort"],
        ["stepBudget"] = ["retry", "more", "skip", "fail", "abort"],
        ["truncated"] = ["retry", "more", "skip", "fail", "abort"],
        ["contextLimit"] = ["retry", "compact", "skip", "fail", "abort"],
        ["runBudget"] = [FlowQuestions.Yes, FlowQuestions.No],
        ["noChecks"] = ["retry", "accept", "fail", "abort"],
        ["checksUnsettled"] = ["retry", "accept", "fail", "abort"],
        ["checksPending"] = ["more", "accept", "fail", "abort"],
        [FlowQuestions.OlderIssue] = ["fix", FlowQuestions.Workaround, FlowQuestions.Plan, "ignore", "abort"],
    };

    /// <summary>
    /// The answers after which the same question can come again, and so are given a counted number of times. The
    /// engine and this check read the one list: a <c>times</c> a configuration gives is counted by the engine that
    /// gives the answer.
    /// </summary>
    public static readonly IReadOnlyList<string> GoesOn = ["more", "retry", "compact", FlowQuestions.Yes];

    /// <summary>The answers that end the matter, which alone may follow a counted one as its <c>then</c>.</summary>
    private static readonly IReadOnlyList<string> Ends = ["accept", "allow", "merge", FlowQuestions.No, "skip", "fail", "fix", FlowQuestions.Workaround, FlowQuestions.Plan, "ignore", "abort"];

    /// <summary>
    /// Which step raises each kind a configuration may answer, by its type or its keys - given the step and the
    /// <c>onFailure</c> that decides for it, its own or the nearest group's - as the table of question kinds says when
    /// each is raised. An answer given beforehand is to a kind its step, or on a group or the workflow some step in it,
    /// raises: one to a kind nothing raises would be read by nothing. <c>runBudget</c> is the run's own, raised by its
    /// budget and answered by the workflow alone.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Func<WorkflowStep, string?, bool>> RaisedBy = new Dictionary<string, Func<WorkflowStep, string?, bool>>(StringComparer.Ordinal)
    {
        // A repeat at its bound with its until still false.
        ["loopBound"] = (step, _) => step.Repeat is not null,

        // A handler raised once more than its maxVisits.
        ["visitBound"] = (step, _) => step.On is not null,

        // The recovery taking a step's failure once more than its maxVisits.
        ["recoveryBound"] = (_, onFailure) => onFailure == WorkflowStep.Recover,

        // A redirect leaving a group while an agent made in it still has its worktree.
        ["openAgents"] = (step, _) => step.Then is not null,

        // A fold's, or a deletion's that folds, and those a refresh and a rebase share with it.
        ["foldNewRows"] = (step, _) => WorkflowStepTypes.Folds(step),
        ["foldOutside"] = (step, _) => WorkflowStepTypes.Folds(step),
        ["foldTwoChanges"] = (step, _) => WorkflowStepTypes.Folds(step) || step.Type is "refresh" or "rebase",
        ["foldConflicts"] = (step, _) => WorkflowStepTypes.Folds(step) || step.Type is "refresh" or "rebase",

        // A reasoning step's conversation at a limit of its own.
        ["turnLimit"] = (step, _) => step.Type == "reason",
        ["stepBudget"] = (step, _) => step.Type == "reason",
        ["truncated"] = (step, _) => step.Type == "reason",
        ["contextLimit"] = (step, _) => step.Type == "reason",

        // A wait for the checks that found none, found them still running, or found one neither green nor red.
        ["noChecks"] = (step, _) => step.Type == "ci-wait",
        ["checksPending"] = (step, _) => step.Type == "ci-wait",
        ["checksUnsettled"] = (step, _) => step.Type == "ci-wait",

        // A triage of an issue that was there before the run, which stops no step and is not critical.
        [FlowQuestions.OlderIssue] = (step, _) => step.Raised == WorkflowStep.RaisedByPreExisting,
    };

    /// <summary>Returns every problem found, in the order the definition declares what they concern.</summary>
    /// <param name="definition">A workflow's parsed definition.</param>
    /// <param name="hasCommitTemplate">
    /// Whether the configuration the definition is checked under declares a <c>commit.template</c>: where it does, the
    /// template writes a commit's message and a step's own <c>message</c> is not used; where it does not, every commit
    /// step names its message. Every caller says which configuration it checks under, so none is checked under one it
    /// did not choose.
    /// </param>
    public static IReadOnlyList<string> Validate(WorkflowDefinition definition, bool hasCommitTemplate)
        => Validate(definition, hasCommitTemplate, files: null);

    /// <summary>
    /// Returns every problem found, in the order the definition declares what they concern, typing a reason step's
    /// output by the schema file it names and checking each prompt's placeholders against what its step can read.
    /// </summary>
    /// <param name="definition">A workflow's parsed definition.</param>
    /// <param name="hasCommitTemplate">Whether the configuration the definition is checked under declares a <c>commit.template</c>.</param>
    /// <param name="files">
    /// The text of a file the definition names, by the path it names it with and the workflow whose directory it is
    /// read in - the run's own where the second is <see langword="null"/>, the called workflow a step of a used one
    /// names it in otherwise; or <see langword="null"/> for the whole delegate where files cannot be given, which the
    /// caller that reads files says on its own. A schema that is not one the subset reads types nothing. Where no files
    /// are given at all, a reason step's output may be anything and no prompt is read.
    /// </param>
    /// <param name="providers">
    /// The configuration's providers and tiers, resolved; or <see langword="null"/> where the configuration cannot be
    /// given, which leaves V38's config half unchecked - a definition is never checked against a configuration the
    /// caller did not choose.
    /// </param>
    /// <param name="languages">
    /// The names <c>codebaseGraph.languages</c> may hold, as the extractors' registry gives them
    /// (<see cref="Codebase.CodeGraphExtractors.Judged"/>) - this check keeps no list of its own; or
    /// <see langword="null"/> where the caller has no registry, or one a part of the core that could not be loaded is missing
    /// from, which leaves that one rule of V52 unchecked.
    /// </param>
    /// <param name="search">
    /// The configuration's web search, resolved; or <see langword="null"/> where the configuration cannot be given, which
    /// leaves V55's names unchecked, a name given twice refused all the same.
    /// </param>
    /// <param name="skills">
    /// The lookup of the skills a prompt names, in the three places; or <see langword="null"/> where the caller reads no
    /// files of the repository, which leaves every <c>{skill.&lt;name&gt;}</c> unlooked-for - a check that reads no file
    /// cannot say one is missing.
    /// </param>
    /// <param name="runners">
    /// What the configuration says of the runners the definition's <c>run</c> steps name - whether each writes the tree -
    /// the one fact the engine gives a step write on a tree by (<see cref="FlowClaims.Of"/>); or <see langword="null"/>
    /// where the configuration cannot be given, and every such step is taken to write, so no definition is refused for a
    /// writer it may have.
    /// </param>
    /// <param name="reading">
    /// How the agent files of the workflow a file is read in are read (<see cref="DefinitionReading"/>), by that workflow -
    /// the run's own where it is <see langword="null"/>; every file as a person edits it where none is given.
    /// </param>
    public static IReadOnlyList<string> Validate(
        WorkflowDefinition definition,
        bool hasCommitTemplate,
        Func<string, string?, string?>? files,
        DssHarness.Core.Agents.AgentProviders? providers = null,
        IReadOnlyList<string>? languages = null,
        Web.Search.WebSearchSources? search = null,
        AgentSkills? skills = null,
        IFlowRunnerFacts? runners = null,
        Func<string?, DefinitionReading>? reading = null)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var check = new Check(definition, hasCommitTemplate, files, providers, languages, search, skills, runners, reading);
        return check.Problems;
    }

        /// <summary>
        /// What each agent of the definition runs at, one line apiece - for a definition that holds, said by
        /// <c>validate-workflow</c>: each reason step a run can start, the advisor and the reporter, with each model it may
        /// run on and the level it resolves to (its own default, where the step gives it none) - the step's keys over its
        /// agent definition's, each resolved on its own. Nothing where the caller gave no providers, which is no configuration
        /// to resolve against; agent definitions are read only where the caller gave files.
        /// </summary>
        /// <param name="definition">A workflow's parsed definition.</param>
        /// <param name="providers">The configuration's providers and tiers, resolved.</param>
        /// <param name="files">The named files of the workflow's directory, by the path a definition names them with; null where the caller reads none.</param>
        /// <param name="reading">
        /// How the agent files of the workflow a file is read in are read (<see cref="DefinitionReading"/>), by that workflow -
        /// the run's own where it is <see langword="null"/>; every file as a person edits it where none is given.
        /// </param>
        public static IReadOnlyList<string> ModelLevels(
            WorkflowDefinition definition,
            DssHarness.Core.Agents.AgentProviders providers,
            Func<string, string?, string?>? files = null,
            Func<string?, DefinitionReading>? reading = null)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(providers);

            return new Check(definition, hasCommitTemplate: false, files, providers, reading: reading).Levels();
        }

        /// <summary>
        /// Every model an agent of the definition may run on - each reason step a run can start, the advisor and the
        /// reporter, on the model it names or every model of its tier, its agent definition's below its own - each once, in
        /// the order first met: what <c>validate-workflow</c> says the prices of. Resolved as the definition's check
        /// resolves them; nothing where what an agent names resolves to none, and no agent definitions are read where the
        /// caller gave no files.
        /// </summary>
        /// <param name="definition">A workflow's parsed definition.</param>
        /// <param name="providers">The configuration's providers and tiers, resolved.</param>
        /// <param name="files">The named files of the workflow's directory, by the path a definition names them with; null where the caller reads none.</param>
        /// <param name="reading">
        /// How the agent files of the workflow a file is read in are read (<see cref="DefinitionReading"/>), by that workflow -
        /// the run's own where it is <see langword="null"/>; every file as a person edits it where none is given.
        /// </param>
        public static IReadOnlyList<(DssHarness.Core.Configuration.AgentProviderConfig Provider, DssHarness.Core.Configuration.AgentModelConfig Model)> ModelsRunOn(
            WorkflowDefinition definition,
            DssHarness.Core.Agents.AgentProviders providers,
            Func<string, string?, string?>? files = null,
            Func<string?, DefinitionReading>? reading = null)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(providers);

            return new Check(definition, hasCommitTemplate: false, files, providers, reading: reading).Models();
        }

        /// <summary>The model each create-agent step makes its agent for, by its place among the definition's (<see cref="FlowScope.Of"/>): the first model of the first reason
        /// step that works in it (<c>in</c>), as that step resolves it - its agent definition's tier or model below its
        /// own, where files are given to read them by - or - where no reason step works in it - the first model of the
        /// configuration's default tier, or, where that gives none,
        /// of the first reason step of its workflow that names the agent definition it is made with. A step whose model
        /// resolves to none is not among them; the definition's check refuses it.
        /// </summary>
        /// <param name="definition">A workflow's parsed definition.</param>
        /// <param name="providers">The configuration's providers and tiers, resolved.</param>
        /// <param name="files">The named files of the workflow's directory, by the path a definition names them with; null where the caller reads none.</param>
        /// <param name="reading">
        /// How the agent files of the workflow a file is read in are read (<see cref="DefinitionReading"/>), by that workflow -
        /// the run's own where it is <see langword="null"/>; every file as a person edits it where none is given.
        /// </param>
        public static IReadOnlyDictionary<FlowScope.Placed, string> AgentModels(
            WorkflowDefinition definition,
            DssHarness.Core.Agents.AgentProviders providers,
            Func<string, string?, string?>? files = null,
            Func<string?, DefinitionReading>? reading = null)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(providers);

            return new Check(definition, hasCommitTemplate: false, files, providers, reading: reading).AgentModels();
        }

    /// <summary>
    /// The inputs of the <c>run</c> step <paramref name="placed"/> whose values may be what an agent produced, in
    /// the order the step writes them: each whose template reads anything but the person's own configuration, as every
    /// reference of the definition is read here. The one reading of who gives a run step's input, which the engine hands the
    /// runner it runs (<see cref="DssHarness.Core.Runners.InputsGiven.Step"/>), so a value an agent produced is held as an agent's call's
    /// is - to an input that declares a kind, never over a value the runner's <c>.env</c> or secrets supply - and every other
    /// as a person's.
    /// </summary>
    /// <param name="definition">The workflow, as the run froze it when it began.</param>
    /// <param name="placed">The step among the definition's placed steps (<see cref="FlowScope.Of"/>); null for a step of no place in it.</param>
    /// <returns>The names; <see langword="null"/> where no run step is declared there.</returns>
    /// <remarks>
    /// Of the person's own configuration alone: text written in the template, a param, the run's own counts, facts and
    /// standing - its name, its status and whether it is done, failed, paused or stopped, how many failed steps it passed
    /// over, the filterFrom of its later work - an input of the run, the input of a used workflow filled from such reads or
    /// naming a file or a step of its directory, and the work item of a <c>forEach</c> that reads such, unless a plan update
    /// may hand it the planner's item. Everything else may hold what an agent wrote, and is read as that: a step's output and
    /// its facts, a previous iteration's, the source and the issue a handler or the recovery reads, what a commit carries,
    /// the texts of a question, a status, an update and a piece, a skill, a text and the bar - read live from what a fold
    /// may have changed - the run's record of affected tests, its texts and the issues it owes its next round. Each
    /// placeholder is read as the engine fills it, an expression whole, so no read inside one goes unread. Every run step's
    /// are read at once, by one check of the definition, the first time any is asked of it, and kept with the definition as
    /// long as it is held (<see cref="AgentMadeByDefinition"/>): a run's steps look theirs up, and no step's run checks the
    /// definition again - the work is the definition's, whatever number of run steps a run runs.
    /// </remarks>
    public static IReadOnlyList<string>? AgentMadeInputs(WorkflowDefinition definition, FlowScope.Placed? placed)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var made = AgentMadeByDefinition.GetValue(definition, static loaded => new Check(loaded, hasCommitTemplate: false, files: null).AgentMadeInputs());

        return placed is null ? null : made.GetValueOrDefault(placed.Same);
    }

    /// <summary>
    /// Each loaded definition's run steps' agent-made inputs, by each step's place (<see cref="AgentMadeInputs"/>), read once
    /// and kept as long as the definition itself is held: by the definition's own instance, so a definition made anew - a
    /// copy with other steps among them - is read anew. A step is asked for by its place.
    /// </summary>
    private static readonly ConditionalWeakTable<WorkflowDefinition, IReadOnlyDictionary<FlowScope.Placed, IReadOnlyList<string>>> AgentMadeByDefinition = new();

    /// <summary>
    /// Where the values the group <paramref name="placed"/> keeps in its records hold what a value made from
    /// <c>run.affectedTests</c> (<see cref="WorkflowExpressions.AffectedTests"/>) yields, as the check reads what each
    /// expression yields - itself, through an input of a use around it, through an output a use declares or a list a block
    /// gathers, through a group's output read whole - and at the depth it sits there (<see cref="AffectedPlace"/>): in the
    /// inputs its use fills, by its with value or the input's default; and in its output, an output its use declares and a
    /// list it gathers (<see cref="AffectedValues"/>). None where no group is declared there, or it keeps none so. The engine
    /// asks it where a run a release from 0.6.21 to 0.7.2 began resumes: a group that release opened or ended keeps each such value as it
    /// made it, each list made from the record a flat list of the units the record kept - the value itself, or one a member
    /// of it holds - which the resume reads, at each place this says, as this release reads that record
    /// (<see cref="FlowAffected072.Read"/>).
    /// </summary>
    /// <param name="definition">The workflow, as the run froze it when it began.</param>
    /// <param name="placed">The group among the definition's placed steps; null for one of no place in it.</param>
    /// <remarks>
    /// Every group's are read at once, by one check of the definition, the first time any is asked of it, and kept with the
    /// definition as long as it is held (<see cref="AffectedKeptByDefinition"/>), as <see cref="AgentMadeInputs"/>'s are.
    /// </remarks>
    public static AffectedValues AffectedKept(WorkflowDefinition definition, FlowScope.Placed? placed)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var kept = AffectedKeptByDefinition.GetValue(definition, static loaded => new Check(loaded, hasCommitTemplate: false, files: null).AffectedKept());

        return (placed is null ? null : kept.GetValueOrDefault(placed.Same)) ?? AffectedValues.None;
    }

    /// <summary>
    /// Where what a group keeps in its records holds what a value made from <c>run.affectedTests</c> yields
    /// (<see cref="AffectedKept"/>), each the place of one object, whose members (<see cref="AffectedPlace.Member"/>) hold it.
    /// </summary>
    /// <param name="Inputs">
    /// The place of the inputs its use fills, each a member of it by its name; <see langword="null"/> where none holds it.
    /// </param>
    /// <param name="Outputs">
    /// The place of its output - each output its use declares and each list it gathers that none it declares is written
    /// over a member of it by its name; <see langword="null"/> where none holds it.
    /// </param>
    public sealed record AffectedValues(AffectedPlace? Inputs, AffectedPlace? Outputs)
    {
        /// <summary>A group that keeps none so.</summary>
        public static AffectedValues None { get; } = new(null, null);
    }

    /// <summary>
    /// Where, in a value, what a value made from <c>run.affectedTests</c> yields sits (<see cref="AffectedKept"/>): the value
    /// itself as one of the units the run's record kept (<see cref="Unit"/>), a member of it by its name
    /// (<see cref="Member"/>), each item of it (<see cref="Items"/>) - so <c>run.affectedTests</c> itself is a list each
    /// item of which is a unit (<see cref="AffectedTests"/>), and a use's output read whole an object a member of which is
    /// such a list. A place that holds nothing is none, never an empty one. One that is any of several places
    /// (<see cref="Together"/>) holds them as they are, none copied, and what is asked of it is asked of each of them once
    /// and kept (<see cref="Joined{TSelf, TAsked}"/>): so it is made in work linear in the places, and a place reached many ways
    /// through it is never gone through for each of them. One a use in a loop is given back of itself may hold itself, below a
    /// member or an item of it.
    /// </summary>
    public sealed class AffectedPlace : Joined<AffectedPlace, AffectedPlace.Question>
    {
        /// <summary>No member of a value holds it.</summary>
        private static readonly IReadOnlyDictionary<string, AffectedPlace> NoMembers = new Dictionary<string, AffectedPlace>(StringComparer.Ordinal);

        /// <summary>The members that hold it, each by its name; none where the place is any of several.</summary>
        private readonly IReadOnlyDictionary<string, AffectedPlace> _members;

        /// <summary>Where each item holds it; none where the place is any of several.</summary>
        private readonly AffectedPlace? _items;

        /// <summary>A place said by its own members and items.</summary>
        private AffectedPlace(bool unit, IReadOnlyDictionary<string, AffectedPlace> members, AffectedPlace? items)
            : base(items is null ? members.Values : members.Values.Append(items))
        {
            Unit = unit;
            _members = members;
            _items = items;
        }

        /// <summary>The place of a value that may be any of <paramref name="among"/>.</summary>
        private AffectedPlace(IReadOnlyList<AffectedPlace> among)
            : base(among)
            => _members = NoMembers;

        /// <summary>A place <paramref name="ring"/> is to say, open in it until it closes.</summary>
        private AffectedPlace(JoinedRing<AffectedPlace, Question> ring)
            : base(ring)
            => _members = NoMembers;

        /// <summary>What is asked of a place: each item of the value, or its member of a name.</summary>
        /// <param name="Items">Whether its items are asked for.</param>
        /// <param name="Name">The member's name; empty where its items are.</param>
        public readonly record struct Question(bool Items, string Name);

        /// <summary>The place of <c>run.affectedTests</c> itself: a list each item of which is one of the units the record kept.</summary>
        public static AffectedPlace AffectedTests { get; } = new(false, NoMembers, new AffectedPlace(true, NoMembers, null));

        /// <summary>Whether the value may itself be one of the units the record kept.</summary>
        public bool Unit { get; private set; }

        /// <summary>Where each item of the value, a list, holds it; <see langword="null"/> where no item does.</summary>
        public AffectedPlace? Items => Ask(new(Items: true, string.Empty));

        /// <summary>Where the member of the value, an object, named <paramref name="name"/> holds it; <see langword="null"/> where it does not.</summary>
        /// <param name="name">The member's name.</param>
        public AffectedPlace? Member(string name) => Ask(new(Items: false, name));

        /// <summary>
        /// Where what keys that all ask for one another hold sits - uses that are each given what another held the iteration
        /// before - each read once (<see cref="JoinedRing{TSelf, TAsked}"/>): what their readings take from outside the ring, and
        /// nothing where they take nothing.
        /// </summary>
        internal static IAskedRing<AffectedPlace?> Ring() => new JoinedRing<AffectedPlace, Question>(static ring => new AffectedPlace(ring), otherwise: null);

        /// <inheritdoc/>
        internal override bool Stands => Unit;

        /// <inheritdoc/>
        internal override AffectedPlace? Answer(Question asked) => asked.Items ? _items : _members.GetValueOrDefault(asked.Name);

        /// <inheritdoc/>
        private protected override AffectedPlace? Join(IEnumerable<AffectedPlace> found) => Together(found);

        /// <inheritdoc/>
        private protected override void Settle(IReadOnlyList<AffectedPlace> among) => Unit = among.Any(place => place.Unit);

        /// <summary>
        /// What <paramref name="steps"/> walk to inside a value at <paramref name="place"/>: a key the member of that name,
        /// an index each item; <see langword="null"/> where what they walk to holds nothing.
        /// </summary>
        /// <param name="place">The value's place, or <see langword="null"/> where it holds nothing.</param>
        /// <param name="steps">The segments a read goes on through inside the value.</param>
        public static AffectedPlace? Walked(AffectedPlace? place, IEnumerable<FlowExpression.Segment> steps)
        {
            ArgumentNullException.ThrowIfNull(steps);

            foreach (var step in steps)
            {
                if (place is null)
                {
                    return null;
                }

                // One step of the reading for each segment walked.
                Work.Step();
                place = step.Key is { } key ? place.Member(key) : place.Items;
            }

            return place;
        }

        /// <summary>
        /// The one place of a value that may be any of <paramref name="places"/>: a unit where any may be one, each member any
        /// holds at the place they hold it at together, each item likewise, each found where it is asked for;
        /// <see langword="null"/> where none holds anything. Each place is taken once, however many
        /// times it is met, and one met alone is answered as it is.
        /// </summary>
        /// <param name="places">The places, each or <see langword="null"/>.</param>
        public static AffectedPlace? Together(IEnumerable<AffectedPlace?> places)
        {
            ArgumentNullException.ThrowIfNull(places);

            var distinct = new List<AffectedPlace>();
            var met = new HashSet<AffectedPlace>(ReferenceEqualityComparer.Instance);

            foreach (var place in places)
            {
                // One step of the reading for each place joined.
                Work.Step();

                if (place is not null && met.Add(place))
                {
                    distinct.Add(place);
                }
            }

            return distinct.Count <= 1 ? distinct.FirstOrDefault() : new AffectedPlace(distinct);
        }

        /// <summary>
        /// The place of an object whose members are <paramref name="members"/>, each by its name at its place, those that
        /// hold nothing left out; <see langword="null"/> where none holds anything.
        /// </summary>
        /// <param name="members">Each member's name and place.</param>
        public static AffectedPlace? Of(IEnumerable<(string Name, AffectedPlace? Place)> members)
        {
            ArgumentNullException.ThrowIfNull(members);

            var held = new Dictionary<string, List<AffectedPlace?>>(StringComparer.Ordinal);

            foreach (var (name, place) in members)
            {
                // One step of the reading for each member placed.
                Work.Step();

                if (place is not null)
                {
                    if (!held.TryGetValue(name, out var each))
                    {
                        held[name] = each = [];
                    }

                    each.Add(place);
                }
            }

            return held.Count == 0 ? null : new AffectedPlace(false, held.ToDictionary(member => member.Key, member => Together(member.Value)!, StringComparer.Ordinal), null);
        }

        /// <summary>The place of a list each item of which is at <paramref name="items"/>; <see langword="null"/> where that holds nothing.</summary>
        /// <param name="items">Where each item holds it, or <see langword="null"/>.</param>
        public static AffectedPlace? ListOf(AffectedPlace? items) => items is null ? null : new AffectedPlace(false, NoMembers, items);
    }

    /// <summary>
    /// Where each loaded definition's groups' values hold what a value made from <c>run.affectedTests</c> yields
    /// (<see cref="AffectedKept"/>), by the group's place, read once and kept as long as the definition itself is held: by the definition's own instance,
    /// so a definition made anew is read anew. A group is asked for by its place.
    /// </summary>
    private static readonly ConditionalWeakTable<WorkflowDefinition, IReadOnlyDictionary<FlowScope.Placed, AffectedValues>> AffectedKeptByDefinition = new();

    /// <summary>
    /// The keys of one provider a definition's steps would read and the slot does not hold, with the steps that would
    /// read them: first as a step's first model, then as a later model of its tier.
    /// </summary>
    /// <param name="Provider">The provider that appoints them.</param>
    /// <param name="Missing">Every name of its <c>apiKeyNames</c> the slot does not hold, or holds where no run may use it, in its order.</param>
    /// <param name="ReadBy">Each step that would read one, as a sentence names it - a later model of its tier said so - each once.</param>
    public sealed record KeyNeed(DssHarness.Core.Configuration.AgentProviderConfig Provider, IReadOnlyList<string> Missing, IReadOnlyList<string> ReadBy);

    /// <summary>
    /// The keys a definition's steps would read that the slot does not hold, one need for each provider - for a
    /// definition that holds, said by <c>validate-workflow</c>, which passes: a machine that only checks a
    /// configuration needs no key, and a run refuses a step whose first model's keys the slot holds none of, never starting
    /// its agent (<see cref="DssHarness.Core.Agents.AgentNotStartedBecause.KeyMissing"/>). A step would read a provider's keys where
    /// one of its models is the provider's and the client that reaches it signs each request with the provider's key
    /// (<see cref="DssHarness.Core.Agents.AgentProviders.KeysRead"/>, the one place that says it); the advisor and the
    /// reporter are asked the same; a step of a used workflow whose gate its use closes never starts, and reads none. Every
    /// name the slot lacks is said, one beside a name it holds among them.
    /// </summary>
    /// <param name="definition">A workflow's parsed definition.</param>
    /// <param name="providers">The configuration's providers and tiers, resolved.</param>
    /// <param name="slot">What the slot declares: a name is held as it gives one (<see cref="DssHarness.Core.Secrets.AgentSlotPresent.Gives"/>).</param>
    public static IReadOnlyList<KeyNeed> MissingKeys(WorkflowDefinition definition, DssHarness.Core.Agents.AgentProviders providers, DssHarness.Core.Secrets.AgentSlotPresent slot)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(slot);

        return new Check(definition, hasCommitTemplate: false, files: null, providers).Keys(slot);
    }

    /// <summary>One check of one definition, holding what the walk built so no rule reads a fact twice.</summary>
    private sealed class Check
    {
        private readonly WorkflowDefinition _definition;
        private readonly bool _hasCommitTemplate;
        private readonly List<string> _problems = [];

        /// <summary>Every step, in the order the definition declares them, each read of one a step of the work however it is read (<see cref="Work.Looked"/>).</summary>
        private readonly IReadOnlyList<Entry> _entries;

        /// <summary>The steps placed so far, as <see cref="_entries"/> reads them.</summary>
        private readonly List<Entry> _placed = [];

        /// <summary>The definition's placed steps (<see cref="FlowScope.Of"/>): every name is found by walking it.</summary>
        private readonly FlowScope.Tree _tree;

        /// <summary>
        /// Every place to its entry - the first declared at a path, as <see cref="FlowScope"/> finds one where siblings
        /// share a name (<see cref="FlowScope.Placed.Same"/>).
        /// </summary>
        private readonly Dictionary<FlowScope.Placed, Entry> _byPlace = [];

        /// <summary>Each step that uses a workflow, by its very place: a later use of a name holds its own workflow's steps (<see cref="UseAround"/>).</summary>
        private readonly Dictionary<FlowScope.Placed, Entry> _uses = [];

        /// <summary>
        /// The place the recovery's steps hang from, where the workflow declares one: placed after every step of the
        /// flow, so that its steps see them all, and found by no name a step of the flow could read.
        /// </summary>
        private Entry? _recover;

        /// <summary>
        /// The groups whose <c>forEach</c> was refused for itself - not written whole, reading a name nothing provides, or
        /// yielding what is no list - which no later rule reads again.
        /// </summary>
        private readonly HashSet<FlowScope.Placed> _refusedForEach = [];

        /// <summary>What the readings that follow a read to what fills it found, made the first time one asks (<see cref="Found"/>).</summary>
        private ReadsFound? _found;

        /// <summary>The run's own inputs by name, read the first time one is looked for (<see cref="RunInputs"/>).</summary>
        private IReadOnlyDictionary<string, FlowInput>? _runInputs;

        /// <summary>The run's own params by name, read the first time one is looked for (<see cref="RunParams"/>).</summary>
        private IReadOnlyDictionary<string, FlowParam>? _runParams;

        /// <summary>What the step that builds a work item waits for, found the first time one asks (<see cref="WaitsForTheAgent"/>).</summary>
        private FlowGraph.Waiting? _builderWaits;

        /// <summary>The steps each step waits for by the waits its own level declares, found the first time one asks (<see cref="WaitsFor"/>).</summary>
        private Reach<Entry>? _beside;

        /// <summary>The steps that run in place of the one that builds a work item, found the first time one asks (<see cref="Alternatives"/>).</summary>
        private IReadOnlyList<Entry>? _alternatives;

        /// <summary>Whether a handler's then sends the run back to each step or a group around it, by the step (<see cref="RunsAgain"/>).</summary>
        private readonly Dictionary<Entry, Entry?> _sentBack = new(ReferenceEqualityComparer.Instance);

        /// <summary>The steps a handler's then sends the run back to (<see cref="SentBackTo"/>).</summary>
        private HashSet<Entry>? _sentBackTo;

        /// <summary>The texts each use sees declared around it, by the use (<see cref="TextsAround"/>).</summary>
        private readonly Dictionary<Entry, System.Collections.Immutable.ImmutableDictionary<string, Entry>> _textsAround = new(ReferenceEqualityComparer.Instance);

        /// <summary>The create-agent steps whose tree a step writes (<see cref="WritesTheTreeOf"/>).</summary>
        private HashSet<Entry>? _written;

        /// <summary>Whether a step is a graphify-codebase step (<see cref="Graphifies"/>).</summary>
        private bool? _graphifies;

        /// <summary>Who names each step, and how (<see cref="Referrers"/>).</summary>
        private Dictionary<Entry, List<(Entry Other, Naming How)>>? _referrers;

        /// <summary>The steps of the top level a pre-existing issue raises (<see cref="Triages"/>).</summary>
        private IReadOnlyList<Entry>? _triages;

        /// <summary>Each group's own steps (<see cref="MembersOf"/>).</summary>
        private ILookup<Entry, Entry>? _members;

        /// <summary>The step amend.step names, once found (<see cref="Planner"/>).</summary>
        private Entry? _planner;

        /// <summary>Whether <see cref="_planner"/> was found.</summary>
        private bool _plannerFound;

        /// <summary>The reason steps each create-agent step's model is read from, found the first time one asks (<see cref="ReasonStepsMadeFor"/>).</summary>
        private (Dictionary<Entry, Entry> WorkingIn, Dictionary<(string Agent, string? WorkflowOf), Entry> Naming)? _madeFor;

        /// <summary>
        /// The first test step, in the order declared, that may choose by its work item's changes - beside which a filter that
        /// reads <c>run.affectedTests</c> is refused - found once for every step that asks, once the flow is placed.
        /// </summary>
        private readonly Lazy<Entry?> _choosingByChanges;

        internal Check(
            WorkflowDefinition definition,
            bool hasCommitTemplate,
            Func<string, string?, string?>? files,
            DssHarness.Core.Agents.AgentProviders? providers = null,
            IReadOnlyList<string>? languages = null,
            Web.Search.WebSearchSources? search = null,
            AgentSkills? skills = null,
            IFlowRunnerFacts? runners = null,
            Func<string?, DefinitionReading>? reading = null)
        {
            _definition = definition;
            _entries = Work.Looked(_placed);
            _tree = FlowScope.Of(definition);
            _hasCommitTemplate = hasCommitTemplate;
            _runners = runners ?? EveryRunnerWrites.Facts;
            _files = files;
            _reading = reading ?? (_ => DefinitionReading.Edited);
            _providers = providers;
            _languages = languages;
            _search = search;
            _skills = skills;
            _choosingByChanges = new(() => _entries.FirstOrDefault(other => other.Step.Type == "test" && MayChooseByChanges(other.Step)), LazyThreadSafetyMode.None);

            DefinitionRules();
            Index(_tree.Top, parent: null);
            IndexRecover();
            Shadowing();
            Cycle();
            WorkflowAnswers();
            Steps();
            Uses();
            AgentBodies();
            CodebaseGraph();
            Amend();
            Checkpoints();
            SharedEndings();
            Agents();
            AgentPrompts();
            Outputs();
            PullRequests();
            Pushes();
        }

        internal IReadOnlyList<string> Problems => _problems;

        /// <summary>
        /// The place of a read made once every step may have run - an output's <c>from</c>, read when the run has ended,
        /// and a plan update's <c>scope</c>, read when the update stands: after every step, so every step is behind it.
        /// </summary>
        private const int AfterEveryStep = int.MaxValue;

        /// <summary>
        /// One step, placed in the flow: its place in the definition's tree (<see cref="FlowScope.Placed"/>), and the group it
        /// is declared in is <paramref name="Parent"/>, none at the top level. A read that is no step's - a declared output's
        /// <c>from</c> - has no place, and is <paramref name="Named"/> as a refusal says it.
        /// </summary>
        private sealed record Entry(WorkflowStep Step, FlowScope.Placed? Place, int Order, Entry? Parent, Func<string>? Named = null)
        {
            /// <summary>The group it is declared in, none at the top level: each read a step of the work (<see cref="Work.Step"/>), so a walk out through the groups counts as the work it is, however it is written.</summary>
            public Entry? Parent
            {
                get
                {
                    Work.Step();
                    return field;
                }
            } = Parent;

            /// <summary>Its path among the flow, made now: only a refusal says it.</summary>
            public string Path => Named?.Invoke() ?? Place!.Path;

            /// <summary>Its path as words a refusal holds: made only when the refusal is said (<see cref="Said"/>).</summary>
            public Said Spelt => new(() => Path);

            /// <summary>The path of the group it is declared in, made now, or <see langword="null"/> at the top level: only a refusal says it.</summary>
            public string? ParentPath => Parent?.Path;

            /// <summary>The place its names are read in - the group it is declared in - or <see langword="null"/> at the top level.</summary>
            public FlowScope.Placed? Scope => Parent?.Place;

            /// <summary>Whether <paramref name="other"/>'s path is under this step's (<see cref="FlowScope.Placed.Owns"/>).</summary>
            public bool Owns(Entry other) => Place is not null && other.Place is not null && Place.Owns(other.Place);

            /// <summary>Whether this entry stands where <paramref name="other"/> does: the same place of the flow.</summary>
            public bool At(Entry? other) => other is not null && Place is not null && ReferenceEquals(Place.Same, other.Place?.Same);

            /// <summary>
            /// Whether <paramref name="other"/> is this entry: each is one place of the flow, so it is equal to itself alone -
            /// never compared member by member, which would walk its groups out to the top level however deep it stands.
            /// </summary>
            /// <param name="other">The entry compared.</param>
            public bool Equals(Entry? other) => ReferenceEquals(this, other);

            /// <inheritdoc/>
            public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        }

        /// <summary>The entry of the step <paramref name="placed"/> names - the first declared at its path - or none.</summary>
        private Entry? EntryOf(FlowScope.Placed? placed) => placed is null ? null : _byPlace.GetValueOrDefault(placed.Same);

        /// <summary>
        /// The entry of the first step declared at a path written in the definition (<see cref="FlowScope.Tree.FirstAt"/>), or
        /// none: a walk as long as the path, counted by its characters, so a path every step asks of is walked once for them
        /// all (<see cref="Planner"/>, <see cref="ReadsFound.WorkItems"/>).
        /// </summary>
        private Entry? EntryAt(string? path) => string.IsNullOrWhiteSpace(path) ? null : EntryOf(_tree.FirstAt(Work.Text(path)));

        /// <summary>
        /// The entry of the first step declared at <paramref name="name"/> under <paramref name="group"/>'s path
        /// (<see cref="FlowScope.Tree.FirstUnder"/>), or none: one look, however wide the group is.
        /// </summary>
        private Entry? EntryUnder(Entry group, string name) => group.Place is { } place ? EntryOf(_tree.FirstUnder(place, name)) : null;

        /// <summary>The step <c>amend.step</c> names, or none: walked to the first time one asks, as every prompt that reads an update does.</summary>
        private Entry? Planner()
        {
            if (!_plannerFound)
            {
                _planner = EntryAt(_definition.Amend?.Step);
                _plannerFound = true;
            }

            return _planner;
        }

        /// <summary>The run's own inputs by name: read once for the check, however many reads name one.</summary>
        private IReadOnlyDictionary<string, FlowInput> RunInputs => _runInputs ??= _definition.InputsByName;

        /// <summary>The run's own params by name: read once for the check, however many reads name one.</summary>
        private IReadOnlyDictionary<string, FlowParam> RunParams => _runParams ??= _definition.ParamsByName;

        /// <summary>Whether two entries are declared in one scope: siblings, or both at the top level.</summary>
        private static bool Beside(Entry one, Entry other) => ReferenceEquals(one.Scope?.Same, other.Scope?.Same);

        /// <summary>
        /// How a refusal names <paramref name="entry"/> - <c>step 'a.b'</c>, <c>group 'a.b'</c> - its path made only when a
        /// refusal says it: interpolated where a refusal is written, never before.
        /// </summary>
        private static Said Words(Entry entry, string kind = "step") => new(() => $"{kind} '{entry.Path}'");

        private void DefinitionRules()
        {
            LimitRules(
                new FlowUseOwn(
                    MaxReasoningAgents: _definition.MaxReasoningAgents,
                    MaxParallelProcesses: _definition.MaxParallelProcesses,
                    MaxOpenAgents: _definition.MaxOpenAgents,
                    MaxRetries: _definition.MaxRetries,
                    BackoffSeconds: _definition.BackoffSeconds,
                    MaxInstances: _definition.MaxInstances,
                    HandoffSeconds: _definition.HandoffSeconds,
                    Priority: _definition.Priority),
                lead: $"");

            if (_definition.Budget is { } budget)
            {
                if (budget.Usd is null && budget.Tokens is null && budget.Minutes is null)
                {
                    _problems.Add("budget holds no usd, tokens or minutes; a budget with nothing to count is no budget. Give at least one, or take the section out to have none.");
                }

                // Every amount given is one the run can spend down to its reserve: a zero would pause the run before it
                // began, beside whatever else the budget counts.
                foreach (var (key, amount) in new[] { ("usd", budget.Usd), ("tokens", (double?)budget.Tokens), ("minutes", budget.Minutes) })
                {
                    if (amount is <= 0)
                    {
                        _problems.Add($"budget.{key} must be above zero, found {amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                    }
                }

                // Dollars are counted in the number a cost is (AgentPrices.Countable): a budget past it would hold an agent to a
                // share no cost can be counted against.
                if (budget.Usd is { } usd && DssHarness.Core.Agents.AgentPrices.PastCountingProblem("budget.usd", usd) is { } past)
                {
                    _problems.Add($"{past}; give a budget a cost can be counted against");
                }

                Within(budget.ReservePercent, 1, 50, $"budget.reservePercent");
            }

            if (_definition.Recover is { } recover)
            {
                RecoverRules(recover, lead: $"");
            }

            ModelRules(_definition.Advisor?.Tier, _definition.Advisor?.Model, $"advisor");
            ModelRules(_definition.Reporter?.Tier, _definition.Reporter?.Model, $"reporter");
            Within(_definition.Advisor?.Retries, 1, 20, $"advisor.retries");
            Within(_definition.Advisor?.BackoffSeconds, 1, WorkflowStep.MostBackoffSeconds, $"advisor.backoffSeconds");
            Within(_definition.Reporter?.Retries, 1, 20, $"reporter.retries");
            Within(_definition.Reporter?.BackoffSeconds, 1, WorkflowStep.MostBackoffSeconds, $"reporter.backoffSeconds");

            foreach (var input in _definition.Inputs)
            {
                DeclaredNameRules(input.Name, "input");

                if (input.Required && input.Default is not null)
                {
                    _problems.Add($"input '{input.Name}' is required and declares a default: a default always supplies the value, so required would never refuse. Give the default, or require the value.");
                }

                if (input.Options.Count > 0 && input.Default is { Length: > 0 } && !input.Options.Contains(input.Default, StringComparer.Ordinal))
                {
                    _problems.Add($"input '{input.Name}' defaults to '{input.Default}', which is not one of its options ({string.Join(", ", input.Options.Select(option => $"'{option}'"))}); a run that used the default would be refused for the value the file itself gave");
                }

                foreach (var repeated in input.Options.GroupBy(option => option, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key))
                {
                    _problems.Add($"input '{input.Name}' lists '{repeated}' among its options more than once; an option is one value a run may be started with, and a second says nothing the first did not");
                }
            }

            // A run keeps the file each of its own file inputs names in a directory of the input's name
            // (OrchestratorLayout.InputCopy), and a file system that folds case holds one directory for two names that differ
            // by case alone: such names are refused on every system alike, so a workflow that loads on one loads on all. A
            // name written twice whole was refused where the file was read.
            foreach (var alike in _definition.Inputs.GroupBy(input => input.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            {
                _problems.Add($"the inputs {ReportText.Listed(alike.Select(input => $"'{input.Name}'"), "and")} differ by case alone, and a run keeps a file input's copy in a directory named for the input, which a file system that folds case - Windows', macOS's - holds once for {ReportText.All(alike.Count())}; name them apart");
            }

            foreach (var parameter in _definition.Params)
            {
                DeclaredNameRules(parameter.Name, "param");

                if (parameter.Required && parameter.Default is not null)
                {
                    _problems.Add($"param '{parameter.Name}' is required and declares a default: a default always supplies the value, so required would never refuse. Give the default, or require the value.");
                }
            }

            // V43: every question the engine raises is recommended by the advisor before a person is asked it, so the
            // workflow a run is started of names one; a used workflow's own is optional, for the run's recommends for its
            // steps where its use does not govern itself.
            if (_definition.Advisor is null)
            {
                _problems.Add(
                    "the workflow names no advisor; every question the engine raises is recommended by the advisor before a person is asked it, "
                    + $"so a workflow a run is started of names one. Write the block init writes at the file's top level - {WorkflowTemplates.ShippedAdvisor} - "
                    + $"with its agent's file and its prompt in the workflow's directory, as '{Hosts.ToolPackage.Command} {WorkflowExportService.CommandName} {WorkflowTemplates.ShippedWorkflowName} --shipped --to <dir>' writes them");
            }
        }

        /// <summary>
        /// The bounds of a run's limits - its own, or those of a workflow a use that governs itself
        /// (<c>useParentLimits: false</c>) applies to its steps - each said after <paramref name="lead"/>: what a run's
        /// own key may not hold, a use may not declare for the steps it governs.
        /// </summary>
        /// <param name="limits">The limits, as a run's own or a governing use's settings hold them.</param>
        /// <param name="lead">What each refusal starts with: nothing for the run's own, the governing use for a use's.</param>
        private void LimitRules(FlowUseOwn limits, FormattableString lead)
        {
            Within(limits.MaxReasoningAgents, 1, 32, $"{lead}maxReasoningAgents");
            Positive(limits.MaxParallelProcesses, $"{lead}maxParallelProcesses");
            Positive(limits.MaxOpenAgents, $"{lead}maxOpenAgents");
            Within(limits.MaxRetries, 1, 20, $"{lead}maxRetries");
            Within(limits.BackoffSeconds, 1, WorkflowStep.MostBackoffSeconds, $"{lead}backoffSeconds");
            Within(limits.MaxInstances, 100, 100_000, $"{lead}maxInstances");
            Within(limits.HandoffSeconds, 30, 900, $"{lead}handoffSeconds");
            Within(limits.Priority, Execution.DispatchOrder.LeastPriority, int.MaxValue, $"{lead}priority");
        }

        /// <summary>
        /// What a recovery's own keys may say - the run's own, and that of each workflow a step uses, alike: its
        /// <c>maxVisits</c> in its range, and a failure of its own work never given to a recovery, which would be the
        /// recovery calling itself, nor passed over, which would leave the step that gave it its failure neither put right
        /// nor failed.
        /// </summary>
        /// <param name="recover">The recovery.</param>
        /// <param name="lead">What each refusal starts with: nothing for the run's own, the use for a used workflow's.</param>
        private void RecoverRules(FlowRecover recover, FormattableString lead)
        {
            Within(recover.MaxVisits, 1, FlowRecover.MostVisits, $"{lead}recover.maxVisits");

            if (recover.OnFailure == WorkflowStep.Recover)
            {
                _problems.Add(CallsItself(new Said(() => $"{lead}recover"), "gives a failure of its own work to the recovery (onFailure: recover)"));
            }
            else if (recover.OnFailure == "continue")
            {
                _problems.Add($"{lead}recover passes a failure of its own work over (onFailure: continue); the step that gave it its failure would be neither put right nor failed - say pause or stop");
            }
        }

        /// <summary>
        /// V66: what a use that governs itself (<c>useParentLimits: false</c>) applies to its steps holds to every rule the
        /// run's own key of that name does - its limits, its <c>maxInstances</c>, its advisor's tier, model and tries, its
        /// answers, and the shape it gives the run's graph - for a use cannot declare what a run could not. Its
        /// budget and its reporter are carried and applied to nothing yet, so nothing is held of them here. Each refusal
        /// names the used workflow and the step that uses it.
        /// </summary>
        /// <param name="entry">The step that uses the workflow and governs itself.</param>
        /// <param name="use">The workflow it uses.</param>
        /// <param name="own">The workflow's own run-level settings, which the use applies.</param>
        private void GoverningRules(Entry entry, FlowUse use, FlowUseOwn own)
        {
            var governing = Governing(entry, use);
            FormattableString lead = $"{governing}: ";

            LimitRules(own, lead);

            if (own.Advisor is { } advisor)
            {
                ModelRules(advisor.Tier, advisor.Model, $"{lead}advisor");
                Within(advisor.Retries, 1, 20, $"{lead}advisor.retries");
                Within(advisor.BackoffSeconds, 1, WorkflowStep.MostBackoffSeconds, $"{lead}advisor.backoffSeconds");
            }

            // Its answers are consulted for its steps' questions, after their own and before the run's: they answer as a
            // group's would, at the step that uses the workflow.
            foreach (var (kind, answer) in own.Answers ?? new Dictionary<string, FlowAnswer>())
            {
                AnswerRules(kind, answer, new Said(() => $"{governing}"), entry);
            }

            if (own.CodebaseGraph is { } graph)
            {
                GraphShapeRules(graph, lead);
            }
        }

        /// <summary>How a refusal names the workflow a use that governs itself runs, and the step that uses it.</summary>
        private static FormattableString Governing(Entry entry, FlowUse use)
            => $"the workflow '{use.Name}' governing step '{entry.Spelt}' (useParentLimits: false)";

        /// <summary>
        /// Walks the flow once, placing every step - a group before its members - and checking every sibling list's names:
        /// on a stack of the lists still to walk, each with the names met in it and how far along it the walk is, so no
        /// nesting is recursed through, however deep.
        /// </summary>
        private void Index(IReadOnlyList<FlowScope.Placed> steps, Entry? parent)
        {
            var lists = new Stack<(IReadOnlyList<FlowScope.Placed> Steps, Entry? Parent, HashSet<string> Names, int Next)>();
            lists.Push((steps, parent, new HashSet<string>(StringComparer.Ordinal), 0));

            while (lists.TryPop(out var list))
            {
                if (list.Next == list.Steps.Count)
                {
                    continue;
                }

                // Its next sibling is walked once its members are.
                lists.Push(list with { Next = list.Next + 1 });

                var placed = list.Steps[list.Next];
                var step = placed.Step;
                var names = list.Names;
                var entry = new Entry(step, placed, _entries.Count, list.Parent);

                // V60, the resolution rule: a step that still names a use was never resolved, and no check after this
                // one can know what it is - the workflow it names was never read.
                if (step.UseSource is not null)
                {
                    _problems.Add($"step '{entry.Path}' uses '{step.UseSource}', and the definition was never resolved; a use is read before the definition is checked, so this is a defect of the tool that read it");
                }

                if (FlowScope.IsReserved(step.Name))
                {
                    _problems.Add($"step '{entry.Path}' is named '{step.Name}', a word a definition reads for its own; a read could not tell the step from the word");
                }
                else if (!FlowScope.IsWellFormedName(step.Name))
                {
                    _problems.Add($"step '{entry.Path}' is named '{step.Name}', which is not a lower-case word with dashes within; a read's segments are told apart by dots, so a name may not hold one");
                }

                if (!names.Add(step.Name))
                {
                    _problems.Add($"two steps of '{list.Parent?.Path ?? "the flow's root"}' are named '{step.Name}'; what depends on it, or reads it, could only ever mean one of them");
                }

                // One step of the check's walk: what a definition's reading costs, read once for it.
                Work.Step();

                _placed.Add(entry);
                _byPlace.TryAdd(placed.Same, entry);

                if (step.Use is not null)
                {
                    _uses.Add(placed, entry);
                }

                if (placed.Members.Count > 0)
                {
                    lists.Push((placed.Members, entry, new HashSet<string>(StringComparer.Ordinal), 0));
                }
            }
        }

        /// <summary>
        /// Places the recovery's steps, where the workflow declares them, under a place of their own after every step
        /// of the flow: they read every step of it, and nothing of the flow reads them.
        /// </summary>
        private void IndexRecover()
        {
            if (_definition.Recover is { } recover)
            {
                // A policy a step of a used workflow reads from a step-kind input is the one its use fills it with, as
                // the run reads it: a use that fills failTo with recover gives the recovery its steps' failures.
                if (!_entries.Any(entry => (entry.Step.OnFailure is { } written && PolicyFilled(entry, written) == WorkflowStep.Recover) || entry.Step.OnAddress == WorkflowStep.Recover))
                {
                    _problems.Add("the workflow declares recover, and no step gives it a failure or an issue to fix; a step says onFailure: recover, itself or through a group around it, for its failures to reach it, or onAddress: recover for the pre-existing issues it decides to fix");
                }

                // The recovery's own onFailure is what a failure of one of its steps does where the step says none, as a
                // group's is for its members. Its place is the recovery's whatever a step of the flow is named, as
                // FlowScope reads the path.
                var place = _tree.Recovery!;

                _recover = new Entry(place.Step, place, _entries.Count, null);
                _placed.Add(_recover);
                _byPlace[place.Same] = _recover;
                Index(place.Members, _recover);
            }

            IndexUseRecoveries();
        }

        /// <summary>
        /// Places the recovery of each workflow a step uses, under the step that uses it: its steps are the called
        /// workflow's own, read by no name outside its use, and reached by a failure inside it before the caller's
        /// handling of the step. A use among a recovery's own steps brings a recovery of its own, placed in its turn - the
        /// walk goes on over every step it places, as <see cref="FlowScope.Declared"/> and the run do.
        /// </summary>
        private void IndexUseRecoveries()
        {
            for (var at = 0; at < _entries.Count; at++)
            {
                if (_entries[at] is not { Step.Use.Recover: not null, Place.Recovery: { } recovery } used)
                {
                    continue;
                }

                var place = new Entry(recovery.Step, recovery, _entries.Count, used);
                _placed.Add(place);
                _byPlace.TryAdd(recovery.Same, place);
                Index(recovery.Members, place);
            }
        }

        /// <summary>
        /// Refuses a step named as a step it can see from outside its own group by bare name: a step beside a group
        /// around it, or that group itself - and for the recovery's steps, a step of the flow's top level. A name is looked
        /// up from the inside out, so the inner step would be read wherever the outer one was meant, and the outer one
        /// could no longer be named from there at all.
        /// </summary>
        private void Shadowing()
        {
            // FlowScope owns which name an inner step can see; the wording is this check's.
            foreach (var (step, shadowed) in _tree.Shadowings())
            {
                _problems.Add($"step '{step.Path}' has the name of step '{shadowed.Path}', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place");
            }
        }

        private void WorkflowAnswers()
        {
            foreach (var (kind, answer) in _definition.Answers)
            {
                AnswerRules(kind, answer, Said.Of("the workflow"), owner: null);
            }
        }

        /// <summary>V15, the one cycle: <see cref="FlowGraph"/> owns the walk, and the first cycle it closes is said whole.</summary>
        private void Cycle()
        {
            if (FlowGraph.FindCycle(_definition) is { } cycle)
            {
                _problems.Add($"the workflow has a dependency cycle: {string.Join(" -> ", cycle)}");
            }
        }

        /// <summary>Checks every step's own keys, once the whole flow is placed.</summary>
        private void Steps()
        {
            foreach (var entry in _entries)
            {
                if (entry.Place is { IsRecovery: true })
                {
                    // A recovery's own place takes no keys: its steps are checked as every step is.
                    continue;
                }

                CommonStepRules(entry);

                if (entry.Step.IsGroup)
                {
                    GroupRules(entry);
                    continue;
                }

                var type = WorkflowStepTypes.Find(entry.Step.Type ?? string.Empty);
                var where = Words(entry);

                if (type is null)
                {
                    // Refused where the file was read; nothing more can be checked of a step of no type.
                    continue;
                }

                // Every step that runs may bound one attempt; a group and a step that only asks were refused the key
                // where the file was read.
                var limitHolds = Within(entry.Step.TimeoutMinutes, 1, WorkflowStep.MostTimeoutMinutes, $"{where}: timeoutMinutes");

                switch (type.Type)
                {
                    case "reason":
                        ReasonRules(entry);
                        break;

                    case "create-agent" when entry.Step.TakesIssues is true:
                        if (entry.Parent is not null || entry.Place is { IsRecovery: true })
                        {
                            _problems.Add($"{where} says takesIssues and is not a step of the flow's top level; it waits for every issue of the run, and a step inside one would wait for itself");
                        }
                        else if (Triages().Count == 0)
                        {
                            _problems.Add($"{where} says takesIssues, and no step is raised by pre-existing issues (raised: {WorkflowStep.RaisedByPreExisting}); there is no issue to wait for or to file");
                        }

                        break;

                    case "build":
                    case "test":
                    case "run":
                    case "check-mutations":
                    case "graphify-codebase":
                    case WorkflowStepTypes.ShardForm:
                        if (entry.Step.In is not null)
                        {
                            WorksIn(entry, entry.Step.In);
                        }

                        // The arms a sweep runs may be read where the step starts, as an expression the engine resolves -
                        // the item's own, from the record its builder answered - and a base names the commit whose copy it
                        // sweeps - a template naming one, or 'item', the newest commit the run's ledger gives this item -
                        // so the bytes are the item's own and never the main tree as it moves.
                        if (type.Type == "check-mutations")
                        {
                            if (entry.Step.Arms?.Expression is { } arms)
                            {
                                Expression(entry, arms, "arms");
                            }

                            // A base written empty is refused as every empty template is; 'item' is the work item of the
                            // nearest forEach around the step, the forEach of a workflow that uses this one among them, as
                            // the run's ledger attributes an item's commits (FlowItems): a sweep no forEach
                            // holds has no item whose commit it could sweep.
                            if (string.Equals(entry.Step.Base?.Trim(), SweepStepRunner.ItemBase, StringComparison.Ordinal)
                                && Found.NearestForEach(entry) is null)
                            {
                                _problems.Add($"{where}: base is 'item', the newest commit the run's ledger gives the work item the step is one of, and no group holding '{entry.Path}' runs a forEach; sweep a commit a template names, or move the step into the forEach whose items it sweeps");
                            }
                        }

                        if (type.Type == "test")
                        {
                            TestRules(entry, where);
                        }

                        // Each is read where the step starts, as an expression the engine resolves: the leg and the count
                        // a form is for, and the form an agent answered.
                        if (type.Type == WorkflowStepTypes.ShardForm)
                        {
                            Expression(entry, entry.Step.Leg ?? string.Empty, ShardFormStepRunner.LegKey);
                            Expression(entry, entry.Step.ShardsYielded ?? string.Empty, ShardSplit.ShardsKey);
                            Expression(entry, entry.Step.Form ?? string.Empty, ShardFormStepRunner.FormKey);
                        }

                        break;

                    case "anchor-balance":
                        if (entry.Step.Rows?.Expression is { } rows)
                        {
                            Expression(entry, rows, "rows");
                        }

                        break;

                    case "anchor-citations":
                        if (entry.Step.AnchorPaths?.Expression is { } paths)
                        {
                            Expression(entry, paths, "paths");
                        }
                        else if (FlowStepKeys.Misspelt(entry.Step.AnchorPaths?.Written ?? []) is { } misspeltPath)
                        {
                            // Each is compared as a citation names its file: one the file system reads past would hold the
                            // check to a file no citation names, and pass.
                            _problems.Add($"{where} names '{misspeltPath.Path}' in paths, which {misspeltPath.Why}");
                        }

                        break;

                    case "class-closure":
                        // The classes and the record are read where the step starts, as expressions the engine resolves;
                        // the thresholds of its homes' touches are whole numbers from one up - a home touched by no other
                        // hand needs no audit, and a hotspot of one touch is every home.
                        Expression(entry, entry.Step.Classes ?? string.Empty, "classes");
                        Expression(entry, entry.Step.Record ?? string.Empty, "record");

                        if (entry.Step.Arms?.Expression is { } listed)
                        {
                            Expression(entry, listed, "arms");
                        }

                        Positive(entry.Step.Touches, $"{where}: touches");
                        Positive(entry.Step.Hotspot, $"{where}: hotspot");

                        break;

                    case "route-findings":
                        // The findings are read where the step starts, as an expression the engine resolves: the review's
                        // own, each classed introduced or reopened by the reviewers that found them - and the item's classes
                        // and its record, whose ids are the classes a reopened finding may name.
                        Expression(entry, entry.Step.Findings ?? string.Empty, "findings");
                        Expression(entry, entry.Step.Classes ?? string.Empty, "classes");
                        Expression(entry, entry.Step.Record ?? string.Empty, "record");

                        break;

                    case ReviewDeltaStepRunner.StepType:
                        Expression(entry, entry.Step.Findings ?? string.Empty, "findings");
                        Expression(entry, entry.Step.Classes ?? string.Empty, "classes");
                        Expression(entry, entry.Step.Record ?? string.Empty, "record");

                        if (entry.Step.Within?.Expression is { } held)
                        {
                            Expression(entry, held, "within");
                        }

                        foreach (var pattern in entry.Step.Within?.Written ?? [])
                        {
                            if (GlobPattern.Problem(pattern) is { } typo)
                            {
                                _problems.Add($"{where} takes within: the pattern '{pattern}' {typo}");
                            }
                        }

                        // Each aspect is a reason step of the review, whose agent's record says what it read, and none of them
                        // starts before this step says what it is to read.
                        if (entry.Step.Review is { } review)
                        {
                            if (Sibling(entry, review) is not { Step.IsGroup: true } reviewing)
                            {
                                _problems.Add($"{where}: review names '{review}', which is no group declared beside it");
                            }
                            else
                            {
                                if (MembersOf(reviewing).FirstOrDefault(member => member.Step.Type != "reason") is { } other)
                                {
                                    _problems.Add($"{where}: review names '{review}', whose step '{other.Step.Name}' is {KindOf(other.Step)}; each step of the review is one aspect, a reason step");
                                }

                                if (!WaitsFor(reviewing, entry))
                                {
                                    _problems.Add($"{where}: review names '{review}', which waits for it neither directly nor through the steps it depends on; an aspect would start before this step says what it is to read");
                                }
                            }
                        }

                        break;

                    case "ci-read":
                    case "ci-wait":
                        Positive(entry.Step.Limit, $"{where}: limit");
                        Within(entry.Step.AppearSeconds, 30, 3_600, $"{where}: appearSeconds");
                        var waitHolds = Within(entry.Step.WaitMinutes, 1, 720, $"{where}: waitMinutes");
                        Within(entry.Step.PollSeconds, 10, 600, $"{where}: pollSeconds");

                        // One attempt of a wait waits as long as its waitMinutes say, and reads its checks once more as
                        // they end: a time limit not past that would end a wait that ran its course as incomplete, or race
                        // its own answer. Weighed only where both are in their ranges, each refused on its own otherwise.
                        if (type.Type == "ci-wait"
                            && limitHolds
                            && waitHolds
                            && entry.Step.TimeoutMinutes is { } limit
                            && (entry.Step.WaitMinutes ?? WorkflowStep.DefaultWaitMinutes) is var wait
                            && limit <= wait)
                        {
                            _problems.Add(string.Create(
                                System.Globalization.CultureInfo.InvariantCulture,
                                $"{where}: timeoutMinutes ({limit}) is not more than its waitMinutes ({wait}{(entry.Step.WaitMinutes is null ? ", the default" : string.Empty)}); one attempt waits that long for its checks, so its time limit is longer"));
                        }

                        break;

                    case "fold":
                    case "delete-agent":
                    case "refresh":
                    case "rebase":
                        FoldRules(entry);
                        break;

                    case "validate-plan":
                        if (entry.Step.Items is { } items)
                        {
                            Expression(entry, items, "items");
                        }

                        if (entry.Step.Scope is not null)
                        {
                            Expression(entry, entry.Step.Scope, "scope");
                        }

                        break;

                    case "commit":
                        // Where the configuration declares a template, the template writes the message and a step's own is
                        // not used: one definition then holds under a configuration with a template and one without.
                        if (entry.Step.Message is null && !_hasCommitTemplate)
                        {
                            _problems.Add($"{where} {Configuration.CommitTemplate.NoMessage}");
                        }

                        CommitVariablesWithoutATemplate(entry);
                        break;

                    case "pause":
                        PauseRules(entry);
                        break;

                    default:
                        break;
                }

                Templates(entry, type);
                Prompts(entry);
                Skills(entry);
            }
        }

        /// <summary>
        /// V61, the one boundary of a used workflow: the use whose world a read in a key of <paramref name="entry"/> is made
        /// in, or <see langword="null"/> in the flow's own. Every step under a use reads the called workflow's inputs and
        /// params as <c>input</c> and <c>param</c>, and no step of the workflow that called it: the use is the one around what the key reads among (<see cref="ReadsAmong"/>), as the run reads it
        /// (<see cref="FlowCoordinator"/>'s use at a scope). A use's <c>with</c>, <c>when</c> and <c>forEach</c>, and a
        /// repeat's <c>until</c>, <c>blocking</c> and <c>leftover</c>, are read in the world around it, the calling
        /// workflow's; its declared output's <c>from</c> in the used workflow's own.
        /// </summary>
        /// <param name="entry">The step whose key it is.</param>
        /// <param name="own">How the key is read, where it is a group's own; null for every other key, a template's read, and where the step itself is asked of. Never left out: a declared output's is the used workflow's.</param>
        private Entry? UseOf(Entry entry, FlowScope.OwnKey? own) => UseAround(ReadsAmong(entry, own));

        /// <summary>
        /// The group a key of <paramref name="entry"/> reads as one of the steps of: the entry itself, where the table reads
        /// the key inside the workflow it uses (<see cref="FlowScope.OwnKey.InTheUsedWorkflow"/>), else the group it is
        /// declared in, or <see langword="null"/> at the top level.
        /// </summary>
        private static Entry? ReadsAmong(Entry entry, FlowScope.OwnKey? own) => own is { InTheUsedWorkflow: true } ? entry : entry.Parent;

        /// <summary>
        /// The use whose inputs a step declared in <paramref name="scope"/> reads: the nearest of the place and the groups
        /// around it that uses a workflow, as the tree placed it (<see cref="FlowScope.Placed.User"/>), or
        /// <see langword="null"/> where none does, as at the flow's top level.
        /// </summary>
        private Entry? UseAround(Entry? scope) => scope?.Place?.User is { } user ? _uses[user] : null;

        /// <summary>
        /// The texts that declare the name <paramref name="named"/> for a step: the nearest use around it whose called
        /// workflow declares it, and else the run's own where the run does. Where neither does, the owner to name in
        /// the refusal: the nearest use around the step - the world it reads in - or the run.
        /// </summary>
        /// <param name="entry">The step reading <c>{text.&lt;named&gt;}</c>.</param>
        /// <param name="own">How the key it reads it in is read (<see cref="UseOf"/>).</param>
        /// <param name="named">The text's name.</param>
        private (string? Owner, IReadOnlyDictionary<string, string>? Texts) TextsFor(Entry entry, FlowScope.OwnKey? own, string named)
        {
            var nearest = UseOf(entry, own);

            if (TextsAround(nearest).TryGetValue(named, out var declaring))
            {
                return (declaring.Step.Use!.Name, declaring.Step.Use.Texts);
            }

            return _definition.Texts is { } texts && texts.ContainsKey(named) ? (null, texts) : (nearest?.Step.Use!.Name, null);
        }

        /// <summary>
        /// The use nearest <paramref name="use"/> - itself among them - whose called workflow declares each text, by the
        /// text's name: kept for each use, made from the one kept for the use around it with its own texts set over it, so
        /// each use is looked at once however deep the uses nest and however many steps read a text.
        /// </summary>
        /// <param name="use">A use, or <see langword="null"/> for the run's own steps, which no use holds.</param>
        private System.Collections.Immutable.ImmutableDictionary<string, Entry> TextsAround(Entry? use)
        {
            var unkept = new Stack<Entry>();
            var around = System.Collections.Immutable.ImmutableDictionary.Create<string, Entry>(StringComparer.Ordinal);

            for (var at = use; at is not null; at = UseOf(at, own: null))
            {
                // One step of the walk out: each use is kept once.
                Work.Step();

                if (_textsAround.TryGetValue(at, out var kept))
                {
                    around = kept;
                    break;
                }

                unkept.Push(at);
            }

            while (unkept.TryPop(out var next))
            {
                if (next.Step.Use!.Texts is { } own)
                {
                    around = around.SetItems(Work.Each(own.Keys).Select(name => KeyValuePair.Create(name, next)));
                }

                _textsAround[next] = around;
            }

            return around;
        }

        /// <summary>Checks every step that uses a workflow: the values it fills the workflow's inputs with, read as each input's kind declares.</summary>
        private void Uses()
        {
            foreach (var entry in _entries)
            {
                if (entry.Step.Use is { } use)
                {
                    UseRules(entry, use);
                }
            }
        }

        /// <summary>
        /// The values one use fills the inputs of the workflow it uses with - each with value, and the default of each
        /// input it leaves to one - read as the input's kind declares, where the use sits, as the run reads them when the
        /// use opens; the used workflow's recovery, held to the run's own recovery's rules; and the settings a use that
        /// governs itself applies, held to the run's own.
        /// </summary>
        private void UseRules(Entry entry, FlowUse use)
        {
            var where = Words(entry);
            var declared = use.Inputs.ToDictionary(input => input.Name, StringComparer.Ordinal);

            foreach (var name in entry.Step.With.Keys.Where(name => !declared.ContainsKey(name)))
            {
                _problems.Add($"{where} fills '{name}' with, and the workflow '{use.Name}' it uses declares no input of that name");
            }

            foreach (var input in use.Inputs.Where(input => input.Required && input.Default is null && !entry.Step.With.ContainsKey(input.Name)))
            {
                _problems.Add($"{where} names no '{input.Name}' in with, and the workflow '{use.Name}' it uses requires the input");
            }

            foreach (var input in use.Inputs)
            {
                // A default is read where the with value it stands for would be, whatever workflow wrote it: the caller's
                // inputs, params and texts, its step names found from the use's own place (FlowScope.OwnKey.AsEachOpens).
                // An empty default is the input not given, except where the kind is an expression's, which reads it as
                // one and says nothing.
                var given = entry.Step.With.TryGetValue(input.Name, out var with) ? with : input.Default;

                if (given is null || (with is null && given.Length == 0 && input.Kind != FlowInput.ValueKind))
                {
                    continue;
                }

                var key = FlowScope.OwnKey.Fill(input.Name, given: with is not null);
                FillRules(entry, use, input, given, key, $"{where}.{key}");
            }

            if (use.Recover is { } called)
            {
                RecoverRules(called, $"{where} uses the workflow '{use.Name}', whose ");
            }

            // A use that governs itself (useParentLimits: false) applies the used workflow's run-level keys to its
            // steps - every one but an amend, which is a run's own and is refused here, never silently dropped.
            if (use.Own is { } own)
            {
                if (own.Amends)
                {
                    _problems.Add($"{where} says useParentLimits: false on the workflow '{use.Name}' it uses, which declares an amend; an amend is a run's own - a request amended, or an answer changed, while it works - and no step of a run applies one");
                }

                GoverningRules(entry, use, own);
            }

            // Each declared output of the used workflow, checked as the workflow's own are, inside the use and after
            // every step of it (FlowScope.OwnKey.OnceTheUseEnds) - which is what a later step of the caller reads as the
            // use step's output - as the engine reads it there when the use ends.
            foreach (var output in use.Outputs)
            {
                Expression(AfterItsSteps(entry), output.From, FlowScope.OwnKey.Output(output.Name));
            }
        }

        /// <summary>
        /// One value a use fills an input of the workflow it uses with - its with value, or the input's default - read as
        /// the input's kind declares, where the use sits: an expression for a <c>value</c>, a template written whole for a
        /// <c>text</c>, a path of the used workflow's directory for a <c>file</c>, and a single name for a <c>step</c>.
        /// </summary>
        /// <param name="entry">The step that uses the workflow.</param>
        /// <param name="use">The workflow it uses.</param>
        /// <param name="input">The input filled.</param>
        /// <param name="value">What fills it.</param>
        /// <param name="key">The key the value is said under, after the use's path (<see cref="FlowScope.OwnKey.Fill"/>).</param>
        /// <param name="what">The value as a refusal names it.</param>
        private void FillRules(Entry entry, FlowUse use, FlowInput input, string value, string key, FormattableString what)
        {
            switch (input.Kind)
            {
                case FlowInput.TextKind:
                    // Filled as a template is when the use opens: one not written whole fails the use there.
                    if (WorkflowExpressions.TemplateSyntaxProblem(value) is { } broken)
                    {
                        _problems.Add($"'{entry.Path}.{key}' is not written whole: {broken}, and nothing it reads past there would be checked");
                        break;
                    }

                    CheckedPlaceholders(value, $"{entry.Spelt}.{key}", new(), entry, key, read => CheckRead(entry, key, read, $"{entry.Spelt}.{key}"));

                    break;

                case FlowInput.FileKind:
                    if (value.Length == 0 || value.Contains('{') || value.Contains(':') || value.StartsWith('/') || value.StartsWith('\\') || value.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(part => part is "." or ".."))
                    {
                        _problems.Add($"{what} is '{value}', which is no path relative to the directory of the workflow '{use.Name}' it uses; a file input is such a path, read inside that directory");
                    }

                    break;

                case FlowInput.StepKind:
                    StepInputRules(entry, use, value, what);
                    break;

                default:
                    Expression(entry, value, key);
                    break;
            }
        }

        /// <summary>
        /// The place a read of the use <paramref name="use"/> once every step of it may have run is made from: a declared
        /// output's <c>from</c>, read when the use ends - inside it, as the table says of that key
        /// (<see cref="FlowScope.OwnKey.OnceTheUseEnds"/>). One place for each use, made the first time it is asked and
        /// kept (<see cref="_afterItsSteps"/>): what a declared output yields is typed once for it (<see cref="Yield"/>, keyed
        /// by the very place), however many steps read the output.
        /// </summary>
        private Entry AfterItsSteps(Entry use)
        {
            if (!_afterItsSteps.TryGetValue(use, out var after))
            {
                after = _afterItsSteps[use] = new Entry(use.Step, use.Place, AfterEveryStep, use.Parent);
            }

            return after;
        }

        /// <summary>The place each use's reads after every step of it are made from (<see cref="AfterItsSteps"/>), by the very use.</summary>
        private readonly Dictionary<Entry, Entry> _afterItsSteps = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// One <c>step</c>-kind value a use fills an input with - its with value or the input's default: a single name,
        /// which where a step of the used workflow reads it into <c>onFailure</c> is one of the failure policies, and where
        /// into <c>then</c> a step of the caller it sees - so a policy names a recovery to reach, and a name a step beside
        /// the use. The recovery a policy reaches is the one a failure of a step of the used workflow reaches
        /// (<see cref="RecoveryFrom"/>): the used workflow's own, or that of a workflow around it.
        /// </summary>
        private void StepInputRules(Entry entry, FlowUse use, string value, FormattableString what)
        {
            if (value.Length == 0 || value.Contains('{') || value.Contains('.') || value.Contains('/') || value.Contains('\\') || value.Contains(' '))
            {
                _problems.Add($"{what} is '{value}', which is no single name: a step input is one word, the policy a step's onFailure takes or the step a handler's then sends the run to");
                return;
            }

            if (WorkflowStep.FailurePolicies.Contains(value, StringComparer.Ordinal))
            {
                if (value == WorkflowStep.Recover && RecoveryFrom(entry) is null)
                {
                    _problems.Add($"{what} is 'recover', and neither the workflow '{use.Name}' it uses nor the calling workflow declares a recover; one of them must, for the failures it hands there");
                }

                return;
            }

            if (Scope(entry, value) is null)
            {
                _problems.Add($"{what} is '{value}', which is no step the use sees and no failure policy; a step input names a step beside the use, or one of {string.Join(", ", WorkflowStep.FailurePolicies.Select(known => $"'{known}'"))}");
            }
        }

        /// <summary>The keys every step takes, group or typed step alike.</summary>
        private void CommonStepRules(Entry entry)
        {
            var step = entry.Step;
            var where = Words(entry, step.IsGroup ? "group" : "step");

            Within(step.Retries, 1, 20, $"{where}: retries");
            HandlerRules(entry, where);

            if (step.OnFailure is { } policy && policy.Contains('{'))
            {
                // V62, the one place a failure policy is read rather than written: a step of a workflow used as a step
                // takes it from one of the used workflow's step-kind inputs, filled by the use - every other step says
                // one of the policies itself. What the use fills it with is known where the file is read, and is one
                // of the policies: an input it fills with nothing, and gives no default, would leave the step's failure
                // to go where a step that wrote nothing's goes, in silence.
                if (UseOf(entry, own: null) is not { Step.Use: { } use })
                {
                    _problems.Add($"{where} reads its onFailure from '{policy}', and only a step of a workflow used as a step does: a step of the workflow itself says one of {string.Join(", ", WorkflowStep.FailurePolicies.Select(known => $"'{known}'"))}");
                }
                else if (InputRead(entry, policy, FlowInput.StepKind) is not { } read)
                {
                    _problems.Add($"{where} reads its onFailure from '{policy}', which is not one read of a step-kind input; it is {{input.<name>}} whole, the name of an input the workflow '{use.Name}' declares of the kind 'step'");
                }
                else if (read.Given is not { Length: > 0 } given)
                {
                    _problems.Add($"{where} reads its onFailure from '{policy}', and '{read.Holder.Path}' fills the input with no name; a step's onFailure is one of {string.Join(", ", WorkflowStep.FailurePolicies.Select(known => $"'{known}'"))}, and the use fills it with one");
                }
                else if (!given.Contains('{') && !WorkflowStep.FailurePolicies.Contains(given, StringComparer.Ordinal))
                {
                    _problems.Add($"{where} reads its onFailure from '{policy}', which '{read.Holder.Path}' fills with '{given}', and that is none of {string.Join(", ", WorkflowStep.FailurePolicies.Select(known => $"'{known}'"))}");
                }
            }

            foreach (var (askedKey, askedWith) in new[] { ("prompt", step.Prompt), ("resumePrompt", step.ResumePrompt) })
            {
                if (askedWith is null || !askedWith.Contains('{'))
                {
                    continue;
                }

                // V63, the one place a file a step is asked with is read rather than written: a step of a workflow
                // used as a step is asked with a file one of the used workflow's file-kind inputs names, filled by
                // the use - every other step names its file itself.
                if (UseOf(entry, own: null) is not { Step.Use: { } use })
                {
                    _problems.Add($"{where} is asked with '{askedWith}', and only a step of a workflow used as a step reads its {askedKey} so: it is {{input.<name>}} whole, the name of an input the used workflow declares of the kind 'file'");
                }
                else if (InputRead(entry, askedWith, FlowInput.FileKind) is not { } read)
                {
                    _problems.Add($"{where} is asked with '{askedWith}', which is not one read of a file-kind input; it is {{input.<name>}} whole, the name of an input the workflow '{use.Name}' declares of the kind 'file'");
                }
                else if (read.Given is not { Length: > 0 } file || file.Contains('{'))
                {
                    _problems.Add($"{where} is asked with '{askedWith}', and '{read.Holder.Path}' fills the input with no path; a step is asked with a file, and the use fills it with one");
                }
            }

            // A failure given to the recovery reaches the one the run finds for it (RecoveryFrom): a step of that
            // recovery gives it its own failure, and so calls itself - written out, or read from an input its use fills
            // with recover. Where a written recover reaches none, it is said here; where a use's fill does, it is said
            // where the use fills it.
            if (step.OnFailure is { } own && PolicyFilled(entry, own) == WorkflowStep.Recover)
            {
                var reached = RecoveryFrom(entry.Parent);
                var filled = own.Contains('{') && InputRead(entry, own, FlowInput.StepKind) is { } read
                    ? new Said(() => $", which reads its onFailure from '{own}', filled with '{WorkflowStep.Recover}' by '{read.Holder.Path}',")
                    : null;

                if (reached is null && filled is null)
                {
                    _problems.Add($"{where} gives its failure to the recovery (onFailure: recover), and neither the workflow nor any workflow it uses around it declares a recover; declare one, or say what the failure does");
                }
                else if (reached is not null && reached.Owns(entry))
                {
                    _problems.Add(CallsItself(new Said(() => $"{where}{filled}"), "is a step of the recovery and gives its failure to the recovery"));
                }
            }

            // A reasoning step is never recovered, by its own word or a group's, written out or read from an input its use
            // fills with recover: its agent is tried again and on its fallback, an account at its limit or a provider that
            // fails pauses the run, and what still fails is asked.
            if (step.Type == "reason" && EffectiveOnFailure(entry) is { Policy: WorkflowStep.Recover } recovered)
            {
                var filledBy = recovered.Written.Contains('{') && InputRead(recovered.Owner, recovered.Written, FlowInput.StepKind) is { } read
                    ? read.Holder.Path
                    : null;

                _problems.Add((ReferenceEquals(recovered.Owner, entry), filledBy) switch
                {
                    (true, null) => $"{where} is a reasoning step and gives its failure to the recovery; a reasoning step is never recovered - its agent is tried again and on its fallback, and what still fails is asked: say pause",
                    (true, { } holder) => $"{where} reads its onFailure from '{recovered.Written}', filled with '{WorkflowStep.Recover}' by '{holder}', and a reasoning step is never recovered - its agent is tried again and on its fallback, and what still fails is asked: say pause",
                    (false, null) => $"{where} is a reasoning step, and its failure would go to the recovery by the onFailure of '{recovered.Owner.Path}'; a reasoning step is never recovered - say pause on it",
                    (false, { } holder) => $"{where} is a reasoning step, and its failure would go to the recovery by the onFailure of '{recovered.Owner.Path}', '{recovered.Written}' filled with '{WorkflowStep.Recover}' by '{holder}'; a reasoning step is never recovered - say pause on it",
                });
            }

            if (step.DependsOn.Any(name => string.Equals(name, step.Name, StringComparison.Ordinal)))
            {
                _problems.Add($"{where} depends on itself; a step waits for what runs before it, and this one would wait for itself");
            }

            foreach (var duplicated in step.DependsOn.GroupBy(name => name, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key))
            {
                _problems.Add($"{where} depends on '{duplicated}' more than once");
            }

            foreach (var name in step.DependsOn)
            {
                if (Sibling(entry, name) is not { } dependency)
                {
                    _problems.Add($"{where} depends on '{name}', which is no step declared beside it; a step waits for its own siblings, and a step of another group is waited for by the group that holds it");
                    continue;
                }

                if (dependency.Order > entry.Order)
                {
                    _problems.Add($"{where} depends on '{name}', which is declared after it; steps are declared in the order they run, and a dependency declared after the step that waits for it is met never or too late");
                }

                if (dependency.Step.Always is true)
                {
                    _problems.Add($"{where} depends on '{name}', an always step; an always step is started by the end of the session, and no step waits for it");
                }
            }

            if (step.When is not null)
            {
                Expression(entry, step.When, "when");
            }

            foreach (var (kind, answer) in step.Answers)
            {
                AnswerRules(kind, answer, where, entry);
            }
        }

        /// <summary>What a handler's keys say: that its source is beside it, its codes are codes, and where it sends the run.</summary>
        private void HandlerRules(Entry entry, Said where)
        {
            var step = entry.Step;

            if (step.On is null)
            {
                if (step.Then is not null)
                {
                    _problems.Add($"{where} says then without on; then is where a handler sends the run when it is done, and a step the schedule starts has nothing to send back");
                }

                if (step.MaxVisits is not null)
                {
                    _problems.Add($"{where} says maxVisits without on; it bounds how often a handler is raised, and the schedule starts a step once");
                }

                return;
            }

            var raisedBy = step.On;

            if (string.Equals(raisedBy.Step, step.Name, StringComparison.Ordinal))
            {
                _problems.Add(CallsItself(where, "is raised by its own ending"));
            }
            else if (Sibling(entry, raisedBy.Step) is not { } source)
            {
                _problems.Add($"{where} is raised by '{raisedBy.Step}', which is no step declared beside it; a handler is raised by its own siblings");
            }
            else if (source.Step.Always is true)
            {
                _problems.Add($"{where} is raised by '{raisedBy.Step}', an always step; an always step runs at the session's end, when nothing is left to handle its ending");
            }

            if (raisedBy.Codes.Any(code => code is < 1 or > 255))
            {
                _problems.Add($"{where} is raised by the codes {string.Join(", ", raisedBy.Codes)}, and an exit code is from 1 to 255");
            }

            foreach (var duplicated in raisedBy.Codes.GroupBy(code => code).Where(group => group.Count() > 1).Select(group => group.Key))
            {
                _problems.Add($"{where} is raised by the code {duplicated} more than once");
            }

            if (raisedBy.Codes.Count > 0 && raisedBy.Outcome == "success")
            {
                _problems.Add($"{where} is raised by a success with codes; a step that ended done ended with 0, and codes are a failure's");
            }

            if (step.DependsOn.Count > 0)
            {
                _problems.Add($"{where} is raised by '{raisedBy.Step}' and also depends on {string.Join(", ", step.DependsOn.Select(name => $"'{name}'"))}: a handler waits for its source's ending and for nothing else");
            }

            if (step.Always is true)
            {
                _problems.Add($"{where} is raised by '{raisedBy.Step}' and is always; an always step is started by the end of the session, never by a step");
            }

            Within(step.MaxVisits, 1, 20, $"{where}: maxVisits");

            if (step.Then is not { } written)
            {
                return;
            }

            // A handler of a used workflow may take its target from a step-kind input of that workflow, filled by the
            // use: where the value is known where the file is read, the target is checked as a written one is.
            var then = written;

            if (written.Contains('{'))
            {
                if (InputRead(entry, written, FlowInput.StepKind) is not { } read)
                {
                    _problems.Add($"{where} sends the run to '{written}', which is not one read of a step-kind input; a handler's then is a step's name, or {{input.<name>}} whole for one a used workflow's step input fills");
                    return;
                }

                if (read.Given is not { Length: > 0 } given)
                {
                    _problems.Add($"{where} sends the run to '{written}', and '{read.Holder.Path}' fills the input with no name; a handler's then is a step's name, and the use fills it with one");
                    return;
                }

                if (given.Contains('{'))
                {
                    // No single name, refused where the use fills it.
                    return;
                }

                then = given;
            }

            if (AlwaysAround(entry) is { } always)
            {
                _problems.Add($"{where} sends the run to '{then}' from inside the always group '{always.Path}'; an always group runs once, at the session's end, and is never gone back over");
            }

            if (string.Equals(then, step.Name, StringComparison.Ordinal))
            {
                _problems.Add(CallsItself(where, "sends the run back to itself"));
            }
            else if (ThenOf(entry) is not { } sent)
            {
                _problems.Add($"{where} sends the run to '{then}', which is no step it sees; a redirect goes to a step beside it or beside a group around it, never into a group from outside");
            }
            else if (sent.Step.Step.Raised is not null)
            {
                _problems.Add($"{where} sends the run to '{sent.Step.Path}', which is raised by a pre-existing issue and never scheduled; nothing sends the run to it");
            }
            else if (sent.Step.Step.Always is true)
            {
                _problems.Add($"{where} sends the run to '{then}', an always step, which runs once at the session's end and is never gone back to");
            }
            else if (NameBeside(entry, sent.Holder, sent.Step) is { } holder && sent.Step.Step.DependsOn.Contains(holder, StringComparer.Ordinal))
            {
                _problems.Add($"{where} sends the run to '{then}', which depends on '{holder}', the group the handler is in: it waits for that group, and would start no sooner");
            }
        }

        /// <summary>Checks what one group holds: its loop, its gathers, and the two together.</summary>
        private void GroupRules(Entry entry)
        {
            var step = entry.Step;
            var where = Words(entry, "group");

            if (step.ForEach is not null && step.Repeat is not null)
            {
                _problems.Add($"{where} says both forEach and repeat; a group runs its steps once for each work item, or again and again until its bound is met, and a group that did both would never tell which it was doing");
            }

            if (step.Gather.Count > 0 && (step.ForEach is not null || step.Repeat is not null))
            {
                _problems.Add($"{where} gathers and loops; gather is a block's, which runs its steps once and gathers what they wrote into one list");
            }

            GatherNames(entry);

            if (step.Repeat is { } repeat)
            {
                var hasIterations = repeat.MaxIterations is not null;
                var hasRounds = repeat.Rounds is not null;

                if (hasIterations && hasRounds)
                {
                    _problems.Add($"{where} repeats to maxIterations {repeat.MaxIterations} and to rounds {repeat.Rounds}; one bound says the most iterations, the other says the rounds to follow and what keeps the loop going past them, and a loop with both would never tell which it was asked");
                }

                if (!hasIterations && !hasRounds)
                {
                    _problems.Add($"{where} repeats with no bound; give maxIterations, or rounds with blocking, so the loop always has an end");
                }

                if (hasRounds && repeat.Blocking is null)
                {
                    _problems.Add($"{where} repeats in rounds and says no blocking; blocking is what says, past the rounds, whether what is left must still be dealt with, and a loop without it would end with the rounds whatever was left");
                }

                if (!hasRounds && (repeat.Blocking is not null || repeat.BlockersLimitRounds is not null || repeat.BlockersUnbounded))
                {
                    _problems.Add($"{where} says {(repeat.Blocking is not null ? "blocking" : "blockersLimitRounds")} without rounds; past the rounds is the only place either is read");
                }

                // A loop's own keys are read once an iteration has ended, from the group's own place
                // (FlowScope.OwnKey.OnceItsMembersRan): its members are read by their bare names there, as a member reads
                // its siblings.
                var whole = Expression(entry, repeat.Until, FlowScope.OwnKey.Until);

                // An until is read once each iteration has ended, to say whether another is needed: one that reads none of
                // what the iterations produce says the same after every one of them.
                if (whole && !WorkflowExpressions.ReadsOf(repeat.Until).Any(read => ReadsOwnSteps(entry, FlowScope.OwnKey.Until, read)))
                {
                    _problems.Add($"{where} repeats until '{repeat.Until}', which reads nothing its own steps produce; no iteration could change what it says, so the loop would stop after its first or run to its bound");
                }

                var blockingWhole = repeat.Blocking is not null && Expression(entry, repeat.Blocking, FlowScope.OwnKey.Blocking);
                var leftoverWhole = repeat.Leftover is not null && Expression(entry, repeat.Leftover, FlowScope.OwnKey.Leftover);

                Within(repeat.MaxIterations, 1, 20, $"{where}: repeat.maxIterations");
                Within(repeat.Rounds, 1, 20, $"{where}: repeat.rounds");
                Within(repeat.BlockersLimitRounds, 1, 20, $"{where}: repeat.blockersLimitRounds");

                if (repeat.BlockersUnbounded && _definition.Budget is null)
                {
                    _problems.Add($"{where}: repeat.blockersLimitRounds is false and the workflow has no budget: nothing would bound the loop");
                }

                if (repeat.DecideAfter is { } decide)
                {
                    // The deciding step is a direct step of the repeated group, one the schedule draws in its course:
                    // the loop reads its decision at that step's ending, so a step that never ends in the course of an
                    // iteration - a handler, a step raised by an issue, an always step - would leave it undecided.
                    if (entry.Step.Steps.FirstOrDefault(member => string.Equals(member.Name, decide, StringComparison.Ordinal)) is not { } decider)
                    {
                        _problems.Add($"{where} decides after '{decide}', which is no step of the group it repeats");
                    }
                    else if (decider.On is not null || decider.Raised is not null || decider.Always == true)
                    {
                        _problems.Add($"{where} decides after '{decide}', which never runs in the course of an iteration - {(decider.On is not null ? "a handler" : decider.Raised is not null ? "a step raised by an issue" : "an always step")} - so the loop would read its decision nowhere; name a step the schedule draws");
                    }
                    else if (EntryUnder(entry, decide) is { } deciding)
                    {
                        DecisionRules(entry, deciding, [(FlowScope.OwnKey.Until, whole ? repeat.Until : null), (FlowScope.OwnKey.Blocking, blockingWhole ? repeat.Blocking : null), (FlowScope.OwnKey.Leftover, leftoverWhole ? repeat.Leftover : null)]);
                    }
                }
            }

            if (step.ForEach is not null)
            {
                var before = _problems.Count;

                Expression(entry, step.ForEach, "forEach");

                if (_problems.Count > before)
                {
                    _refusedForEach.Add(entry.Place!.Same);
                }
            }
        }

        /// <summary>
        /// V64 and V65, a repeat that decides after one of its steps (<c>decideAfter</c>): the loop reads its decision -
        /// its <c>until</c>, its <c>blocking</c>, its bound, and its <c>leftover</c> where it ends - where that step of the
        /// iteration ends, so what they read of the iteration is the deciding step and the steps it waits for, which have
        /// ended by then (V64): any other step of it may not have run, and would read nothing. And the iteration is ended
        /// where the loop ends there, so every other step of it runs before the deciding step - is one it waits for - or
        /// after it - waits for it (V65): one beside it, ordered neither way, could still be running when the loop ends,
        /// and run on in an iteration that has ended. An always step runs after its group's end, never in its course, and
        /// a step raised by an issue is refused in a group for itself; neither is held to the order.
        /// </summary>
        /// <param name="group">The repeated group.</param>
        /// <param name="deciding">The step it decides after, one of its own the schedule draws.</param>
        /// <param name="keys">The loop's keys read at the decision, each with its expression where it is written whole.</param>
        private void DecisionRules(Entry group, Entry deciding, IReadOnlyList<(string Key, string? Expression)> keys)
        {
            var decider = deciding.Step.Name;

            foreach (var (key, expression) in keys)
            {
                if (expression is null)
                {
                    continue;
                }

                foreach (var read in WorkflowExpressions.ReadsOf(expression).Where(read => !WorkflowExpressions.IsRoot(read.Root)))
                {
                    if (Resolve(group, read, FlowScope.OwnKey.Of(key)) is not { Step: var resolved } || !group.Owns(resolved) || MemberOf(group, resolved) is not { } member)
                    {
                        continue;
                    }

                    if (!ReferenceEquals(member, deciding) && !WaitsFor(deciding, member))
                    {
                        _problems.Add($"'{group.Path}.{key}' reads '{read.Whole}', and '{member.Path}' is neither '{decider}' nor a step it waits for: the loop decides where '{decider}' ends (decideAfter), and '{member.Step.Name}' may not have run by then - read what '{decider}' found, or what a step it waits for found");
                    }
                }
            }

            foreach (var member in MembersOf(group).Where(member => !ReferenceEquals(member, deciding) && member.Step.Always is not true && member.Step.Raised is null))
            {
                if (!WaitsFor(deciding, member) && !WaitsFor(member, deciding))
                {
                    _problems.Add($"group '{group.Path}' decides after '{decider}', and its step '{member.Step.Name}' neither waits for it nor is waited for by it: the loop may end where '{decider}' ends while '{member.Step.Name}' still runs beside it - make '{decider}' wait for it, or make it wait for '{decider}'");
                }
            }
        }

        /// <summary>Every step declared directly in <paramref name="group"/>, in the order declared: found for every group in one walk over the steps the first time one asks.</summary>
        private IEnumerable<Entry> MembersOf(Entry group)
            => (_members ??= _entries.Where(member => member.Parent is not null).ToLookup(member => member.Parent!))[group];

        /// <summary>
        /// The step declared directly in <paramref name="group"/> that is <paramref name="step"/> or holds it; null where the
        /// group does not hold it. Asked of a step a read of the group reaches inside it, it walks out no further than the
        /// read walked in - one place for each segment of the read.
        /// </summary>
        private static Entry? MemberOf(Entry group, Entry step)
        {
            for (var at = step; at is not null; at = at.Parent)
            {
                if (ReferenceEquals(at.Parent, group))
                {
                    return at;
                }
            }

            return null;
        }

        /// <summary>
        /// Whether <paramref name="read"/>, in the expression of <paramref name="key"/> of the group <paramref name="group"/>,
        /// reads what one of the group's own steps produces: a member's output or facts, or the previous iteration's.
        /// </summary>
        private bool ReadsOwnSteps(Entry group, string key, WorkflowExpressions.Read read)
        {
            if (read.Root == "previous")
            {
                return true;
            }

            return !WorkflowExpressions.IsRoot(read.Root) && Resolve(group, read, FlowScope.OwnKey.Of(key)) is { } resolved && group.Owns(resolved.Step);
        }

        private void ReasonRules(Entry entry)
        {
            var step = entry.Step;
            var where = Words(entry);
            var resumesItself = ResumeChain.ResumesItself(step);
            var resumesAnother = step.Resume is not null && !resumesItself;

            // The agent definition a reason step works by is the one at the root of its chain of work, read as its run reads
            // it (ResumeChain.Root): its own where it begins its own work - resuming no step, or itself - and else that of
            // the step whose work it goes on with. A root that names none is refused once, at the root, never again at
            // each step that goes on with it; a resume that leads to no reason step is refused below for that.
            if (!resumesAnother && ResumeChain.RootOf(_tree, entry.Place!).Agent is null)
            {
                _problems.Add(resumesItself
                    ? $"{where} names no agent and resumes itself; a step that goes on with its own work works by the agent definition it began it with, which it names"
                    : $"{where} names no agent and resumes no step; a reason step runs an agent of its own, or goes on with the agent of the step it resumes");
            }

            if (step.Resume is not null)
            {
                var resumed = Scope(entry, step.Resume);

                if (resumed is null)
                {
                    _problems.Add($"{where} resumes '{step.Resume}', which is no step an enclosing group declares");
                }
                else if (resumed.Step.Type != "reason")
                {
                    _problems.Add($"{where} resumes '{step.Resume}', which is a {resumed.Step.Type ?? "group"} step; only a reason step leaves a conversation to go on with");
                }
                else if (resumed.Order > entry.Order)
                {
                    _problems.Add($"{where} resumes '{step.Resume}', which is declared after it; work cannot be gone on with before it is begun");
                }
                else if (resumesItself && !RunsAgain(entry))
                {
                    _problems.Add($"{where} resumes itself and runs once; a step goes on with its own work only where it runs again - inside a repeat, where a handler's then sends the run back to it, or as a step of the recovery");
                }
            }

            // Another's work runs in that step's agent, on its model and in its worktree: a step that goes on with it says
            // none of them, and writes what that step writes.
            if (resumesAnother && ResumedKeys(step) is [_, ..] named)
            {
                _problems.Add($"{where} resumes '{step.Resume}' and names {string.Join(", ", named)}; a step that goes on with another's work runs in that step's agent, on its model and in its worktree, and names none of agent, client, tier, model, access, in or writes");
            }

            if (step.ResumePrompt is not null && !resumesItself)
            {
                _problems.Add($"{where} says resumePrompt and does not resume itself; resumePrompt is what a step that goes on with its own work is asked with when it runs again, and any other step is asked with its prompt");
            }

            // V55: a step's search names the sources its web_search asks. One that goes on with another's work asks the
            // sources that step's search names, its conversation's tool listing them, and names none of its own. Whether the
            // step's agent has the web is its definition's to say, read with the definitions.
            if (step.Search is { } search)
            {
                if (resumesAnother)
                {
                    _problems.Add($"{where} resumes '{step.Resume}' and says search; a step that goes on with another's work asks the sources that step's search names, and names none of its own");
                }
                else
                {
                    // The words are made only where the lists hold a problem that says them.
                    var owner = new Said(() => $"the search of {where}");

                    _problems.AddRange(_search is { } sources
                        ? sources.ListProblems(search, owner, new Said(() => $"{where} searches"))
                        : Web.Search.WebSearchSources.TwiceProblems(search, owner));
                }
            }

            // The issues a step files are its conversation's to file: a step that goes on with it is given what it is given, and
            // what one files is folded with the work of the agent it writes as.
            if (step.FilesIssues is not null && resumesAnother)
            {
                _problems.Add($"{where} resumes '{step.Resume}' and says filesIssues; a step that goes on with another's work files issues where that step does, and says nothing of its own");
            }
            else if (step.FilesIssues is true && step.Access != "write")
            {
                _problems.Add($"{where} says filesIssues and only reads; an issue is filed with the work it is folded with: say access: write, and the agent it works in");
            }

            // V53: the graph a step asks is the run's own, made by a graphify-codebase step upstream of the step that
            // asks it - or, in the recovery and in a raised step, ended before it - and a step that goes on with another's work asks the
            // graph that step's conversation holds, saying none of its own. V54: each graph key only where it does
            // something - the cap and the pack's seed only where a pack is given, the narrowing of reads only under the
            // tool, and the tool only where the step's agent reads.
            GraphRules(entry, where, resumesAnother);

            if (step.Independent is true && step.Resume is not null)
            {
                _problems.Add($"{where} is independent and resumes '{step.Resume}'; independence is never being given the author's work, and resuming is going on with exactly that");
            }

            // A step that goes on with another's work has that step's access, worktree and writes, and was refused above for
            // naming any of them.
            if (!resumesAnother)
            {
                AccessRules(entry, where);
            }

            CommitRules(entry, where, resumesAnother);

            if (step.AskRounds is not null && step.Ask is not true)
            {
                _problems.Add($"{where} says askRounds without ask; how often a step may ask is a step that asks's own bound");
            }

            Within(step.AskRounds, 1, 5, $"{where}: askRounds");
            Within(step.BackoffSeconds, 1, WorkflowStep.MostBackoffSeconds, $"{where}: backoffSeconds");
            ModelRules(step.Tier, step.Model, $"{where}");
            PreExistingRules(entry, where);
        }

        /// <summary>A reasoning step's own access: one that writes works in the worktree it names, and one that reads names none and writes nothing.</summary>
        private void AccessRules(Entry entry, Said where)
        {
            var step = entry.Step;

            if (step.Access == "write")
            {
                if (step.In is null)
                {
                    _problems.Add($"{where} writes and names no 'in'; a writing step works in an agent's worktree, and the create-agent step that made it is the one to name");
                }
                else
                {
                    WorksIn(entry, step.In);
                }
            }
            else
            {
                if (step.In is not null)
                {
                    _problems.Add($"{where} reads and names 'in'; a reading step works as an agent of its own that only reads, never in a worktree a create-agent step made");
                }

                if (step.Writes is not null)
                {
                    _problems.Add($"{where} names writes and only reads; a step that writes says access: write and names the create-agent step it works in");
                }
            }

            if (step.Writes?.Expression is { } writes)
            {
                Expression(entry, writes, "writes");
            }
            else
            {
                // V32's other half, where the key lives: a reason step's written-out writes are patterns, and a
                // pattern that could name nothing is a typo the run would refuse at its start.
                foreach (var pattern in step.Writes?.Written ?? [])
                {
                    if (GlobPattern.Problem(pattern) is { } typo)
                    {
                        _problems.Add($"{where} names the pattern '{pattern}' in writes, and it {typo}");
                    }
                }
            }
        }

        /// <summary>
        /// The commit a reason step's tree starts at (<c>commit</c>) is a reading step's alone: the tree it names is the one
        /// the engine's own read-only agent is given, brought there as the step starts. A step that writes, or works in a
        /// worktree a create-agent step made - by its own keys, or by those of the step whose work it goes on with, whose
        /// agent it works as - works where its work is folded from, which nothing brings to a commit, and is refused naming
        /// one rather than starting in a tree the key does not say.
        /// </summary>
        /// <param name="entry">The reason step.</param>
        /// <param name="where">The step's path, as its problems name it.</param>
        /// <param name="resumesAnother">Whether the step goes on with another step's work.</param>
        private void CommitRules(Entry entry, Said where, bool resumesAnother)
        {
            var step = entry.Step;

            if (step.Commit is null)
            {
                return;
            }

            var root = resumesAnother ? ResumeChain.RootOf(_tree, entry.Place!) : step;

            if (root.Access != "write" && root.In is null)
            {
                return;
            }

            var does = root.Access == "write" ? "writes" : $"works in '{root.In}'";
            var whose = resumesAnother ? $"goes on with the work of '{step.Resume}', which {does}," : does;

            _problems.Add(
                $"{where} {whose} and names commit; a tree starts at a commit only where its step only reads - the engine's own read-only "
                + "agent's, brought there as the step starts - and a worktree a create-agent step made holds work that is folded, which no step brings to a commit");
        }

        /// <summary>
        /// V53 and V54 over a reason step's four graph keys: the graph a step asks is the run's own, made by a
        /// graphify-codebase step upstream of it - or, in the recovery and in a raised step, declared (<see cref="GraphifyUpstream"/>) - and a
        /// step that goes on with another's work asks the graph that step's conversation holds, its mode that step's,
        /// saying none of its own while it may say <c>graphFrom</c> and <c>graphPromptTokens</c> for its own pack; each
        /// key only where it does something, judged by the mode the run resolves - the pack's cap and seed only where a
        /// pack is given, the narrowing of reads only under the tool, and the tool only where the step's agent reads -
        /// and a seed that names a step one the step can see, never a step named like a seed's word.
        /// </summary>
        /// <param name="entry">The reason step.</param>
        /// <param name="where">The step's path, as its problems name it.</param>
        /// <param name="resumesAnother">Whether the step goes on with another step's work.</param>
        private void GraphRules(Entry entry, Said where, bool resumesAnother)
        {
            var step = entry.Step;
            var upstream = GraphifyUpstream(entry);
            var mode = GraphModeOf(entry);

            if (step.Graph is "map" or "tools" && !upstream)
            {
                _problems.Add($"{where} says graph: {step.Graph}, and no graphify-codebase step is upstream of it; the graph a step asks is the run's own, made upstream of it - or, in the recovery and in a raised step, ended before it");
            }

            if (resumesAnother && step.Graph is not null)
            {
                _problems.Add($"{where} resumes '{step.Resume}' and says graph; a step that goes on with another's work asks the graph that step's conversation holds, and may say graphFrom and graphPromptTokens for its own pack");
            }

            if (resumesAnother && step.GraphReads is not null)
            {
                _problems.Add($"{where} resumes '{step.Resume}' and says graphReads; the narrowing of a step's reads is its conversation's own, begun where the step it goes on with began");
            }

            if (step.GraphReads is not null && mode != "tools")
            {
                _problems.Add($"{where} says graphReads and its graph is {mode}; the narrowing of reads holds a step's whole-file reads to the graph only where it is given the tool (graph: tools)");
            }

            if (step.Graph == "tools" && WorksAs(entry).Definition is { } definition && !definition.May.Contains("read"))
            {
                _problems.Add($"{where} says graph: tools and its agent does not read; the graph tool is an agent's read turned to the graph, and an agent that cannot read is given the map alone");
            }

            var pack = mode != "off";

            if (step.GraphPromptTokens is not null && !pack)
            {
                _problems.Add($"{where} says graphPromptTokens and no pack is given it; the cap does nothing where a step asks no graph");
            }

            if (step.GraphFrom is { } from)
            {
                if (!pack)
                {
                    _problems.Add($"{where} says graphFrom and no pack is given it; where a pack starts from does nothing where a step asks no graph");
                }
                else if (WorkflowStep.GraphFromWords.Contains(from, StringComparer.Ordinal))
                {
                    // The word means the seed: a step named like it is never the one a graphFrom names, and is said so
                    // where the name finds one, rather than seeding from the word in silence.
                    if (Scope(entry, from) is { Step.Type: "reason" } named)
                    {
                        _problems.Add($"{where} says graphFrom: '{from}', which is the pack's own seed and names the reason step '{named.Path}' too; a step named {ReportText.Listed(WorkflowStep.GraphFromWords, "or")} cannot seed a pack - rename it to seed from it");
                    }
                }
                else
                {
                    if (Scope(entry, from) is not { } seeded)
                    {
                        _problems.Add($"{where} says graphFrom: '{from}', which is no step an enclosing group declares");
                    }
                    else if (seeded.Step.Type != "reason")
                    {
                        _problems.Add($"{where} says graphFrom: '{from}', which is a {seeded.Step.Type ?? "group"} step; a working set is what a reason step's own work leaves");
                    }
                }
            }

            Within(step.GraphPromptTokens, 0, WorkflowStep.MostGraphPromptTokens, $"{where}: graphPromptTokens");
        }

        /// <summary>
        /// The step's use of the run's graph with its default resolved, as the run resolves it (<see cref="WorkflowStep.GraphOf"/>):
        /// by the <c>graph</c> of the step its chain of work began with (<see cref="ResumeChain.Root"/>, whose walk stops at
        /// a ring) and that step's agent, with the step's own upstream graphify step - a step that goes on with another's
        /// work asks the graph that step's conversation holds.
        /// </summary>
        /// <param name="entry">The reason step.</param>
        private string GraphModeOf(Entry entry)
        {
            var (root, definition) = WorksAs(entry);

            return WorkflowStep.GraphOf(root, definition, GraphifyUpstream(entry));
        }

        /// <summary>
        /// Whether a <c>graphify-codebase</c> step is upstream of <paramref name="entry"/> - a step its waits reach,
        /// through its own dependencies and those of every group around it, as the run reads it
        /// (<see cref="FlowStepGraph.Graphified"/>, found once for every step that asks) - or, where the step is the
        /// recovery's own, or one raised by what another step reports and never scheduled, one is declared. The run gives such
        /// a step a graph only where a graphify step of the run has ended done before it starts, which no definition can say;
        /// one declared is the check's approximation of that, the most the run could give.
        /// </summary>
        /// <param name="entry">The step.</param>
        private bool GraphifyUpstream(Entry entry)
            => FlowStepGraph.RunsWherever(_tree, entry.Place!)
                ? FlowStepGraph.Graphified(_tree).Any
                : FlowStepGraph.Graphified(_tree).By(entry.Place!).Any;

        /// <summary>
        /// The keys <paramref name="step"/> names that a step going on with another's work takes from that step - its
        /// agent and how the agent's model is chosen, its access, its worktree and what it writes - in the order the
        /// refusal lists them.
        /// </summary>
        /// <param name="step">The step.</param>
        private static IReadOnlyList<string> ResumedKeys(WorkflowStep step)
            => [.. new (string Key, bool Named)[]
                {
                    ("agent", step.Agent is not null),
                    ("client", step.Client is not null),
                    ("tier", step.Tier is not null),
                    ("model", step.Model is not null),
                    ("access", step.Access is not null),
                    ("in", step.In is not null),
                    ("writes", step.Writes is not null),
                }.Where(key => key.Named).Select(key => key.Key)];

        /// <summary>
        /// Whether <paramref name="entry"/> can run again, and so go on with its own work: it is inside a repeat, a
        /// handler's <c>then</c> can send the run back to it or to a group holding it, or it is a step of the recovery, which
        /// a step that fails again goes back to. A group holds what its path does, as every rule of a group reads it: in a
        /// definition refused for two groups of one name, a step of the later one is held by the group a name finds too.
        /// </summary>
        private bool RunsAgain(Entry entry)
            => RepeatAround(entry) is not null
                || InRecovery(entry, own: null)
                || SentBackTo().Contains(entry)
                || ReadsFound.Nearest(entry.Parent, scope => EntryOf(scope.Place) is { } group && SentBackTo().Contains(group), _sentBack) is not null;

        /// <summary>Every step a handler's <c>then</c> sends the run back to, found in one walk over the steps the first time one asks.</summary>
        private HashSet<Entry> SentBackTo()
            => _sentBackTo ??= [.. _entries.Select(handler => ThenOf(handler)?.Step).OfType<Entry>()];

        /// <summary>
        /// The step the <c>then</c> of <paramref name="handler"/> sends the run to, as the run reads it - as written, or as
        /// the use around the handler fills the step input it is read from (<see cref="FlowScope.Tree.ThenOf"/>) - with the
        /// place beside it that holds the handler, none where the handler is declared beside it; null where it names none.
        /// </summary>
        private (Entry Step, FlowScope.Placed? Holder)? ThenOf(Entry handler)
            => _tree.ThenOf(handler.Place!) is { } then && EntryOf(then.Step) is { } step ? (step, then.Holder) : null;

        /// <summary>Checks the create-agent step a step names with <c>in</c>: one it sees, that makes an agent, declared before it.</summary>
        private void WorksIn(Entry entry, string name)
        {
            var where = Words(entry);

            if (Scope(entry, name) is not { } worksIn)
            {
                _problems.Add($"{where} works in '{name}', which is no step an enclosing group declares");
            }
            else if (worksIn.Step.Type != "create-agent")
            {
                _problems.Add($"{where} works in '{name}', which is a {worksIn.Step.Type ?? "group"} step; a worktree is made by a create-agent step");
            }
            else if (worksIn.Order > entry.Order)
            {
                _problems.Add($"{where} works in '{name}', which is declared after it; a worktree cannot be worked in before it is made");
            }
            else
            {
                WaitsForTheAgent(entry, worksIn, "works in");
            }
        }

        /// <summary>
        /// A step that works in or on the agent <paramref name="create"/> makes waits for it to end: through its own
        /// dependencies, or those of a group around it, as far as they go. One that does not could start before the agent
        /// is made - its tree not there, and its records placed before the agent they belong to.
        /// </summary>
        private void WaitsForTheAgent(Entry entry, Entry create, string does)
        {
            // An alternative to the step that builds a work item runs in its place, with its dependencies (V44): it - and,
            // where it is a group, every step inside it, as inside any group - waits for what the builder waits for,
            // beside what its own dependencies reach. A step of a used workflow whose gate this use closes never starts:
            // nothing of it works in the agent. One whose gate the use opens starts as any step does, and waits. The
            // builder is read where its path leads, as the graph reads a path (FlowGraph.Waited.At): one that names no
            // step, refused by name, waits for what the groups around where it would be wait for. What waits for which agent
            // is found once for every step and every agent, and the builder's path walked once.
            var waits = FlowGraph.WaitsOn(_tree, entry.Place!, create.Place!)
                || (_definition.Amend is { } amend
                    && Alternatives().Any(scope => scope.At(entry) || scope.Owns(entry))
                    && !string.IsNullOrWhiteSpace(amend.WhenAddScope)
                    && (_builderWaits ??= FlowGraph.WaitedFor(_tree).At(amend.WhenAddScope)).For(create.Place!))
                || HeldOffByItsUse(entry);

            if (!waits)
            {
                _problems.Add($"step '{entry.Path}' {does} the agent '{create.Path}' makes, and does not wait for it: name '{create.Step.Name}', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made");
            }
        }

        /// <summary>
        /// The steps that run in place of the one that builds a work item - those <c>amend.whenChangeScope</c> and
        /// <c>amend.whenRemoveScope</c> name, each walked to once for every step that asks - in that order; none where they
        /// name no step.
        /// </summary>
        private IReadOnlyList<Entry> Alternatives()
            => _alternatives ??= _definition.Amend is { } amend
                ? [.. new[] { amend.WhenChangeScope, amend.WhenRemoveScope }.Select(EntryAt).OfType<Entry>()]
                : [];

        /// <summary>A tier and a model at one level: the model would be used, and the tier never read.</summary>
        private void ModelRules(string? tier, string? model, FormattableString where)
        {
            if (tier is not null && model is not null)
            {
                _problems.Add($"{where} names a model and a tier: the model would be used and the tier never read");
            }
        }

        /// <summary>
        /// What a test step's keys say of its filter: given as an expression, it is read as when is, with the same reads
        /// and refusals, and yields a list (V16-V19); its filterWhen is an expression that yields a boolean; and
        /// filterWhen, affected and noTests each say what becomes of the units the step is given, so a step that gives no
        /// filter and says no filterFrom other than named takes none of them - a key that loads is a key that is read. A
        /// filterFrom written as a word is one of its words (<see cref="WorkflowStep.FilterFromWords"/>): changes and both
        /// work in the tree of an agent a step of the flow writes (<see cref="WritesTheTreeOf"/>), in a flow that graphs a
        /// codebase; items keeps nothing and gives no filter, for it runs what the run's work items kept. A filter that
        /// reads <c>run.affectedTests</c>, which holds no leg an item ran whole - itself, through an input its use fills
        /// with it, or through an output a use declares from it (<see cref="ReadsAffectedTests"/>, said so) - is refused
        /// where a step may choose by its
        /// item's changes, whose legs may run whole: such a leg would run fewer at that filter, and filterFrom items runs it whole.
        /// </summary>
        private void TestRules(Entry entry, Said where)
        {
            var step = entry.Step;
            var from = step.FilterFrom is { } written && WorkflowExpressions.TemplateReads(written).Count == 0 ? written : null;

            if (from is not null && !WorkflowStep.FilterFromWords.Contains(from, StringComparer.Ordinal))
            {
                _problems.Add($"{where}: filterFrom must be {ReportText.Listed(WorkflowStep.FilterFromWords, "or")}, found '{from}'");
            }

            if (from is WorkflowStep.FilterFromChanges or WorkflowStep.FilterFromBoth)
            {
                if (step.In is not { } named || Scope(entry, named) is not { Step.Type: "create-agent" } create)
                {
                    // A step that names no agent, or one that is no create-agent, is refused for that by its own rule.
                    if (step.In is null)
                    {
                        _problems.Add($"{where} says filterFrom: {from} and gives no in: a step's own changes are a work item's, made in an agent's worktree");
                    }
                }
                else if (!WritesTheTreeOf(create))
                {
                    _problems.Add($"{where} says filterFrom: {from} and its in names '{named}', whose agent no step of the flow writes: a step's own changes are a work item's, made in an agent's worktree");
                }

                if (!Graphifies())
                {
                    _problems.Add($"{where} says filterFrom: {from} and the workflow graphs no codebase: what a work item's changes affect is found from the run's codebase graph; add a graphify-codebase step, as the shipped workflow has it");
                }

                if (from == WorkflowStep.FilterFromChanges && step.Filter is not null)
                {
                    _problems.Add($"{where} says filterFrom: changes and gives a filter: changes runs what the item's changes affect and never its filter; say filterFrom: both to run the two together");
                }
            }

            if (from == WorkflowStep.FilterFromItems)
            {
                foreach (var (key, given) in new[] { ("filter", step.Filter is not null), ("affected", step.Affected is not null) })
                {
                    if (given)
                    {
                        _problems.Add($"{where} says filterFrom: items and gives {key}: items runs what the run's work items kept in its record of affected tests, leg by leg, and keeps nothing of its own");
                    }
                }
            }

            if (_choosingByChanges.Value is { } choosing && ReadsAffectedTests(entry) is { } read)
            {
                var how = Through(read);

                _problems.Add($"{where} reads run.{WorkflowExpressions.AffectedTests} in its filter{how}, which holds no leg an item ran whole, and step '{choosing.Path}' may choose by its work item's changes, whose legs may run whole: such a leg would run fewer here; say filterFrom: items, which runs it whole");
            }

            if (step.Filter?.Expression is { } filter)
            {
                Expression(entry, filter, "filter");
            }

            if (step.FilterWhen is { } filterWhen)
            {
                Expression(entry, filterWhen, "filterWhen");
            }

            if (step.Shards is { } shards && !ShardDealer.Holds(shards))
            {
                _problems.Add($"{where}: {ShardSplit.ShardsKey} must be {ShardSplit.CountAllowed}, found {shards.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            }

            // Refused whatever it says: a key that loads is a key that is read.
            if (step.IsolatedShards is not null)
            {
                _problems.Add(step.Shards is null
                    ? $"{where} says {ShardSplit.IsolatedKey} and gives no {ShardSplit.ShardsKey}: it says how a step's shards share their leg's set-ups"
                    : $"{where}: {ShardSplit.IsolatedKey} {ShardSplit.IsolatedUnsupported}");
            }

            if (step.Filter is null && (step.FilterFrom is null || from == WorkflowStep.FilterFromNamed))
            {
                foreach (var (key, given) in new[] { ("filterWhen", step.FilterWhen), ("affected", step.Affected), ("noTests", step.NoTests) })
                {
                    if (given is not null)
                    {
                        _problems.Add($"{where} says {key} and gives no filter: {key} says what becomes of the filter's units, and a step with no filter runs every test of its legs");
                    }
                }
            }
        }

        /// <summary>
        /// Whether a step of the flow writes the tree of the agent <paramref name="create"/> makes: one that works in it or
        /// acts on it (<c>in</c>, <c>of</c>) and holds write on its tree, by the one rule the engine gives a step write on a
        /// tree by (<see cref="FlowClaims.Of"/>) - a reason step whatever its access, a fold, a run whose runner writes.
        /// </summary>
        /// <param name="create">A create-agent step.</param>
        private bool WritesTheTreeOf(Entry create)
            => (_written ??= [.. _entries
                .Where(other => other.Step.AgentStep is { } named
                    && FlowClaims.Of(other.Step, _runners).Any(claim => claim.Kind == FlowClaimKind.Write && string.Equals(claim.Tree, named, StringComparison.Ordinal)))
                .Select(other => Scope(other, other.Step.AgentStep!))
                .OfType<Entry>()]).Contains(create);

        /// <summary>Whether a step of the workflow is a graphify-codebase step, found the first time one asks.</summary>
        private bool Graphifies() => _graphifies ??= _entries.Any(entry => entry.Step.Type == "graphify-codebase");

        /// <summary>
        /// Every step that names each by <c>dependsOn</c>, <c>resume</c>, <c>on</c> or <c>then</c> - this as the use around it
        /// fills it (<see cref="ThenOf"/>) - each with how, in the order the steps are declared, each way once: found in one
        /// walk over the steps the first time one asks.
        /// </summary>
        private Dictionary<Entry, List<(Entry Other, Naming How)>> Referrers()
        {
            if (_referrers is { } kept)
            {
                return kept;
            }

            var referrers = new Dictionary<Entry, List<(Entry Other, Naming How)>>(ReferenceEqualityComparer.Instance);

            void Add(Entry? target, Entry other, Naming how)
            {
                if (target is null)
                {
                    return;
                }

                var list = referrers.TryGetValue(target, out var held) ? held : referrers[target] = [];

                if (list is not [.., var last] || !ReferenceEquals(last.Other, other) || last.How != how)
                {
                    list.Add((other, how));
                }
            }

            foreach (var other in _entries)
            {
                foreach (var name in other.Step.DependsOn)
                {
                    Add(Sibling(other, name), other, Naming.DependsOn);
                }

                if (other.Step.Resume is { } resumed)
                {
                    Add(Scope(other, resumed), other, Naming.Resume);
                }

                if (other.Step.On is { } on)
                {
                    Add(Sibling(other, on.Step), other, Naming.On);
                }

                Add(ThenOf(other)?.Step, other, Naming.Then);
            }

            return _referrers = referrers;
        }

        /// <summary>The first step declared that depends on <paramref name="entry"/>, or <see langword="null"/>.</summary>
        private Entry? FirstWaiting(Entry entry)
            => Referrers().GetValueOrDefault(entry)?.FirstOrDefault(referrer => referrer.How == Naming.DependsOn).Other;

        /// <summary>How a step names another (<see cref="Referrers"/>).</summary>
        private enum Naming
        {
            /// <summary>Under <c>dependsOn</c>.</summary>
            DependsOn,

            /// <summary>As the step whose work it goes on with, <c>resume</c>.</summary>
            Resume,

            /// <summary>As the step whose ending raises it, <c>on.step</c>.</summary>
            On,

            /// <summary>As where it sends the run, <c>then</c>.</summary>
            Then,
        }

        /// <summary>Whether <paramref name="step"/>, a test step, may choose its units by its work item's changes: it says changes or both, or a template that may fill to either.</summary>
        private static bool MayChooseByChanges(WorkflowStep step)
            => step.FiltersByChanges || (step.FilterFrom is { } written && WorkflowExpressions.TemplateReads(written).Count > 0);

        private void FoldRules(Entry entry)
        {
            var step = entry.Step;
            var where = Words(entry);

            if (step.Of is not null && step.Others is not null)
            {
                _problems.Add($"{where} names 'of' and 'others'; it works on one agent, or on every other one, and never both");
            }

            if (step.Of is null && step.Others is null && step.Type is "refresh" or "rebase")
            {
                _problems.Add($"{where} names neither 'of' nor 'others'; it works on one agent, or on every live one but the agent 'others' names");
            }

            if (step.Of == WorkflowStep.OfSource)
            {
                // The recovery's source names no step: a refresh or a rebase of the recovery's own works on the agent of
                // each step its visit sends the run back to, and no other step has a visit to read it from.
                if (step.Type is not ("refresh" or "rebase"))
                {
                    _problems.Add($"{where} names '{WorkflowStep.OfSource}' as its of, which only a refresh or a rebase of the recovery may: it works on the agent of each step the visit sends the run back to, and a {step.Type} works on one agent a create-agent step made");
                }
                else if (!InOwnRecovery(entry, own: null))
                {
                    _problems.Add(InRecovery(entry, own: null)
                        ? $"{where} names '{WorkflowStep.OfSource}' as its of, and the recovery whose source that is is beyond the workflow it is declared in: a step of a used workflow works on what its own recovery sends back"
                        : $"{where} names '{WorkflowStep.OfSource}' as its of, and is no step of the recovery: '{WorkflowStep.OfSource}' is the agent of each step a visit of the recovery sends the run back to");
                }

                // Raised by each step a visit sends back, at that moment, as a triage is by an issue: nothing schedules it,
                // so nothing it waits for, nothing that waits for it, and no when - every step sent back takes in.
                if (step.DependsOn is [var first, ..])
                {
                    _problems.Add($"{where} names '{WorkflowStep.OfSource}' as its of and also depends on '{first}'; it is raised by each step a visit of the recovery sends back, once that visit has ended, and waits for nothing else");
                }

                if (FirstWaiting(entry) is { } waiting)
                {
                    _problems.Add($"{where} names '{WorkflowStep.OfSource}' as its of, and '{waiting.Path}' depends on it; it is raised by each step a visit of the recovery sends back, never scheduled, so nothing waits for it");
                }

                if (step.When is not null)
                {
                    _problems.Add($"{where} names '{WorkflowStep.OfSource}' as its of and says when; every step a visit of the recovery sends back to an agent's tree takes in what the main tree holds");
                }
            }

            foreach (var (key, named) in new[] { ("of", step.Of == WorkflowStep.OfSource ? null : step.Of), ("others", step.Others) })
            {
                if (named is null)
                {
                    continue;
                }

                if (Scope(entry, named) is not { } agent)
                {
                    _problems.Add($"{where} names '{named}' as its {key}, which is no step an enclosing group declares");
                }
                else if (agent.Step.Type != "create-agent")
                {
                    _problems.Add($"{where} names '{named}' as its {key}, which is a {agent.Step.Type ?? "group"} step; an agent is made by a create-agent step");
                }
                else if (key == "of")
                {
                    WaitsForTheAgent(entry, agent, "works on");
                }
            }

            if (step.DiscardUncommitted is true && (step.Allow is not null || step.Within is not null))
            {
                _problems.Add($"{where} discards what is not committed and says what its fold may carry; a deletion that discards folds nothing, so allow and within would be read by nothing");
            }

            foreach (var (key, list) in new[] { ("within", step.Within), ("paths", step.Paths), ("except", step.Except), ("stale", step.Stale), ("merge", step.Merge) })
            {
                if (list?.Expression is { } expression)
                {
                    Expression(entry, expression, key);
                }
            }

            if (step.Allow?.New?.Expression is { } allowed)
            {
                Expression(entry, allowed, "allow.new");
            }

            if (step.Allow?.Merge?.Expression is { } merged)
            {
                Expression(entry, merged, "allow.merge");
            }

            // V32's patterns: within is a pattern list, and a pattern that could name nothing is a typo the run
            // would refuse at its start. (writes is a reason step's key; its patterns are checked there.)
            foreach (var pattern in step.Within?.Written ?? [])
            {
                if (GlobPattern.Problem(pattern) is { } typo)
                {
                    _problems.Add($"{where} takes within: the pattern '{pattern}' {typo}");
                }
            }

            // V29: the fold family's keys, read to the requests the verbs themselves take, each rule's wording the
            // request's and spelt in a step's keys, written out here, when the definition is loaded, so a key that
            // names what the run would refuse at its start is refused before a run begins. That allow's settled, lost
            // and over and a rebase's settled are written out is the reader's own refusal, where the file is read.
            if (step.Allow is { } allow && new FoldAllowances
                {
                    Merge = [.. allow.Merge?.Written ?? []],
                    Settled = allow.Settled,
                    New = [.. allow.New?.Written ?? []],
                    AcceptLost = allow.AcceptLost,
                    AcceptOver = allow.AcceptOver,
                }.Problem(OptionSpelling.Key) is { } spelling)
            {
                _problems.Add($"{where} takes allow: {spelling}");
            }

            if (step.Type == "refresh")
            {
                var request = new RefreshRequest
                {
                    Paths = [.. step.Paths?.Written ?? []],
                    All = step.All is true,
                    Except = [.. step.Except?.Written ?? []],
                    Stale = [.. step.Stale?.Written ?? []],
                    Merge = [.. step.Merge?.Written ?? []],
                };

                // All beside paths an expression yields is the request's own rule, said in its words: the request built
                // from what is written out never holds those paths, which are known only when the step runs.
                if ((step.Paths?.Expression is not null && step.All is true
                        ? RefreshRequest.AllBesidePathsProblem(OptionSpelling.Key)
                        : request.Problem(OptionSpelling.Key)) is { } refresh)
                {
                    _problems.Add($"{where} takes refresh: {refresh}");
                }
            }

            if (step.Type == "rebase" && new RebaseRequest
                {
                    Merge = [.. step.Merge?.Written ?? []],
                    Settled = [.. step.Settled ?? []],
                }.Problem(OptionSpelling.Key) is { } rebase)
            {
                _problems.Add($"{where} takes a rebase: {rebase}");
            }
        }

        private void PauseRules(Entry entry)
        {
            var step = entry.Step;
            var where = Words(entry);

            if (step.Options.Count == 0)
            {
                _problems.Add($"{where} offers no options; a question with nothing to answer leaves a person typing into a run that reads nothing");
            }

            var options = new HashSet<string>(step.Options, StringComparer.Ordinal);

            if (options.Count != step.Options.Count)
            {
                _problems.Add($"{where} offers one option more than once");
            }

            foreach (var reserved in options.Where(option => FlowQuestions.Reserved.Contains(option, StringComparer.Ordinal)))
            {
                _problems.Add($"{where} offers the option '{reserved}', a word the run gives a meaning of its own on every question ({string.Join(", ", FlowQuestions.Reserved)}): say it by another word");
            }

            if (step.QuestionType is { } type && !FlowQuestions.Types.Contains(type, StringComparer.Ordinal))
            {
                _problems.Add($"{where} says its questionType is '{type}'; it is {string.Join(" or ", FlowQuestions.Types)}");
            }

            if (step.QuestionType == FlowQuestions.YesNo && !options.SetEquals([FlowQuestions.Yes, FlowQuestions.No]))
            {
                _problems.Add($"{where} asks a question of the type {FlowQuestions.YesNo}, whose options are {FlowQuestions.Yes} and {FlowQuestions.No}; with others it is of the type {FlowQuestions.How}");
            }

            foreach (var text in step.Text.Where(option => !options.Contains(option)))
            {
                _problems.Add($"{where} says the option '{text}' takes a text, and offers no such option");
            }

            if (step.Questions is not null)
            {
                Expression(entry, step.Questions, "questions");
            }

            foreach (var before in step.PreAnswer)
            {
                var whole = Expression(entry, before.When, "preAnswer.when");

                if (!options.Contains(before.Answer))
                {
                    _problems.Add($"{where} is answered beforehand with '{before.Answer}', which is not one of the options it offers");
                }
                else if (step.Text.Contains(before.Answer, StringComparer.Ordinal) && before.Text is null)
                {
                    _problems.Add($"{where} is answered beforehand with '{before.Answer}' and no text; '{before.Answer}' needs a text with it, and the answer would carry none");
                }
                else if (!step.Text.Contains(before.Answer, StringComparer.Ordinal) && before.Text is not null)
                {
                    _problems.Add($"{where} is answered beforehand with '{before.Answer}' and a text; '{before.Answer}' takes no text, and this one would be read by nothing");
                }

                // A pre-answer is what the person said with the run, so it is found in what they gave: an input its when
                // reads, or words it quotes from one. One that reads neither would answer whatever was typed.
                if (before.Quote is null
                    && whole
                    && !WorkflowExpressions.ReadsOf(before.When).Any(read => read.Root == "input"))
                {
                    _problems.Add($"{where} is answered beforehand by an entry that reads no input and quotes none: a pre-answer is what the person gave with the run, and an answer the configuration gives whatever was typed is written under answers");
                }

                if (before.Quote is { } quote)
                {
                    Expression(entry, quote.Text, "preAnswer.quote.text");

                    if (!RunInputs.TryGetValue(quote.Input, out var quoted))
                    {
                        _problems.Add($"{where} quotes the input '{quote.Input}', which the workflow does not declare");
                    }
                    else if (quoted.Kind != FlowInput.TextKind)
                    {
                        _problems.Add($"{where} quotes the input '{quote.Input}', a {quoted.Kind} input; a quote is looked for in the words a person gave, which a text input holds");
                    }
                }
            }
        }

        private void Amend()
        {
            if (_definition.Amend is not { } amend)
            {
                return;
            }

            if (amend.Input is not null && !RunInputs.ContainsKey(amend.Input))
            {
                _problems.Add($"amend.input names '{amend.Input}', which the workflow does not declare as an input");
            }

            if (amend.Before is not null)
            {
                if (EntryAt(amend.Before) is { } before)
                {
                    if (before.Parent is not null)
                    {
                        _problems.Add($"amend.before names '{amend.Before}', which is a step inside the group '{before.ParentPath}'; a change is planned again only while the flow's own stages still have a step to plan it");
                    }
                }
                else
                {
                    _problems.Add($"amend.before names '{amend.Before}', which is no step of the flow");
                }
            }

            if (Planner() is { } planner)
            {
                if (planner.Step.Type != "reason")
                {
                    _problems.Add($"amend.step names '{amend.Step}', a {planner.Step.Type} step; a plan is updated by a reasoning agent, and no other step holds the conversation it is updated in");
                }

                // The updated plan is written once everything may have run: nothing is behind the scope's own reads.
                Expression(planner with { Order = AfterEveryStep }, amend.Scope, "amend.scope");

                if (amend.Then is not null && Sibling(planner, amend.Then) is null)
                {
                    _problems.Add($"amend.then names '{amend.Then}', which is no step declared beside '{amend.Step}'");
                }
            }
            else
            {
                _problems.Add($"amend.step names '{amend.Step}', which is no step of the flow");
            }

            foreach (var (key, named) in new[] { ("whenAddScope", amend.WhenAddScope), ("whenChangeScope", amend.WhenChangeScope), ("whenRemoveScope", amend.WhenRemoveScope) })
            {
                if (EntryAt(named) is null)
                {
                    _problems.Add($"amend.{key} names '{named}', which is no step of the flow");
                }
            }

            foreach (var (key, named) in new[] { ("step", amend.Step), ("before", amend.Before), ("whenAddScope", amend.WhenAddScope), ("whenChangeScope", amend.WhenChangeScope), ("whenRemoveScope", amend.WhenRemoveScope) })
            {
                if (named is not null && (named == FlowScope.Recovery || named.StartsWith(FlowScope.Recovery + ".", StringComparison.Ordinal)))
                {
                    _problems.Add($"amend.{key} names '{named}', a step of the recovery; a plan update is planned and placed by the flow's own steps");
                }
            }

            Within(amend.ChangedAnswerMinutes, 1, 60, $"amend.changedAnswerMinutes");
            Within(amend.MaxAddedIterations, 0, 10, $"amend.maxAddedIterations");

            PlanUpdateRules(amend);
        }

        private void Outputs()
        {
            // An output declared twice was refused where the file was read.
            foreach (var output in _definition.Outputs)
            {
                DeclaredNameRules(output.Name, "output");

                // An output is read when the run has ended, at the flow's top level: the whole flow is behind it. It is
                // named as the file names the key, 'outputs.<name>.from'.
                Expression(new Entry(new WorkflowStep { Name = output.Name }, Place: null, AfterEveryStep, null, () => $"outputs.{output.Name}"), output.From, "from");
            }
        }

        /// <summary>
        /// Checks one answer a configuration gives a question kind beforehand, given where it is written: the
        /// workflow's own <c>answers</c> (<paramref name="owner"/> <see langword="null"/>), a group's or a step's.
        /// </summary>
        private void AnswerRules(string kind, FlowAnswer answer, Said where, Entry? owner)
        {
            if (!QuestionKinds.Contains(kind, StringComparer.Ordinal))
            {
                _problems.Add($"{where} answers the kind '{kind}', which is no question kind. Known: {string.Join(", ", QuestionKinds.Select(known => $"'{known}'"))}.");
                return;
            }

            if (string.IsNullOrWhiteSpace(answer.Answer))
            {
                _problems.Add($"{where} answers the kind '{kind}' with nothing; an answer is spelled as the question's options spell it");
                return;
            }

            switch (kind)
            {
                case "foldLostRows" or "foldOverCells":
                    _problems.Add($"{where} answers '{kind}': a lost or an over cell at a fold is a person's to accept, and no line of a configuration accepts it");
                    return;

                case FlowQuestions.Disagreement:
                    _problems.Add($"{where} answers '{kind}': whether a work item stays as it is, against what a person said of it, is theirs to say, and no line of a workflow says it");
                    return;

                case var persons when FlowQuestions.PersonsKinds.Contains(persons, StringComparer.Ordinal):
                    _problems.Add($"{where} answers '{persons}': what config.json is to declare is a person's to say, and no line of a workflow says it");
                    return;

                case "failure":
                    _problems.Add($"{where} answers 'failure': what a step's failure does is its onFailure, which answers that question beforehand");
                    return;

                case "ask":
                    _problems.Add($"{where} answers 'ask': whether a step may put its questions to a person is the step's own ask");
                    return;

                case "runBudget" when owner is not null:
                    _problems.Add($"{where} answers 'runBudget': the run's budget is the workflow's, and only the workflow's own answers answer for it");
                    return;

                case "pause":
                    if (owner?.Step.Type != "pause")
                    {
                        _problems.Add($"{where} answers 'pause': a pause step's question is answered on that step alone");
                    }
                    else if (owner.Step.Person is true)
                    {
                        _problems.Add($"{where} answers 'pause' and says person: the step is one only a person answers");
                    }
                    else if (!owner.Step.Options.Contains(answer.Answer, StringComparer.Ordinal))
                    {
                        _problems.Add($"{where} answers 'pause' with '{answer.Answer}', which is not one of the options the step offers");
                    }
                    else
                    {
                        PauseAnswerGivenOnce(answer, where);
                    }

                    return;
            }

            if (RaisedBy.ContainsKey(kind) && !Raises(owner, kind))
            {
                _problems.Add(owner is null
                    ? $"{where} answers '{kind}', which no step of it raises; the answer would be read by nothing"
                    : owner.Step.IsGroup
                        ? $"{where} answers '{kind}', which no step in it raises; the answer would be read by nothing"
                        : $"{where} answers '{kind}', which it never raises; the answer would be read by nothing");
                return;
            }

            // A solution is a person's to give or to take, so a fix carries none a line of a workflow could say.
            IReadOnlyList<string> offered = kind == FlowQuestions.OlderIssue ? AnswersOf[kind] : [.. AnswersOf[kind].Where(known => known != FlowQuestions.Fix)];

            if (FlowQuestions.NowSaid(kind, answer.Answer) == FlowQuestions.Fix && !offered.Contains(FlowQuestions.Fix, StringComparer.Ordinal))
            {
                _problems.Add($"{where} answers '{kind}' with '{answer.Answer}'{(answer.Answer == FlowQuestions.Fix ? string.Empty : $", which is '{FlowQuestions.Fix}' now")}: the solution it carries out is a person's to give or to take, and no line of a workflow says it. Its answers: {string.Join(", ", offered.Select(known => $"'{known}'"))}.");
                return;
            }

            if (!offered.Contains(answer.Answer, StringComparer.Ordinal))
            {
                _problems.Add($"{where} answers '{kind}' with '{answer.Answer}', which it does not offer. Its answers: {string.Join(", ", offered.Select(known => $"'{known}'"))}.");
                return;
            }

            if (answer.Answer == FlowQuestions.Plan && !MakesPlans())
            {
                _problems.Add($"{where} answers '{kind}' with plan, and no step of the flow's top level says raised: {WorkflowStep.RaisedByPlan}; that step makes the plan, and a question is never offered plan without it");
            }

            if (answer.Times is null && GoesOn.Contains(answer.Answer, StringComparer.Ordinal))
            {
                _problems.Add($"{where} answers '{kind}' with {answer.Answer} and no times: say how many times, from 1 to 20");
            }

            if (answer.Answer == "skip" || answer.Then == "skip")
            {
                // skip is offered only where the step is skippable, so the engine gives it nowhere else: every step this
                // answer would answer - the nearest answers that name the kind - must be one.
                foreach (var answered in Unskippable(owner, kind))
                {
                    _problems.Add($"{where} answers '{kind}' {(answer.Answer == "skip" ? "with skip" : "then skip")}, and '{answered.Path}' is no skippable step; skip ends a step skipped only where it says skippable");
                }
            }

            if (answer.Times is not null)
            {
                Within(answer.Times, 1, 20, $"{where}: the times of the answer to '{kind}'");

                if (!GoesOn.Contains(answer.Answer, StringComparer.Ordinal))
                {
                    // The times the answer gives, as its key holds them - in range or not - so said as the number, which no
                    // count's word says (ReportText.Times).
                    _problems.Add($"{where} answers '{kind}' with {answer.Answer} {answer.Times} times; times count an answer after which the same question can come again - {string.Join(", ", GoesOn.SkipLast(1))} or {GoesOn[^1]} - and {answer.Answer} ends the matter");
                }
            }

            if (answer.Then is { } then)
            {
                if (answer.Times is null)
                {
                    _problems.Add($"{where} answers '{kind}' then {then} with no times; then is what is answered once the counted answers are spent");
                }

                if (!offered.Contains(then, StringComparer.Ordinal) || !Ends.Contains(then, StringComparer.Ordinal))
                {
                    _problems.Add($"{where} answers '{kind}' then '{then}', which is not one of its answers that end the matter: {string.Join(", ", offered.Where(known => Ends.Contains(known, StringComparer.Ordinal)).Select(known => $"'{known}'"))}");
                }
            }
        }

        /// <summary>
        /// Whether <paramref name="kind"/> can come where an answer to it is written: at the step that writes it, on a group
        /// at the group or any step in it (<see cref="FlowScope.Placed.Owns"/>), and on the workflow
        /// (<paramref name="owner"/> <see langword="null"/>) at any step of it, the recovery's included - as the kind's one
        /// walk found it (<see cref="AskedOf"/>): a count of the raisers by path, so one look at any depth.
        /// </summary>
        private bool Raises(Entry? owner, string kind)
        {
            var asked = AskedOf(kind);

            if (owner is null)
            {
                return asked.Any;
            }

            var path = owner.Place!.Same;

            return asked.Raising[owner.Place.Index] || asked.ByPath[path.PathLast + 1] > asked.ByPath[path.PathIn + 1];
        }

        /// <summary>
        /// The steps no <c>skippable</c> says may be skipped that an answer written at <paramref name="owner"/> answers, as
        /// the engine finds the nearest <c>answers</c> that names the kind: each such step that raises it - the owner itself,
        /// a step in it, any step for the workflow's own - with no answers of its own, or of a group between it and the owner,
        /// that name the kind first; in the order the definition declares them. They are the raisers whose nearest such
        /// answers are the owner's own - for a use's governing answers, which no step's answers hold, the nearest around the
        /// use - from where the owner stands in the kind's walk to the end of its subtree (<see cref="AskedOf"/>): work in
        /// what is refused of it alone, however deep, and however many uses that govern themselves hold one another.
        /// </summary>
        private List<Entry> Unskippable(Entry? owner, string kind)
        {
            var asked = AskedOf(kind);
            var nearest = owner is null ? null : asked.Answerer[owner.Place!.Index];
            var answered = new List<Entry>();

            if ((nearest is null ? asked.Unanswered : asked.ByAnswerer.GetValueOrDefault(nearest)) is not { } listed)
            {
                return answered;
            }

            for (var at = owner is null ? 0 : asked.Start[owner.Place!.Index]; at < listed.Count && (owner is null || listed[at].Place!.Index <= owner.Place!.Last); at++)
            {
                // One step of the answer's weighing for each step it answers and may not skip.
                Work.Step();
                answered.Add(listed[at]);
            }

            // In a definition refused for two steps of one path, a step under a later group of the owner's path is the
            // owner's too, and no answers between it and the owner are read first: one with none around it at all. Those
            // under the owner's path are one stretch of them by path, its own subtree's among them, already told.
            if (owner is { Place: { } place })
            {
                for (var at = asked.UnansweredStart[place.Same.PathIn + 1]; at < asked.UnansweredStart[place.Same.PathLast + 1]; at++)
                {
                    Work.Step();

                    if (asked.UnansweredByPath[at] is var under && !ReferenceEquals(under, owner) && (under.Place!.Index <= place.Index || under.Place.Index > place.Last))
                    {
                        answered.Add(under);
                    }
                }
            }

            answered.Sort(static (one, other) => one.Order.CompareTo(other.Order));
            return answered;
        }

        /// <summary>
        /// What answers written beforehand to one question kind reach, for every place of the tree (<see cref="Raises"/>,
        /// <see cref="Unskippable"/>): found in one walk of it, the first time the kind is asked, each place one look after
        /// its group's - a group placed before its members. Of the steps that raise it, those that may be skipped are in none
        /// of the lists: a skip answers them, and no answer reads one again.
        /// </summary>
        /// <param name="Raising">Whether the step at each place raises the kind, by its place in the walk.</param>
        /// <param name="ByPath">How many steps raise it at the paths before each path, by the path's number (<see cref="FlowScope.Placed.PathIn"/>), and all of them at the end.</param>
        /// <param name="Any">Whether any step of the definition raises it, the recovery's own place aside.</param>
        /// <param name="Answerer">The nearest of each place and the groups around it whose own answers name the kind, by its place in the walk.</param>
        /// <param name="ByAnswerer">The steps that raise it and may not be skipped, by that nearest answerer, in walk order.</param>
        /// <param name="Unanswered">Those of them with no such answerer, in walk order.</param>
        /// <param name="Start">Where, among the steps listed by its answerer, each place's own subtree begins, by its place in the walk.</param>
        /// <param name="UnansweredByPath">Those with no such answerer, by path.</param>
        /// <param name="UnansweredStart">Where each path's begin among them, by the path's number, and one past the last at the end.</param>
        private sealed record Asked(
            bool[] Raising,
            int[] ByPath,
            bool Any,
            Entry?[] Answerer,
            Dictionary<Entry, List<Entry>> ByAnswerer,
            List<Entry> Unanswered,
            int[] Start,
            Entry[] UnansweredByPath,
            int[] UnansweredStart);

        /// <summary>
        /// What answers to <paramref name="kind"/> reach (<see cref="Asked"/>), found once for the check: one walk of every
        /// place in the tree's order, the raisers then counted by path - whether a step raises the kind is
        /// <see cref="RaisedBy"/>'s, given the policy that decides for it (<see cref="EffectiveOnFailure"/>); a kind it
        /// holds no rule for is raised by every step.
        /// </summary>
        private Asked AskedOf(string kind)
        {
            if (_asked.TryGetValue(kind, out var known))
            {
                return known;
            }

            var raises = RaisedBy.GetValueOrDefault(kind);
            var all = _tree.All;
            var entries = new Entry[all.Count];
            var raising = new bool[all.Count];
            var byPath = new int[_tree.PathCount + 1];
            var unansweredStart = new int[_tree.PathCount + 1];
            var answerer = new Entry?[all.Count];
            var start = new int[all.Count];
            var byAnswerer = new Dictionary<Entry, List<Entry>>(ReferenceEqualityComparer.Instance);
            var unanswered = new List<Entry>();
            var any = false;

            // Every place has the one entry the check placed it as.
            foreach (var entry in _entries)
            {
                entries[entry.Place!.Index] = entry;
            }

            foreach (var place in all)
            {
                // One step of the kind's walk for each place.
                Work.Step();

                var entry = entries[place.Index];
                var nearest = entry.Step.Answers.ContainsKey(kind) ? entry : place.Parent is { } group ? answerer[group.Index] : null;
                var listed = nearest is null ? unanswered : byAnswerer.TryGetValue(nearest, out var held) ? held : byAnswerer[nearest] = [];

                answerer[place.Index] = nearest;
                start[place.Index] = listed.Count;

                if (!ReferenceEquals(entry, _recover) && (raises is null || raises(entry.Step, EffectiveOnFailure(entry)?.Policy)))
                {
                    raising[place.Index] = any = true;
                    byPath[place.Same.PathIn + 1]++;

                    if (entry.Step.Skippable is not true)
                    {
                        listed.Add(entry);

                        if (nearest is null)
                        {
                            unansweredStart[place.Same.PathIn + 1]++;
                        }
                    }
                }
            }

            // The paths are numbered each before the paths under it, so the raisers under a path are those counted
            // between its number and its last's.
            for (var at = 1; at <= _tree.PathCount; at++)
            {
                byPath[at] += byPath[at - 1];
                unansweredStart[at] += unansweredStart[at - 1];
            }

            var unansweredByPath = new Entry[unanswered.Count];
            var filled = (int[])unansweredStart.Clone();

            foreach (var step in unanswered)
            {
                unansweredByPath[filled[step.Place!.Same.PathIn]++] = step;
            }

            return _asked[kind] = new Asked(raising, byPath, any, answerer, byAnswerer, unanswered, start, unansweredByPath, unansweredStart);
        }

        /// <summary>What answers to each kind asked reach (<see cref="AskedOf"/>), by the kind.</summary>
        private readonly Dictionary<string, Asked> _asked = new(StringComparer.Ordinal);

        /// <summary>Checks every template key of one typed step, against the step's own place in the flow.</summary>
        private void Templates(Entry entry, WorkflowStepTypes.StepType type)
        {
            var step = entry.Step;

            foreach (var key in type.TemplateKeys)
            {
                foreach (var text in FlowStepTemplates.Texts(step, key))
                {
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        _problems.Add($"'{entry.Path}.{key}' is empty; a template is the text a step hands on, and an empty one hands on nothing");
                        continue;
                    }

                    if (WorkflowExpressions.TemplateSyntaxProblem(text) is { } broken)
                    {
                        _problems.Add($"'{entry.Path}.{key}' is not written whole: {broken}, and nothing it reads past there would be checked");
                        continue;
                    }

                    CheckedPlaceholders(text, $"{entry.Spelt}.{key}", new(), entry, key: null, read => CheckRead(entry, null, read, $"{entry.Spelt}.{key}"));
                }
            }
        }

        /// <summary>
        /// Checks one expression: that it says something, is written whole, and reads only the flow's own names - read
        /// from where <paramref name="entry"/> sits, or from the group's own place where <paramref name="key"/> is one the
        /// group reads in a scope it opened (<see cref="ScopeOf"/>). Answers whether it was whole, so that a rule over
        /// what it reads is asked only of one that parses.
        /// </summary>
        private bool Expression(Entry entry, string expression, string key)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                _problems.Add($"'{entry.Path}.{key}' is empty; an expression is read for what it says, and an empty one says nothing");
                return false;
            }

            if (WorkflowExpressions.SyntaxProblem(expression) is { } broken)
            {
                _problems.Add($"'{entry.Path}.{key}' is not written whole: {broken}, and nothing it reads past there would be checked");
                return false;
            }

            // The grammar itself, beside wholeness: what the engine will one day read must parse today, or the
            // refusal surfaces when a run is already going instead of when the definition is loaded.
            if (FlowExpression.GrammarProblem(expression) is { } grammar)
            {
                _problems.Add($"'{entry.Path}.{key}' is not written whole: {grammar}, and nothing past there would be checked");
                return false;
            }

            var before = _problems.Count;

            // A placeholder in braces is read by the run as the one path it names, by what its braces hold: one that names none
            // - that does not parse, or is no single path - is refused for it, as the run would refuse it there, once however
            // often it is written, and no rule of a root is asked of what is not a path.
            foreach (var placeholder in FlowExpression.Parse(expression).Placeholders().DistinctBy(placeholder => placeholder.Whole, StringComparer.Ordinal))
            {
                if (FlowExpression.Placeholder.Unnamed(placeholder.Whole) is { } unnamed)
                {
                    _problems.Add($"'{entry.Spelt}.{key}' reads '{placeholder.Whole}', which {unnamed}");
                }
            }

            foreach (var read in WorkflowExpressions.ReadsOf(expression).Where(read => !read.Template || FlowExpression.Placeholder.Unnamed(read.Whole) is null))
            {
                CheckRead(entry, key, read, $"{entry.Spelt}.{key}");
            }

            // run.affectedTests does not say a leg an item ran whole, nor, while the run's record holds units a run a release
            // from 0.6.21 to 0.7.2 began kept of no known giver, which tests they select - it says that is not known (FlowAffectedTestsFile.
            // ValueOf). A test step's filter that yields such a value runs every leg whole; an expression that decides what
            // else runs cannot, so one that reads it - itself, through an input its use fills with it, or through an output a
            // use declares from it - is refused.
            if (_problems.Count == before && DecidesWhatRuns.Contains(key) && AffectedReadAt(expression, entry, key) is { } at)
            {
                var how = Through(at);

                _problems.Add($"'{entry.Path}.{key}' reads run.{WorkflowExpressions.AffectedTests}{how}, which holds no leg an item ran whole and, while the run's record holds units a run a release from 0.6.21 to 0.7.2 began kept without saying who gave each, says which tests they select is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known");
            }

            // Typed where every name it reads is one the definition holds: a read already refused is not refused again
            // for what it would have been.
            if (_problems.Count == before)
            {
                Types(entry, expression, key);
            }

            return true;
        }

        /// <summary>
        /// Checks one read - of an expression or a template of <paramref name="key"/>, or of a template no key holds - against
        /// the steps, inputs and params the definition declares, its names found where the key says
        /// (<see cref="ScopeOf"/>), and the names only some prompts read against the text it is read in
        /// (<paramref name="readIn"/>).
        /// </summary>
        private void CheckRead(Entry entry, string? key, WorkflowExpressions.Read read, FormattableString what, ReadIn readIn = ReadIn.Key)
        {
            var segments = read.Names;
            var own = FlowScope.OwnKey.Of(key);

            switch (read.Root)
            {
                case "input":
                    if (segments.Count < 2)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', which names no input; read 'input.<name>'");
                        return;
                    }

                    if (UseOf(entry, own) is { Step.Use: { } use } filling)
                    {
                        // Inside a used workflow, an input is one the called workflow declares - what the use fills
                        // with - never one of the calling run's.
                        if (filling.Place!.Input(segments[1]) is null)
                        {
                            _problems.Add($"'{what}' reads '{read.Whole}', and the workflow '{use.Name}' declares no input '{segments[1]}'");
                        }

                        return;
                    }

                    if (!RunInputs.ContainsKey(segments[1]))
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and the workflow declares no input '{segments[1]}'");
                    }

                    return;

                case "param":
                    if (segments.Count < 2)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', which names no param; read 'param.<name>'");
                        return;
                    }

                    if (UseOf(entry, own) is { Step.Use: { } used } holding)
                    {
                        if (!Found.ParamsOf(holding, used).Contains(segments[1]))
                        {
                            _problems.Add($"'{what}' reads '{read.Whole}', and the workflow '{used.Name}' declares no param '{segments[1]}'");
                        }

                        return;
                    }

                    if (!RunParams.ContainsKey(segments[1]))
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and the workflow declares no param '{segments[1]}'");
                    }

                    return;

                case "item" or "index" or "iteration":
                {
                    // The work item, its index or the iteration of the loop the key reads it of, inside the world it reads
                    // in: a step of a used workflow reads its own forEach's item and its own repeat's iteration, never one
                    // of the workflow that called it (V61), nor a recovery's step one of the step it was given.
                    var (group, past) = read.Root == "iteration" ? LoopRead(entry, key, Found.NearestRepeat) : ItemGroup(entry, key);

                    if (group is null)
                    {
                        _problems.Add(Unbound(entry, key, read, what, past));
                    }

                    return;
                }

                case "previous":
                    {
                        // Followed by an index it names no step, which the grammar refuses of the word alone.
                        if (segments.Count < 2)
                        {
                            _problems.Add($"'{what}' reads '{read.Whole}', whose 'previous' names a step's work; say which one: read 'previous.<step>'");
                            return;
                        }

                        // The iteration before this one, of the repeat whose iteration the key reads (LoopRead, as
                        // 'iteration' is read): a repeat group's own until, blocking and leftover are read once an
                        // iteration has ended and a use's with as each opens, its members name one another as the
                        // iteration before theirs, and its when is read before its first iteration, so only a group
                        // around it answers for that. The step it names is found as a bare name is, where the key finds
                        // its names (ScopeOf: a use's with, read in the iteration it opens, from the use's own place,
                        // so a repeat that uses a workflow reads the used workflow's steps of the iteration before), and
                        // is one the repeat holds - inside the world it reads in: a step of a used workflow reads its own
                        // repeat's iterations, never one of the workflow that called it (V61).
                        var (repeated, past) = LoopRead(entry, key, Found.NearestRepeat);

                        if (repeated is null)
                        {
                            _problems.Add(Unbound(entry, key, read, what, past));
                            return;
                        }

                        if (EntryOf(_tree.Resolve(segments[1], ScopeOf(entry, own))) is { } reached
                            && !InItsWorld(entry, own, reached))
                        {
                            _problems.Add(Beyond(what, read, $"'{reached.Path}' is"));
                            return;
                        }

                        if (!(EntryOf(_tree.Resolve(segments[1], ScopeOf(entry, own))) is { } held
                                && repeated.Owns(held)))
                        {
                            // A step the repeat holds deeper than a bare name reaches from here is read by its path
                            // from the repeat's own members, which every reader inside it sees by bare name.
                            var deeper = _tree.Inside(segments[1], repeated.Place!).ToList();

                            _problems.Add(deeper is []
                                ? $"'{what}' reads '{read.Whole}', and '{segments[1]}' is no step of the group '{repeated.Path}' repeats"
                                : $"'{what}' reads '{read.Whole}', and '{segments[1]}' is a step of the group '{repeated.Path}' repeats, nested deeper than a bare name reaches from here: read {ReportText.Listed(deeper.Select(found => $"'previous.{found.Path[(repeated.Path.Length + 1)..]}'"), "or")}");
                        }

                        return;
                    }

                case FlowRunValues.Root:
                    // The run's own are read by name alone: refused for what it is by its one owner.
                    if (FlowRefusedReads.Of(PathOf(read)) is { } bare)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and {bare}");
                        return;
                    }

                    // How the run stands without its always steps is an always step's to read, so that none reads its own
                    // effect; a member of an always group is one.
                    if (segments.Count > 1
                        && WorkflowExpressions.RunStatuses.Contains(segments[1], StringComparer.Ordinal)
                        && entry.Step.Always is not true
                        && FlowScope.Tree.AlwaysAround(ReadsAmong(entry, own)?.Place) is null)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', how the run stands without its always steps, and '{entry.Path}' is neither an always step nor in an always group; only an always step reads how the rest of the flow came to, so that none reads its own effect");
                    }

                    return;

                case "carried":
                    if (!string.Equals(entry.Step.Type, "commit", StringComparison.Ordinal))
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', whose 'carried' says what the checks upstream of a commit checked, and '{entry.Path}' is no commit step");
                    }

                    return;

                case "it":
                    if (!read.InsideAny)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', whose 'it' names the member an any(...) test reads, and this read is in none");
                    }

                    return;

                case AgentSkills.Root:
                    // A reason step's prompt takes a skill's text; whether the skill is there and can be used is the
                    // lookup's own check, over the prompt again with the place and line each name stands on.
                    // One on a side of an operator is no skill to it, and the run finds no value by its name.
                    if (readIn == ReadIn.StepPrompt)
                    {
                        if (!read.Alone)
                        {
                            _problems.Add($"'{what}' reads '{read.Whole}' as a value, and a skill is none: its text is given only where its name is all the braces hold, {{{read.Whole}}}");
                        }

                        return;
                    }

                    _problems.Add(readIn == ReadIn.Key
                        ? $"'{what}' names a skill, and a skill's text is a prompt's alone; the step's own keys read the run's names, never a skill"
                        : $"'{what}' names {{{read.Whole}}}: a skill is text for an agent, and only a reason step's prompt takes one");
                    return;

                case "recommendations" or "question" or "status" or "update":
                    if (PromptAloneUnread(entry, read, readIn) is { } unread)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}': {unread}");
                    }

                    return;

                case "text":
                {
                    if (PromptAloneUnread(entry, read, readIn) is { } alone)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}': {alone}");
                        return;
                    }

                    // A text is named by one segment alone - {text.<name>} - and the name is one the workflow that reads it
                    // declares: the nearest use around the reading step that declares it, and else the run. Both refused for
                    // what they are by their one owner, in its words.
                    if (FlowRefusedReads.Of(PathOf(read), named => TextsFor(entry, own, named) is (var owner, null) ? owner ?? _definition.Name : null) is { } refused)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and {refused}");
                    }

                    return;
                }

                case "piece":
                    PieceRead(entry, read, what);
                    return;

                case "source":
                    // The step whose ending raised a handler around the reader, inside the world it reads in: a step of a
                    // used workflow reads its own handlers' sources, never that of a handler of the workflow that called
                    // it (V61). The failure a recovery puts right is read by the recovery's own steps alone - a use the
                    // recovery holds is handed it through an input, as every fact of the caller.
                    if (InItsWorld(entry, own, Found.NearestHandler(entry)) || InOwnRecovery(entry, own) || entry.Step.Raised is not null)
                    {
                        return;
                    }

                    _problems.Add(Found.NearestHandler(entry) is { } handler
                        ? Beyond(what, read, $"the step whose ending raised '{handler.Path}' is")
                        : InRecovery(entry, own)
                            ? Beyond(what, read, "the failure the recovery around it puts right is")
                            : $"'{what}' reads '{read.Whole}', whose 'source' names the step whose ending raised a handler, and '{entry.Path}' is neither a handler, nor in one, nor a step of the recovery, nor one raised");

                    return;

                case "issue":
                    if (!InOwnRecovery(entry, own) && entry.Step.Raised != WorkflowStep.RaisedByPreExisting)
                    {
                        _problems.Add(InRecovery(entry, own)
                            ? Beyond(what, read, "the pre-existing issue the recovery around it fixes is")
                            : $"'{what}' reads '{read.Whole}', whose 'issue' is the pre-existing issue a step reported, and '{entry.Path}' is neither raised by one nor a step of the recovery that fixes one");
                    }

                    return;

                case FlowScope.Recovery:
                    _problems.Add($"'{what}' reads '{read.Whole}': the recovery's steps are read by their own names inside it, and nothing outside it reads them");
                    return;

                default:
                    if (WorkflowExpressions.IsRoot(read.Root))
                    {
                        return;
                    }

                    var located = Resolve(entry, read, own, out var why);

                    if (why is not null)
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and {why}");
                        return;
                    }

                    // The boundary of a used workflow, before any order is weighed: a step inside it reads the steps of
                    // the workflow that called it never, whatever order they run in - its world is the called one's own.
                    if (located is { Step: var inside } ? !InItsWorld(entry, own, inside) : UseOf(entry, own) is not null)
                    {
                        _problems.Add(Beyond(what, read, located is { } found ? $"'{found.Step.Path}' is" : "it is"));
                        return;
                    }

                    // Where a name is, FlowScope says; whether the step it finds is there to be read, this check: one
                    // declared before the reader, or one of a group's own members where the key is read once they have
                    // run (FlowScope.OwnKey.MembersRan) - a loop's until, blocking and leftover once an iteration has
                    // ended, a use's output's from once its steps have. Every other key of a group - its when, its forEach,
                    // a use's with as each item or iteration opens - is read before any member has run there, by bare name
                    // and by path alike.
                    if (located is not { } resolved || !(resolved.Step.Order < entry.Order || (own is { MembersRan: true } && entry.Owns(resolved.Step))))
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', which no step before '{entry.Path}', no input and no param provides");
                        return;
                    }

                    // A group around the reader is declared before it, and has not ended while it runs: it is not
                    // upstream of it. A read made once every step may have run is made after the group's end too.
                    if (entry.Order != AfterEveryStep && resolved.Step.Owns(entry))
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and '{resolved.Step.Path}' is not upstream of it: '{resolved.Step.Path}' holds '{entry.Path}', and has not ended while it runs");
                        return;
                    }

                    if (resolved.After is [var fact, ..] && fact is "latest" or "assumptions" && resolved.Step.Step.Type != "reason")
                    {
                        _problems.Add($"'{what}' reads '{read.Whole}', and '{resolved.Step.Path}' is {(resolved.Step.Step.IsGroup ? "a group" : $"a {resolved.Step.Step.Type} step")}: only a reason step's work has {(fact == "latest" ? "a latest output" : "assumptions")}");
                    }

                    return;
            }
        }

        /// <summary>
        /// The step <paramref name="read"/> names where <paramref name="entry"/> sits - or from the group's own place, where
        /// <paramref name="own"/> says its key is read in a scope the group opened (<see cref="ScopeOf"/>) - with the names after it, the members of its output or
        /// the engine's facts of it; <see langword="null"/> where it names none. <see cref="FlowScope.Tree.Read"/> owns where
        /// the name is, and <paramref name="why"/> is its reason where a <c>forEach</c> holds the member read.
        /// </summary>
        private (Entry Step, IReadOnlyList<string> After)? Resolve(Entry entry, WorkflowExpressions.Read read, FlowScope.OwnKey? own, out string? why)
            => _tree.Read(read.Names, ScopeOf(entry, own), out why) is { } found
                && EntryOf(found.Step) is { } step
                    ? (step, found.After)
                    : null;

        /// <inheritdoc cref="Resolve(Entry, WorkflowExpressions.Read, FlowScope.OwnKey?, out string?)"/>
        private (Entry Step, IReadOnlyList<string> After)? Resolve(Entry entry, WorkflowExpressions.Read read, FlowScope.OwnKey? own)
            => Resolve(entry, read, own, out _);

        /// <summary>
        /// The scope a key of <paramref name="entry"/> reads its names in: the group's own place, its members first, where the
        /// one table says the key is read in a scope the group opened (<see cref="FlowScope.OwnKey.InItsOwnScope"/>), as the run
        /// finds them there - a use's with as each item, iteration or block opens, a repeat's until, blocking and leftover in an
        /// iteration, a use's output's from once its steps ran. Every other key, and a template's read no key holds, finds
        /// them from where its step is declared.
        /// </summary>
        /// <param name="entry">The step whose key it is.</param>
        /// <param name="own">How the key is read, where it is a group's own; null for every other key and a template's read.</param>
        private static FlowScope.Placed? ScopeOf(Entry entry, FlowScope.OwnKey? own) => own is { InItsOwnScope: true } ? entry.Place : entry.Scope;

        /// <summary>The sibling of <paramref name="entry"/> named <paramref name="name"/>, as <see cref="FlowScope.Tree.SiblingOf"/> finds it, or <see langword="null"/>.</summary>
        private Entry? Sibling(Entry entry, string name)
            => EntryOf(_tree.SiblingOf(name, entry.Scope));

        /// <summary>
        /// The <c>onFailure</c> that decides for <paramref name="entry"/>: its own, or the nearest group's around it that
        /// writes one, with the step that writes it and what it writes - and the policy it is, as the run reads it
        /// (<see cref="PolicyFilled"/>): one read from a step-kind input is the one the use around its writer fills it
        /// with, null where that is none. The one reading of a step's policy every rule that weighs one asks: a reasoning
        /// step is never recovered, a recovery never calls itself, and <c>recoveryBound</c> is raised where it is recover.
        /// Where it is decides the tree, found for each place as it was placed; what it is, the writer's own memo
        /// (<see cref="_policies"/>), read once for each step that writes one however many steps it decides for.
        /// </summary>
        private (string? Policy, Entry Owner, string Written)? EffectiveOnFailure(Entry entry)
        {
            if (entry.Place is not { } place || FlowScope.Tree.OnFailureOf(place) is not { Step.OnFailure: { } written } deciding || EntryOf(deciding) is not { } owner)
            {
                return null;
            }

            if (!_policies.TryGetValue(owner, out var policy))
            {
                policy = _policies[owner] = PolicyFilled(owner, written);
            }

            return (policy, owner, written);
        }

        /// <summary>The policy each step that writes an <c>onFailure</c> gives, as the run reads it (<see cref="PolicyFilled"/>), by the very step.</summary>
        private readonly Dictionary<Entry, string?> _policies = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The policy <paramref name="written"/>, the <c>onFailure</c> <paramref name="writer"/> writes, is as the run
        /// reads it (<see cref="FlowScope.Tree.PolicyRead"/>), filled by the use around its writer; null where it is none.
        /// </summary>
        private string? PolicyFilled(Entry writer, string written)
            => FlowScope.Tree.PolicyRead(writer.Scope?.User, written);

        /// <summary>
        /// A key of <paramref name="entry"/>, a step of a used workflow, read whole from one of that workflow's inputs of
        /// <paramref name="kind"/> - <c>{input.&lt;name&gt;}</c> and nothing else - with the step that uses the workflow
        /// and what it fills the input with, as the run's facts read it too (<see cref="FlowScope.Tree.InputRead"/>): null
        /// where the step is of no used workflow, or <paramref name="written"/> is no such read.
        /// </summary>
        private (Entry Holder, string? Given)? InputRead(Entry entry, string written, string kind)
            => UseOf(entry, own: null) is { } holder && FlowScope.Tree.InputRead(holder.Place, written, kind, out var given) ? (holder, given) : null;

        /// <summary>
        /// The recovery a failure handed to the recovery from inside <paramref name="from"/> reaches, as the tree places it
        /// (<see cref="FlowScope.Tree.RecoveryReaching"/>), the reading the facts of a run go by too; null where none does. A
        /// step's own failure is handed from the group it is declared in, never from itself.
        /// </summary>
        private Entry? RecoveryFrom(Entry? from)
            => EntryOf(_tree.RecoveryReaching(from?.Place));

        /// <summary>
        /// The refusal of a read of a loop's binding - <c>item</c>, <c>index</c>, <c>iteration</c> or <c>previous</c> - in
        /// <paramref name="key"/> of <paramref name="entry"/> that binds no loop (<see cref="LoopRead"/>): past the world the
        /// entry reads in, where the nearest loop is (<paramref name="past"/>); read in a group's own key before it opens an
        /// item or an iteration of its own (<see cref="FlowScope.OwnKey.BeforeItsItems"/>) where the group runs that loop
        /// itself, so it is of a group around it, which none runs - and where to read it instead; or where no group holding
        /// the entry runs one. The one wording of the four.
        /// </summary>
        private static string Unbound(Entry entry, string? key, WorkflowExpressions.Read read, FormattableString what, Entry? past)
        {
            var repeats = read.Root is "iteration" or "previous";

            if (past is { } loop)
            {
                return Beyond(what, read, read.Root switch
                {
                    "item" => $"the work item of the forEach '{loop.Path}' is",
                    "index" => $"the index of the work item of the forEach '{loop.Path}' is",
                    _ => $"the iteration of the repeat '{loop.Path}' is",
                });
            }

            if (FlowScope.OwnKey.Of(key) is { InItsOwnScope: false } && (repeats ? entry.Step.Repeat is not null : entry.Step.ForEach is not null))
            {
                var around = read.Root switch
                {
                    "item" => "the work item of a forEach group",
                    "index" => "the index of the work item of a forEach group",
                    "iteration" => "the iteration of a repeat group",
                    _ => "the iteration before this one of a repeat group",
                };

                return $"'{what}' reads '{read.Whole}', and the group '{entry.Path}' reads it before it opens {(repeats ? "an iteration" : "an item")} of its own, so it is {around} around it, and none runs one; read it in a step of the group";
            }

            var named = read.Root switch
            {
                "item" => "the work item of a forEach group",
                "index" => "the index of the work item of a forEach group",
                "iteration" => "the iteration of a repeat group",
                _ => "the iteration of a repeat group before this one",
            };

            return $"'{what}' reads '{read.Whole}', whose '{read.Root}' names {named}, and no group holding '{entry.Path}' runs one";
        }

        /// <summary>
        /// The refusal of a read that reaches past the boundary of the workflow used as a step it is made in (V61):
        /// <paramref name="whose"/> - what it reaches, and the verb - is of the workflow that called it.
        /// </summary>
        private static string Beyond(FormattableString what, WorkflowExpressions.Read read, string whose)
            => $"'{what}' reads '{read.Whole}', and a workflow used as a step reads only its own steps and its own names: {whose} of the workflow that called it. Give the fact to the called workflow as one of its inputs";

        /// <summary>
        /// The nearest group around <paramref name="entry"/> - never the step itself - that says <c>always</c>, or
        /// <see langword="null"/>: as the tree places it, the reading the facts of a run go by too.
        /// </summary>
        private static FlowScope.Placed? AlwaysAround(Entry entry) => FlowScope.Tree.AlwaysAround(entry.Parent?.Place);

        /// <summary>
        /// Whether <paramref name="entry"/> is one of the recovery's steps, or inside one - the flow's own, or a used
        /// workflow's: a recovery's place holds it, found by the check's one finder of what is around a step
        /// (<see cref="ReadsFound.NearestRecovery"/>) - a place read by none of its steps' names, the advisor of a use, is in
        /// the recovery its use is in.
        /// </summary>
        /// <param name="entry">The step.</param>
        /// <param name="own">How the key read is read (<see cref="ReadsAmong"/>); null where the step itself is asked of.</param>
        private bool InRecovery(Entry entry, FlowScope.OwnKey? own) => Found.NearestRecovery(ReadsAmong(entry, own)) is not null;

        /// <summary>
        /// Whether <paramref name="entry"/> is a step of a recovery inside the world it reads in (V61): the recovery its own
        /// workflow declares, or one nested in it - never the recovery of a workflow that calls it, whose source and issue
        /// a use the recovery holds is handed through its inputs. The recoveries around a step and its use are on one line
        /// out from it, so the nearest recovery is inside its use where any is.
        /// </summary>
        /// <param name="entry">The step.</param>
        /// <param name="own">How the key read is read (<see cref="ReadsAmong"/>); null where the step itself is asked of.</param>
        private bool InOwnRecovery(Entry entry, FlowScope.OwnKey? own)
            => InItsWorld(entry, own, Found.NearestRecovery(ReadsAmong(entry, own)));

        /// <summary>
        /// The name of the group holding <paramref name="entry"/> - or of <paramref name="entry"/> itself - that is declared
        /// beside <paramref name="target"/>, where it sends the run: what a redirect to <paramref name="target"/> leaves, or
        /// <see langword="null"/> where that is the target itself - by <paramref name="holder"/>, the place beside the target
        /// that holds the step, found with the target (<see cref="ThenOf"/>), however deep the step stands. A later group of
        /// the target's own name, which the definition is refused for, is a group beside it: the target holds what stands in
        /// its own subtree alone.
        /// </summary>
        private static string? NameBeside(Entry entry, FlowScope.Placed? holder, Entry target)
        {
            var (place, sent) = (entry.Place!, target.Place!);
            var beside = holder ?? place;

            return ReferenceEquals(beside.Same, sent.Same) && sent.Index <= place.Index && place.Index <= sent.Last ? null : beside.Name;
        }

        /// <summary>
        /// The step a bare name resolves to where <paramref name="entry"/> sits, as <see cref="FlowScope.Tree.Resolve"/> finds
        /// it: itself, or a step of a scope an enclosing group holds - the scopes a step's own <c>of</c>, <c>in</c>,
        /// <c>resume</c> and <c>then</c> name, which reach the agents and worktrees of the groups around them.
        /// </summary>
        private Entry? Scope(Entry entry, string name)
            => EntryOf(_tree.Resolve(name, entry.Scope));

        /// <summary>
        /// Whether <paramref name="nearest"/> - of <paramref name="entry"/> and the groups around it, the nearest that holds
        /// what is asked, or a step it reads - is inside the world a key of <paramref name="entry"/> reads in
        /// (<see cref="UseOf"/>): a group's own loop is its own expressions' to read, as its members'
        /// is, and a step of a used workflow looks no further than the step that uses it (V61), whose own keys - its forEach,
        /// its until, its handler's raise - are the calling workflow's, where a declared output's from is the used one's. The
        /// check's one test of that edge (<see cref="FlowScope.Placed.InTheWorldOf"/>, which the run asks too): of the loop
        /// a read of <c>item</c>, <c>index</c>, <c>iteration</c> or <c>previous</c> names (<see cref="LoopRead"/>), of the
        /// step <c>previous</c> reaches, of a handler's source and the recovery a step is in, and of a step a bare name
        /// reads.
        /// </summary>
        /// <param name="entry">The step whose key it is.</param>
        /// <param name="own">How the key is read, where it is a group's own; null for every other key and a template's read.</param>
        /// <param name="nearest">What is asked of.</param>
        private bool InItsWorld(Entry entry, FlowScope.OwnKey? own, Entry? nearest)
            => nearest?.Place is { } place && FlowScope.Placed.InTheWorldOf(UseOf(entry, own)?.Place, place);

        /// <summary>
        /// The one reading of which group's work item a read of <c>item</c> in <paramref name="key"/> of <paramref name="entry"/>
        /// reads - for whether the read names one (<see cref="CheckRead"/>) and for what it yields (<see cref="Reading"/>): the
        /// nearest forEach of the entry and the groups around it, as the run walks the scopes up from where it reads the key -
        /// past the entry itself for a key read before it opens an item (<see cref="FlowScope.OwnKey.BeforeItsItems"/>) - inside the world
        /// the entry reads in (<see cref="InItsWorld"/>). Where the nearest is past that world it is <c>Past</c> and there is
        /// no group; where there is none, neither is said.
        /// </summary>
        /// <param name="entry">The step whose key it is.</param>
        /// <param name="key">The key; none for a template's read, which is read as the step runs.</param>
        private (Entry? Group, Entry? Past) ItemGroup(Entry entry, string? key)
            => LoopRead(entry, key, Found.NearestForEach);

        /// <summary>
        /// The one reading of which loop a read of one of its bindings in <paramref name="key"/> of <paramref name="entry"/>
        /// reads - the item and its index of a forEach (<see cref="ItemGroup"/>), the iteration of a repeat and the iteration
        /// before it (<c>previous</c>): the nearest such
        /// group of the entry and the groups around it, <paramref name="nearest"/> finds, as the run walks the scopes up from
        /// where it reads the key - past the entry itself for a key read before it opens an item or an iteration
        /// (<see cref="FlowScope.OwnKey.BeforeItsItems"/>) - inside the world the entry reads in (<see cref="InItsWorld"/>). Where the
        /// nearest is past that world it is <c>Past</c> and there is no group; where there is none, neither is said.
        /// </summary>
        /// <param name="entry">The step whose key it is.</param>
        /// <param name="key">The key; none for a template's read, which is read as the step runs.</param>
        /// <param name="nearest">The check's one finder of the loops of the kind around a step.</param>
        private (Entry? Group, Entry? Past) LoopRead(Entry entry, string? key, Func<Entry?, Entry?> nearest)
        {
            var own = FlowScope.OwnKey.Of(key);

            return nearest(own is { InItsOwnScope: false } ? entry.Parent : entry) is { } found
                ? InItsWorld(entry, own, found) ? (found, null) : (null, found)
                : (null, null);
        }

        /// <summary>
        /// The nearest group <paramref name="entry"/> is part of that repeats - itself, or one holding it - whatever world it
        /// is in; none where <paramref name="entry"/> is none, above the top level. Found by the check's one finder of what is
        /// around a step.
        /// </summary>
        private Entry? RepeatAround(Entry? entry) => Found.NearestRepeat(entry);

        private void DeclaredNameRules(string name, string what)
        {
            if (FlowScope.IsReserved(name))
            {
                _problems.Add($"the {what} '{name}' is named with a word a definition reads for its own; name it another way");
            }
            else if (!FlowScope.IsWellFormedDeclaredName(name))
            {
                _problems.Add($"the {what} '{name}' is not a word with a lower-case letter first: letters, digits and dashes within");
            }
        }

        /// <summary>Refuses <paramref name="value"/> below one; <paramref name="what"/> is made only where it is refused.</summary>
        private void Positive(int? value, FormattableString what)
        {
            if (value is < 1)
            {
                _problems.Add($"{FormattableString.Invariant(what)} is {value}, and so not one or more");
            }
        }

        /// <summary>
        /// The one rule every self-call breaks: no step sends its own failure, ending or reported issues back to itself, since
        /// a step that is to run again after it failed says <c>retries</c>, and the recovery's own steps have theirs.
        /// </summary>
        private static string CallsItself(Said where, string how)
            => $"{where} {how}, and so calls itself; a step never does - one that is to run again after it failed says retries";

        /// <summary>
        /// V51: a reason step's pre-existing issues go to a step of the flow's top level that is raised by them, never
        /// scheduled, and that sends one it decides to fix to the recovery; where a workflow has such a step, every other
        /// reason step names it, so no issue a step meets is lost.
        /// </summary>
        private void PreExistingRules(Entry entry, Said where)
        {
            var step = entry.Step;

            if (step.Raised is not null)
            {
                RaisedRules(entry, where);
            }

            if (step.Raised != WorkflowStep.RaisedByPreExisting && step.OnAddress is not null)
            {
                _problems.Add($"{where} says onAddress and is not raised by a pre-existing issue; onAddress says where a step raised by one sends an issue it decides to fix");
            }

            if (step.Raised == WorkflowStep.RaisedByPreExisting)
            {
                return;
            }

            if (step.OnPreExisting is { } named)
            {
                // A step of the flow's top level, found as every name a sibling only is.
                var triage = _tree.SiblingOf(named, scope: null);

                if (triage is null)
                {
                    _problems.Add($"{where} says onPreExisting: '{named}', which is no step of the flow's top level; the step that triages a reported issue is one the whole flow names");
                }
                else if (triage.Step.Raised != WorkflowStep.RaisedByPreExisting)
                {
                    _problems.Add($"{where} says onPreExisting: '{named}', which says no raised: {WorkflowStep.RaisedByPreExisting}; the step that triages a reported issue is raised by it, never scheduled");
                }
            }
            else if (Triages().FirstOrDefault() is { } triage)
            {
                _problems.Add($"{where} says no onPreExisting while '{triage.Step.Name}' triages pre-existing issues; every reasoning step names the step its issues go to, so none it meets is lost");
            }
        }

        /// <summary>
        /// A raised step - by a pre-existing issue, or by a question answered with a plan: at the top level and triggered only;
        /// the first sends a fix to the recovery, and there is one of the second at most, for each question has one plan.
        /// </summary>
        private void RaisedRules(Entry entry, Said where)
        {
            var step = entry.Step;
            var plans = step.Raised == WorkflowStep.RaisedByPlan;
            var raiser = plans ? "a question answered with a plan" : "a pre-existing issue";

            if (entry.Parent is not null || entry.Place is { IsRecovery: true })
            {
                _problems.Add(plans
                    ? $"{where} says raised: {WorkflowStep.RaisedByPlan} and is not a step of the flow's top level; the step that makes a plan is one every question of the flow can raise"
                    : $"{where} says raised: {WorkflowStep.RaisedByPreExisting} and is not a step of the flow's top level; the step that triages a reported issue is one every step of the flow can name");
            }

            if (plans && _entries.FirstOrDefault(other => other.Step.Raised == WorkflowStep.RaisedByPlan) is { } first && !ReferenceEquals(first, entry))
            {
                _problems.Add($"{where} says raised: {WorkflowStep.RaisedByPlan}, as '{first.Path}' does; a question answered with a plan has one, made by one step");
            }

            // Triggered only, as the recovery is: nothing schedules it, so nothing it waits for and nothing that waits for it.
            if (step.DependsOn is [var before, ..])
            {
                _problems.Add($"{where} is raised by {raiser} and also depends on '{before}'; a raised step waits for what it is given and for nothing else");
            }

            // What waits for it names it under dependsOn, found as a dependency is: the sibling of that name, the first
            // declared where siblings share one.
            if (FirstWaiting(entry) is { } waiting)
            {
                _problems.Add($"{where} is raised by {raiser}, and '{waiting.Path}' depends on it; a raised step is never scheduled, so nothing waits for it");
            }

            if (step.On is not null)
            {
                _problems.Add($"{where} is raised by {raiser} and by another step's ending (on); a step is raised one way");
            }

            if (step.When is not null)
            {
                _problems.Add($"{where} is raised by {raiser} and says when; {(plans ? "every plan asked for is made" : "every issue raised to it is triaged")}");
            }

            if (step.Always is true)
            {
                _problems.Add($"{where} is raised by {raiser} and is always; a step runs at the session's end or for what raises it, never both");
            }

            if (plans)
            {
                PlanSchemaRules(step, where);
                return;
            }

            if (step.OnAddress is null)
            {
                _problems.Add($"{where} is raised by a pre-existing issue and says no onAddress; an issue it decides to fix goes to the recovery: say onAddress: {WorkflowStep.Recover}");
            }
            else if (_definition.Recover is null)
            {
                _problems.Add($"{where} says onAddress: {WorkflowStep.Recover}, and the workflow declares no recover; an issue to fix at its root is the recovery's work");
            }

            if (step.OnPreExisting is not null)
            {
                _problems.Add(CallsItself(where, "is raised by a pre-existing issue and sends the issues it meets to be triaged (onPreExisting)"));
            }
        }

        /// <summary>
        /// The schema of a step that makes plans requires what a plan is made of (<see cref="WorkflowStep.PlanMembers"/>), each
        /// as text: one that leaves any out lets the step answer, paid for, with what is no plan. A schema that is not there, or
        /// does not read, is said by whoever reads files.
        /// </summary>
        private void PlanSchemaRules(WorkflowStep step, Said where)
        {
            if (step.Outputs is not { } outputs || SchemaOf(outputs, step.WorkflowOf) is not { } schema)
            {
                return;
            }

            var missing = WorkflowStep.PlanMembers.Where(member => !schema.Requires(member, "string")).Select(member => $"'{member}'").ToList();

            if (missing.Count > 0)
            {
                _problems.Add($"{where} says raised: {WorkflowStep.RaisedByPlan}, and its schema '{outputs}' does not require {ReportText.Listed(missing, "and")} as text; the plan a person is given is made of them, and an answer without them fails the step");
            }
        }

        /// <summary>Whether a step of the flow's top level makes the plan a question is answered with, as the engine finds it; looked for the first time an answer asks.</summary>
        private bool MakesPlans() => _makesPlans ??= _definition.Steps.Any(step => step.Raised == WorkflowStep.RaisedByPlan);

        private bool? _makesPlans;

        /// <summary>The steps of the flow's top level raised by a pre-existing issue, in the order declared, found the first time one asks.</summary>
        private IReadOnlyList<Entry> Triages()
            => _triages ??= [.. _entries.Where(entry => entry.Parent is null && !ReferenceEquals(entry, _recover) && entry.Step.Raised == WorkflowStep.RaisedByPreExisting)];

        /// <summary>
        /// V52: the workflow's <c>codebaseGraph</c> shapes the graph its <c>graphify-codebase</c> steps make, held to
        /// <see cref="GraphShapeRules"/>. A graphify step's <c>in</c> is checked with every machine step's. V66: where the
        /// workflow declares none, the uses that govern themselves and declare one give the run's graph one shape.
        /// </summary>
        private void CodebaseGraph()
        {
            if (_definition.CodebaseGraph is { } graph)
            {
                GraphShapeRules(graph, lead: $"");
                return;
            }

            // A run has one graph, of one shape: where the run's own workflow declares none, the shape a use that governs
            // itself declares is the run's - and two such uses that declare different shapes would leave which one it is
            // to whichever ran first. Uses of one workflow declare one shape.
            var shaped = _entries.Where(entry => entry.Step.Use?.Own?.CodebaseGraph is not null).ToList();

            foreach (var other in shaped.Skip(1).Where(other => !SameShape(shaped[0].Step.Use!.Own!.CodebaseGraph!, other.Step.Use!.Own!.CodebaseGraph!)))
            {
                _problems.Add($"steps '{shaped[0].Path}' and '{other.Path}' govern themselves (useParentLimits: false) by the workflows '{shaped[0].Step.Use!.Name}' and '{other.Step.Use!.Name}', which shape the run's graph differently, and the run's own workflow declares no codebaseGraph: a run has one graph, of one shape - declare it in the run's own workflow, or give the two one shape");
            }
        }

        /// <summary>
        /// V52 over one <c>codebaseGraph</c> block - the run's own, or one a use that governs itself declares - each
        /// refusal said after <paramref name="lead"/>: it stands only beside a graphify-codebase step of the run, its
        /// patterns are patterns, its lists are not given empty, its languages are the registry's, each once, and its
        /// values are in their ranges.
        /// </summary>
        /// <param name="graph">The block.</param>
        /// <param name="lead">What each refusal starts with: nothing for the run's own, the governing use for a use's.</param>
        private void GraphShapeRules(FlowCodebaseGraph graph, FormattableString lead)
        {
            if (!Graphifies())
            {
                _problems.Add($"{lead}codebaseGraph shapes the run's graph, and no step of the workflow is a graphify-codebase step: say where the graph is made, or leave the block out");
            }

            foreach (var (key, patterns, leftOut) in new[] { ("include", graph.Include, "every path graphed"), ("exclude", graph.Exclude, "no path left out") })
            {
                if (patterns is { Count: 0 })
                {
                    _problems.Add($"{lead}codebaseGraph.{key} is given empty, which is never read as {leftOut}: name its patterns, or leave the key out for {leftOut}");
                }

                foreach (var pattern in patterns ?? [])
                {
                    if (GlobPattern.Problem(pattern) is { } typo)
                    {
                        _problems.Add($"{lead}codebaseGraph.{key} names the pattern '{pattern}', and it {typo}");
                    }
                }
            }

            if (graph.Languages is { Count: 0 })
            {
                _problems.Add($"{lead}codebaseGraph.languages is given empty, which is never read as every one used: name the implementations, or leave the key out for every one");
            }

            foreach (var twice in (graph.Languages ?? []).GroupBy(language => language, StringComparer.Ordinal).Where(group => group.Count() > 1))
            {
                _problems.Add($"{lead}codebaseGraph.languages names '{twice.Key}' more than once");
            }

            if (_languages is { } known)
            {
                foreach (var unknown in (graph.Languages ?? []).Where(language => !known.Contains(language, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal))
                {
                    _problems.Add($"{lead}codebaseGraph extracts '{unknown}', which this tool has no extractor for; it extracts: {string.Join(", ", known)}");
                }
            }

            Within(graph.MapTokens, 0, Codebase.CodebaseGraphShape.MostMapTokens, $"{lead}codebaseGraph.mapTokens");

            if (graph.Generated is { } generated && !Codebase.CodebaseGraphShape.GeneratedValues.Contains(generated, StringComparer.Ordinal))
            {
                _problems.Add($"{lead}codebaseGraph.generated is '{generated}', which is none of {string.Join(", ", Codebase.CodebaseGraphShape.GeneratedValues.Select(value => $"'{value}'"))}: generated code's declarations are kept, its file's entry naming why it is generated, or left out with the file listed");
            }

            // The shape owns what a sound keyNaming is; the block's refusal words each fault for the one who wrote it.
            foreach (var (fault, naming) in graph.KeyNaming is { } keyNaming ? Codebase.CodebaseGraphShape.NamingProblems(keyNaming) : [])
            {
                _problems.Add(fault switch
                {
                    Codebase.KeyNamingFault.None => $"{lead}codebaseGraph.keyNaming is given empty, which is never read as no key joined: name its policies, or leave the key out for {ReportText.Listed(Codebase.CodebaseGraphShape.DefaultKeyNaming, "and")}",
                    Codebase.KeyNamingFault.Twice => $"{lead}codebaseGraph.keyNaming names '{naming}' more than once",
                    _ => $"{lead}codebaseGraph.keyNaming names '{naming}', which is none of {Codebase.CodebaseGraphShape.NamingList}: how a configuration key's last segment is written in the code that reads it",
                });
            }

            if (graph.Claims is { } claims)
            {
                if (claims.Count == 0)
                {
                    _problems.Add($"{lead}codebaseGraph.claims is given empty, which is never read as no ending claimed: name the endings, or leave the key out");
                }

                foreach (var (language, endings) in claims)
                {
                    if (string.IsNullOrWhiteSpace(language))
                    {
                        _problems.Add($"{lead}codebaseGraph.claims holds a key that is no implementation's name");
                    }

                    if (_languages is { } extractors && !extractors.Contains(language, StringComparer.Ordinal))
                    {
                        _problems.Add($"{lead}codebaseGraph.claims maps endings to '{language}', which this tool has no extractor for; it extracts: {string.Join(", ", extractors)}");
                    }
                    else if (graph.Languages is { Count: > 0 } used && !string.IsNullOrWhiteSpace(language) && !used.Contains(language, StringComparer.Ordinal))
                    {
                        _problems.Add($"{lead}codebaseGraph.claims maps endings to '{language}', which codebaseGraph.languages leaves out, so the fallback would read every file it claims: name '{language}' in languages, or leave its claims out");
                    }

                    if (endings.Count == 0)
                    {
                        _problems.Add($"{lead}codebaseGraph.claims.{language} is given empty, which is never read as none claimed: name its endings, or leave the implementation out");
                    }

                    foreach (var ending in endings)
                    {
                        if (ending is not { Length: > 1 } || !ending.StartsWith('.') || ending.EndsWith('.') || ending.IndexOfAny(['/', '\\']) >= 0 || ending.Any(char.IsWhiteSpace))
                        {
                            _problems.Add($"{lead}codebaseGraph.claims.{language} names the ending '{ending}', which is not a file name's ending: a dot, what follows it, and no separator");
                        }
                    }
                }

                foreach (var twice in claims.SelectMany(pair => pair.Value.Select(ending => (pair.Key, ending))).GroupBy(mapped => mapped.ending, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
                {
                    _problems.Add($"{lead}codebaseGraph.claims maps the ending '{twice.Key}' to {ReportText.Listed(twice.Select(mapped => $"'{mapped.Key}'"), "and")}, and a file is never given to one by order");
                }
            }
        }

        /// <summary>
        /// Whether two <c>codebaseGraph</c> blocks give the run's graph one shape, as the shape itself says
        /// (<see cref="Codebase.CodebaseGraphShape.SameAs"/>) - every default held where a block says nothing, a list of one
        /// set alike in any order. A block whose patterns are no patterns is refused for them, and its patterns are weighed
        /// as they are written.
        /// </summary>
        private static bool SameShape(FlowCodebaseGraph one, FlowCodebaseGraph other)
        {
            static bool Readable(FlowCodebaseGraph graph)
                => (graph.Include ?? []).Concat(graph.Exclude ?? []).All(pattern => GlobPattern.Problem(pattern) is null);

            static bool Same(IReadOnlyList<string>? first, IReadOnlyList<string>? second)
                => first is null ? second is null : second is not null && first.SequenceEqual(second, StringComparer.Ordinal);

            if (!Readable(one) || !Readable(other))
            {
                return Same(one.Include, other.Include) && Same(one.Exclude, other.Exclude)
                    && (one with { Include = null, Exclude = null }).Shape.SameAs((other with { Include = null, Exclude = null }).Shape);
            }

            return one.Shape.SameAs(other.Shape);
        }

        /// <summary>
        /// Refuses <paramref name="value"/> outside <paramref name="least"/> to <paramref name="most"/>; whether it holds, absent
        /// among them. <paramref name="what"/> is made only where it is refused.
        /// </summary>
        private bool Within(int? value, int least, int most, FormattableString what)
        {
            if (value < least || value > most)
            {
                _problems.Add($"{FormattableString.Invariant(what)} must be from {least.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} to {most.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}, found {value?.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                return false;
            }

            return true;
        }

        /// <summary>
        /// The roots of the run's own names that only a prompt reads, each with why: a step's own keys - its templates and
        /// its expressions - and a pull request's body, which the engine fills and no agent reads, read none of them; each
        /// prompt reads those <see cref="PromptAloneUnread"/> says.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, string> PromptsAlone = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // V43.
            ["recommendations"] = "the repository's bar for a recommendation is text for an agent, and only a reason step's prompt and the advisor's read it",
            ["text"] = "a workflow's texts are prose for an agent, and only a reason step's prompt and the advisor's read them",
            ["question"] = "only the advisor's prompt reads a question",

            // V45.
            ["status"] = "only the reporter's prompts read the status",

            // V44.
            ["update"] = "a plan update is told to an agent, and only the prompts of the step that plans it and of the steps of its scope read one",
        };

        /// <summary>V45: why the reporter's status prompt reads no question.</summary>
        private const string NoStatusQuestion = "the status is the tool's own question, and no person wrote one";

        /// <summary>
        /// Why <paramref name="read"/>, of a root only a prompt reads (<see cref="PromptsAlone"/>), is not read in the text
        /// <paramref name="readIn"/> says, or <see langword="null"/> where it is: the bar in a reason step's prompt and
        /// the advisor's (V43); a question in the advisor's alone (V43); the status in the reporter's two, and the
        /// person's question in its askPrompt alone (V45); a plan update in the prompts of the step that plans it and of
        /// the steps of its scope (V44).
        /// </summary>
        private string? PromptAloneUnread(Entry entry, WorkflowExpressions.Read read, ReadIn readIn)
            => (read.Root, readIn) switch
            {
                ("recommendations", ReadIn.StepPrompt or ReadIn.AdvisorPrompt) => null,
                ("text", ReadIn.StepPrompt or ReadIn.AdvisorPrompt) => null,
                ("question", ReadIn.AdvisorPrompt) => null,
                ("status", ReadIn.AskPrompt) => null,
                ("status", ReadIn.StatusPrompt) => read.Names is [_, "question", ..] ? NoStatusQuestion : null,
                ("update", ReadIn.StepPrompt) => UpdateUnread(entry),
                _ => PromptsAlone[read.Root],
            };

        /// <summary>
        /// V44: why a reason step's prompt reads no plan update, or <see langword="null"/> where it does - a prompt of the
        /// step that plans one or of a step of its scope, the group that step is declared in; at the top level, every
        /// step of the flow. Where amend.step names no step, or one in the recovery, it was refused already, and no
        /// prompt is held to it.
        /// </summary>
        private string? UpdateUnread(Entry entry)
        {
            if (_definition.Amend is not { } amend)
            {
                return "a plan update is told to an agent, and the workflow takes none: it declares no amend block";
            }

            if (Planner() is not { } planner || InRecovery(planner, own: null))
            {
                return null;
            }

            return InRecovery(entry, own: null) || (planner.Parent is { } scope && !scope.Owns(entry)) ? PromptsAlone["update"] : null;
        }

        /// <summary>
        /// The text a placeholder is read in, which says which of the names only some prompts read it may name: a step's
        /// own key, a reason step's <c>prompt</c> or <c>resumePrompt</c>, a pull request's <c>body</c>, the advisor's
        /// prompt, or one of the reporter's two.
        /// </summary>
        private enum ReadIn
        {
            Key,
            StepPrompt,
            Body,
            AdvisorPrompt,
            StatusPrompt,
            AskPrompt,
        }

        /// <summary>
        /// V39: what a block gathers is read after its name as its members are - <c>review.findings</c> - so each name is
        /// gathered once, and is neither one of the engine's facts of a step nor the name of a member, either of which
        /// that path would read in its place.
        /// </summary>
        private void GatherNames(Entry entry)
        {
            var where = Words(entry, "group");

            foreach (var twice in entry.Step.Gather.GroupBy(name => name, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key))
            {
                _problems.Add($"{where} gathers '{twice}' twice; a block gathers one list of each name");
            }

            foreach (var name in entry.Step.Gather.Distinct(StringComparer.Ordinal))
            {
                if (WorkflowExpressions.StepFacts.Contains(name, StringComparer.Ordinal))
                {
                    _problems.Add($"{where} gathers '{name}', which after a step's name is one of the engine's own facts of it ({string.Join(", ", WorkflowExpressions.StepFacts)}): '{entry.Path}.{name}' would read that fact and the gathered list at once. Gather it under another name");
                }
                else if (entry.Place?.Member(name) is not null)
                {
                    _problems.Add($"{where} gathers '{name}', the name of one of its members: '{entry.Path}.{name}' would read that member and the gathered list at once. Gather it under another name");
                }
            }
        }

        /// <summary>
        /// V30, where the configuration declares no commit template: the step's message is the commit's, and variables,
        /// which fill a template's placeholders, would be read by nothing. Where it declares one, the validation service
        /// holds the step's variables to the ones the template declares, from the configuration itself.
        /// </summary>
        private void CommitVariablesWithoutATemplate(Entry entry)
        {
            if (!_hasCommitTemplate && entry.Step.Variables.Count > 0)
            {
                _problems.Add($"step '{entry.Path}' gives variables and the configuration declares no commit.template; variables fill a template's placeholders, and with none its message is the commit's and they would be read by nothing");
            }
        }

        /// <summary>
        /// V40: an answer to a pause step is one of its options, given once each time the step asks - never counted, as an
        /// answer after which the same question can come again is, and so never given <c>times</c> or a <c>then</c>.
        /// </summary>
        private void PauseAnswerGivenOnce(FlowAnswer answer, Said where)
        {
            if (answer.Times is not null)
            {
                // The times the answer gives, as its key holds them - in range or not - so said as the number, which no
                // count's word says (ReportText.Times).
                _problems.Add($"{where} answers 'pause' with {answer.Answer} {answer.Times} times; times count an answer after which the same question can come again - {string.Join(", ", GoesOn.SkipLast(1))} or {GoesOn[^1]} - and a pause step's answer ends the matter");
            }

            if (answer.Then is not null)
            {
                _problems.Add($"{where} answers 'pause' then {answer.Then}; then is what is answered once the counted answers are spent, and a pause step's answer is never counted");
            }
        }

        /// <summary>
        /// V31: <c>pushCheckpoints</c> pushes the checkpoint commits as they are made, so a workflow that says it and has
        /// no push step that is a checkpoint says something nothing would do.
        /// </summary>
        private void Checkpoints()
        {
            if (_definition.PushCheckpoints is true && !_entries.Any(entry => entry.Step is { Type: "push", Checkpoint: true }))
            {
                _problems.Add("the workflow sets pushCheckpoints, and none of its push steps is a checkpoint: the key would change nothing");
            }
        }

        /// <summary>
        /// V36: two handlers of one source that one ending could raise never both name a <c>then</c>: both are raised, and
        /// the run can go to one step only, so which it went to would be nobody's choice. Each handler is kept by the endings
        /// that raise it (<see cref="RaisedAt"/>), and one declared after it looks among those of its own endings alone: the
        /// work is the handlers, the codes they name and the pairs refused, never every handler held to every other.
        /// </summary>
        private void SharedEndings()
        {
            var redirecting = Work.Looked(_entries.Where(entry => entry.Step is { On: not null, Then: not null }).ToList());
            var raised = new Dictionary<(FlowScope.Placed? Scope, string Source, RaisedAt Ending, int Code), List<int>>();
            var pairs = new SortedSet<(int First, int Second)>();

            for (var at = 0; at < redirecting.Count; at++)
            {
                var on = redirecting[at].Step.On!;
                List<(RaisedAt Ending, int Code)> itsOwn = [], meets = [];

                if (BySuccess(on))
                {
                    itsOwn.Add((RaisedAt.Success, 0));
                    meets.Add((RaisedAt.Success, 0));
                }

                if (ByFailure(on))
                {
                    // One that names no codes is raised with every other a failure raises, and two that name codes by a code
                    // both name.
                    itsOwn.Add((RaisedAt.Failure, 0));

                    if (on.Codes.Count == 0)
                    {
                        itsOwn.Add((RaisedAt.EveryCode, 0));
                        meets.Add((RaisedAt.Failure, 0));
                    }
                    else
                    {
                        (RaisedAt, int)[] codes = [.. on.Codes.Distinct().Select(code => (RaisedAt.Code, code))];
                        itsOwn.AddRange(codes);
                        meets.AddRange([(RaisedAt.EveryCode, 0), .. codes]);
                    }
                }

                // A handler's source is a sibling, so two handlers of one source are declared beside each other (Beside).
                (FlowScope.Placed? Scope, string Source) source = (redirecting[at].Scope?.Same, on.Step);

                foreach (var (ending, code) in Work.Each(meets))
                {
                    foreach (var first in Work.Each(raised.GetValueOrDefault((source.Scope, source.Source, ending, code)) ?? []))
                    {
                        pairs.Add((first, at));
                    }
                }

                foreach (var (ending, code) in Work.Each(itsOwn))
                {
                    var key = (source.Scope, source.Source, ending, code);
                    (raised.TryGetValue(key, out var handlers) ? handlers : raised[key] = []).Add(at);
                }
            }

            foreach (var (first, second) in pairs)
            {
                var (one, other) = (redirecting[first], redirecting[second]);
                _problems.Add($"steps '{one.Path}' and '{other.Path}' are both raised when '{one.Step.On!.Step}' {SharedEnding(one.Step.On, other.Step.On!)}, and both name a then: the run can go to one step");
            }
        }

        /// <summary>An ending of a handler's source that raises it, as <see cref="SharedEndings"/> keeps the handler by it.</summary>
        private enum RaisedAt
        {
            /// <summary>The source succeeds.</summary>
            Success,

            /// <summary>The source fails, whatever codes the handler names.</summary>
            Failure,

            /// <summary>The source fails, and the handler names no codes: whatever it fails with raises it.</summary>
            EveryCode,

            /// <summary>The source fails with the one code beside it.</summary>
            Code,
        }

        /// <summary>Whether its source's success raises a handler: one that names no codes, where it answers to any end.</summary>
        private static bool BySuccess(FlowOn on) => on.Outcome == "success" || (on.Outcome == "end" && on.Codes.Count == 0);

        /// <summary>Whether its source's failure raises a handler, with the codes it names where it names any.</summary>
        private static bool ByFailure(FlowOn on) => on.Outcome is "failure" or "end";

        /// <summary>
        /// The ending of one source that raises both <paramref name="one"/> and <paramref name="other"/>, in words - that it
        /// succeeds, that it fails, or that it fails with the codes both answer to - or <see langword="null"/> where no
        /// ending raises both. A step that ended done ended with 0, so an <c>end</c> that names codes is raised by a failure
        /// with one of them alone.
        /// </summary>
        private static string? SharedEnding(FlowOn one, FlowOn other)
        {
            if (BySuccess(one) && BySuccess(other))
            {
                return "succeeds";
            }

            if (!ByFailure(one) || !ByFailure(other))
            {
                return null;
            }

            if (one.Codes.Count == 0 && other.Codes.Count == 0)
            {
                return "fails";
            }

            IReadOnlyList<int> shared = one.Codes.Count == 0 || other.Codes.Count == 0
                ? [.. one.Codes.Concat(other.Codes).Distinct()]
                : [.. one.Codes.Intersect(other.Codes)];

            return shared.Count == 0 ? null : $"fails with {ReportText.Listed(shared.Select(code => code.ToString(System.Globalization.CultureInfo.InvariantCulture)), "or")}";
        }

        /// <summary>
        /// V38's config half, for each agent the definition runs - a reasoning step, the advisor and the reporter:
        /// what a step names is resolved against the configuration's providers and tiers, so a model no provider
        /// lists, a tier nothing defines, an effort a model does not take and a client that does not reach the
        /// provider are all refused with the step that names them, when the definition is checked. What a step's
        /// agent definition names stands below its own: the step's model or tier wins over the definition's as one pick
        /// (<see cref="DssHarness.Core.Agents.AgentResolution.Picked"/>), its effort and client each on their own, and
        /// the definition's effort is read through after the step's. A step that goes on with another's work is checked
        /// as the step at the root of its chain (<see cref="ResumeChain.Root"/>), whose definition, tier, model and client
        /// it runs with.
        /// </summary>
        private void Agents()
        {
            if (_providers is not { } providers)
            {
                return;
            }

            foreach (var entry in _entries)
            {
                if (entry.Step.Type == "reason")
                {
                    var (root, definition) = WorksAs(entry);
                    AgentRules(providers, root.Tier, root.Model, entry.Step.Effort, entry.Step.EffortByModel, root.Client, definition, runBudget: true, new Said(() => $"workflow '{_definition.Name}' step '{entry.Path}'"));
                }
                else if (entry.Step.Type == "create-agent" && MadeFor(entry, providers) is null && DefaultTierProblem(providers) is { } problem)
                {
                    // The reason step an agent is made for says its model, and is checked as one; an agent no reason step
                    // says one for is made for the default tier's first, which must then be there.
                    _problems.Add(
                        $"workflow '{_definition.Name}' step '{entry.Path}' makes an agent no reason step works in, or runs the definition of, which is made for the first model of the default tier, and "
                        + problem + (providers.DefaultTier is null ? "; name the tier there" : string.Empty));
                }
            }

            foreach (var (advisor, where, workflow, _) in Advisors())
            {
                AgentRules(providers, advisor.Tier, advisor.Model, advisor.Effort, advisor.EffortByModel, advisor.Client, DefinitionOf(advisor.Agent, workflow), runBudget: true, where);
            }

            if (_definition.Reporter is { } reporter)
            {
                AgentRules(providers, reporter.Tier, reporter.Model, reporter.Effort, reporter.EffortByModel, reporter.Client, DefinitionOf(reporter.Agent), runBudget: false, Said.Of("reporter"));
            }
        }

        /// <summary>
        /// Every advisor a run may ask a recommendation of: the run's own, and the one each use that governs itself
        /// (<c>useParentLimits: false</c>) declares, which serves its steps' questions - each with how a refusal names
        /// it, the workflow whose directory holds its files (the run's own where null), and the use that declares it.
        /// </summary>
        private IEnumerable<(FlowAdvisor Advisor, Said Where, string? Workflow, Entry? Use)> Advisors()
        {
            if (_definition.Advisor is { } own)
            {
                yield return (own, Said.Of("advisor"), null, null);
            }

            foreach (var entry in _entries)
            {
                if (entry.Step.Use is { Own.Advisor: { } advisor } use)
                {
                    yield return (advisor, new Said(() => $"{Governing(entry, use)}: advisor"), use.Name, entry);
                }
            }
        }

        /// <summary>
        /// The agent definition <paramref name="agent"/> names, as its <c>agents/&lt;name&gt;.md</c> file reads it in the
        /// workflow <paramref name="workflow"/> names - the run's own, or the called workflow a step of which names it:
        /// read once wherever it is named, its file's problems said once. Null where no files are given, the file is not
        /// there or does not read - the service that reads files says a missing one, the parser's problems are said here.
        /// </summary>
        private AgentDefinition? DefinitionOf(string? agent, string? workflow = null)
        {
            if (agent is null || _files is null)
            {
                return null;
            }

            var key = (workflow ?? string.Empty, agent);

            if (_agents.TryGetValue(key, out var read))
            {
                return read;
            }

            if (_files($"agents/{agent}.md", workflow) is not { } text)
            {
                return _agents[key] = null;
            }

            // A file an earlier release kept drops what this build retired, and the check says nothing of it: the session
            // that goes on with the run says it (WorkflowCheck.Dropped).
            var (definition, problems) = AgentDefinitionParser.Parse(text, agent, _reading(workflow));

            foreach (var problem in problems)
            {
                _problems.Add($"agents/{agent}.md: {problem}");
            }

            // The body is the system prompt, sent as written: a skill's text is a step's prompt's to name, and nothing
            // fills a placeholder there. Said at the file's own line, past the frontmatter.
            if (definition is not null && Yaml.Frontmatter.Of(text) is { Body: { } body, BodyLine: var first })
            {
                var lines = body.Split('\n');

                for (var line = 0; line < lines.Length; line++)
                {
                    foreach (var named in WorkflowExpressions.TemplateReads(lines[line]).Where(named => named.Root == AgentSkills.Root))
                    {
                        _problems.Add($"agent '{agent}' names {{{named.Whole}}} in its body (line {first + line}): the body is the system prompt and is sent as written. Name the skill in a step's prompt");
                    }
                }
            }

            return _agents[key] = definition;
        }

        /// <summary>
        /// The run's own values after <c>run</c> that no agent writes: its name, how it stands, how many failed steps it passed
        /// over, and the filterFrom of its later work, which the engine says. Every other - its record of affected tests, the
        /// issues it owes, its texts - holds what its agents' work named.
        /// </summary>
        private static readonly IReadOnlyList<string> PersonsRunValues = ["name", .. WorkflowExpressions.RunStatuses, "passedOver", WorkflowExpressions.LaterFilterFrom];

        /// <summary>
        /// The inputs of each run step the definition declares that read what an agent produced, by the step's place
        /// (<see cref="WorkflowValidator.AgentMadeInputs"/>): every step read in one pass, in work linear in the definition
        /// however deep its steps sit - each use's input, each forEach's item and the nearest forEach of each place a
        /// read sits found once for them all (<see cref="Found"/>), the use around it and its inputs by name the tree's.
        /// </summary>
        internal IReadOnlyDictionary<FlowScope.Placed, IReadOnlyList<string>> AgentMadeInputs()
        {
            var made = new Dictionary<FlowScope.Placed, IReadOnlyList<string>>();

            foreach (var entry in _byPlace.Values)
            {
                if (entry.Step.Type == "run")
                {
                    // Filled where the step sits: a use around it fills its inputs, a forEach around it its item.
                    made[entry.Place!.Same] = [.. entry.Step.Inputs.Where(input => AgentMadeText(input.Value, entry, key: null)).Select(input => input.Key)];
                }
            }

            return made;
        }

        /// <summary>
        /// Where what each group the definition declares keeps holds what a value made from <c>run.affectedTests</c> yields,
        /// by the group's place (<see cref="WorkflowValidator.AffectedKept"/>): the inputs its use fills, each value a use
        /// fills an input with read once for them all (<see cref="AffectedFillPlace"/>); and its output, read as a read of it
        /// whole is (<see cref="AffectedWholePlace"/>) - in work linear in the definition.
        /// </summary>
        internal IReadOnlyDictionary<FlowScope.Placed, AffectedValues> AffectedKept()
        {
            var kept = new Dictionary<FlowScope.Placed, AffectedValues>();

            foreach (var entry in _byPlace.Values)
            {
                if (!entry.Step.IsGroup)
                {
                    continue;
                }

                var inputs = entry.Step.Use is { } use ? AffectedPlace.Of(use.Inputs.Select(input => (input.Name, AffectedFillPlace(entry, input)))) : null;
                var outputs = AffectedWholePlace(entry);

                if (inputs is not null || outputs is not null)
                {
                    kept[entry.Place!.Same] = new AffectedValues(inputs, outputs);
                }
            }

            return kept;
        }

        /// <summary>
        /// Whether a template reads what an agent may have produced: any of its placeholders, each read as the engine fills
        /// it - an expression whole (<see cref="FlowTemplate"/>) - reading such a name (<see cref="AgentMadeRead"/>). A
        /// placeholder never closed fills nothing.
        /// </summary>
        /// <param name="text">The template.</param>
        /// <param name="entry">The step whose key it is, where the read sits.</param>
        /// <param name="key">The key; none for a template the step fills as it runs (<see cref="ItemGroup"/>).</param>
        private bool AgentMadeText(string text, Entry entry, string? key)
            => FlowTemplate.Pieces(text).Any(piece => piece.Kind == FlowTemplate.PieceKind.Placeholder && AgentMadeExpression(piece.Name, entry, key));

        /// <summary>
        /// Whether any read of an expression yields what an agent may have produced (<see cref="AgentMadeRead"/>): what a use
        /// fills an input with and what a forEach's item is taken from, each found once, however many of them it is followed
        /// out through (<see cref="ReadsFound.AgentMade"/>).
        /// </summary>
        private bool AgentMadeExpression(string expression, Entry entry, string? key)
            => WorkflowExpressions.ReadsOf(expression).Any(read => AgentMadeRead(read, entry, key));

        /// <summary>
        /// Whether one read yields what an agent may have produced (<see cref="WorkflowValidator.AgentMadeInputs"/> says
        /// which reads do not), an input read as its use filled it - the use whose world the step reads in
        /// (<see cref="UseOf"/>) - and an item as its forEach yields it - the group the check's one reading of a work item
        /// names (<see cref="ItemGroup"/>) - each a step out from where it was read, so the reading ends, and each found once.
        /// </summary>
        /// <param name="read">The read.</param>
        /// <param name="entry">The step whose key it is, where the read sits.</param>
        /// <param name="key">The key; none for a template the step fills as it runs.</param>
        private bool AgentMadeRead(WorkflowExpressions.Read read, Entry entry, string? key)
        {
            // One step of the reading for each read where it is written: what it reaches is found once (ReadsFound).
            Work.Step();

            switch (read.Root)
            {
                // The person's params and the run's own counts; a member any(...) tests is its list's, read beside it, and
                // a function names nothing.
                case "param" or "index" or "iteration" or "visit" or "it" or "empty" or "any" or "union":
                    return false;

                case var fact when WorkflowExpressions.RunFacts.Contains(fact, StringComparer.Ordinal):
                    return false;

                // Read whole, the run's values hold its record of affected tests among them.
                case "run":
                    return read.Names is not [_, { } value, ..] || !PersonsRunValues.Contains(value, StringComparer.Ordinal);

                case "input":
                    {
                        // Past every use they are the run's own inputs, a person's; inside one, what its with filled them
                        // with - read whole, every one of them.
                        if (UseOf(entry, FlowScope.OwnKey.Of(key)) is not { Step.Use: { } use } boundary)
                        {
                            return false;
                        }

                        return read.Names is [_, { } named, ..]
                            ? boundary.Place!.Input(named) is { } input && AgentMadeFill(boundary, input)
                            : use.Inputs.Any(input => AgentMadeFill(boundary, input));
                    }

                case "item":
                    {
                        // The work item of the group the key reads it of: what its list yields, read as the group's own
                        // forEach - unless a plan update may hand the work-item group the planner's own item in the place of
                        // one. A read that names none, which the check refuses, is taken for an agent's.
                        if (ItemGroup(entry, key).Group is not { } group || group == Found.WorkItems)
                        {
                            return true;
                        }

                        return Found.AgentMade.Of(
                            new(PlaceKind.Item, group.Place!.Same, string.Empty),
                            () => AgentMadeExpression(group.Step.ForEach!, group, "forEach"));
                    }

                default:
                    return true;
            }
        }

        /// <summary>
        /// Whether the value <paramref name="use"/> fills <paramref name="input"/> with - its with value, or the input's
        /// default - may be what an agent produced: read where the use sits, as the run reads it when the use opens, a
        /// template's reads and an expression's; a file or a step of the used workflow's directory is the person's own.
        /// </summary>
        private bool AgentMadeFill(Entry use, FlowInput input)
            => Found.AgentMade.Of(new(PlaceKind.Fill, use.Place!.Same, input.Name), () =>
            {
                // One step of the reading for each value a use fills an input with.
                Work.Step();

                var given = use.Step.With.TryGetValue(input.Name, out var with) ? with : input.Default;
                var key = FlowScope.OwnKey.Fill(input.Name, given: with is not null);

                // The use's own scope binds the item its with reads, and the inputs it reads are those of a use around it.
                return given is not null && input.Kind switch
                {
                    FlowInput.TextKind => AgentMadeText(given, use, key),
                    FlowInput.FileKind or FlowInput.StepKind => false,
                    _ => AgentMadeExpression(given, use, key),
                };
            });

        /// <summary>
        /// What this check's readings that follow a read to what fills it have found (<see cref="ReadsFound"/>): one for the
        /// check, made the first time a reading asks, so a use's input followed for one step is never followed again for
        /// another, whichever reading asked first.
        /// </summary>
        private ReadsFound Found => _found ??= new ReadsFound(WorkItemGroup);

        /// <summary>
        /// Which read of its filter <paramref name="entry"/>, a test step, reads <c>run.affectedTests</c> by, or none
        /// (<see cref="AffectedReadAt"/>): its expression read where the step sits, a use around it filling the inputs it
        /// reads, and a use before it declaring the outputs it reads.
        /// </summary>
        /// <param name="entry">The step.</param>
        private AffectedFrom? ReadsAffectedTests(Entry entry)
            => entry.Step.Filter?.Expression is { } filter ? AffectedReadAt(filter, entry, "filter") : null;

        /// <summary>
        /// Where a read of <c>run.affectedTests</c> reached it (<see cref="AffectedRead"/>), as a refusal names it: the use,
        /// its path made only where the refusal says it, and the input it fills with what reads it, or the output it declares
        /// from what reads it.
        /// </summary>
        /// <param name="Use">The use's entry.</param>
        /// <param name="Name">The input's or the output's name.</param>
        /// <param name="Output">Whether it is an output the use declares, which a read after the use makes; else an input it fills, read inside it.</param>
        private sealed record AffectedVia(Entry Use, string Name, bool Output);

        /// <summary>
        /// One read that reads <c>run.affectedTests</c> (<see cref="AffectedReadAt"/>), by what it reads it of: an input of the use
        /// around it, or what a read of a step reaches; neither, where it reads it itself.
        /// </summary>
        /// <param name="Input">The input a use fills with it.</param>
        /// <param name="Reach">What the read of a step reaches that holds it.</param>
        private readonly record struct AffectedFrom(AffectedVia? Input, StepReach? Reach);

        /// <summary>
        /// How a refusal says the input or the output of a use that a read of <c>run.affectedTests</c> reached it through
        /// (<see cref="AffectedReadAt"/>): the one wording of each; empty for a read of it itself.
        /// </summary>
        private string Through(AffectedFrom from)
            => (from.Reach is { } reach ? Reaches(reach) : from.Input) switch
            {
                { Output: true } via => $" through the output '{via.Name}' the use '{via.Use.Path}' declares from it",
                { } via => $" through the input '{via.Name}' its use '{via.Use.Path}' fills with it",
                null => string.Empty,
            };

        /// <summary>
        /// The output through which <paramref name="reach"/>, which holds what reads <c>run.affectedTests</c>
        /// (<see cref="AffectedHeld"/>), reaches it: the output itself, where a use declares it; else that of the first member the
        /// group holds that does, in the order it holds them, and so on inward - so it depends on the definition alone, never on
        /// what was asked first. Gone down in a loop, and kept for each group passed: however many refusals say it, each group's
        /// members are gone through once.
        /// </summary>
        private AffectedVia Reaches(StepReach reach)
        {
            var passed = new List<PlaceAsked>();
            AffectedVia via;

            while (true)
            {
                // One step for each place gone inward.
                Work.Step();

                if (reach.Kind is Reached.Declared)
                {
                    via = new AffectedVia(reach.Step, reach.Output!.Name, Output: true);
                    break;
                }

                var asked = ReachAsked(reach);

                if (Found.Reached.TryGetValue(asked, out var known))
                {
                    via = known;
                    break;
                }

                passed.Add(asked);
                reach = Work.Each(ReachMembers(reach)).First(AffectedHeld);
            }

            foreach (var asked in passed)
            {
                Found.Reached[asked] = via;
            }

            return via;
        }

        /// <summary>What <paramref name="reach"/>, a list a group gathers or its output read whole, is kept by.</summary>
        private static PlaceAsked ReachAsked(StepReach reach)
            => reach.Kind is Reached.Gathered
                ? new(PlaceKind.Gathered, reach.Step.Place!.Same, reach.Name!)
                : new(PlaceKind.Whole, reach.Step.Place!.Same, string.Empty);

        /// <summary>
        /// What each member of a group holds of <paramref name="reach"/>, a list it gathers - the output of each member that holds
        /// one of the name (<see cref="HoldersOf"/>), read by it as the run gathers it and the typing reads it (<see cref="Held"/>),
        /// never one of the engine's facts of it - or its output read whole, each name it reaches: each output it declares, then
        /// each list it gathers (<see cref="OutputNames"/>).
        /// </summary>
        private IEnumerable<StepReach> ReachMembers(StepReach reach)
            => reach.Kind is Reached.Gathered
                ? HoldersOf(reach.Step)[reach.Name!].Select(member => Held(member, [new FlowExpression.Segment(reach.Name!, null)], string.Empty))
                : OutputNames(reach.Step).Select(name => Held(reach.Step, [new FlowExpression.Segment(name, null)], string.Empty));

        /// <summary>Whether <paramref name="expression"/> reads <c>run.affectedTests</c>, as <see cref="AffectedReadAt"/> says.</summary>
        private bool AffectedRead(string expression, Entry entry, string key) => AffectedReadAt(expression, entry, key) is not null;

        /// <summary>
        /// Which read of <paramref name="expression"/>, read where <paramref name="entry"/> sits - or from the group's own place
        /// where <paramref name="key"/> says so (<see cref="ScopeOf"/>) - first reads <c>run.affectedTests</c>, or none: a read of it; a read of an input of the
        /// nearest use around it - each input a read of the inputs whole reaches - that the use fills with what reads it
        /// (<see cref="AffectedFill"/>); or a read of a step (<see cref="StepRead"/>) whose reach (<see cref="Reach"/>) holds
        /// what reads it (<see cref="AffectedHeld"/>). An expression the grammar does not spell reads nothing here: its
        /// own check refuses it. A work item is not followed to the forEach that gives it: a forEach that reads it is refused
        /// for itself. What each use fills or declares is found once, however many of them it is followed through
        /// (<see cref="ReadsFound.Affected"/>).
        /// </summary>
        /// <param name="expression">The expression.</param>
        /// <param name="entry">The step whose key it is; a use's own, for what it fills an input with; the place after every step of a use (<see cref="AfterItsSteps"/>), for an output's from.</param>
        /// <param name="key">The key the expression is, which says where its names are found.</param>
        private AffectedFrom? AffectedReadAt(string expression, Entry entry, string key)
        {
            var own = FlowScope.OwnKey.Of(key);

            if (FlowExpression.GrammarProblem(expression) is not null)
            {
                return null;
            }

            foreach (var read in FlowExpression.Parse(expression).Reads())
            {
                // One step of the reading for each read where it is written: what it reaches is found once (Found).
                Work.Step();

                if (read.Names is ["run", WorkflowExpressions.AffectedTests, ..])
                {
                    return new AffectedFrom(null, null);
                }

                // Past every use the inputs are the run's own, a person's; inside one, what its with filled them with.
                if (read.Root == "input")
                {
                    // An input by its name: `input` alone names none, which the check refuses (CheckRead), so no checked
                    // definition reads it.
                    if (read.Names is [_, { } named, ..] && UseOf(entry, own) is { } boundary
                        && boundary.Place!.Input(named) is { } filled
                        && AffectedFill(boundary, filled))
                    {
                        return new AffectedFrom(new AffectedVia(boundary, filled.Name, Output: false), null);
                    }

                    continue;
                }

                // A step's output, read as the typing reads which step it is and what it reaches: what a use declares, or
                // a block gathers.
                if (StepRead(entry, read.Root, [.. read.Names.Skip(1).Select(name => new FlowExpression.Segment(name, null))], own) is { } step
                    && Reach(read.Root, step.Step, step.Left, step.Written) is var reach
                    && AffectedHeld(reach))
                {
                    return new AffectedFrom(null, reach);
                }
            }

            return null;
        }

        /// <summary>
        /// Whether what a read of a step reaches (<paramref name="reach"/>, <see cref="Reach"/>) reaches <c>run.affectedTests</c>:
        /// an output a use declares where its from reads it (<see cref="AffectedOutput"/>); a list a group gathers where a
        /// member's output holds one that reads it, and a group's output read whole where any name it reaches does, each output
        /// it declares, then each list it gathers (<see cref="OutputNames"/>, <see cref="ReachMembers"/>): each found once for
        /// the group however many reads reach it. One of the engine's facts of a step, a step's own output and what holds nothing read none.
        /// </summary>
        /// <param name="reach">What the read reaches.</param>
        private bool AffectedHeld(StepReach reach)
            => reach.Kind switch
            {
                Reached.Declared => AffectedOutput(reach.Step, reach.Output!),

                // Found once for each group's output read whole, and for each list it gathers; one step for each member read.
                Reached.Gathered or Reached.Whole => Found.Affected.Of(ReachAsked(reach), () => Work.Each(ReachMembers(reach)).Any(AffectedHeld)),
                _ => false,
            };

        /// <summary>
        /// Whether the output <paramref name="output"/> <paramref name="use"/> declares reads <c>run.affectedTests</c>: its
        /// from, read within the use once every step of it may have run, as the run reads it when the use ends. Found once for
        /// each use's output, however many reads reach it.
        /// </summary>
        private bool AffectedOutput(Entry use, WorkflowOutput output)
            => Found.Affected.Of(new(PlaceKind.Output, use.Place!.Same, output.Name), () =>
                !string.IsNullOrWhiteSpace(output.From) && AffectedRead(output.From, AfterItsSteps(use), FlowScope.OwnKey.Output(output.Name)));

        /// <summary>
        /// Whether the value <paramref name="use"/> fills <paramref name="input"/> with - its with value, or the input's
        /// default - reads <c>run.affectedTests</c>: read where the use sits, as the run reads it when the use opens, an
        /// expression's reads and each placeholder of a template's, an expression whole; a file or a step of the used
        /// workflow's directory reads none. Found once for each use's input, however many reads reach it.
        /// </summary>
        private bool AffectedFill(Entry use, FlowInput input)
            => Found.Affected.Of(new(PlaceKind.Fill, use.Place!.Same, input.Name), () =>
            {
                // One step of the reading for each value a use fills an input with.
                Work.Step();

                var given = use.Step.With.TryGetValue(input.Name, out var with) ? with : input.Default;
                var key = FlowScope.OwnKey.Fill(input.Name, given: with is not null);

                // The inputs its with reads are those of a use around it, and the steps it reads found from the use's own
                // place, as the run reads them in the scope the use opens.
                var reads = given is not null && input.Kind switch
                {
                    FlowInput.TextKind => FlowTemplate.Pieces(given).Any(piece => piece.Kind == FlowTemplate.PieceKind.Placeholder && AffectedRead(piece.Name, use, key)),
                    FlowInput.FileKind or FlowInput.StepKind => false,
                    _ => AffectedRead(given, use, key),
                };

                return reads;
            });

        /// <summary>
        /// Where, in what <paramref name="expression"/> yields read where <paramref name="entry"/> sits - or from within the
        /// group's own place where <paramref name="key"/> says so (<see cref="ScopeOf"/>) - what a value made from <c>run.affectedTests</c> yields
        /// sits (<see cref="AffectedPlace"/>): the one reading of it, which the resume of a run a release from 0.6.21 to 0.7.2 began reads
        /// that release's values by (<see cref="AffectedKept"/>). Only what the expression yields is read: a path
        /// (<see cref="AffectedPathPlace"/>), each term of a <c>??</c>, and each item of each list a <c>union</c> joins, a
        /// list whose items hold what theirs do; a condition, a comparison, an <c>empty</c> and an <c>any</c> yield a
        /// boolean, a literal and a placeholder no value made from it, which <see cref="AffectedRead"/> still reads for what
        /// may decide what runs. The tree is gone down on a stack of this walk's own, a step for each node.
        /// </summary>
        /// <param name="expression">The expression.</param>
        /// <param name="entry">The step whose key it is; a use's own, for what it fills an input with; the place after every step of a use (<see cref="AfterItsSteps"/>), for an output's from.</param>
        /// <param name="key">The key the expression is, which says where its names are found.</param>
        private AffectedPlace? AffectedYieldPlace(string expression, Entry entry, string key)
        {
            var own = FlowScope.OwnKey.Of(key);

            if (FlowExpression.GrammarProblem(expression) is not null)
            {
                return null;
            }

            var whole = new List<AffectedPlace?>();
            var items = new List<AffectedPlace?>();
            var pending = new Stack<(FlowExpression Node, bool Listed)>();
            pending.Push((FlowExpression.Parse(expression), false));

            while (pending.TryPop(out var at))
            {
                // One step of the reading for each node of what the expression yields.
                Work.Step();

                switch (at.Node)
                {
                    case FlowExpression.Coalesce coalesce:
                        foreach (var term in coalesce.Terms)
                        {
                            pending.Push((term, at.Listed));
                        }

                        break;

                    // What union yields is a list of every item of each list it joins, however deep unions nest.
                    case FlowExpression.Union union:
                        foreach (var list in union.Lists)
                        {
                            pending.Push((list, true));
                        }

                        break;

                    case FlowExpression.Path path when AffectedPathPlace(path, entry, own) is { } place:
                        (at.Listed ? items : whole).Add(at.Listed ? place.Items : place);
                        break;
                }
            }

            return AffectedPlace.Together([.. whole, AffectedPlace.ListOf(AffectedPlace.Together(items))]);
        }

        /// <summary>
        /// Where, in what <paramref name="path"/> yields, what a value made from <c>run.affectedTests</c> yields sits: the
        /// list itself, walked by what follows it; an input of the nearest use around it - the inputs whole, each by its
        /// name - by what the use fills it with (<see cref="AffectedFillPlace"/>); a step's output by what it reaches
        /// (<see cref="Reach"/>, <see cref="AffectedHeldPlace"/>), walked by what follows that. One of the run's other names,
        /// a work item - a forEach that reads the record is refused for itself - and what no step holds yield none.
        /// </summary>
        private AffectedPlace? AffectedPathPlace(FlowExpression.Path path, Entry entry, FlowScope.OwnKey? own)
        {
            switch (path.Root)
            {
                case "run":
                    return path.Steps is [{ Key: WorkflowExpressions.AffectedTests }, ..] ? AffectedPlace.Walked(AffectedPlace.AffectedTests, path.Steps.Skip(1)) : null;

                // Past every use the inputs are the run's own, a person's; inside one, what its with filled them with.
                case "input":
                    // An input by its name: `input` alone names none, which the check refuses (CheckRead), so no checked
                    // definition reads it.
                    return path.Steps is [{ Key: { } named }, ..] && UseOf(entry, own) is { } boundary && boundary.Place!.Input(named) is { } input
                        ? AffectedPlace.Walked(AffectedFillPlace(boundary, input), path.Steps.Skip(1))
                        : null;

                default:
                    if (StepRead(entry, path.Root, path.Steps, own) is not { } step)
                    {
                        return null;
                    }

                    var reach = Reach(path.Root, step.Step, step.Left, step.Written);
                    return AffectedPlace.Walked(AffectedHeldPlace(reach), reach.Rest);
            }
        }

        /// <summary>
        /// Where, in what a read of a step reaches (<paramref name="reach"/>, <see cref="Reach"/>), what a value made from
        /// <c>run.affectedTests</c> yields sits, before the segments after it: an output a use declares by its from
        /// (<see cref="AffectedOutputPlace"/>), a list a group gathers by its members' (<see cref="AffectedGatheredPlace"/>),
        /// a group's output read whole by each name it reaches - each output it declares, then each list it gathers
        /// (<see cref="AffectedWholePlace"/>). One of the engine's facts of a step, a step's own output and what holds nothing
        /// hold none.
        /// </summary>
        private AffectedPlace? AffectedHeldPlace(StepReach reach)
            => reach.Kind switch
            {
                Reached.Declared => AffectedOutputPlace(reach.Step, reach.Output!),
                Reached.Gathered => AffectedGatheredPlace(reach.Step, reach.Name!),
                Reached.Whole => AffectedWholePlace(reach.Step),
                _ => null,
            };

        /// <summary>
        /// Where <paramref name="group"/>'s output read whole holds what a value made from <c>run.affectedTests</c> yields:
        /// each name it reaches - each output it declares, then each list it gathers (<see cref="OutputNames"/>) - read as a
        /// read of that name is (<see cref="Held"/>). Found once for each group, however many reads of it whole reach it.
        /// </summary>
        private AffectedPlace? AffectedWholePlace(Entry group)
            => Found.Places.Of(new(PlaceKind.Whole, group.Place!.Same, string.Empty), () => AffectedPlace.Of(OutputNames(group).Select(name =>
            {
                var held = Held(group, [new FlowExpression.Segment(name, null)], string.Empty);
                return (name, AffectedPlace.Walked(AffectedHeldPlace(held), held.Rest));
            })));

        /// <summary>
        /// Where what the output <paramref name="output"/> <paramref name="use"/> declares holds what a value made from
        /// <c>run.affectedTests</c> yields: in what its from yields, read within the use once every step of it may have run,
        /// as the run reads it when the use ends. Found once for each use's output.
        /// </summary>
        private AffectedPlace? AffectedOutputPlace(Entry use, WorkflowOutput output)
            => Found.Places.Of(new(PlaceKind.Output, use.Place!.Same, output.Name), () => string.IsNullOrWhiteSpace(output.From) ? null : AffectedYieldPlace(output.From, AfterItsSteps(use), FlowScope.OwnKey.Output(output.Name)));

        /// <summary>
        /// Where the list <paramref name="group"/> gathers under <paramref name="name"/> holds what a value made from
        /// <c>run.affectedTests</c> yields: in each item, as each item of each member's list of that name holds it, as the
        /// run gathers each member's list item by item (<c>Gather</c>) and the typing reads it (<see cref="Held"/>): the
        /// members' that hold one of the name (<see cref="HoldersOf"/>). Found once for each group's name.
        /// </summary>
        private AffectedPlace? AffectedGatheredPlace(Entry group, string name)
            => Found.Places.Of(new(PlaceKind.Gathered, group.Place!.Same, name), () =>
            {
                IReadOnlyList<FlowExpression.Segment> under = [new FlowExpression.Segment(name, null)];

                return AffectedPlace.ListOf(AffectedPlace.Together(HoldersOf(group)[name].Select(member =>
                {
                    var held = Held(member, under, string.Empty);
                    return AffectedPlace.Walked(AffectedHeldPlace(held), held.Rest)?.Items;
                })));
            });

        /// <summary>
        /// Where what <paramref name="use"/> fills <paramref name="input"/> with - its with value, or the input's default -
        /// holds what a value made from <c>run.affectedTests</c> yields, read where the use sits as the run reads it when the
        /// use opens: a value input's expression by what it yields (<see cref="AffectedYieldPlace"/>); a text, a file and a
        /// step of the used workflow's directory are none of it. Found once for each use's input.
        /// </summary>
        private AffectedPlace? AffectedFillPlace(Entry use, FlowInput input)
            => Found.Places.Of(new(PlaceKind.Fill, use.Place!.Same, input.Name), () =>
                (use.Step.With.TryGetValue(input.Name, out var with) ? with : input.Default) is { } given
                    && input.Kind is not (FlowInput.TextKind or FlowInput.FileKind or FlowInput.StepKind)
                    ? AffectedYieldPlace(given, use, FlowScope.OwnKey.Fill(input.Name, given: with is not null))
                    : null);

        /// <summary>What a value a reading follows a read to is of (<see cref="PlaceAsked"/>).</summary>
        private enum PlaceKind
        {
            /// <summary>What a use fills an input with.</summary>
            Fill,

            /// <summary>An output a use declares.</summary>
            Output,

            /// <summary>A list a group gathers.</summary>
            Gathered,

            /// <summary>A group's output read whole.</summary>
            Whole,

            /// <summary>The work item a group's forEach gives.</summary>
            Item,
        }

        /// <summary>A value a reading follows a read to, found once however many reads reach it (<see cref="ReadsFound"/>).</summary>
        /// <param name="Kind">What it is of.</param>
        /// <param name="At">The use's or the group's place.</param>
        /// <param name="Name">The input's, the output's or the list's name; empty for an output read whole and an item.</param>
        private readonly record struct PlaceAsked(PlaceKind Kind, FlowScope.Placed At, string Name);

        /// <summary>
        /// What one check's readings that follow a read to what fills it found - who gives a run step's inputs
        /// (<see cref="AgentMadeInputs"/>) and whether an expression reads the run's record of affected tests
        /// (<see cref="AffectedRead"/>) - kept so each is found once however many reads reach it: what each forEach's item,
        /// each use's input and output, each group's gathered list and each group's output read whole was found to be, by its
        /// place; the nearest forEach, repeat, handler and recovery (<see cref="InRecovery"/>) of each place a read or a rule
        /// sits, each found by one walk out from it that ends where one was found before; and the params and outputs each used
        /// workflow declares, and the lists each group gathers, by name. The use around a step and what it fills, the tree holds
        /// (<see cref="UseOf"/>). However many uses and groups a read is followed through, what it reaches is found from the
        /// innermost out, with no call inside a call (<see cref="AskedOnce{TKey, TAnswer}"/>); and where uses in a loop are given
        /// what one another held the iteration before, what any of them holds reaches each, whichever was asked first: each is
        /// read twice, however many they are (<see cref="IAskedRing{TAnswer}"/>).
        /// </summary>
        /// <param name="workItems">
        /// Finds the group a plan update may hand the planner's own item (<see cref="WorkItemGroup"/>), or none: asked the first
        /// time a reading needs it, once every step and recovery is placed - never when a step's use is first found, which a
        /// placing of the recoveries may ask.
        /// </param>
        private sealed class ReadsFound(Func<Entry?> workItems)
        {
            private readonly Dictionary<Entry, Entry?> _forEaches = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<Entry, Entry?> _recoveries = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<Entry, Entry?> _repeats = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<Entry, Entry?> _handlers = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<Entry, ILookup<string, FlowParam>> _params = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<Entry, ILookup<string, WorkflowOutput>> _outputs = new(ReferenceEqualityComparer.Instance);
            private readonly Lazy<Entry?> _workItems = new(workItems, LazyThreadSafetyMode.None);

            /// <summary>The group a plan update may hand the planner's own item, or <see langword="null"/>.</summary>
            public Entry? WorkItems => _workItems.Value;

            /// <summary>Whether what each use fills each of its inputs with, and each forEach's item, may be what an agent produced.</summary>
            public AskedOnce<PlaceAsked, bool> AgentMade { get; } = new(false, static () => new AnyHolds());

            /// <summary>
            /// Whether what each use fills each of its inputs with, each output a use declares, each list a group gathers and each
            /// group's output read whole reads <c>run.affectedTests</c>.
            /// </summary>
            public AskedOnce<PlaceAsked, bool> Affected { get; } = new(false, static () => new AnyHolds());

            /// <summary>
            /// Through which use's output each group's output read whole, and each list a group gathers, reaches
            /// <c>run.affectedTests</c>: found where a refusal first says it (<see cref="Reaches(StepReach)"/>).
            /// </summary>
            public Dictionary<PlaceAsked, AffectedVia> Reached { get; } = [];

            /// <summary>
            /// Where what each use fills each of its inputs with, each output a use declares, each list a group gathers and each
            /// group's output read whole holds what a value made from <c>run.affectedTests</c> yields.
            /// </summary>
            public AskedOnce<PlaceAsked, AffectedPlace?> Places { get; } = new(null, AffectedPlace.Ring);

            /// <summary>The nearest of <paramref name="entry"/> and the groups around it that is a forEach, or <see langword="null"/>.</summary>
            /// <param name="entry">Where the read sits, or <see langword="null"/> from the flow's top level.</param>
            public Entry? NearestForEach(Entry? entry) => Nearest(entry, scope => scope.Step.ForEach is not null, _forEaches);

            /// <summary>
            /// The nearest of <paramref name="entry"/> and the places around it whose path is a recovery's - the flow's, or a
            /// used workflow's - or <see langword="null"/>: asked from a step's group, the recovery the step is in, as its path
            /// says it - a step inside a group named as the recovery beside it, refused for its name, among them.
            /// </summary>
            /// <param name="entry">Where the step sits, or <see langword="null"/> from the flow's top level.</param>
            public Entry? NearestRecovery(Entry? entry) => Nearest(entry, scope => scope.Place is { Same.AtRecovery: true }, _recoveries);

            /// <summary>The nearest of <paramref name="entry"/> and the groups around it that repeats, or <see langword="null"/>.</summary>
            /// <param name="entry">Where the read sits, or <see langword="null"/> from the flow's top level.</param>
            public Entry? NearestRepeat(Entry? entry) => Nearest(entry, scope => scope.Step.Repeat is not null, _repeats);

            /// <summary>The nearest of <paramref name="entry"/> and the groups around it that is a handler (<c>on</c>), or <see langword="null"/>.</summary>
            /// <param name="entry">Where the read sits, or <see langword="null"/> from the flow's top level.</param>
            public Entry? NearestHandler(Entry? entry) => Nearest(entry, scope => scope.Step.On is not null, _handlers);

            /// <summary>The params of the workflow <paramref name="boundary"/> uses, by name: read once for the use.</summary>
            /// <param name="boundary">The use.</param>
            /// <param name="use">What it uses.</param>
            public ILookup<string, FlowParam> ParamsOf(Entry boundary, FlowUse use) => ByName(_params, boundary, use.Params, param => param.Name);

            /// <summary>The outputs the workflow <paramref name="boundary"/> uses declares, by name: read once for the use.</summary>
            /// <param name="boundary">The use.</param>
            /// <param name="use">What it uses.</param>
            public ILookup<string, WorkflowOutput> OutputsOf(Entry boundary, FlowUse use) => ByName(_outputs, boundary, use.Outputs, output => output.Name);

            /// <summary>The names of the lists <paramref name="group"/> gathers: its place's own set (<see cref="FlowScope.Placed.Gathers"/>), made once as the tree is placed; none for a read that is no step's, which has no place and gathers nothing.</summary>
            /// <param name="group">The group.</param>
            public IReadOnlySet<string> GatheredBy(Entry group) => group.Place?.Gathers ?? FlowScope.Placed.NothingGathered;

            /// <summary>The members of each group that hold a list it gathers, by the list's name (<see cref="HoldersOf"/>), by the group.</summary>
            public Dictionary<Entry, ILookup<string, Entry>> Holders { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>What the steps of each group hold by their own outputs of the lists it gathers (<see cref="OwnHeld"/>), by the group.</summary>
            public Dictionary<Entry, (ILookup<string, JsonSchemaSubset.Reading> Named, bool Any)> OwnHeld { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>What <paramref name="holder"/> declares, <paramref name="declared"/>, by name: read the first time one is looked for and kept in <paramref name="kept"/>.</summary>
            private static ILookup<string, T> ByName<T>(Dictionary<Entry, ILookup<string, T>> kept, Entry holder, IReadOnlyList<T> declared, Func<T, string> name)
            {
                if (!kept.TryGetValue(holder, out var byName))
                {
                    byName = kept[holder] = Work.Each(declared).ToLookup(name, StringComparer.Ordinal);
                }

                return byName;
            }

            /// <summary>
            /// The nearest of <paramref name="entry"/> and the groups around it that <paramref name="holds"/> says, walking out
            /// until one is found or one walked before is met, every place walked kept with what was found for it in
            /// <paramref name="found"/> - one for each thing asked of what is around a step.
            /// </summary>
            public static Entry? Nearest(Entry? entry, Func<Entry, bool> holds, Dictionary<Entry, Entry?> found)
            {
                var walked = new List<Entry>();
                Entry? nearest = null;

                for (var scope = entry; scope is not null; scope = scope.Parent)
                {
                    Work.Step();

                    if (found.TryGetValue(scope, out nearest))
                    {
                        break;
                    }

                    walked.Add(scope);

                    if (holds(scope))
                    {
                        nearest = scope;
                        break;
                    }
                }

                foreach (var each in walked)
                {
                    found[each] = nearest;
                }

                return nearest;
            }
        }

        /// <summary>
        /// The model each create-agent step makes its agent for, and each reason step that names no agent its own read-only
        /// one, where one resolves (<see cref="WorkflowValidator.AgentModels"/>): kept by the step's place, so no step's path
        /// is made to keep it or to ask it.
        /// </summary>
        internal IReadOnlyDictionary<FlowScope.Placed, string> AgentModels()
        {
            var models = new Dictionary<FlowScope.Placed, string>();

            if (_providers is not { } providers)
            {
                return models;
            }

            foreach (var entry in _entries.Where(entry => entry.Step.Type == "create-agent"))
            {
                (string? Tier, string? Model) picked = MadeFor(entry, providers) is { } reasonStep && WorksAs(reasonStep) is var (root, definition)
                    ? DssHarness.Core.Agents.AgentResolution.Picked(root.Tier, root.Model, definition)
                    : (null, null);

                if (providers.ModelsFor(picked.Tier, picked.Model) is [var first, ..])
                {
                    models[entry.Place!.Same] = first.Model.Code;
                }
            }

            // A reason step that makes an agent of its own - one that reads and begins work of its own - is given the
            // engine's own read-only one, made for the model the step itself resolves to. A create-agent's own entry
            // is above; this is the reason steps' alone.
            foreach (var entry in _entries.Where(entry => entry.Step.Type == "reason" && WorkflowStepTypes.MakesAgent(entry.Step) && entry.Step.In is null))
            {
                var (root, definition) = WorksAs(entry);
                var picked = DssHarness.Core.Agents.AgentResolution.Picked(root.Tier, root.Model, definition);

                if (providers.ModelsFor(picked.Tier, picked.Model) is [var own, ..])
                {
                    models[entry.Place!.Same] = own.Model.Code;
                }
            }

            return models;
        }

        /// <summary>
        /// The reason step whose model the agent the create-agent step <paramref name="create"/> makes is made for: the first,
        /// in the order declared, that works in it; where none does and the default tier gives no model, the first of its
        /// workflow that names the definition it is made with, so a workflow that names a tier on each of its reason steps
        /// asks nothing more of a configuration. Null where the default tier's model is the agent's, or none is.
        /// </summary>
        private Entry? MadeFor(Entry create, DssHarness.Core.Agents.AgentProviders providers)
        {
            var (workingIn, naming) = _madeFor ??= ReasonStepsMadeFor();

            return workingIn.GetValueOrDefault(create)
                ?? (DefaultTierProblem(providers) is null || create.Step.Agent is not { } agent
                    ? null
                    : naming.GetValueOrDefault((agent, create.Step.WorkflowOf)));
        }

        /// <summary>
        /// The first reason step, in the order declared, that works in each create-agent step, and the first of each
        /// workflow that names each agent definition (<see cref="MadeFor"/>): found in one walk of the steps for every
        /// create-agent step that asks.
        /// </summary>
        private (Dictionary<Entry, Entry> WorkingIn, Dictionary<(string Agent, string? WorkflowOf), Entry> Naming) ReasonStepsMadeFor()
        {
            var workingIn = new Dictionary<Entry, Entry>();
            var naming = new Dictionary<(string Agent, string? WorkflowOf), Entry>();

            foreach (var entry in _entries)
            {
                if (entry.Step.Type != "reason")
                {
                    continue;
                }

                if (entry.Step.In is { } name && Scope(entry, name) is { } worksIn)
                {
                    workingIn.TryAdd(worksIn, entry);
                }

                if (entry.Step.Agent is { } agent)
                {
                    naming.TryAdd((agent, entry.Step.WorkflowOf), entry);
                }
            }

            return (workingIn, naming);
        }

        /// <summary>
        /// What a reason step works as, as its run resolves it: the step at the root of its chain of resumes
        /// (<see cref="ResumeChain.Root"/>) - itself where it begins its own work - whose tier, model and client it runs
        /// on, and the agent definition that step names, which it works by. A step that goes on with another's work
        /// names none of these itself; its effort stays its own.
        /// </summary>
        private (WorkflowStep Root, AgentDefinition? Definition) WorksAs(Entry reason)
        {
            var root = ResumeChain.RootOf(_tree, reason.Place!);

            return (root, DefinitionOf(root.Agent, root.WorkflowOf));
        }

        /// <summary>
        /// Why the configuration's default tier gives no model, as a refusal ends: it names none, or one tierConfig does
        /// not define; null where it gives one.
        /// </summary>
        private static string? DefaultTierProblem(DssHarness.Core.Agents.AgentProviders providers)
            => providers.DefaultTier is not { } tier
                ? "the configuration names no defaults.agentTier"
                : providers.ModelsOf(tier).Count == 0
                    ? $"defaults.agentTier names '{tier}', which tierConfig does not define. Defined: {string.Join(", ", providers.Tiers.OrderBy(name => name, StringComparer.Ordinal))}"
                    : null;

        /// <summary>
        /// Each reason step a run of the definition can start, in the order declared: one of a used workflow whose gate its
        /// use closes (<see cref="HeldOffByItsUse"/>) never starts, so it runs on no model and reads no key - what each
        /// step runs at, the keys the steps would read and the models priced count it nowhere. Its own rules hold it still,
        /// for the file is the same wherever a use opens the gate.
        /// </summary>
        private IEnumerable<Entry> ReasonStepsThatStart()
            => _entries.Where(entry => entry.Step.Type == "reason" && !HeldOffByItsUse(entry));

        /// <summary>
        /// One line for each agent of the definition that names a model, a tier or an effort: each model it may run on
        /// and the level it resolves to, so a person reads what every step will run at.
        /// </summary>
        internal IReadOnlyList<string> Levels()
        {
            if (_providers is not { } providers)
            {
                return [];
            }

            var lines = new List<string>();

            foreach (var entry in ReasonStepsThatStart())
            {
                var (root, definition) = WorksAs(entry);
                AddLevels($"step '{entry.Path}'", root.Tier, root.Model, entry.Step.Effort, entry.Step.EffortByModel, definition, providers, lines);
            }

            foreach (var (advisor, where, workflow, _) in Advisors())
            {
                AddLevels($"{where}", advisor.Tier, advisor.Model, advisor.Effort, advisor.EffortByModel, DefinitionOf(advisor.Agent, workflow), providers, lines);
            }

            if (_definition.Reporter is { } reporter)
            {
                AddLevels("reporter", reporter.Tier, reporter.Model, reporter.Effort, reporter.EffortByModel, DefinitionOf(reporter.Agent), providers, lines);
            }

            return lines;
        }

        /// <summary>
        /// One need for each provider with a key the slot lacks that a step would read, with every step that would read
        /// one - first models before later models of a tier, for a run refuses only where the first model of one of its
        /// steps has none of its keys, and a later model is said and passed over.
        /// </summary>
        internal IReadOnlyList<KeyNeed> Keys(DssHarness.Core.Secrets.AgentSlotPresent slot)
        {
            if (_providers is not { } providers)
            {
                return [];
            }

            // Each step that would read a provider's keys is said by its words, made only where the slot lacks one of them;
            // whether it is said already is asked of a set, by the words' own instance - one for each step.
            var needed = new Dictionary<string, (Configuration.AgentProviderConfig Provider, List<string> Missing, List<Said> First, List<Said> Later, HashSet<Said> Said)>(StringComparer.Ordinal);

            void Need(Said where, string? tier, string? model, string? client)
            {
                foreach (var (provider, at) in providers.ModelsFor(tier, model).Select((entry, at) => (entry.Provider, at)))
                {
                    var missing = providers.KeysRead(provider, client).Where(name => !slot.Gives(name)).ToList();

                    if (missing.Count == 0)
                    {
                        continue;
                    }

                    if (!needed.TryGetValue(provider.Name, out var steps))
                    {
                        steps = (provider, missing, [], [], []);
                        needed[provider.Name] = steps;
                    }

                    // A step that reads the provider's keys for its first model reads them for a later one too, and a
                    // tier that tries two of its models says the step once either way: the first model of a tier is
                    // met before its later ones, so a step said under its first is never said again.
                    if (steps.Said.Add(where))
                    {
                        (at == 0 ? steps.First : steps.Later).Add(where);
                    }
                }
            }

            void NeedOf(Said where, string? tier, string? model, string? client, AgentDefinition? definition)
            {
                var picked = DssHarness.Core.Agents.AgentResolution.Picked(tier, model, definition);
                Need(where, picked.Tier, picked.Model, client ?? definition?.Client);
            }

            foreach (var entry in ReasonStepsThatStart())
            {
                var (root, definition) = WorksAs(entry);
                NeedOf(Words(entry), root.Tier, root.Model, root.Client, definition);
            }

            foreach (var (advisor, where, workflow, _) in Advisors())
            {
                NeedOf(where, advisor.Tier, advisor.Model, advisor.Client, DefinitionOf(advisor.Agent, workflow));
            }

            if (_definition.Reporter is { } reporter)
            {
                NeedOf(Said.Of("reporter"), reporter.Tier, reporter.Model, reporter.Client, DefinitionOf(reporter.Agent));
            }

            return [.. needed.Values.Select(entry => new KeyNeed(
                entry.Provider,
                entry.Missing,
                [.. entry.First.Select(where => $"{where}"), .. entry.Later.Select(where => $"{where} (a later model of its tier)")]))];
        }

        /// <summary>Every model an agent may run on, each once, in the order first met.</summary>
        internal IReadOnlyList<(Configuration.AgentProviderConfig Provider, Configuration.AgentModelConfig Model)> Models()
        {
            if (_providers is not { } providers)
            {
                return [];
            }

            IEnumerable<(string? Tier, string? Model)> agents = ReasonStepsThatStart()
                .Select(WorksAs)
                .Select(agent => DssHarness.Core.Agents.AgentResolution.Picked(agent.Root.Tier, agent.Root.Model, agent.Definition))
                .Concat(Advisors().Select(advisor => DssHarness.Core.Agents.AgentResolution.Picked(advisor.Advisor.Tier, advisor.Advisor.Model, DefinitionOf(advisor.Advisor.Agent, advisor.Workflow))))
                .Concat(_definition.Reporter is { } reporter ? [DssHarness.Core.Agents.AgentResolution.Picked(reporter.Tier, reporter.Model, DefinitionOf(reporter.Agent))] : []);

            return [.. agents
                .SelectMany(agent => providers.ModelsFor(agent.Tier, agent.Model))
                .DistinctBy(entry => entry.Model.Code, StringComparer.Ordinal)];
        }

        private void AddLevels(
            string where,
            string? tier,
            string? model,
            string? effort,
            IReadOnlyDictionary<string, string>? effortByModel,
            AgentDefinition? definition,
            DssHarness.Core.Agents.AgentProviders providers,
            List<string> lines)
        {
            // What the definition names stands below the step's, by the one pick the run resolves by: a model named
            // outright, by the step or its definition, comes of no tier.
            var picked = DssHarness.Core.Agents.AgentResolution.Picked(tier, model, definition);
            var models = providers.ModelsFor(picked.Tier, picked.Model);

            if (models.Count == 0)
            {
                return;
            }

            var on = picked.Model is null ? $" ({picked.Tier ?? providers.DefaultTier})" : string.Empty;

            lines.Add($"{where}{on}: {string.Join(", ", models.Select(entry => $"{entry.Model.Code} at {DssHarness.Core.Agents.AgentResolution.LevelFor(entry.Model.Code, effort, effortByModel, definition?.Effort, definition?.EffortByModel)?.Level ?? "its own default"}"))}");
        }

        private void AgentRules(
            DssHarness.Core.Agents.AgentProviders providers,
            string? tier,
            string? model,
            string? effort,
            IReadOnlyDictionary<string, string>? effortByModel,
            string? client,
            AgentDefinition? definition,
            bool runBudget,
            Said where)
        {
            // What the definition names stands below the step's, by the one pick the run resolves by: a step that names
            // neither a tier nor a model runs on what its definition names - its model, else its tier, never a tier of
            // one and a model of the other - and a client it does not name is the definition's.
            (tier, model) = DssHarness.Core.Agents.AgentResolution.Picked(tier, model, definition);
            client ??= definition?.Client;

            // A configuration that declares no providers has no model at all, so whatever the step names - a tier, a
            // model, or neither - it is told how to add them before anything is looked for in them.
            if (providers.HasNoProvidersAtAll)
            {
                var names = model is not null ? $"names model '{model}'" : tier is not null ? $"names tier '{tier}'" : "names neither a tier nor a model";

                _problems.Add($"{where} {names} and the config declares no providers and no tierConfig: {DssHarness.Core.Agents.AgentProvidersService.TemplateHint}");
                return;
            }

            if (model is not null)
            {
                if (providers.Of(model) is not { } named)
                {
                    _problems.Add($"{where} resolves to model '{model}', which no provider lists. Listed: {string.Join("; ", providers.Providers.Select(provider => $"{provider.Name}: {string.Join(", ", provider.Models.Select(entry => entry.Code))}"))}. Add it to its provider's models under providers");
                    return;
                }

                if (client is not null && !ClientReaches(client, named.Provider))
                {
                    _problems.Add($"{where} resolves to client '{client}', which does not reach provider '{named.Provider.Name}', whose model '{model}' it names");
                }

                if (effort is null && effortByModel is null && definition?.Effort is null && definition?.EffortByModel is null && named.Model.Efforts is [])
                {
                    _problems.Add($"{where} names model '{model}', whose entry takes no efforts");
                }

                EffortRules([(named.Provider, named.Model)], null, effort, effortByModel, definition, where);
                BudgetPrices(providers, [(named.Provider, named.Model)], client, definition, runBudget, where);
                return;
            }

            if (tier is null)
            {
                // A step that names neither a tier nor a model, on itself or in its definition, runs on the
                // configuration's default tier, which nothing builds in.
                if (DefaultTierProblem(providers) is { } problem)
                {
                    _problems.Add($"{where} names neither a tier nor a model, and {problem}{(providers.DefaultTier is null ? "; say one on the step, in its agent's definition, or under defaults.agentTier" : string.Empty)}");
                    return;
                }

                var defaults = providers.ModelsOf(providers.DefaultTier!);

                // The default tier is a tier like a named one: its models are checked each on its own.
                if (client is not null)
                {
                    foreach (var (provider, _) in defaults.Where(entry => !ClientReaches(client, entry.Provider)))
                    {
                        _problems.Add($"{where} resolves to client '{client}', which does not reach provider '{provider.Name}', whose models serve tier '{providers.DefaultTier}'");
                    }
                }

                EffortRules(defaults, providers.DefaultTier, effort, effortByModel, definition, where);
                BudgetPrices(providers, defaults, client, definition, runBudget, where);
                return;
            }

            var models = providers.ModelsOf(tier);

            if (models.Count == 0)
            {
                _problems.Add($"{where} names tier '{tier}', which tierConfig does not define. Defined: {string.Join(", ", providers.Tiers.OrderBy(name => name, StringComparer.Ordinal))}");
                return;
            }

            if (client is not null)
            {
                foreach (var (provider, _) in models.Where(entry => !ClientReaches(client, entry.Provider)))
                {
                    _problems.Add($"{where} resolves to client '{client}', which does not reach provider '{provider.Name}', whose models serve tier '{tier}'");
                }
            }

            EffortRules(models, tier, effort, effortByModel, definition, where);
            BudgetPrices(providers, models, client, definition, runBudget, where);
        }

        /// <summary>
        /// Each model of an agent budgeted in dollars - by its definition's <c>maxBudgetUsd</c>, or by the run's budget where
        /// it is charged to it - checked for the prices of every kind its run is billed by, in the words of the one owner of
        /// the rule (<see cref="DssHarness.Core.Agents.AgentPrices.BudgetRefusal"/>): a budget is charged with the cost
        /// counted from them. Each model is checked against the client the run reaches it through
        /// (<see cref="DssHarness.Core.Agents.AgentResolution.ClientOf"/>, each entry of the order on its own) and what that
        /// client's kind is billed by given its entry (<see cref="DssHarness.Core.Agents.AgentProviders.BilledBy"/>) - the
        /// one fact the run asks before any client is taken - so a model a run would refuse is refused here, before the run.
        /// </summary>
        private void BudgetPrices(
            DssHarness.Core.Agents.AgentProviders providers,
            IReadOnlyList<(DssHarness.Core.Configuration.AgentProviderConfig Provider, DssHarness.Core.Configuration.AgentModelConfig Model)> models,
            string? client,
            AgentDefinition? definition,
            bool runBudget,
            Said where)
        {
            if ((!runBudget || _definition.Budget?.Usd is null) && definition?.MaxBudgetUsd is null)
            {
                return;
            }

            foreach (var (provider, model) in models)
            {
                var through = DssHarness.Core.Agents.AgentResolution.ClientOf(client, definition, provider);
                var billedBy = DssHarness.Core.Agents.AgentProviders.BilledBy(through, providers.ClientOf(through));

                if (DssHarness.Core.Agents.AgentPrices.BudgetRefusal(provider, model, billedBy) is { } priceless)
                {
                    _problems.Add($"{where} runs under a budget in dollars through client '{through}', and {priceless}");
                }
            }
        }

        /// <summary>Each model's effort checked against what it takes, by the one owner of the check (<see cref="DssHarness.Core.Agents.AgentEffortRules"/>).</summary>
        private void EffortRules(
            IReadOnlyList<(DssHarness.Core.Configuration.AgentProviderConfig Provider, DssHarness.Core.Configuration.AgentModelConfig Model)> models,
            string? tier,
            string? effort,
            IReadOnlyDictionary<string, string>? effortByModel,
            AgentDefinition? definition,
            Said where)
        {
            // The words are made only where the rules find a problem that says them.
            _problems.AddRange(DssHarness.Core.Agents.AgentEffortRules.Problems(models, tier, effort, effortByModel, definition, where));
        }

        /// <summary>Whether <paramref name="client"/> is one the tool builds in and reaches <paramref name="provider"/>'s type.</summary>
        private static bool ClientReaches(string client, DssHarness.Core.Configuration.AgentProviderConfig provider)
            => DssHarness.Core.Agents.AgentProviders.Reaches(client, provider);

        /// <summary>
        /// The work-item group: the <c>forEach</c> group the step <c>amend.whenAddScope</c> names is declared directly in,
        /// one instance of which builds each work item; <see langword="null"/> where the workflow has no amend block, or its
        /// whenAddScope names no step of the flow declared so.
        /// </summary>
        private Entry? WorkItemGroup()
            => _definition.Amend is { } amend
                && EntryAt(amend.WhenAddScope) is { Parent: { Step.ForEach: not null } group }
                && !InRecovery(group, own: null)
                    ? group
                    : null;

        /// <summary>
        /// V46: <c>piece</c> is the part of a plan update one instance of the work-item group carries, so only a step of
        /// that group reads it; outside it, and in a workflow with no such group, no piece is there to read. A step of a
        /// used workflow whose gate this use closes (<see cref="HeldOffByItsUse"/>) never runs, so nothing it would read
        /// is read, whether the workflow has a work-item group or not; one whose gate the use opens runs, and is held to
        /// the rule as any step is.
        /// </summary>
        private void PieceRead(Entry entry, WorkflowExpressions.Read read, FormattableString what)
        {
            if (HeldOffByItsUse(entry))
            {
                return;
            }

            if (Found.WorkItems is not { } group)
            {
                _problems.Add($"'{what}' reads '{read.Whole}', whose 'piece' is the part of a plan update a work item carries, and the workflow has no work-item group: amend.whenAddScope names the step of a forEach group that builds one");
            }
            else if (!group.Owns(entry))
            {
                _problems.Add($"'{what}' reads '{read.Whole}', whose 'piece' is the part of a plan update a work item carries, and '{entry.Path}' is no step of the work-item group '{group.Path}'");
            }
        }

        /// <summary>
        /// Whether <paramref name="entry"/> says a <c>when</c> that reads one input of a used workflow alone: the used
        /// workflow's own gate over its steps, filled by each use, which holds what it gates off where a use fills the
        /// input so they do not run there.
        /// </summary>
        private static bool GatedByOneInput(Entry entry)
            => entry.Step.When is { } gated
                && WorkflowExpressions.ReadsOf(gated) is [var read]
                && read.Root == "input"
                && read.Names.Count == 2;

        /// <summary>
        /// Whether <paramref name="entry"/>, a step of a used workflow gated by one of its inputs
        /// (<see cref="GatedByOneInput"/>), is held off by the use around it: the use's with value - or, where it gives
        /// none, the input's default - is known where the file is read and makes the <c>when</c> false, so the step never
        /// starts where this use runs the workflow. A fill read from anything the run holds, or none at all, is known only
        /// when the use opens, and holds nothing off here. The gate is read as the run reads it when the step is drawn.
        /// </summary>
        private bool HeldOffByItsUse(Entry entry)
        {
            if (!GatedByOneInput(entry)
                || UseOf(entry, own: null) is not { } holder
                || WorkflowExpressions.ReadsOf(entry.Step.When!) is not [{ Names: [_, { } named] }]
                || holder.Place!.Input(named) is not { } input
                || (holder.Step.With.GetValueOrDefault(named) ?? input.Default) is not { } given
                || Known(input, given) is not { } value)
            {
                return false;
            }

            try
            {
                return FlowExpression.Parse(entry.Step.When!).Evaluate(path => path.Root == "input" && path.Steps is [{ Key: { } key }, ..] && key == named
                        ? new FlowExpression.PathRead(value, 1)
                        : new FlowExpression.PathRead(FlowValue.Missing, 0))
                    is var gate && gate.IsScalar && gate.AsScalar(entry.Step.When!) is false;
            }
            catch (Exception ex) when (ex is UnresolvedReadException or ArgumentException)
            {
                // A gate that cannot be read with this fill fails the step where it is drawn: it holds nothing off.
                return false;
            }
        }

        /// <summary>
        /// The value a use fills <paramref name="input"/> with, where it is known before the run: an expression that reads
        /// nothing, read as the run reads it; a template with no placeholder, its text; a path or a name, as written. Null
        /// where it reads what only the run holds, or is not written whole.
        /// </summary>
        private static FlowValue? Known(FlowInput input, string given)
        {
            try
            {
                return input.Kind switch
                {
                    FlowInput.ValueKind => FlowExpression.Parse(given) is { } expression && expression.Reads().Count == 0
                        ? expression.Evaluate(_ => FlowValue.Missing)
                        : null,
                    FlowInput.TextKind => WorkflowExpressions.TemplateSyntaxProblem(given) is null && WorkflowExpressions.TemplateReads(given).Count == 0
                        ? FlowValue.Of(FlowTemplate.Fill(given, _ => new FlowExpression.PathRead(FlowValue.Missing, 0), out _))
                        : null,
                    _ => FlowValue.Of(given),
                };
            }
            catch (Exception ex) when (ex is UnresolvedReadException or ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// What the amend block says beyond each step it names being there: that it takes an amended request or a changed
        /// answer, from a text input (V44); that the step that plans an update is one step, raised by an update alone
        /// (V44); and that the three steps that carry its pieces are alternatives at one place of the work-item group,
        /// which expands from the items of the check it waits for (V46, V47). A step of the recovery, already refused for
        /// it, is held to nothing more.
        /// </summary>
        private void PlanUpdateRules(FlowAmend amend)
        {
            if (amend.Input is null && amend.ChangedAnswerMinutes is null)
            {
                _problems.Add("amend names neither input nor changedAnswerMinutes; at least one is named - the text input an amendment adds to, or the minutes the last answer can be changed for - and neither has a default");
            }
            else if (amend.Input is { } named && RunInputs.TryGetValue(named, out var input) && input.Kind != FlowInput.TextKind)
            {
                _problems.Add($"amend.input names '{named}', a {input.Kind} input; an amendment adds words to the request, which a text input holds");
            }

            if (amend.Judged is not null && amend.Input is null)
            {
                _problems.Add("amend.judged names what judges a person's disagreement with a work item, and amend names no input: a disagreement is an amendment, which this workflow takes none of");
            }

            if (amend.Judged is not null && amend.Before is null)
            {
                _problems.Add("amend.judged names what judges a person's disagreement with a work item, and amend names no before: the run goes on while a person decides one turned down, and the step its end begins with, which waits for them, is before's");
            }

            if (Planner() is { } planner && !InRecovery(planner, own: null))
            {
                PlannerRules(amend, planner);
                JudgeRules(amend, planner);
            }

            if (EntryAt(amend.WhenAddScope) is { } builder && !InRecovery(builder, own: null))
            {
                WorkItemRules(amend, builder);
            }
        }

        /// <summary>
        /// V44: the step that plans an update is raised as a handler is, by an update alone, in the newest instance of its
        /// scope - so one step, in no <c>forEach</c> and no <c>always</c> group; never raised by an ending, passed by,
        /// waiting or counted against a bound; going on with the work of a step of its own scope; and never sending the
        /// run back to itself.
        /// </summary>
        private void PlannerRules(FlowAmend amend, Entry planner)
        {
            var named = $"amend.step names '{amend.Step}'";

            if (Found.NearestForEach(planner.Parent) is { } many)
            {
                _problems.Add($"{named}, which is inside the forEach '{many.Path}': the step that plans an update is one step, not one of many");
            }

            if (AlwaysAround(planner) is { } always)
            {
                _problems.Add($"{named}, which is inside the always group '{always.Path}': the step that plans an update is raised while the run works, and an always group runs once, at the session's end");
            }

            var step = planner.Step;
            IReadOnlyList<string> raisedOtherwise =
            [
                .. new (string Key, bool Says)[] { ("on", step.On is not null), ("when", step.When is not null), ("dependsOn", step.DependsOn.Count > 0), ("maxVisits", step.MaxVisits is not null) }
                    .Where(key => key.Says)
                    .Select(key => key.Key),
            ];

            if (raisedOtherwise.Count > 0)
            {
                _problems.Add($"{named}, which says {string.Join(", ", raisedOtherwise)}: the step that plans an update is raised by an update alone - never by an ending, never passed by, waiting for nothing and counted against no bound");
            }

            // A resume nothing declares is the reason step's own refusal; one that reaches a step around the planner's
            // scope is this one's.
            if (step.Resume is { } resumed && Sibling(planner, resumed) is null && Scope(planner, resumed) is not null)
            {
                _problems.Add($"{named}, which goes on with '{resumed}', and '{resumed}' is not declared beside it: the step that plans an update goes on with the work of a step of its own scope");
            }

            if (amend.Then is { } then && string.Equals(then, step.Name, StringComparison.Ordinal))
            {
                _problems.Add(CallsItself(Said.Of("amend.step"), $"sends the run back to itself (amend.then: {then})"));
            }
        }

        /// <summary>
        /// That the member <c>amend.judged</c> names is one the planning step's schema holds, with every member a judgement of
        /// a person's disagreement is read by (<see cref="FlowDisagreement.Members"/>). A schema that types nothing is said by
        /// whoever reads the files.
        /// </summary>
        private void JudgeRules(FlowAmend amend, Entry planner)
        {
            if (amend.Judged is not { } judged
                || planner.Step.Outputs is not { } outputs
                || SchemaOf(outputs, planner.Step.WorkflowOf) is not { } schema)
            {
                return;
            }

            if (schema.Member(judged) is not { } member)
            {
                _problems.Add($"amend.judged names '{judged}', which the schema '{outputs}' of step '{amend.Step}' does not hold: that step's answer says there whether a person's disagreement with a work item holds");
                return;
            }

            var missing = FlowDisagreement.Members.Where(name => member.Member(name) is null).ToList();

            if (missing.Count > 0)
            {
                _problems.Add($"amend.judged names '{judged}', and the schema '{outputs}' of step '{amend.Step}' holds no {string.Join(", ", missing)} there: a judgement is {string.Join(", ", FlowDisagreement.Members)}");
            }
        }

        /// <summary>
        /// V46 and V47: <c>whenAddScope</c> names the step that builds a work item, declared directly in a <c>forEach</c>
        /// group - the work-item group - outside every <c>always</c> group, and no handler. <c>whenChangeScope</c> and
        /// <c>whenRemoveScope</c> each name that step or an alternative beside it, of its type, which runs in its place: with
        /// its dependencies, and named by its name, so the alternative says none of its own and no other step names it.
        /// The group expands from the items of a <c>validate-plan</c> step beside it, which it waits for, so the work items
        /// an update places in a round are checked with the round's own.
        /// </summary>
        private void WorkItemRules(FlowAmend amend, Entry builder)
        {
            if (builder.Parent is not { Step.ForEach: not null } group)
            {
                _problems.Add($"amend.whenAddScope names '{amend.WhenAddScope}', which is declared directly in no forEach group: a work item is built by a step of the group that runs once for each, the work-item group");
                return;
            }

            if (AlwaysAround(builder) is { } always)
            {
                _problems.Add($"amend.whenAddScope names '{amend.WhenAddScope}', which is inside the always group '{always.Path}': a work item is built while the run works, and an always group runs once, at the session's end");
            }

            if (builder.Step.On is { } on)
            {
                _problems.Add($"amend.whenAddScope names '{amend.WhenAddScope}', a handler raised by '{on.Step}': the step that builds a work item begins its instance's work, and a handler is raised by another step's ending");
            }

            var alternatives = new List<Entry>();

            foreach (var (key, named) in new[] { ("whenChangeScope", amend.WhenChangeScope), ("whenRemoveScope", amend.WhenRemoveScope) })
            {
                // A step that is not there, or a step of the recovery, was refused by name already.
                if (EntryAt(named) is not { } alternative || InRecovery(alternative, own: null) || ReferenceEquals(alternative, builder))
                {
                    continue;
                }

                if (!Beside(alternative, builder))
                {
                    _problems.Add($"amend.{key} names '{named}', which is not declared beside '{amend.WhenAddScope}': the three are alternatives at one place of one forEach group");
                    continue;
                }

                if (!alternatives.Contains(alternative))
                {
                    alternatives.Add(alternative);
                    AlternativeRules(alternative, builder, $"amend.{key} names '{named}'");
                }
            }

            ExpandsFromACheck(group);
        }

        /// <summary>
        /// An alternative to the step that builds a work item runs in its place in an instance: of its type, with its
        /// dependencies and under its name, beginning the instance's work - so it says no dependsOn, on, resume or
        /// always of its own, and no other step names it. It may say one thing of its own: a <c>when</c> that reads
        /// one input of the used workflow it is a step of alone, the workflow's own gate, which holds the alternative
        /// off where a use fills that input so its alternatives do not run there.
        /// </summary>
        private void AlternativeRules(Entry alternative, Entry builder, string named)
        {
            var step = alternative.Step;

            if (!string.Equals(step.Type, builder.Step.Type, StringComparison.Ordinal))
            {
                _problems.Add($"{named}, {KindOf(step)}, and '{builder.Path}' is {KindOf(builder.Step)}: an alternative runs in that step's place, and is of its type");
            }

            IReadOnlyList<string> ownWiring =
            [
                .. new (string Key, bool Says)[] { ("dependsOn", step.DependsOn.Count > 0), ("on", step.On is not null), ("resume", step.Resume is not null), ("always", step.Always is true) }
                    .Where(key => key.Says)
                    .Select(key => key.Key),
            ];

            if (step.When is not null && !(UseOf(alternative, own: null) is not null && GatedByOneInput(alternative)))
            {
                ownWiring = [.. ownWiring, "when"];
            }

            if (ownWiring.Count > 0)
            {
                _problems.Add($"{named}, which says {string.Join(", ", ownWiring)}: it runs in the place of '{builder.Step.Name}', with that step's dependencies, and begins the work of its instance - the one thing it may say of its own is a when that reads one input of the used workflow alone, which holds it off where a use fills that input");
            }

            var why = $"'{step.Name}' runs in the place of '{builder.Step.Name}', and is named by that step's name";

            foreach (var (other, how) in Referrers().GetValueOrDefault(alternative) ?? [])
            {
                if (ReferenceEquals(other, alternative) || ReferenceEquals(other, _recover))
                {
                    continue;
                }

                var where = Words(other, other.Step.IsGroup ? "group" : "step");

                _problems.Add(how switch
                {
                    Naming.DependsOn => $"{where} depends on '{step.Name}': {why}",
                    Naming.Resume => $"{where} resumes '{step.Name}': {why}",
                    Naming.On => $"{where} is raised by '{step.Name}': {why}",
                    _ => $"{where} sends the run to '{step.Name}': {why}",
                });
            }
        }

        /// <summary>
        /// V47: where a workflow takes plan updates, the work-item group expands from the <c>items</c> of a
        /// <c>validate-plan</c> step declared beside it, which it waits for, directly or through the steps it depends on:
        /// the work items of a round are checked together with those an update places in it, by the check the group
        /// expands from. A <c>forEach</c> refused for itself already - not written whole, reading a name nothing provides
        /// or yielding what is no list - is read for nothing more: one defect is said once.
        /// </summary>
        private void ExpandsFromACheck(Entry group)
        {
            var forEach = group.Step.ForEach!;

            if (group.Place is { } refused && _refusedForEach.Contains(refused.Same))
            {
                return;
            }

            var reads = WorkflowExpressions.ReadsOf(forEach);

            if (reads.Count == 0)
            {
                _problems.Add(UncheckedItems(group, forEach));
            }

            foreach (var read in reads)
            {
                if (WorkflowExpressions.IsRoot(read.Root)
                    || Resolve(group, read, FlowScope.OwnKey.Of("forEach")) is not { Step.Step.Type: "validate-plan", After: ["items"] } found
                    || read.Whole.Contains('[', StringComparison.Ordinal)
                    || !Beside(found.Step, group))
                {
                    _problems.Add(UncheckedItems(group, read.Whole));
                }
                else if (!WaitsFor(group, found.Step))
                {
                    _problems.Add($"group '{group.Path}' expands from '{read.Whole}', and waits for '{found.Step.Step.Name}' neither directly nor through the steps it depends on: the work items it runs are the ones that check checked, once it has ended");
                }
            }
        }

        private static string UncheckedItems(Entry group, string read)
            => $"group '{group.Path}' expands from '{read}', which no validate-plan step checked: with an amend block the work items of a round are checked together with those an update places in it, by the check the group expands from";

        /// <summary>
        /// Whether <paramref name="waiter"/> waits for <paramref name="awaited"/>, a step declared beside it: depends on it
        /// or is a handler raised by its ending - as <see cref="FlowGraph"/> draws the edges - or does either to a step
        /// that does, however many steps along. Asked of the waits their own level declares alone, so that a cycle through
        /// the groups around them, refused for itself, answers nothing here; and found for every step at once, so that each
        /// step of a wide loop, or each of a chain of groups, costs its own waits, and where they cross without meeting the
        /// runs the narrower cross in (<see cref="Reach{T}"/>).
        /// </summary>
        private bool WaitsFor(Entry waiter, Entry awaited)
        {
            _beside ??= new Reach<Entry>(
                _entries,
                entry => (entry.Step.On is { } raised ? entry.Step.DependsOn.Append(raised.Step) : entry.Step.DependsOn).Select(name => Sibling(entry, name)).OfType<Entry>(),
                static _ => true);

            Work.Step();
            return _beside.From(waiter).Holds(_beside.NumberOf(awaited));
        }

        /// <summary>What a step is, as a refusal says it: a group, or a step of its type.</summary>
        private static string KindOf(WorkflowStep step) => step.IsGroup ? "a group" : $"a {step.Type} step";

        /// <summary>The text of a file the definition names, by the path it names it with; <see langword="null"/> where no files are given.</summary>
        private readonly Func<string, string?, string?>? _files;

        /// <summary>How the agent files of a workflow are read, by the workflow: as a person edits them, or as an earlier release kept them.</summary>
        private readonly Func<string?, DefinitionReading> _reading;

        /// <summary>
        /// What the configuration says of the runners the definition's <c>run</c> steps name, where the caller gave it; else
        /// that every one writes the tree (<see cref="EveryRunnerWrites"/>).
        /// </summary>
        private readonly IFlowRunnerFacts _runners;

        /// <summary>
        /// The runner facts of a check that was given no configuration: every runner writes the tree, so the check never
        /// refuses a step for a writer the configuration may give it.
        /// </summary>
        private sealed class EveryRunnerWrites : IFlowRunnerFacts
        {
            /// <summary>The one instance.</summary>
            public static readonly EveryRunnerWrites Facts = new();

            /// <inheritdoc/>
            public bool WritesTree(string runner) => true;
        }

        /// <summary>The configuration's providers and tiers, where the caller gave them: V38's config half is checked only under a configuration the caller chose.</summary>
        private readonly DssHarness.Core.Agents.AgentProviders? _providers;

        /// <summary>The names <c>codebaseGraph.languages</c> may hold, where the caller gave the registry's; <see langword="null"/> where it gave none.</summary>
        private readonly IReadOnlyList<string>? _languages;

        /// <summary>The configuration's web search, where the caller gave it: V55's names are checked only under a configuration the caller chose.</summary>
        private readonly Web.Search.WebSearchSources? _search;

        /// <summary>
        /// The lookup of the skills a prompt names, in the three places; <see langword="null"/> where the caller reads
        /// no files of the repository, which leaves every <c>{skill.&lt;name&gt;}</c> unlooked-for.
        /// </summary>
        private readonly AgentSkills? _skills;

        /// <summary>Each skill a prompt names, as the lookup found it, by its name (<see cref="SkillOf"/>); <see langword="null"/> where no place has it.</summary>
        private readonly Dictionary<string, AgentSkillFound?> _foundSkills = new(StringComparer.Ordinal);

        /// <summary>Each reason step's schema as a reading, by the path its <c>outputs</c> names; <see langword="null"/> where it types nothing.</summary>
        private readonly Dictionary<(string Workflow, string Named), JsonSchemaSubset.Reading?> _schemas = new();

        /// <summary>
        /// Each agent definition the definition's steps, its advisor and its reporter name, as its file read it - or
        /// null where the file does not read or no files are given, its problems said once by the first that names it.
        /// </summary>
        private readonly Dictionary<(string Workflow, string Agent), AgentDefinition?> _agents = new();

        /// <summary>
        /// What each expression read only for what it yields yields (<see cref="Yield"/>), and what each block gathers under each
        /// name (<see cref="Gathered"/>): typed once however many reads ask for it - an input of a used workflow read by each
        /// step under the use, a group's work item by each step in it - from the innermost out, however many uses and steps it
        /// is followed through. What uses in a loop are given back of one another is what any of them takes from elsewhere,
        /// whichever was asked first, and anything where none takes something (<see cref="JsonSchemaSubset.Reading.Ring"/>).
        /// </summary>
        private readonly AskedOnce<YieldAsked, JsonSchemaSubset.Reading> _yielded = new(JsonSchemaSubset.Reading.Anything, JsonSchemaSubset.Reading.Ring);

        /// <summary>What is typed once (<see cref="_yielded"/>).</summary>
        /// <param name="At">The step whose key it is, the very entry; the group, for a list it gathers.</param>
        /// <param name="Name">The key; the list's name, for one a group gathers.</param>
        /// <param name="Own">How the key is read, where it is a group's own.</param>
        /// <param name="Gathered">Whether it is a list the group gathers.</param>
        private readonly record struct YieldAsked(Entry At, string Name, FlowScope.OwnKey? Own, bool Gathered);

        /// <summary>Every typing refusal said: one path read twice in one key is said once.</summary>
        private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

        /// <summary>Each built-in type's output schema as a reading, read once.</summary>
        private static readonly Lazy<IReadOnlyDictionary<string, JsonSchemaSubset.Reading>> BuiltIn = new(() =>
            WorkflowStepTypes.All
                .Where(type => type.Output is not null)
                .ToDictionary(type => type.Type, type => JsonSchemaSubset.Read(JsonDepth.ParseNode(type.Output!)!), StringComparer.Ordinal));

        /// <summary>
        /// What each key that holds an expression must yield, and why, where it must be one kind (V16-V19, and the keys
        /// that take a list, checked as a <c>forEach</c> is); a key not here - a <c>leftover</c>, an output's
        /// <c>from</c> - takes anything.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, (string Kind, string Why)> Yields = new Dictionary<string, (string Kind, string Why)>(StringComparer.Ordinal)
        {
            ["when"] = ("boolean", TrueOrFalse),
            ["filterWhen"] = ("boolean", TrueOrFalse),
            [FlowScope.OwnKey.Until] = ("boolean", TrueOrFalse),
            [FlowScope.OwnKey.Blocking] = ("boolean", TrueOrFalse),
            ["preAnswer.when"] = ("boolean", TrueOrFalse),
            ["forEach"] = ("array", "the group runs its steps once for each of its items"),
            ["items"] = ("array", "the plan check checks the work items it holds"),
            ["scope"] = ("array", "a plan update is the pieces it holds"),
            ["amend.scope"] = ("array", "a plan update is the pieces it holds"),
            ["questions"] = ("array", "the step shows each question it holds under its own"),
            ["writes"] = ("array", Listed),
            ["filter"] = ("array", Listed),
            ["within"] = ("array", Listed),
            ["paths"] = ("array", Listed),
            ["except"] = ("array", Listed),
            ["stale"] = ("array", Listed),
            ["merge"] = ("array", Listed),
            ["rows"] = ("array", Listed),
            ["allow.new"] = ("array", Listed),
            ["allow.merge"] = ("array", Listed),
            ["preAnswer.quote.text"] = ("string", "a quote is the words looked for in what the person gave"),
        };

        /// <summary>
        /// The keys whose expression decides what runs - a group's items, whether a step runs, whether its filter is given,
        /// when a loop ends, whether a question is answered for the person - none of which can run whole where what it reads
        /// is not known, so none may read <c>run.affectedTests</c> (<see cref="Expression"/>).
        /// </summary>
        private static readonly IReadOnlySet<string> DecidesWhatRuns = new HashSet<string>(["forEach", "when", "filterWhen", FlowScope.OwnKey.Until, FlowScope.OwnKey.Blocking, "preAnswer.when"], StringComparer.Ordinal);

        /// <summary>Why a boolean is what a test reads.</summary>
        private const string TrueOrFalse = "nothing is read as true or as false but true and false";

        /// <summary>Why a key that takes a list is read as one.</summary>
        private const string Listed = "the key takes a list, written out or as an expression that yields one";

        /// <summary>Says a typing refusal, once however many times its read is met in one key.</summary>
        private void Report(string problem)
        {
            if (_reported.Add(problem))
            {
                _problems.Add(problem);
            }
        }

        /// <summary>
        /// Types one expression whose every read the definition holds: each path is held to what holds it - a step's
        /// schema, the engine's facts of it, an input, the run's own names - each operator to what it takes, and the
        /// whole to what its key reads (<see cref="Yields"/>).
        /// </summary>
        private void Types(Entry entry, string expression, string key)
        {
            var yielded = Yield(entry, expression, key, Report);

            if (Yields.TryGetValue(key, out var yields) && !yielded.MayBe(yields.Kind))
            {
                _problems.Add($"'{entry.Spelt}.{key}' yields {FlowExpression.Said(yielded)}, where {KindSaid(yields.Kind)} is read: {yields.Why}");
            }
        }

        /// <summary><paramref name="kind"/>, one the subset names, as a sentence says it.</summary>
        private static string KindSaid(string kind) => FlowExpression.Said(JsonSchemaSubset.Reading.Of(kind));

        /// <summary>
        /// What <paramref name="expression"/>, the <paramref name="key"/> of <paramref name="entry"/>, yields, saying each
        /// misuse to <paramref name="report"/> - or to nothing, where it is read only for what it yields. One that does not
        /// parse may be anything. One read only for what it yields is typed once, and one whose reading needs its own as that
        /// says (<see cref="_yielded"/>); one whose misuses are said is typed where its key is.
        /// </summary>
        private JsonSchemaSubset.Reading Yield(Entry entry, string expression, string key, Action<string>? report)
            => report is null
                ? _yielded.Of(new(entry, key, FlowScope.OwnKey.Of(key), Gathered: false), () => YieldRead(entry, expression, key, report: null))
                : YieldRead(entry, expression, key, report);

        /// <summary>The one typing of an expression (<see cref="Yield"/>), its names found where its key says (<see cref="ScopeOf"/>).</summary>
        private JsonSchemaSubset.Reading YieldRead(Entry entry, string expression, string key, Action<string>? report)
        {
            FormattableString what = $"{entry.Spelt}.{key}";
            var own = FlowScope.OwnKey.Of(key);

            try
            {
                // A path's refusal is said whole where the path is read; an operator's after the key's name.
                return FlowExpression.Parse(expression).TypeOf(
                    path => Reading(entry, key, path.Root, path.Steps, path.Whole, what, own, template: false, report),
                    problem => report?.Invoke($"'{what}' {problem}"),

                    // A placeholder in the expression is filled as a template is: the one path it names is held to what holds
                    // it as a template's is, where it stands - and to no one where nothing is said, for what it yields is a text.
                    report is null ? null : path => Reading(entry, key, path.Root, path.Steps, path.Whole, what, own, template: true, report));
            }
            catch (ArgumentException)
            {
                // Refused for its grammar where the key is checked.
                return JsonSchemaSubset.Reading.Anything;
            }
        }

        /// <summary>What a path through <paramref name="steps"/> of the work item of <paramref name="group"/> yields: an item of what the group's <c>forEach</c> does, and anything where no group is given.</summary>
        private JsonSchemaSubset.Reading ItemReading(Entry? group, IReadOnlyList<FlowExpression.Segment> steps, Subject said)
            => group is null
                ? JsonSchemaSubset.Reading.Anything
                : said.Walked(Yield(group, group.Step.ForEach!, "forEach", report: null).Items ?? JsonSchemaSubset.Reading.Anything, "item", steps, $"the work item of group '{group.Spelt}'");

        /// <summary>
        /// What a path from <paramref name="root"/> through <paramref name="steps"/> yields, read from where
        /// <paramref name="entry"/> sits, its name already found by <see cref="CheckRead"/>: a step's output by its
        /// schema, the engine's facts of a step, an input or a param as a text, the work item of the group
        /// <paramref name="key"/> reads it of (<see cref="ItemGroup"/>), the step a handler's <c>source</c> names, the
        /// iteration before, and the run's own names - the texts of a question, the status, a plan update and a piece, the bar
        /// and the run facts among them. Where nothing holds the path, <paramref name="report"/> is told why and it may be
        /// anything; the names this check does not type - a skill, and a <c>source</c> in the recovery - may be
        /// anything.
        /// </summary>
        private JsonSchemaSubset.Reading Reading(
            Entry entry,
            string? key,
            string root,
            IReadOnlyList<FlowExpression.Segment> steps,
            string whole,
            FormattableString what,
            FlowScope.OwnKey? own,
            bool template,
            Action<string>? report)
        {
            Work.Step();

            var said = new Subject(whole, what, report);

            switch (root)
            {
                case "input" or "param":
                    // The use around it and its inputs by name are the tree's, and what fills each is typed once (Yield),
                    // however many steps under the use read it.
                    if (root == "input"
                        && UseOf(entry, own) is { } boundary
                        && steps is [{ Key: { } input }, ..]
                        && boundary.Place!.Input(input) is { } filled)
                    {
                        // An input of a used workflow yields what the expression that fills it yields - its with value, or
                        // its default - read whole in the caller, where the use sits, as the run reads it when the use
                        // opens; or a string, the kinds that are templates, paths and names. One that fills it with
                        // nothing may be anything.
                        var given = boundary.Step.With.GetValueOrDefault(input);
                        var value = given ?? filled.Default;

                        return said.Walked(
                            filled.Kind is FlowInput.TextKind or FlowInput.FileKind or FlowInput.StepKind
                                ? JsonSchemaSubset.Reading.Of("string")
                                : string.IsNullOrWhiteSpace(value)
                                    ? JsonSchemaSubset.Reading.Anything
                                    : Yield(boundary, value, FlowScope.OwnKey.Fill(input, given is not null), report: null),
                            $"input.{input}",
                            steps.Skip(1),
                            $"the input '{input}' of the workflow '{boundary.Step.Use!.Name}'");
                    }

                    // One no name follows, an index first among them, is refused where the read is checked (CheckRead).
                    return steps is [{ Key: { } declared }, ..]
                        ? said.Walked(JsonSchemaSubset.Reading.Of("string"), $"{root}.{declared}", steps.Skip(1), $"{root} '{declared}'")
                        : JsonSchemaSubset.Reading.Anything;

                case "index" or "iteration" or "visit":
                    return said.Walked(JsonSchemaSubset.Reading.Of("integer"), root, steps, $"the run");

                case "item":
                    return ItemReading(ItemGroup(entry, key).Group, steps, said);

                case "run":
                    return RunReading(steps, template, said);

                case "carried":
                    return CarriedReading(steps, template, said);

                case "question" or "status" or "update" or "piece":
                    return TextsReading(root, steps, said);

                case "issue":
                    return said.Walked(FlowPreExistingReport.ValueReading, root, steps, $"the pre-existing issue");

                case "recommendations":
                    return said.Walked(JsonSchemaSubset.Reading.Of("string"), root, steps, $"the bar for a recommendation");

                case "text":
                    return steps is [{ Key: { } named }, ..]
                        ? said.Walked(JsonSchemaSubset.Reading.Of("string"), $"text.{named}", steps.Skip(1), $"the text '{named}'")
                        : JsonSchemaSubset.Reading.Anything;

                case var fact when WorkflowExpressions.RunFacts.Contains(fact, StringComparer.Ordinal):
                    if (!template)
                    {
                        said.RefusedAs($"which is a run fact, text a template reads, not a value for an expression: an expression reads the run by run.<name>");
                        return JsonSchemaSubset.Reading.Anything;
                    }

                    return said.Walked(JsonSchemaSubset.Reading.Of("string"), root, steps, $"the run");

                default:
                    // A step's output, or one of the engine's facts of it, by the step the read names (StepRead); a name
                    // this check does not type, and the source in the recovery, may be anything.
                    return StepRead(entry, root, steps, own) is { } stepRead
                        ? ReachReading(Reach(root, stepRead.Step, stepRead.Left, stepRead.Written), said)
                        : JsonSchemaSubset.Reading.Anything;
            }
        }

        /// <summary>
        /// The step a read from <paramref name="root"/> through <paramref name="steps"/> names, read from where
        /// <paramref name="entry"/> sits - or from the group's own place where <paramref name="own"/> says so (<see cref="ScopeOf"/>) - with the
        /// read as written up to it and the segments after it: the step a name reads (<see cref="FlowScope.Tree.Read"/>), the one
        /// whose iteration before <c>previous</c> reads, and the one whose ending raised the handler a step is in, which
        /// <c>source</c> reads; <see langword="null"/> where it names none this check can tell - one of the run's own names,
        /// the source in the recovery and of a step raised by a pre-existing issue, whichever step it was, and a name no step
        /// holds. The one reading of which step a read reads: for what it yields (<see cref="Reading"/>), and whether it
        /// reaches the run's record of affected tests (<see cref="AffectedRead"/>).
        /// </summary>
        private (Entry Step, string Written, IReadOnlyList<FlowExpression.Segment> Left)? StepRead(Entry entry, string root, IReadOnlyList<FlowExpression.Segment> steps, FlowScope.OwnKey? own)
        {
            switch (root)
            {
                case "previous":
                    {
                        IReadOnlyList<string> names = [.. new FlowExpression.Path(root, steps).Names.Skip(1)];

                        if (_tree.Read(names, ScopeOf(entry, own), out _) is not { } found
                            || EntryOf(found.Step) is not { } before)
                        {
                            return null;
                        }

                        var (written, rest) = Split(steps, names.Count - found.After.Count);
                        return (before, $"previous{written}", rest);
                    }

                case "source":
                    {
                        // A handler, or a step inside one, reads the step whose ending raised it.
                        if (Found.NearestHandler(entry) is not { Step.On: { } on } handler
                            || Sibling(handler, on.Step) is not { } raised)
                        {
                            return null;
                        }

                        // Its own output and the engine's facts of its ending, never a step inside it (SourceReach).
                        return (raised, root, steps);
                    }

                default:
                    {
                        if (WorkflowExpressions.IsRoot(root))
                        {
                            return null;
                        }

                        var names = new FlowExpression.Path(root, steps).Names;

                        if (_tree.Read(names, ScopeOf(entry, own), out _) is not { } found
                            || EntryOf(found.Step) is not { } step)
                        {
                            return null;
                        }

                        var (written, rest) = Split(steps, names.Count - found.After.Count - 1);
                        return (step, $"{root}{written}", rest);
                    }
            }
        }

        /// <summary>
        /// One read being typed, and where its refusal goes: the read whole and the key it is read in, said as every
        /// refusal of a read is, <c>'{what}' reads '{whole}', and ...</c>.
        /// </summary>
        private sealed record Subject(string Whole, FormattableString What, Action<string>? Report)
        {
            /// <summary>
            /// What <paramref name="steps"/> walk to from <paramref name="start"/>, a value written
            /// <paramref name="at"/> that <paramref name="owner"/> says; where they find nothing, the refusal says so and
            /// the value may be anything - of one still open, once it closes (<see cref="JsonSchemaSubset.Reading.OrAnything"/>).
            /// </summary>
            public JsonSchemaSubset.Reading Walked(JsonSchemaSubset.Reading start, string at, IEnumerable<FlowExpression.Segment> steps, FormattableString owner)
            {
                if (FlowExpression.Walk(start, at, steps, out var why) is { } walked)
                {
                    return JsonSchemaSubset.Reading.OrAnything(walked);
                }

                Refused($"{owner} {why}");
                return JsonSchemaSubset.Reading.Anything;
            }

            /// <summary>Says why the read is refused, after the read itself (<see cref="Say"/>).</summary>
            public void Refused(FormattableString why) => Say($"and {why}");

            /// <summary>Says the read is refused for what it is, with nothing after the read but <paramref name="why"/> (<see cref="Say"/>).</summary>
            public void RefusedAs(FormattableString why) => Say(why);

            /// <summary>Says the read, then <paramref name="rest"/>: the words made only where there is one to say them to.</summary>
            private void Say(FormattableString rest) => Report?.Invoke($"'{What}' reads '{Whole}', {rest}");
        }

        /// <summary>
        /// <paramref name="read"/> as the engine parses it, its indexes kept: what <see cref="FlowRefusedReads"/> is asked of
        /// where the check reads a root it owns a rule of. Every read the check asks of one parses as a path - an expression's
        /// once its grammar holds, a placeholder's once it is read as the fill parses it (<see cref="CheckedPlaceholders"/>) or,
        /// in an expression, as the run reads the one path it names (<see cref="FlowExpression.Placeholder.Unnamed"/>).
        /// </summary>
        /// <param name="read">The read, as the expression or the placeholder wrote it.</param>
        private static FlowExpression.Path PathOf(WorkflowExpressions.Read read)
            => FlowExpression.Parse(read.Whole) as FlowExpression.Path
                ?? throw new InvalidOperationException($"The check asked a rule of '{read.Whole}', which parses as no path: a read it checks is one path.");

        /// <summary>
        /// What a read of the run's own names yields: a value an expression reads, or a text a template alone takes;
        /// any other name the run has none of. One its one owner refuses for what it is (<see cref="FlowRefusedReads"/>) is
        /// said refused in its words, as where it is checked, and may be anything.
        /// </summary>
        private static JsonSchemaSubset.Reading RunReading(IReadOnlyList<FlowExpression.Segment> steps, bool template, Subject said)
        {
            if (FlowRefusedReads.Of(new FlowExpression.Path(FlowRunValues.Root, steps)) is { } bare)
            {
                said.Refused($"{bare}");
                return JsonSchemaSubset.Reading.Anything;
            }

            var name = steps[0].Key!;
            var under = steps.Skip(1);

            if (WorkflowExpressions.RunValues.TryGetValue(name, out var value))
            {
                return said.Walked(value, $"run.{name}", under, $"the run");
            }

            if (WorkflowExpressions.RunTexts.Contains(name, StringComparer.Ordinal))
            {
                if (template)
                {
                    return said.Walked(JsonSchemaSubset.Reading.Of("string"), $"run.{name}", under, $"the run");
                }

                said.RefusedAs($"which is text for a template, not a value for an expression: the engine writes it from its step records for a person to read");
                return JsonSchemaSubset.Reading.Anything;
            }

            said.Refused($"the run has no '{name}': {FlowRunValues.Own}");
            return JsonSchemaSubset.Reading.Anything;
        }

        /// <summary>
        /// The roots whose texts the engine gives by name - a question, the status, a plan update and a piece - each with
        /// what a refusal calls it and the texts it gives (<see cref="WorkflowExpressions"/> owns each list).
        /// </summary>
        private static readonly IReadOnlyDictionary<string, (string Owner, IReadOnlyList<string> Texts)> TextsUnder =
            new Dictionary<string, (string Owner, IReadOnlyList<string> Texts)>(StringComparer.Ordinal)
            {
                ["question"] = ("a question", WorkflowExpressions.QuestionTexts),
                ["status"] = ("the status", WorkflowExpressions.StatusTexts),
                ["update"] = ("a plan update", WorkflowExpressions.UpdateTexts),
                ["piece"] = ("a piece", WorkflowExpressions.PieceTexts),
            };

        /// <summary>What a read of a question, the status, a plan update or a piece yields: one of the texts it gives, and nothing else.</summary>
        private static JsonSchemaSubset.Reading TextsReading(string root, IReadOnlyList<FlowExpression.Segment> steps, Subject said)
        {
            var (owner, texts) = TextsUnder[root];

            if (steps is not [{ Key: { } name }, ..] || !texts.Contains(name, StringComparer.Ordinal))
            {
                said.Refused($"{owner} is {string.Join(", ", texts.Select(text => $"{root}.{text}"))}, and nothing else");
                return JsonSchemaSubset.Reading.Anything;
            }

            return said.Walked(JsonSchemaSubset.Reading.Of("string"), $"{root}.{name}", steps.Skip(1), $"{owner}");
        }

        /// <summary>What a read of what a commit carries yields: a text for the commit's message and its variables, and nothing else.</summary>
        private static JsonSchemaSubset.Reading CarriedReading(IReadOnlyList<FlowExpression.Segment> steps, bool template, Subject said)
        {
            if (steps is not [{ Key: { } name }, ..] || !WorkflowExpressions.CarriedTexts.Contains(name, StringComparer.Ordinal))
            {
                said.Refused($"what a commit carries is {string.Join(", ", WorkflowExpressions.CarriedTexts.Select(text => $"carried.{text}"))}, and nothing else");
                return JsonSchemaSubset.Reading.Anything;
            }

            if (!template)
            {
                said.RefusedAs($"which is text for a template, not a value for an expression: the engine writes it from its step records for a person to read");
                return JsonSchemaSubset.Reading.Anything;
            }

            return said.Walked(JsonSchemaSubset.Reading.Of("string"), $"carried.{name}", steps.Skip(1), $"the run");
        }

        /// <summary>What a read of a step reaches, by the one reading of it (<see cref="Reach"/>).</summary>
        private enum Reached
        {
            /// <summary>One of the engine's facts of the step, save <c>latest</c>, which is its output; or a <c>source</c> read whole, which holds them.</summary>
            Fact,

            /// <summary>An output a use declares, read by its name.</summary>
            Declared,

            /// <summary>A list a group gathers, read by its name, where no output the group declares is written over it.</summary>
            Gathered,

            /// <summary>A group's output read whole: each output it declares, and each list it gathers that none it declares is written over.</summary>
            Whole,

            /// <summary>The output of a step that is no group, as its type gives it.</summary>
            Own,

            /// <summary>Nothing the step holds: the read is refused, as <see cref="StepReach.Refusal"/> says.</summary>
            None,
        }

        /// <summary>
        /// What a read of <paramref name="Step"/> reaches (<see cref="Reach"/>): what kind of value, the segments the read
        /// goes on through after it and the read as written up to them; the fact's name, the declared output, the gathered
        /// list's name, or why the read is refused, as the kind has one.
        /// </summary>
        /// <param name="Kind">What kind of value it reaches.</param>
        /// <param name="Step">The step whose value it is.</param>
        /// <param name="Rest">The segments the read goes on through inside that value.</param>
        /// <param name="Written">The read as written up to <paramref name="Rest"/>.</param>
        private sealed record StepReach(Reached Kind, Entry Step, IReadOnlyList<FlowExpression.Segment> Rest, string Written)
        {
            /// <summary>The fact's name, for <see cref="Reached.Fact"/>.</summary>
            public string? Fact { get; init; }

            /// <summary>What the fact is, for <see cref="Reached.Fact"/>.</summary>
            public JsonSchemaSubset.Reading? Value { get; init; }

            /// <summary>The output the use declares, for <see cref="Reached.Declared"/>.</summary>
            public WorkflowOutput? Output { get; init; }

            /// <summary>The gathered list's name, for <see cref="Reached.Gathered"/>.</summary>
            public string? Name { get; init; }

            /// <summary>Why the read is refused, for <see cref="Reached.None"/>: made only where the refusal is said.</summary>
            public Said? Refusal { get; init; }
        }

        /// <summary>
        /// What a read of <paramref name="step"/>, written <paramref name="start"/>, reaches through <paramref name="rest"/> -
        /// the one reading of it, which the typing (<see cref="ReachReading"/>) and the reading of <c>run.affectedTests</c>
        /// (<see cref="AffectedHeld"/>) both take: one of the engine's facts of it is its own, save <c>latest</c>, which is
        /// its output; anything else reads its output (<see cref="Held"/>). A read by <c>source</c> holds facts of its own
        /// (<see cref="SourceReach"/>).
        /// </summary>
        /// <param name="root">The read's first name.</param>
        /// <param name="step">The step it reads.</param>
        /// <param name="rest">The segments after what named the step.</param>
        /// <param name="start">The read as written up to them.</param>
        private StepReach Reach(string root, Entry step, IReadOnlyList<FlowExpression.Segment> rest, string start)
        {
            if (root == "source")
            {
                return SourceReach(step, rest, start);
            }

            if (rest is [{ Key: { } fact }, ..] && WorkflowExpressions.StepFacts.Contains(fact, StringComparer.Ordinal))
            {
                IReadOnlyList<FlowExpression.Segment> after = [.. rest.Skip(1)];

                return fact == "latest"
                    ? Held(step, after, $"{start}.{fact}")
                    : new StepReach(Reached.Fact, step, after, $"{start}.{fact}") { Fact = fact, Value = WorkflowExpressions.StepFactReadings[fact] };
            }

            return Held(step, rest, start);
        }

        /// <summary>
        /// What a read by <c>source</c> of <paramref name="step"/>, whose ending raised the handler the read is in, reaches
        /// through <paramref name="rest"/>, by the one table of what the run gives there (<see cref="FlowSourceFacts"/>): a fact
        /// that stands whatever the step's output holds, or whose name the output holds nothing by, is the engine's; every
        /// other name is the output's (<see cref="Held"/>), and one nothing holds that is a step inside a group is
        /// refused as that. Read whole it is an object, the facts and the output's members in it.
        /// </summary>
        private StepReach SourceReach(Entry step, IReadOnlyList<FlowExpression.Segment> rest, string start)
        {
            var held = Held(step, rest, start);

            if (rest is [])
            {
                return held.Kind == Reached.Whole ? held : new StepReach(Reached.Fact, step, rest, start) { Fact = start, Value = JsonSchemaSubset.Reading.Of("object") };
            }

            if (rest[0].Key is not { } name)
            {
                return held;
            }

            if (FlowSourceFacts.Find(name) is { } fact && (fact.Stands == FlowSourceFacts.Standing.Always || !OutputHolds(step, rest[0], start)))
            {
                return new StepReach(Reached.Fact, step, [.. rest.Skip(1)], $"{start}.{name}") { Fact = name, Value = fact.Reading };
            }

            return held.Kind == Reached.None && step.Place?.Member(name) is not null
                ? held with { Refusal = new Said(() => $"'{start}' holds what '{step.Spelt}' itself yielded and how it ended, never a step inside it: have the group gather what '{name}' found") }
                : held;
        }

        /// <summary>Whether what <paramref name="step"/> yields may hold a member <paramref name="named"/>: by what it declares or gathers, or by what its output is typed as.</summary>
        private bool OutputHolds(Entry step, FlowExpression.Segment named, string start)
        {
            var held = Held(step, [named], start);

            if (held.Kind != Reached.Own)
            {
                return held.Kind != Reached.None;
            }

            var refused = false;
            _ = OwnOutput(step, [named], start, new Subject(string.Empty, $"", _ => refused = true));

            return !refused;
        }

        /// <summary>
        /// What a read of <paramref name="step"/>'s output, written <paramref name="start"/>, reaches through
        /// <paramref name="rest"/>, as the run writes that output: a use's is the outputs it declares, each written over
        /// what it gathers of the same name (<c>UseOutputs</c>); a group's is what it gathers, each list gathered from
        /// every member's output by the name (<c>Gather</c>); either is read whole where nothing follows. A step that is no
        /// group has its own output, as its type gives it; a group that gathers nothing and declares no output read has
        /// nothing to read.
        /// </summary>
        private StepReach Held(Entry step, IReadOnlyList<FlowExpression.Segment> rest, string start)
        {
            var path = step.Spelt;

            if (!step.Step.IsGroup)
            {
                return new StepReach(Reached.Own, step, rest, start);
            }

            // The declared outputs of a workflow used as a step are the step's own, once it ends.
            if (step.Step.Use is { } use)
            {
                if (rest is [])
                {
                    return new StepReach(Reached.Whole, step, rest, start);
                }

                if (rest[0].Key is { } output && Found.OutputsOf(step, use)[output].FirstOrDefault() is { } declared)
                {
                    return new StepReach(Reached.Declared, step, [.. rest.Skip(1)], $"{start}.{output}") { Output = declared };
                }
            }

            if (step.Step.Gather.Count == 0)
            {
                return new StepReach(Reached.None, step, rest, start)
                {
                    Refusal = new Said(() => rest is [{ Key: { } named }, ..]
                        ? $"group '{path}' holds no step '{named}' and gathers nothing"
                        : $"group '{path}' gathers nothing: its steps are read by their own names"),
                };
            }

            if (rest is [])
            {
                return new StepReach(Reached.Whole, step, rest, start);
            }

            if (rest[0].Key is { } gathered && Found.GatheredBy(step).Contains(gathered))
            {
                return new StepReach(Reached.Gathered, step, [.. rest.Skip(1)], $"{start}.{gathered}") { Name = gathered };
            }

            return new StepReach(Reached.None, step, rest, start)
            {
                Refusal = new Said(() => rest[0].Key is { } other
                    ? $"group '{path}' holds no step '{other}' and gathers none of that name"
                    : $"what group '{path}' gathers says '{start}' is an object, which is no list to index"),
            };
        }

        /// <summary>
        /// The names a read of <paramref name="group"/>'s output whole reaches (<see cref="Reached.Whole"/>): each output it
        /// declares, then each list it gathers, once.
        /// </summary>
        private static IEnumerable<string> OutputNames(Entry group)
            => (group.Step.Use?.Outputs.Select(output => output.Name) ?? []).Concat(group.Step.Gather).Distinct(StringComparer.Ordinal);

        /// <summary>
        /// The members of <paramref name="group"/> that hold a list it gathers, by the list's name, each in the group's order:
        /// the groups among them whose own output holds one of that name (<see cref="OutputNames"/>) - a use's declared output,
        /// what a nested block gathers. Found once for the group, by going through what each member declares and not through
        /// the members for each name, so what a wide group gathers is read in work linear in its names and its members. A step
        /// that is no group holds what its type gives it (<see cref="OwnHeld"/>).
        /// </summary>
        private ILookup<string, Entry> HoldersOf(Entry group)
        {
            if (!Found.Holders.TryGetValue(group, out var holders))
            {
                var names = Found.GatheredBy(group);

                Found.Holders[group] = holders = MembersOnce(group)
                    .Where(member => member.Step.IsGroup)
                    .SelectMany(member => Work.Each(OutputNames(member)).Where(names.Contains).Select(name => (Name: name, Member: member)))
                    .ToLookup(held => held.Name, held => held.Member, StringComparer.Ordinal);
            }

            return holders;
        }

        /// <summary>
        /// What the steps of <paramref name="group"/> that are no groups hold by their own outputs (<see cref="OwnOutput"/>) of
        /// the lists it gathers: by the list's name, each output a schema names one in, and whether one of them leaves what it
        /// holds unsaid, so a list of any name may be anything. Each output is looked in once, however many steps give it - a
        /// type's is one, and so is a schema file's - and found once for the group, as <see cref="HoldersOf"/> is.
        /// </summary>
        private (ILookup<string, JsonSchemaSubset.Reading> Named, bool Any) OwnHeld(Entry group)
        {
            if (!Found.OwnHeld.TryGetValue(group, out var own))
            {
                var names = Found.GatheredBy(group);
                var silent = new Subject(string.Empty, $"", Report: null);
                var held = new List<(string Name, JsonSchemaSubset.Reading Output)>();
                var any = false;

                var outputs = MembersOnce(group)
                    .Where(member => !member.Step.IsGroup)
                    .Select(member => OwnOutput(member, [], member.Step.Name, silent))
                    .Distinct();

                foreach (var output in outputs)
                {
                    held.AddRange(output.MembersNamed(names, out var open).Select(name => (name, output)));
                    any |= open;
                }

                Found.OwnHeld[group] = own = (held.ToLookup(each => each.Name, each => each.Output, StringComparer.Ordinal), any);
            }

            return own;
        }

        /// <summary>The members of <paramref name="group"/>, in its order, each place once: the first of two of one name, which the check refuses.</summary>
        private IEnumerable<Entry> MembersOnce(Entry group)
            => Work.Each(group.Step.Steps).Select(member => EntryUnder(group, member.Name)).OfType<Entry>().Distinct();

        /// <summary>
        /// What <paramref name="reach"/> yields through the segments after it, each refusal said to
        /// <paramref name="said"/>: a fact as the engine gives it; an output a use declares by what its from yields
        /// (<see cref="DeclaredReading"/>); a gathered list by what its members hold (<see cref="Gathered"/>); a group's
        /// output read whole as an object; a step's own output as its type gives it (<see cref="OwnOutput"/>).
        /// </summary>
        private JsonSchemaSubset.Reading ReachReading(StepReach reach, Subject said)
        {
            switch (reach.Kind)
            {
                case Reached.Fact:
                    return said.Walked(reach.Value!, reach.Written, reach.Rest, $"the engine's fact '{reach.Fact}' of step '{reach.Step.Spelt}'");

                case Reached.Declared:
                    return said.Walked(DeclaredReading(reach.Step, reach.Output!), reach.Written, reach.Rest, $"the output '{reach.Output!.Name}' the workflow '{reach.Step.Step.Use!.Name}' declares");

                case Reached.Gathered:
                    return said.Walked(Gathered(reach.Step, reach.Name!), reach.Written, reach.Rest, $"what group '{reach.Step.Spelt}' gathers");

                case Reached.Whole:
                    return JsonSchemaSubset.Reading.Of("object");

                case Reached.Own:
                    return OwnOutput(reach.Step, reach.Rest, reach.Written, said);

                default:
                    said.Refused($"{reach.Refusal}");
                    return JsonSchemaSubset.Reading.Anything;
            }
        }

        /// <summary>
        /// What the output <paramref name="output"/> <paramref name="use"/> declares yields: its whole from, read where the
        /// use's own check reads it - within the use, once every step of it may have run.
        /// </summary>
        private JsonSchemaSubset.Reading DeclaredReading(Entry use, WorkflowOutput output)
            => string.IsNullOrWhiteSpace(output.From)
                ? JsonSchemaSubset.Reading.Anything
                : Yield(AfterItsSteps(use), output.From, FlowScope.OwnKey.Output(output.Name), report: null);

        /// <summary>
        /// What the output of <paramref name="step"/>, a step that is no group, written <paramref name="start"/>, yields
        /// through <paramref name="rest"/>: a reason step's by the schema file it names, a built-in type's by its built-in
        /// schema - a plan check's items by what its <c>items</c> yields. A type with no output has nothing to read.
        /// </summary>
        private JsonSchemaSubset.Reading OwnOutput(Entry step, IReadOnlyList<FlowExpression.Segment> rest, string start, Subject said)
        {
            var path = step.Spelt;

            if (WorkflowStepTypes.Find(step.Step.Type ?? string.Empty) is not { } type)
            {
                return JsonSchemaSubset.Reading.Anything;
            }

            if (type.Type == "reason")
            {
                return step.Step.Outputs is { } outputs && SchemaOf(outputs, step.Step.WorkflowOf) is { } schema
                    ? said.Walked(schema, start, rest, $"the schema '{outputs}' of step '{path}'")
                    : JsonSchemaSubset.Reading.Anything;
            }

            if (!BuiltIn.Value.TryGetValue(type.Type, out var output))
            {
                said.Refused($"step '{path}', {Article(type.Type)} {type.Type} step, has no output to read");
                return JsonSchemaSubset.Reading.Anything;
            }

            // What a plan check checked is what its items key yields, so a work item it hands a forEach is typed as one.
            if (type.Type == "validate-plan" && rest is [{ Key: "items" }, ..] && step.Step.Items is { } items)
            {
                return said.Walked(Yield(step, items, "items", report: null), $"{start}.items", rest.Skip(1), $"the work items step '{path}' checks");
            }

            return said.Walked(output, start, rest, $"the output of step '{path}', {Article(type.Type)} {type.Type} step,");
        }

        /// <summary>
        /// The list a block gathers under <paramref name="name"/>: the items of that list in each member's output as the run
        /// gathers it, read by the name as any read of it is (<see cref="Held"/>) - a use's declared output by its from, what
        /// a nested group gathers of that name (<see cref="HoldersOf"/>), a step's own output by its type
        /// (<see cref="OwnHeld"/>) - as any one of them. Read once for each group and name, and kept (<see cref="_yielded"/>):
        /// however many steps read what a block gathers, its members are read once.
        /// </summary>
        private JsonSchemaSubset.Reading Gathered(Entry group, string name)
            => _yielded.Of(new(group, name, Own: null, Gathered: true), () =>
            {
                IReadOnlyList<FlowExpression.Segment> under = [new FlowExpression.Segment(name, null)];
                var items = new List<JsonSchemaSubset.Reading>();

                // One step of the reading for each member the list is gathered from, read once.
                foreach (var member in Work.Each(HoldersOf(group)[name]))
                {
                    var list = Held(member, under, member.Step.Name) switch
                    {
                        { Kind: Reached.Declared, Output: { } output } => DeclaredReading(member, output),
                        { Kind: Reached.Gathered, Name: { } gathered } => Gathered(member, gathered),
                        _ => null,
                    };

                    if (list?.Items is { } each)
                    {
                        items.Add(each);
                    }
                }

                var own = OwnHeld(group);

                foreach (var output in Work.Each(own.Named[name]))
                {
                    if (output.Member(name)?.Items is { } each)
                    {
                        items.Add(each);
                    }
                }

                if (own.Any)
                {
                    items.Add(JsonSchemaSubset.Reading.Anything);
                }

                return JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.OrAnything(JsonSchemaSubset.Reading.AnyOf(items)));
            });

        /// <summary>
        /// The schema the reason step's <paramref name="outputs"/> names, as a reading; <see langword="null"/> where no
        /// files are given, the file is not there, or it is no schema the subset reads - each said by whoever reads files.
        /// It is read by the one reading of a schema's text (<see cref="Schemas.JsonSchemaSubset.Whole"/>), the
        /// definitions its references share with the schema files beside it taken in, so a schema holding its work
        /// items by a shared definition types them as the definition says.
        /// </summary>
        private JsonSchemaSubset.Reading? SchemaOf(string outputs, string? workflow = null)
        {
            if (_files is null)
            {
                return null;
            }

            if (!_schemas.TryGetValue((workflow ?? string.Empty, outputs), out var reading))
            {
                reading = _files(outputs, workflow) is { } text
                    && Schemas.JsonSchemaSubset.Whole(text, beside => WorkflowFiles.RootOf(_files(WorkflowFiles.Beside(outputs, beside), workflow))) is { Schema: { } whole, Problems.Count: 0 }
                        ? Schemas.JsonSchemaSubset.Read(whole)
                        : null;

                _schemas[(workflow ?? string.Empty, outputs)] = reading;
            }

            return reading;
        }

        /// <summary><paramref name="steps"/> split after the first <paramref name="names"/> of them, each a name (<see cref="FlowExpression.Path.Names"/>): what those write, and what is left.</summary>
        private static (string Written, IReadOnlyList<FlowExpression.Segment> Left) Split(IReadOnlyList<FlowExpression.Segment> steps, int names)
            => (string.Concat(steps.Take(names).Select(step => $".{step.Key}")), [.. steps.Skip(names)]);

        /// <summary>The article a type's name takes: <c>an orient step</c>, <c>a build step</c>.</summary>
        private static string Article(string type) => type[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a";

        /// <summary>
        /// Checks every placeholder of the files a step is asked with - a reason step's <c>prompt</c> and
        /// <c>resumePrompt</c>, a pull request's <c>body</c> - against what the step can read from where it sits, each
        /// said at the line it first stands on: a name nothing provides, a path no schema holds, a name only another
        /// prompt reads, and in a <c>prompt</c>, which the first iteration is asked with too, the iteration before. A
        /// skill a reason step's prompt names is looked for by whoever reads the skills; a body is a template the engine
        /// fills and no agent reads, and reads what a step's own keys read.
        /// </summary>
        private void Prompts(Entry entry)
        {
            var step = entry.Step;
            var asked = new[]
            {
                ("prompt", step.Type == "reason" ? step.Prompt : null, ReadIn.StepPrompt),
                ("resumePrompt", step.Type == "reason" ? step.ResumePrompt : null, ReadIn.StepPrompt),
                ("body", step.Type == "pull-request" ? step.Body : null, ReadIn.Body),
            };

            foreach (var (key, declared, readIn) in asked)
            {
                if (declared is null)
                {
                    continue;
                }

                // A file read through an input of a used workflow is, at this place, the file the use fills that
                // input with; a file the step names itself is read as it is written, in its own workflow's directory.
                var file = AskedFile(entry, declared);
                FormattableString what = $"{entry.Spelt}.{key}";

                Placeholders($"step '{entry.Spelt}' {key} '{file}'", file, step.WorkflowOf, what, entry, (read, at) =>
                {
                    if (read.Root == "previous" && key == "prompt")
                    {
                        _problems.Add($"{at} reads '{read.Whole}': a prompt is what the first iteration is asked with too, which has none before it; the iteration before is read in a resumePrompt");
                        return;
                    }

                    CheckRead(entry, null, read, what, readIn);
                });
            }
        }

        /// <summary>
        /// The file a step is asked with, as its <paramref name="declared"/> key names it at this place: the key's own
        /// path where it names one, and where it reads an input of a used workflow - the one way a step is asked with a
        /// file it does not name (V63) - the file the use around it fills that input with, or the key as written where
        /// no fill is there to read, for the rule that refuses it says the rest.
        /// </summary>
        private string AskedFile(Entry entry, string declared)
            => declared.Contains('{') && InputRead(entry, declared, FlowInput.FileKind) is { Given: { } file }
                ? file
                : declared;

        /// <summary>
        /// Checks every skill a reason step's <c>prompt</c> and <c>resumePrompt</c> name, each at the line it first
        /// stands on: the lookup's answer - no such skill, with every place looked for it, or one that is there and
        /// cannot be used, its <c>allowed-tools</c> held to the capabilities of the step's agent - and a skill named
        /// twice in one prompt, for once is enough. Where the caller gave no lookup none is looked for, and where no
        /// files are given no prompt is read.
        /// </summary>
        private void Skills(Entry entry)
        {
            var step = entry.Step;

            if (step.Type != "reason")
            {
                return;
            }

            foreach (var (key, named) in new[] { ("prompt", step.Prompt), ("resumePrompt", step.ResumePrompt) })
            {
                if (named is null || AskedFile(entry, named) is not { } file || _files?.Invoke(file, step.WorkflowOf) is not { } text)
                {
                    continue;
                }

                var lines = new Dictionary<string, List<int>>(StringComparer.Ordinal);
                var written = text.Split('\n');

                for (var line = 0; line < written.Length; line++)
                {
                    // Every placeholder of the line, not the reads it yields once each: a skill named twice on one line
                    // is named twice.
                    foreach (var piece in FlowTemplate.Pieces(written[line]).TakeWhile(each => each.Kind != FlowTemplate.PieceKind.Unclosed))
                    {
                        if (piece.Kind != FlowTemplate.PieceKind.Placeholder || piece.Name.Length == 0 || !AgentSkills.Names(piece.Name))
                        {
                            continue;
                        }

                        if (AgentSkills.NameIn(piece.Name, out var unnamed) is not { } name)
                        {
                            _problems.Add($"step '{entry.Path}' {key} '{named}' line {line + 1} names {unnamed}");
                            continue;
                        }

                        (lines.TryGetValue(name, out var at) ? at : lines[name] = []).Add(line + 1);
                    }
                }

                foreach (var (name, at) in lines)
                {
                    if (_skills is { } skills)
                    {
                        // The capabilities of the definition the step works by: its own, or the one the work it goes on
                        // with began with.
                        var (root, definition) = WorksAs(entry);
                        var may = definition?.May ?? AgentDefinition.AllCapabilities;

                        // The step's path is made only where the skill holds a problem that says it.
                        foreach (var problem in SkillOf(skills, name) is { } found
                            ? found.ProblemsFor(new Said(() => entry.Path), root.Agent, may)
                            : [$"{key} '{named}' line {at[0]} names {{skill.{name}}}, and {skills.Missing(name)}"])
                        {
                            _problems.Add(problem);
                        }
                    }

                    if (at.Count > 1)
                    {
                        _problems.Add($"{key} '{named}' names {{skill.{name}}} {ReportText.Times(at.Count)} (lines {ReportText.Listed(at.Select(number => number.ToString(System.Globalization.CultureInfo.InvariantCulture)), "and")}): once is enough");
                    }
                }
            }
        }

        /// <summary>
        /// The skill <paramref name="name"/> names, as <paramref name="skills"/> finds it, or <see langword="null"/> where no
        /// place has it: looked for once for the check - its file read, its folder walked and its digests taken - and one
        /// answer for every step that names it.
        /// </summary>
        private AgentSkillFound? SkillOf(AgentSkills skills, string name)
            => _foundSkills.TryGetValue(name, out var found) ? found : _foundSkills[name] = skills.Find(name);

        /// <summary>
        /// Reads every agent definition the flow names, whatever the configuration: a reason step's, the advisor's and
        /// the reporter's. Its file's problems and its body's placeholders are said whatever providers were given, for
        /// they are the definition's own and not the configuration's half.
        /// </summary>
        private void AgentBodies()
        {
            foreach (var entry in _entries.Where(entry => entry.Step.Type == "reason"))
            {
                _ = DefinitionOf(entry.Step.Agent, entry.Step.WorkflowOf);
            }

            foreach (var (advisor, _, workflow, _) in Advisors())
            {
                _ = DefinitionOf(advisor.Agent, workflow);
            }

            if (_definition.Reporter is { } reporter)
            {
                _ = DefinitionOf(reporter.Agent);
            }
        }

        /// <summary>
        /// V43 and V45: the advisor's prompt and the reporter's two are checked as a step's are, from no place in the flow
        /// - they are asked about the run, and are run in none of it - so none of them reads a step by name. The advisor a
        /// use that governs itself declares is read in its own workflow's directory, inside the use: its names are that
        /// workflow's own.
        /// </summary>
        private void AgentPrompts()
        {
            foreach (var (advisor, where, workflow, use) in Advisors())
            {
                AgentPrompt(where, "prompt", advisor.Prompt, ReadIn.AdvisorPrompt, FlowPromptRoots.Advisor, "the advisor's prompt reads no step by name; what the run stored of the steps a question is about is {question.record}", use, workflow);
            }

            if (_definition.Reporter is { } reporter)
            {
                const string Unnamed = "the reporter's prompts read no step by name; the run's directory, {status.records}, is all the reporter reads";

                AgentPrompt(Said.Of("reporter"), "statusPrompt", reporter.StatusPrompt, ReadIn.StatusPrompt, FlowPromptRoots.Reporter, Unnamed);
                AgentPrompt(Said.Of("reporter"), "askPrompt", reporter.AskPrompt, ReadIn.AskPrompt, FlowPromptRoots.Reporter, Unnamed);
            }
        }

        /// <summary>
        /// Checks one prompt of the advisor's or the reporter's, <paramref name="agent"/>'s <paramref name="key"/>: a read
        /// of the run's own names as a step's is, from the top of the flow after every step - or, for the advisor a use
        /// that governs itself declares, from inside <paramref name="use"/>, its file read in <paramref name="workflow"/>'s
        /// directory - and a read of a step by name refused for <paramref name="unnamed"/>. A read of a root its fill gives
        /// nothing of (<paramref name="roots"/>) is refused, in the words of its root's own rule where that refuses it too.
        /// </summary>
        private void AgentPrompt(Said agent, string key, string file, ReadIn readIn, FlowPromptRoots roots, string unnamed, Entry? use = null, string? workflow = null)
        {
            var asked = use is null
                ? new Entry(new WorkflowStep { Name = $"{agent}" }, Place: null, AfterEveryStep, null, () => $"{agent}")
                : new Entry(new WorkflowStep { Name = "advisor" }, Place: null, AfterEveryStep, use, () => $"{use.Path}.advisor");
            FormattableString what = $"{agent}.{key}";

            Placeholders($"{agent} {key} '{file}'", file, workflow, what, asked, (read, at) =>
            {
                if (!WorkflowExpressions.IsRoot(read.Root))
                {
                    _problems.Add($"{at} reads '{read.Whole}': {unnamed}");
                    return;
                }

                var before = _problems.Count;

                CheckRead(asked, null, read, what, readIn);

                // A function's word, and the member an any(...) tests, are the expression's own, and no root a fill gives.
                if (_problems.Count == before && read.Root is not ("it" or "empty" or "any" or "union") && !roots.Gives(read.Root))
                {
                    _problems.Add($"{at} reads '{read.Whole}', {roots.Ungiven}");
                }
            });
        }

        /// <summary>
        /// Checks each placeholder of <paramref name="file"/> once (<see cref="CheckedPlaceholders"/>), each read by
        /// <paramref name="check"/> and the placeholder typed as <paramref name="entry"/> reads it, said at the line it first
        /// stands on (<paramref name="where"/> and the line): a refusal that names <paramref name="what"/>, the key it is
        /// read in, names the file and the line instead. A file not written whole is refused for it and read no further;
        /// without the files, none is read. <paramref name="owner"/> is the workflow whose directory holds the file,
        /// where it is one of a used workflow's.
        /// </summary>
        private void Placeholders(FormattableString where, string file, string? owner, FormattableString what, Entry entry, Action<WorkflowExpressions.Read, FormattableString> check)
        {
            if (_files?.Invoke(file, owner) is not { } text)
            {
                return;
            }

            if (WorkflowExpressions.TemplateSyntaxProblem(text) is { } broken)
            {
                _problems.Add($"{where} is not written whole: {broken}, and nothing it reads past there would be checked");
                return;
            }

            var seen = new PlaceholdersSeen();
            var lines = text.Split('\n');

            for (var line = 0; line < lines.Length; line++)
            {
                FormattableString at = $"{where} line {line + 1}";
                var before = _problems.Count;

                CheckedPlaceholders(lines[line], what, seen, entry, key: null, read => check(read, at));

                for (var index = before; index < _problems.Count; index++)
                {
                    if (_problems[index].StartsWith($"'{what}' ", StringComparison.Ordinal))
                    {
                        _problems[index] = $"{at}{_problems[index][$"'{what}'".Length..]}";
                    }
                }
            }
        }

        /// <summary>
        /// Checks the placeholders of <paramref name="text"/> as the fill parses each (<see cref="WorkflowExpressions.PlaceholderReads"/>):
        /// every path a placeholder's expression reads, whichever side of an operator it stands on, is a read of its own given
        /// to <paramref name="check"/> - so each meets its own root's rules, and none is read under another's - and a skill's
        /// name as it is written. A placeholder the grammar refuses is refused here, in the grammar's words, as the fill would
        /// refuse it where the step starts, and reads nothing. One none of whose reads was refused is then typed whole, as the
        /// fill reads it (<see cref="PlaceholderTyped"/>), so an operator given what it does not take is refused here and never
        /// left for the fill to refuse mid-run. Each placeholder and each read is given once, of the text or of the file
        /// <paramref name="seen"/> keeps for.
        /// </summary>
        /// <param name="text">A template's text, or one line of a prompt file.</param>
        /// <param name="what">The key the text is read in, as a refusal names it.</param>
        /// <param name="seen">The placeholders and the reads given already, and the reads refused.</param>
        /// <param name="entry">The step the text is read as, whose place each path is typed from.</param>
        /// <param name="key">The key whose scope the names are found in (<see cref="ScopeOf"/>); null for a template's own.</param>
        /// <param name="check">Checks one read, adding a problem where it is refused.</param>
        private void CheckedPlaceholders(string text, FormattableString what, PlaceholdersSeen seen, Entry entry, string? key, Action<WorkflowExpressions.Read> check)
        {
            foreach (var name in WorkflowExpressions.PlaceholderNames(text).Where(name => seen.Names.Add(name)))
            {
                if (WorkflowExpressions.PlaceholderReads(name, out var grammar) is not { } made)
                {
                    _problems.Add($"'{what}' reads '{name}', which is not written whole: {grammar}");
                    continue;
                }

                var refused = false;

                foreach (var read in made)
                {
                    if (seen.Reads.Add(read.Given))
                    {
                        var before = _problems.Count;

                        check(read);

                        if (_problems.Count > before)
                        {
                            _ = seen.Refused.Add(read.Given);
                        }
                    }

                    refused |= seen.Refused.Contains(read.Given);
                }

                // A skill's name is handed over unparsed, and is no value to type.
                if (!refused && !AgentSkills.Names(name))
                {
                    PlaceholderTyped(entry, key, name, what);
                }
            }
        }

        /// <summary>
        /// Types one placeholder whole as the fill reads it - <paramref name="name"/>, what its braces hold, parsed as an
        /// expression - by the one typing of an expression (<see cref="FlowExpression.TypeOf"/>): each path it reads held to
        /// what holds it, its indexes walked as items, from where <paramref name="entry"/> sits, and each operator to what it
        /// takes. A path's refusal is said whole where the path is read, an operator's after the placeholder:
        /// <c>'x' reads '!input.target', whose expression applies ! to ...</c>. Whatever it yields fills the text, so the whole
        /// is held to no kind.
        /// </summary>
        /// <param name="entry">The step the placeholder is read as.</param>
        /// <param name="key">The key whose scope its names are found in (<see cref="ScopeOf"/>); null for a template's own.</param>
        /// <param name="name">What the placeholder's braces hold, one the grammar parses.</param>
        /// <param name="what">The key the placeholder is read in, as a refusal names it.</param>
        private void PlaceholderTyped(Entry entry, string? key, string name, FormattableString what)
        {
            var own = FlowScope.OwnKey.Of(key);

            _ = FlowExpression.Parse(name).TypeOf(
                path => Reading(entry, key, path.Root, path.Steps, path.Whole, what, own, template: true, Report),
                problem => Report($"'{what}' reads '{name}', whose expression {problem}"));
        }

        /// <summary>The placeholders and the reads one template text, or one prompt file, has given already - each is checked once - and the reads refused.</summary>
        private sealed class PlaceholdersSeen
        {
            /// <summary>What each placeholder given holds, as its braces hold it.</summary>
            public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

            /// <summary>Each read given, by what tells two apart (<see cref="WorkflowExpressions.Read.Given"/>).</summary>
            public HashSet<(string, bool, bool)> Reads { get; } = [];

            /// <summary>Each read given that its check refused: a placeholder that makes one is typed no further.</summary>
            public HashSet<(string, bool, bool)> Refused { get; } = [];
        }

        /// <summary>
        /// A pull request's <c>base</c>, which <c>orient</c>, the first step, fills to say <c>orient.baseBranch</c> before
        /// any other step has run: it reads nothing but the run's inputs and <c>run.name</c>, and every pull request of the
        /// flow names the same one, since <c>orient.baseBranch</c> is one branch every step reads.
        /// </summary>
        private void PullRequests()
        {
            var requests = _entries.Where(entry => entry.Step.Type == "pull-request").ToList();

            foreach (var request in requests)
            {
                if (request.Step.Base is not { } named || WorkflowExpressions.TemplateSyntaxProblem(named) is not null)
                {
                    continue;
                }

                // Each path a placeholder reads, on either side of an operator, as the fill parses it: one the grammar refuses
                // is refused where the key is checked.
                foreach (var read in WorkflowExpressions.FilledReads(named).Where(read => read.Whole != "run.name"))
                {
                    if (read.Root != "input")
                    {
                        _problems.Add($"step '{request.Path}' opens its pull request against {{{read.Whole}}}: a pull request's base reads nothing but the run's inputs and run.name, so that orient, the first step, fills orient.baseBranch with it before any other step has run");
                    }
                    else if (UseOf(request, own: null) is { Step.Use: { } use })
                    {
                        // Inside a used workflow an input is the use's (V61), and the base is filled from the run's own
                        // before any use is opened: the read would name one input and be filled with another.
                        _problems.Add($"step '{request.Path}' opens its pull request against {{{read.Whole}}}, and is a step of the workflow '{use.Name}' used as a step: orient fills orient.baseBranch from the run's own inputs before any use is opened, and an input inside a used workflow is the one its use fills - name the branch, or read the run's input in a pull request of the run's own workflow");
                    }
                }
            }

            foreach (var other in requests.Skip(1).Where(other => !string.Equals(other.Step.Base, requests[0].Step.Base, StringComparison.Ordinal)))
            {
                _problems.Add($"steps '{requests[0].Path}' and '{other.Path}' open pull requests against different bases, {Base(requests[0])} and {Base(other)}; orient.baseBranch is one branch, which every step of the flow reads");
            }

            static string Base(Entry request) => request.Step.Base is { } named ? $"'{named}'" : "the remote's default branch";
        }

        /// <summary>
        /// The remote the run's branch goes to (<see cref="FlowCheckout.Remote"/>), which its pushes send it to and its pull
        /// request is opened on, is one: every push step that names a remote names the same one, so which repository that is
        /// never turns on which push step is declared first. A push step that names none goes to that one.
        /// </summary>
        private void Pushes()
        {
            var named = _entries.Where(entry => entry.Step.Type == "push" && entry.Step.Remote is not null).ToList();

            foreach (var other in named.Skip(1).Where(other => !string.Equals(other.Step.Remote, named[0].Step.Remote, StringComparison.Ordinal)))
            {
                _problems.Add($"steps '{named[0].Path}' and '{other.Path}' push to different remotes, '{named[0].Step.Remote}' and '{other.Step.Remote}'; the run's branch goes to one remote, which every push sends it to and its pull request is opened on");
            }
        }
    }
}
