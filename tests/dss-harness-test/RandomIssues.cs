using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A run drawn from a seed whose steps meet older issues: up to six triages over up to three issues, each answering anything a
/// triage may - fix, ask, list, next, unproven, a repeat of another's or a join - urgent or not; fixes that pass, fail and are
/// given up, and some that do not hold; and a person who answers at any moment, in a session or between two. What comes of it is
/// held to the rules a person would state of it (<see cref="OlderIssueRules"/>), which read the run's instances and questions
/// and what the kit answered, and nothing of how the engine decides.
/// </summary>
/// <remarks>
/// Everything from outside the engine happens as a pass of it ends, on its own thread, and every choice is drawn from the seed
/// and the name of what it is about, never from how many were made before: so the run another engine takes up at every pause
/// makes the same choices as the one a single engine drives, and the two end alike.
/// </remarks>
internal sealed class RandomIssues : IFlowStepRunner, IFlowRunnerFacts
{
    /// <summary>How a run of a seed is driven.</summary>
    internal enum Driven
    {
        /// <summary>By one engine.</summary>
        ByOne,

        /// <summary>By another engine from the run's records at every pause.</summary>
        ResumedAtEachPause,

        /// <summary>Stopped once a triage has ended, by chance, and taken up by another engine.</summary>
        StoppedAfterTriages,

        /// <summary>Its process ended at a write of its records, drawn from all it makes, which lands or not, and taken up by another engine.</summary>
        CutAmongItsWrites,
    }

    /// <summary>The most sessions a run may take: each answers a question, or takes a stop up, and a run of so few issues asks far fewer.</summary>
    private const int Sessions = 80;

    /// <summary>How long a session may go on with no pass of it ending: the last resort of a stall, never what a session may take.</summary>
    private static readonly TestBound Bound = TestBound.Hang;

    /// <summary>How many passes of a session may end one after another with nothing at work: past them it waits on what never comes.</summary>
    private const int Idle = 2000;

    /// <summary>The most triages the kit's reports raise; a report made after them says nothing.</summary>
    private const int Triages = 6;

    private static readonly string[] Titles = ["the parser drops a line", "the lexer reads twice", "the writer never flushes"];

    private readonly int _seed;
    private readonly Driven _driven;
    private readonly WorkflowDefinition _definition;
    private readonly string _text;
    private readonly TimerClock _clock = new();
    private readonly List<Asked> _asked = [];
    private readonly HashSet<string> _offered = new(StringComparer.Ordinal);
    private readonly HashSet<string> _stoppedFor = new(StringComparer.Ordinal);
    private readonly List<string> _done = [];
    private FlowCoordinator? _engine;
    private int _reported;
    private bool _inSession;
    private bool _stopping;
    private bool _updated;
    private string? _keptOtherwise;
    private CrashingRecords? _crashing;
    private int _writes;
    private Func<FlowUpdatesFile?>? _updates;
    private CancellationTokenSource? _process;
    private FlowCoordinator.ScheduleView? _view;
    private int _passes;
    private int _idle;

    private RandomIssues(int seed, Driven driven)
    {
        (_seed, _driven) = (seed, driven);
        _text = Drawn();
        _definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", _text);
        _definition = !Plans ? _definition : _definition with { Amend = new FlowAmend("request", 5, null, PlansInAGroup ? "planning.replan" : "replan", PlansInAGroup ? "weigh" : null, PlansInAGroup ? "planning.replan.latest.scope" : "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null) };
        Rules = new(seed);
    }

    /// <summary>What was seen of the run, and the rules it is held to.</summary>
    private OlderIssueRules Rules { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Drives the run of <paramref name="seed"/> as <paramref name="driven"/> says, to its end, holding it to the rules at every
    /// pause and at its end. How it ended, in words that name what became of each issue, each fix and each question; and what was
    /// done till then, in order, with how each step stands.
    /// </summary>
    public static async Task<(string Ended, string Done)> DriveAsync(int seed, Driven driven)
    {
        var run = new RandomIssues(seed, driven);

        try
        {
            var ended = await run.DriveAsync().ConfigureAwait(false);
            var otherwise = SaidKeys.EnginesSoFar();
            Assert.True(otherwise.Count == 0, string.Join("\n", otherwise));
            return (ended, $"{string.Join('\n', run._done)}\n\nHow it stands:\n{OlderIssueRules.Standing(run._engine!)}");
        }
        catch (Exception failed) when (!Token.IsCancellationRequested)
        {
            var otherwise = string.Concat(SaidKeys.EnginesSoFar().Append(run._keptOtherwise).Where(kept => kept is not null && !failed.Message.Contains(kept, StringComparison.Ordinal)).Select(kept => $"\n{kept}"));
            throw new InvalidOperationException($"the issues of seed {Number(seed)}, driven {driven}: {failed.Message}{otherwise}\n\nWhat was done:\n{string.Join('\n', run._done)}\n\nHow it stands:\n{(run._engine is { } engine ? OlderIssueRules.Standing(engine) : "no engine")}\n\nIts steps:\n{string.Join('\n', run._definition.Steps.Where(step => step.DependsOn is { Count: > 0 }).Select(step => $"{step.Name} after {string.Join(", ", step.DependsOn!)}"))}", failed);
        }
    }

    /// <summary>Whether the run is one of fewer issues, met again more often, whose fixes fail and are given up more often: every second seed, for what comes of a decision long after it is too seldom met else.</summary>
    private bool Lean => _seed % 2 == 1;

    /// <summary>
    /// Whether the run meets its issues in the order that tries a decision longest, every fourth seed: one a person is asked of,
    /// another that is fixed, the first again as a repeat or a join of that other, and again after it; everything else is drawn.
    /// </summary>
    private bool Steered => _seed % 4 == 3 && !WorkedAroundThenJoined && !InASetOrder;

    /// <summary>Whether, of those, the fix of the other fails and is given up while the triage that repeats or joins it still answers: every eighth seed.</summary>
    private bool GivesUpEarly => (_seed % 8 == 7 && !WorkedAroundThenJoined && !InASetOrder) || DecidedThenListed;

    /// <summary>The first of the seeds whose triages answer more (<see cref="Wide"/>).</summary>
    internal const int FirstWide = 20_000;

    /// <summary>
    /// Whether the triages answer as they end, of what stands then, naming an issue by the id the run tells it by as often as by
    /// its triage, and what their issue is beside any course that takes it, a join too; and a step may report two issues at once.
    /// Every seed from <see cref="FirstWide"/>: those before it draw as they did.
    /// </summary>
    private bool Wide => _seed >= FirstWide;

    /// <summary>The first of the seeds whose workflow may give a fix up itself (<see cref="GivesUpUnasked"/>).</summary>
    internal const int FirstUnasked = 1_000_000;

    /// <summary>
    /// Whether the workflow answers the recovery's bound itself, so a fix that did not hold is given up with nobody asked: every
    /// second seed from <see cref="FirstUnasked"/>, by chance; those before it draw as they did.
    /// </summary>
    private bool GivesUpUnasked => _seed >= FirstUnasked && Of("the bound is answered", 2) == 0;

    /// <summary>The first of the seeds that draw all a run may meet beside its issues (<see cref="Full"/>).</summary>
    internal const int FirstFull = 2_000_000;

    /// <summary>
    /// Whether the run may end over a failure and go on in another session, its triages fail too, an issue was ignored in an
    /// earlier run, work items meet issues, and the plan of them is updated meanwhile: each by chance, of every seed from
    /// <see cref="FirstFull"/>; those before it draw as they did.
    /// </summary>
    private bool Full => _seed >= FirstFull;

    /// <summary>Whether, of those, a failure of a fix ends the run, which the next session takes up again.</summary>
    private bool StopsOverAFix => HandlesAHandler || (Full && Of("a failed fix stops", 2) == 0);

    /// <summary>Whether, of those, one is given a workaround, and another step then stops on an issue of the same cause.</summary>
    private bool WorkedAroundThenJoined => Full && !InASetOrder && Of("a workaround is joined", 5) == 0;

    /// <summary>Whether, of those, a person ignored the first of the titles in an earlier run.</summary>
    private bool IgnoredEarlier => Full && !WorkedAroundThenJoined && !InASetOrder && Of("ignored earlier", 4) == 0;

    /// <summary>Whether, of those, work items are built too, whose steps meet issues, and an update of their plan may come.</summary>
    private bool Plans => OpenedAgain || (Full && Of("plans", 3) == 0);

    /// <summary>Whether, of those, the recovery works in an agent of its own, as each work item does.</summary>
    private bool MendsInAnAgent => Plans && Of("mends in an agent", 2) == 0;

    /// <summary>The first of the seeds whose recovery and planning meet issues of their own too (<see cref="Within"/>).</summary>
    internal const int FirstWithin = 2_500_000;

    /// <summary>
    /// Whether steps of a visit of the recovery, and of the planning an update holds the run for, meet issues too, and the recovery
    /// takes the main tree into the agent of the step it sends back: of every seed from <see cref="FirstWithin"/>; those before
    /// it draw as they did.
    /// </summary>
    private bool Within => _seed >= FirstWithin;

    /// <summary>Whether, of those, the plan and its update are made in a group of their own, whose steps meet issues too while an update holds the run.</summary>
    private bool PlansInAGroup => OpenedAgain || (Within && Plans && Of("plans in a group", 2) == 0);

    /// <summary>Whether, of those that draw all, a step of the recovery's own meets issues too.</summary>
    private bool LooksAsItMends => Within && !InASetOrder && Of("looks as it mends", 3) == 0;

    /// <summary>Whether that step works in the agent the recovery made, where it makes one.</summary>
    private bool LooksInItsAgent => LooksAsItMends && MendsInAnAgent && Of("looks in its agent", 2) == 0;

    /// <summary>The first of the seeds whose handlers meet issues of their own (<see cref="Handled"/>).</summary>
    internal const int FirstHandled = 3_000_000;

    /// <summary>
    /// Whether handlers run too, and meet issues: one that puts a check's failure right and sends the run back to it, one that
    /// follows its success, one that follows the end of a step an issue may stop, and one that repairs a work item: of every seed
    /// from <see cref="FirstHandled"/>; those before it draw as they did.
    /// </summary>
    private bool Handled => _seed >= FirstHandled;

    /// <summary>The first of the seeds whose handlers are depended on, fail, and are passed by, in a group (<see cref="HandledInAGroup"/>).</summary>
    internal const int FirstHandledInAGroup = 3_500_000;

    /// <summary>
    /// Whether a group runs too whose check has two handlers of its failure - one that says no <c>then</c>, on which a step of the
    /// group depends, and which may meet issues or fail itself and is put right by the recovery; and one its <c>when</c> passes by -
    /// beside a step that may fail the group meanwhile: of every seed from <see cref="FirstHandledInAGroup"/>; those before it draw as
    /// they did.
    /// </summary>
    private bool HandledInAGroup => _seed >= FirstHandledInAGroup;

    /// <summary>
    /// Whether, of those of <see cref="HandledInAGroup"/>, a step of the planning is over with two issues it only listed when one of them
    /// is fixed for a later step, the other decided on by a person for a second and fixed for a third, and an update opens the planning
    /// again just before that last fix ends: every fourth seed, by chance. The first five triages are set, and all else is drawn.
    /// </summary>
    private bool OpenedAgain => HandledInAGroup && Of("opened again", 4) == 0;

    /// <summary>
    /// Whether, of those of <see cref="HandledInAGroup"/>, the step that makes a plan of an issue meets issues that stop it: the one
    /// it plans, under its own title or another, that of another plan, or one of its own; and a person has plans made more often.
    /// </summary>
    private bool PlansAreStopped => HandledInAGroup && !InASetOrder && Of("a plan is stopped", 3) == 0;

    /// <summary>The first of the seeds that draw what was found by reading alone (<see cref="HandlesAHandler"/>).</summary>
    internal const int FirstAimed = 4_000_000;

    /// <summary>
    /// Whether, of the seeds from <see cref="FirstAimed"/>, a handler has a handler of its own failure, and the run ends, over a failed fix,
    /// before the first of them began: every second seed, by chance; those before draw as they did.
    /// </summary>
    private bool HandlesAHandler => _seed >= FirstAimed && !OpenedAgain && Of("aimed at", 2) == 0;

    /// <summary>Whether the first issues of the run are met, and answered, in a set order.</summary>
    private bool InASetOrder => OpenedAgain || HandlesAHandler;

    /// <summary>How many issues such a run meets in the set order.</summary>
    private int SetIssues => OpenedAgain ? 5 : 1;

    /// <summary>Whether a fix of the recovery has failed in the kit.</summary>
    private bool _mendFailed;

    /// <summary>
    /// Whether, of those, one a person decides on is met again as what another triage only listed, every fourth seed: one is
    /// asked of them and given up at once, another is listed, and the first is met again as that other.
    /// </summary>
    private bool DecidedThenListed => Wide && _seed % 4 == 1 && !WorkedAroundThenJoined && !InASetOrder;

    /// <summary>
    /// Whether, of those, one is asked about while another triage of it waits for the issue it joined, every fourth seed: that
    /// one ends last of the three, and has nothing fixed.
    /// </summary>
    private bool AskedBesideAWait => Wide && _seed % 4 == 2 && !WorkedAroundThenJoined && !InASetOrder;

    /// <summary>A number from 0 below <paramref name="below"/>, drawn from the seed and <paramref name="what"/>.</summary>
    private int Of(string what, int below)
    {
        var mixed = 2_166_136_261u;

        foreach (var letter in $"{Number(_seed)}|{what}")
        {
            mixed = unchecked((mixed ^ letter) * 16_777_619u);
        }

        mixed ^= mixed >> 15;
        mixed = unchecked(mixed * 2_246_822_519u);
        mixed ^= mixed >> 13;
        return (int)(mixed % (uint)below);
    }

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The workflow of the seed: its reporters, some waiting for others, the triage, the planner, the recovery, and the step that waits for the issues.</summary>
    private string Drawn()
    {
        var reporters = (OpenedAgain ? 3 : 2) + Of("reporters", OpenedAgain ? 3 : 4);
        var steps = new List<string>();

        for (var at = 0; at < reporters; at++)
        {
            var after = Enumerable.Range(0, at).Where(before => ((Steered || DecidedThenListed || OpenedAgain) && before == at - 1) || (Of($"r{at} after r{before}", 3) == 0 && !(AskedBesideAWait && at < 3))).Select(before => $"r{before}").Concat(OpenedAgain && at == 0 ? ["planning"] : []).ToList();
            steps.Add($"  - name: r{at}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n{(after.Count == 0 ? string.Empty : $"    dependsOn: [{string.Join(", ", after)}]\n")}");
        }

        return $"name: flow\nmaxReasoningAgents: 6\n{(GivesUpUnasked ? "answers:\n  recoveryBound: skip\n" : string.Empty)}{(Plans ? $"maxOpenAgents: {Number(2 + Of("open agents", 3))}\ninputs:\n  - name: request\n    default: ''\n" : string.Empty)}recover:\n  onSuccess: failed-step\n  onFailure: {(StopsOverAFix ? "stop" : "pause")}\n"
            + $"  maxVisits: {Number(Lean ? 1 : 1 + Of("visits", 2))}\n"
            + "  steps:\n    - name: mend\n      type: orient\n      when: \"source.direction != 'none'\"\n"
            + (MendsInAnAgent ? "      dependsOn: [fixer]\n    - name: fixer\n      type: create-agent\n      agent: builder\n    - name: mended\n      type: delete-agent\n      of: fixer\n" + (!Within || Of("closes the fixer last", 3) == 0 ? "      always: true\n" : string.Empty) + $"      dependsOn: [{(LooksInItsAgent ? "past" : "mend")}]\n" : string.Empty)
            + (LooksAsItMends ? $"    - name: look\n      type: reason\n      prompt: work.md\n      outputs: work.json\n      onPreExisting: triage\n      dependsOn: [mend]\n{(LooksInItsAgent ? "      in: fixer\n" : string.Empty)}{(Of("a failed look", 2) == 0 ? "      onFailure: pause\n      skippable: true\n" : string.Empty)}    - name: past\n      type: orient\n      dependsOn: [look]\n" : string.Empty)
            + (Within && Plans ? "    - name: take-in\n      type: refresh\n      of: source\n      all: true\n" : string.Empty)
            + "steps:\n"
            + string.Concat(steps)
            + (Handled ? $"  - name: check\n    type: orient\n{(Of("the check waits", 2) == 0 ? "    dependsOn: [r0]\n" : string.Empty)}"
                + "  - name: amend\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    on: {step: check, outcome: failure}\n    then: check\n    maxVisits: 9\n"
                + "  - name: cite\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    on: {step: check, outcome: success}\n"
                + "  - name: told\n    type: orient\n    on: {step: r1, outcome: success}\n"
                + "  - name: after\n    type: orient\n    dependsOn: [check]\n" : string.Empty)
            + (HandledInAGroup ? InAGroup() : string.Empty)
            + (PlansInAGroup ? WithARepair(PlannedInAGroup) : Plans ? WithARepair(Planned) : string.Empty)
            + $"  - name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true\n    dependsOn: [{string.Join(", ", Enumerable.Range(0, reporters).Select(at => $"r{at}").Concat(Handled ? ["check"] : []))}]\n"
            + "  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n    skippable: true\n    onFailure: " + (Full ? new[] { "continue", "pause", "stop" }[Of("a failed triage", 3)] : "continue") + "\n    commit: abc123\n"
            + "  - name: plans\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n    onPreExisting: triage\n";
    }

    /// <summary>The group of <see cref="HandledInAGroup"/>: what its failure does, and what of it waits for a reporter, are drawn.</summary>
    private string InAGroup()
        => $"  - name: work\n{new[] { string.Empty, "    onFailure: continue\n", "    onFailure: pause\n" }[Of("a failed group", 3)]}    steps:\n"
            + $"      - name: verify\n        type: orient\n"
            + "      - name: heal\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage\n        on: {step: verify, outcome: failure}\n" + (HandlesAHandler ? string.Empty : "        onFailure: recover\n")
            + $"      - name: spare\n        type: orient\n        on: {{step: verify, outcome: {(Of("spare follows", 2) == 0 ? "failure" : "success")}}}\n        when: false\n"
            + (HandlesAHandler ? "      - name: heal2\n        type: orient\n        on: {step: heal, outcome: failure}\n" : string.Empty)
            + $"      - name: close\n        type: orient\n        dependsOn: [verify, heal{(HandlesAHandler ? ", heal2" : string.Empty)}]\n"
            + $"      - name: beside\n        type: orient\n{new[] { string.Empty, "        onFailure: stop\n", "        onFailure: pause\n" }[Of("a failure beside", 3)]}";

    /// <summary><paramref name="planned"/>, its work items' check repaired in their own agent where it fails, for the seeds whose handlers meet issues.</summary>
    private string WithARepair(string planned)
        => Handled ? planned.Replace("      - name: fold\n", "      - name: repair\n        type: reason\n        agent: builder\n        in: make\n        prompt: build.md\n        outputs: out.json\n        onPreExisting: triage\n        on: {step: try, outcome: failure}\n        then: try\n        maxVisits: 9\n      - name: fold\n", StringComparison.Ordinal) : planned;

    /// <summary>The steps that plan two work items, build each in an agent of its own, and carry an update of the plan out.</summary>
    private const string Planned = """
          - name: plan
            type: orient
          - name: replan
            type: reason
            prompt: plan-update.md
            outputs: plan.json
          - name: items
            dependsOn: [plan]
            forEach: 'plan.items'
            steps:
              - name: make
                type: create-agent
                agent: builder
              - name: build
                type: reason
                agent: builder
                in: make
                dependsOn: [make]
                prompt: build.md
                outputs: out.json
                onPreExisting: triage
              - name: try
                type: orient
                dependsOn: [build]
              - name: fold
                type: fold
                of: make
                dependsOn: [try]
              - name: release
                type: delete-agent
                of: make
                dependsOn: [fold]
              - name: rebuild
                type: reason
                agent: builder
                in: make
                prompt: rebuild.md
                outputs: out.json
              - name: withdraw
                type: reason
                agent: builder
                in: make
                prompt: withdraw.md
                outputs: out.json

        """;

    /// <summary>The same, the plan and its update in a group, each step of which but the first reports issues, and a step of it that weighs each plan.</summary>
    private static readonly string PlannedInAGroup = Planned
        .Replace("  - name: plan\n    type: orient\n  - name: replan\n    type: reason\n    prompt: plan-update.md\n    outputs: plan.json\n", "  - name: planning\n    steps:\n      - name: plan\n        type: orient\n      - name: survey\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage\n      - name: replan\n        type: reason\n        prompt: plan-update.md\n        outputs: plan.json\n        onPreExisting: triage\n      - name: weigh\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage\n        dependsOn: [plan]\n", StringComparison.Ordinal)
        .Replace("dependsOn: [plan]\n    forEach: 'plan.items'", "dependsOn: [planning]\n    forEach: 'planning.plan.items'", StringComparison.Ordinal);

    private async Task<string> DriveAsync()
    {
        using var temp = _driven == Driven.ByOne ? null : new TempDirectory();
        var harness = temp is null ? null : new HarnessFactory();
        var layout = temp is null ? null : OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        _updates = harness is null ? null : () => harness.OrchestrationStore.ReadFlowUpdates(layout!);
        var records = Kept();

        try
        {
            _engine = Engine(records, null);

            for (var session = 1; session <= Sessions; session++)
            {
                (_inSession, _stopping) = (true, false);
                var ended = await SessionAsync(_engine);
                _inSession = false;

                Did($"session {Number(session)} ended {ended}");
                var cut = _crashing is { Ended: true };

                if (!cut)
                {
                    // Of a process cut at a write nothing it went on to do reached the disk: whoever takes the run up knows none of it.
                    Rules.See(_engine, stopping: ended is FlowRunStatus.Stopped or FlowRunStatus.Failed);
                }

                if (ended == FlowRunStatus.Done)
                {
                    Rules.AtTheEnd(_engine, _definition);

                    if (Full && harness?.OrchestrationStore.ReadFlow(layout!) is { } flow)
                    {
                        var questions = harness.OrchestrationStore.ReadFlowQuestions(layout!);
                        Rules.LeftForAPerson(_engine, FlowGivenUp.Said(flow, questions, FlowInstanceTree.Of(flow)));
                        Rules.LeftByAChoice(_engine, FlowReports.LeftForAPerson(layout!, flow, questions, FlowEngineState.NoEngine));
                    }

                    // Said last, for what comes of it says more, where anything does.
                    Assert.True(_keptOtherwise is null, _keptOtherwise);
                    return OlderIssueRules.Outcome(_engine);
                }

                Assert.True(ended is FlowRunStatus.Paused or FlowRunStatus.Stopped || (Full && ended is FlowRunStatus.Failed), $"a run whose every question is answered ended {ended}");

                if (ended == FlowRunStatus.Paused)
                {
                    Rules.AtAPause(_engine);
                }

                if (_driven == Driven.ResumedAtEachPause || (_driven == Driven.StoppedAfterTriages && ended is FlowRunStatus.Stopped or FlowRunStatus.Failed) || cut)
                {
                    // A pause leaves nothing of the issues to settle, so who takes the run up tells them as they were told; a stop may.
                    var told = ended == FlowRunStatus.Paused && !cut ? _view?.IssuesTold : null;
                    _asked.Clear();
                    records!.Dispose();
                    records = Kept();
                    _engine = Engine(records, new FlowResume(harness!.OrchestrationStore, layout!, harness.FileSystem).Load(_definition, harness.OrchestrationStore.ReadDefinition(layout!)!));
                    Did("another engine took the run up");
                    _view = new(_engine);
                    var again = _view.IssuesTold;
                    _keptOtherwise ??= told is null || told.Select(Fixed).SequenceEqual(again.Select(Fixed)) ? null : $"the run told its issues as [{string.Join("; ", told)}], and another engine that took it up tells them as [{string.Join("; ", again)}]";
                }

                // A stop may leave nothing to run until a question is answered: whoever takes the run up answers one then too.
                if (ended == FlowRunStatus.Paused || _engine.OpenQuestions.Count > 0)
                {
                    var open = _engine.OpenQuestions.OrderBy(asked => Of($"first {Named(asked)}", 1000)).ToList();
                    Assert.True(open.Count > 0, "a run that waits for nobody ended paused");

                    // One a stop left without its recommendation is answered once the next session has sought that: the next is answered
                    // then, for where the first is withdrawn as that session starts, nothing may run until another is.
                    foreach (var asked in open)
                    {
                        var (answer, text) = AnswerTo(asked);
                        var taken = _engine.TryAnswer(asked.Id, answer, text, out var problem);
                        Did($"{Named(asked)} answered '{answer}'{(taken ? string.Empty : $", not taken: {problem}")}");
                        Assert.True(taken || ended is FlowRunStatus.Stopped or FlowRunStatus.Failed, problem);

                        if (taken)
                        {
                            break;
                        }
                    }
                }

                if (Plans && !OpenedAgain && !_updated && Of($"an update before session {Number(session)}", 4) == 0)
                {
                    _updated = true;
                    Did($"an update of the plan handed over: {_engine.AmendmentHandedOver("build it otherwise", "amend-orchestrator-request", out var why)} {why}");
                }
            }

            throw new InvalidOperationException($"the run goes round: it was not done in {Number(Sessions)} sessions");
        }
        finally
        {
            records?.Dispose();
        }

        FlowRunRecords? Kept() => harness is null ? null : new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout!, FlowRunContext.Of("r1", _definition));
    }

    /// <summary>One session of <paramref name="engine"/>: how it ended. It goes on for as long as a pass of it ends; one that ends none for <see cref="Bound"/> waits on nothing the kit holds, and fails saying what waits.</summary>
    private async Task<FlowRunStatus> SessionAsync(FlowCoordinator engine)
    {
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _process = cut;
        var session = Task.Run(() => engine.RunAsync(cut.Token), Token);

        for (var (passes, since) = (-1, TimeProvider.System.GetTimestamp()); ; )
        {
            _ = await Task.WhenAny(session, Task.Delay(TimeSpan.FromSeconds(1), Token)).ConfigureAwait(false);
            Token.ThrowIfCancellationRequested();

            if (session.IsCompleted)
            {
                if (_crashing is { Ended: true })
                {
                    await session.ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
                    return FlowRunStatus.Stopped;
                }

                // A session that ends failed names the failure that ended it; one over steps nothing started stood still.
                var end = await session.ConfigureAwait(false);
                Assert.True(end.Status != FlowRunStatus.Failed || end.Failed.Count > 0, $"a session stood still: {end.Summary}");
                var stuck = engine.Instances.Values.FirstOrDefault(step => step.Error?.StartsWith("it could not start", StringComparison.Ordinal) == true);
                Assert.True(stuck is null, $"a session stood still: {stuck?.Spelling} never began, {stuck?.Error}");
                return end.Status;
            }

            if (passes != Volatile.Read(ref _passes))
            {
                (passes, since) = (Volatile.Read(ref _passes), TimeProvider.System.GetTimestamp());
            }

            if (Volatile.Read(ref _idle) > Idle || TimeProvider.System.GetElapsedTime(since) > Bound.Span)
            {
                await cut.CancelAsync().ConfigureAwait(false);
                throw new InvalidOperationException($"the run stands still: {(Volatile.Read(ref _idle) > Idle ? $"{Number(Idle)} passes of it ended with nothing at work" : $"no pass of it ended in {Number((int)Bound.Span.TotalSeconds)} s")}, and the kit runs [{string.Join(", ", _asked.Select(asked => asked.Run.Spelling))}]");
            }
        }
    }

    private FlowCoordinator Engine(FlowRunRecords? records, FlowResumeState? resume)
        => TestAdvice.Coordinator(_definition, this, this, _clock, records: new PassEnds(_driven == Driven.CutAmongItsWrites ? Crashing(records!) : records, APassEnds, told: Full ? Did : null), resume: resume, runName: "r1", deleteAgent: (_, _, _) => Task.FromResult(new CommandOutcome(HarnessExit.Success, string.Empty)), startAsking: asking => asking(), scheduled: (_, view) => _view = view, updates: Plans ? _updates : null, inputs: Plans ? new Dictionary<string, string> { ["request"] = "build it" } : null);

    /// <summary>The records of a process that ends at one of its writes, once a run: of a step, or of the questions.</summary>
    private CrashingRecords Crashing(FlowRunRecords records)
    {
        var cut = _crashing is null ? 1 + Of("cut at", 90) : 0;
        _crashing = new CrashingRecords(records, _ => false, lands: Of("the cut lands", 2) == 0, picksStep: (_, _) => ++_writes == cut, picksQuestions: _ => ++_writes == cut);
        return _crashing;
    }

    private void Did(string what) => _done.Add(what);

    /// <summary>What the run tells of an issue, without which fix it waits for: one whose own fix waits its turn is given to the recovery again as the next session begins.</summary>
    private static string Fixed(string told) => System.Text.RegularExpressions.Regex.Replace(told, "being fixed (with|after) [^ ,]+", "being fixed");

    /// <summary>What a triage answered, in a few words.</summary>
    private static string Answered(JsonNode output)
        => $"{output["course"]} {output["duplicates"]}{output["joins"]}{(output["blocks"]!.GetValue<bool>() ? ", it stops its step" : string.Empty)}{(output["critical"]!.GetValue<bool>() ? ", critical" : string.Empty)}";

    private string Named(FlowQuestion asked) => $"{asked.Kind} of {asked.AskedBy(_engine!)}, {Number(_engine!.Questions.Count(other => other.Kind == asked.Kind && other.Instance == asked.Instance))}";

    /// <summary>What the person answers: anything a question takes that lets the run go on.</summary>
    private (string Answer, string? Text) AnswerTo(FlowQuestion asked)
    {
        if (WorkedAroundThenJoined && asked.Held.FirstOrDefault(option => option.Answer == "workaround") is { } around && asked.AskedBy(_engine!) == "triage")
        {
            return (around.Answer, null);
        }

        // A person decides on the one the set order has asked about, by ignoring it or by a plan of it.
        if (OpenedAgain && asked.AskedBy(_engine!) == "triage+4" && asked.Held.Where(option => option.Answer is "ignore" or "plan").ToList() is { Count: > 0 } decided)
        {
            var one = decided[Of($"decides {Named(asked)}", decided.Count)];
            return (one.Answer, one.Text && !one.TextOptional ? "as it says" : null);
        }

        if (PlansAreStopped && Of($"has {Named(asked)} planned", 3) != 0 && asked.Held.FirstOrDefault(option => option.Answer == "plan") is { } planned)
        {
            return (planned.Answer, planned.Text && !planned.TextOptional ? "as it says" : null);
        }

        if ((GivesUpEarly || (Lean && Of($"leans {Named(asked)}", 2) == 0)) && asked.Held.FirstOrDefault(option => option.Answer is "ignore" or "skip") is { } leant)
        {
            return (leant.Answer, null);
        }

        var options = asked.Held.Where(option => option.Answer is not ("abort" or "idea" or "stop" or "continue" or "fail")).ToList();
        var option = options[Of($"answer {Named(asked)}", options.Count)];
        return (option.Answer, option.Text && !option.TextOptional ? "as it says" : null);
    }

    /// <summary>What is done to the run as a pass of its engine ends: a person may answer, a stop may be asked, and one step that runs ends.</summary>
    private void APassEnds()
    {
        Volatile.Write(ref _passes, _passes + 1);

        // One asked for its handoff in this pass ends by that and by nothing the kit draws, whether or not it has answered yet: it
        // answers off the pass, so what the kit ends next would hang on a thread else.
        foreach (var asked in _asked.Where(asked => asked.Run.Telling?.Handoff.Asked == true))
        {
            asked.HandsOff();
        }

        _ = _asked.RemoveAll(asked => asked.Ending.Task.IsCompleted);

        if (_engine is not { } engine || !_inSession)
        {
            return;
        }

        if (_crashing is { Ended: true })
        {
            _ = _process!.CancelAsync();
            return;
        }

        // A session that is to stop settles nothing more, whether it was asked to or a failure ends the run: the one that takes the run up does.
        var settles = !_stopping && _view?.Stopping != true;
        Rules.See(engine, stopping: !settles);

        if (_view is { } view)
        {
            if (settles)
            {
                Rules.WentOn(engine, view);
            }

            Rules.NoMoreSeatsThanTheLimit(engine, view);
            Rules.NothingGoesPastAStoppedStep(engine, view, _done.LastOrDefault() ?? "it began");

            if (settles)
            {
                Rules.NobodyWaitsForWhatIsSettled(engine, view, _done.LastOrDefault() ?? "it began");
            }
        }

        // What the engine keeps of its issues - which triage holds each, where the names lead, what became of each and how many -
        // is what it would read of the run now, whatever turned in the pass: said where the two first differ.
        foreach (var (what, kept, read) in _keptOtherwise is null ? _view?.NamedChainsBeside() ?? [] : [])
        {
            _keptOtherwise ??= string.Equals(kept, read, StringComparison.Ordinal) ? null : $"the engine keeps {what} as {kept}, and a reading of the run as it stands finds {read}, first once {(_done.Count == 0 ? "it began" : _done[^1])}";
        }

        // Nor is a step left whose issues are settled and one of them fixed, whatever settled the last.
        if (_view?.LeftStopped() is [var left, ..])
        {
            _keptOtherwise ??= $"{left}, whose stopping issues are settled, one of them fixed, was not sent back";
        }

        if (_driven == Driven.StoppedAfterTriages
            && engine.Instances.Values.FirstOrDefault(step => step.Step.Name == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Paused && Of($"stop after {step.Spelling}", 3) == 0 && !_stoppedFor.Contains(step.Spelling)) is { } ended)
        {
            _ = _stoppedFor.Add(ended.Spelling);
            Did($"a stop asked, {ended.Spelling} having ended");
            _stopping = true;
            engine.RequestStop();
        }

        // A person who answers while the run works does so once some step beside it has ended since: a step that runs still is what there is to wait for.
        if (_asked.Count > 0
            && engine.OpenQuestions.Where(asked => (GivesUpEarly || Of($"answers at once {Named(asked)}", 3) == 0) && !_offered.Contains(asked.Id)).OrderBy(asked => Of($"first {Named(asked)}", 1000)).FirstOrDefault() is { } open)
        {
            _ = _offered.Add(open.Id);
            var (answer, text) = AnswerTo(open);
            Did($"{Named(open)} answered '{answer}' while the session runs");
            _ = engine.OfferAnswerAsync(open.Id, answer, text);
        }

        if (OpenedAgain && !_updated && _reported == SetIssues && _asked.Any(asked => asked.Run.Spelling.StartsWith("recover", StringComparison.Ordinal)))
        {
            // The fix of the last is at work: the update is under way by the next pass, and that fix ends while it is planned.
            _updated = true;
            Did("an update of the plan offered while the last of the set issues is fixed");
            _ = engine.OfferAmendmentAsync("build it otherwise");
            return;
        }

        if (Plans && !OpenedAgain && !_updated && _asked.FirstOrDefault(asked => asked.Run.Step.Name is "build" && Of($"an update beside {asked.Run.Spelling}", 4) == 0) is not null)
        {
            _updated = true;
            Did("an update of the plan offered while the session runs");
            _ = engine.OfferAmendmentAsync("build it otherwise");
        }

        Volatile.Write(ref _idle, _asked.Count == 0 ? _idle + 1 : 0);

        if (_asked.Count == 0)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            return;
        }

        var next = _asked.OrderBy(asked => (GivesUpEarly && asked.Run.Spelling == "triage+3") || (AskedBesideAWait && asked.Run.Spelling == "triage") || (HandlesAHandler && asked.Run.Spelling == "work.verify" && (!_mendFailed || Runs("recover.mend")))
            || (OpenedAgain && asked.Run.Step.Name == "replan" && _asked.Any(other => other.Run.Spelling.StartsWith("recover", StringComparison.Ordinal)))).ThenBy(asked => Of($"ends {asked.Run.Spelling} {Number(asked.Run.Attempt)}", 1000)).ThenBy(asked => asked.Run.Spelling, StringComparer.Ordinal).First();
        _ = _asked.Remove(next);
        var result = next.Result.Value;
        Did($"{next.Run.Spelling} ended {(next.Run.Issue is null || !result.Passed ? result.Passed ? "done" : "red" : Answered(result.Output!))}{string.Concat((result.PreExisting ?? []).Select(issue => $", reporting '{issue.Title}'{(issue.Blocks ? ", which stops it" : string.Empty)}"))}");
        next.Ending.SetResult(result);
    }

    private bool Runs(string step) => _asked.Any(asked => asked.Run.Spelling == step);

    /// <inheritdoc/>
    public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        if (_crashing is { Ended: true })
        {
            // The process ended at a write before it: nobody started it, so it meets none of the issues the seed draws, and ends with that process.
            var gone = new TaskCompletionSource<FlowStepResult>();
            _ = cancellationToken.Register(() => gone.TrySetCanceled(cancellationToken));
            return gone.Task;
        }

        // Ends where the kit ends it: what the engine does next is done there, so the run's order is the seed's.
        var asked = new Asked(run, new(() => ResultOf(run)), new());

        if (!Wide || run.Step.Name != "triage")
        {
            _ = asked.Result.Value;
        }

        _asked.Add(asked);
        _ = cancellationToken.Register(() => asked.Ending.TrySetCanceled(cancellationToken));

        // A step asked for its handoff answers it at once: the engine waits for it inside the pass.
        if (run.Telling is { } telling)
        {
            _ = telling.Handoff.WhenAsked.ContinueWith(_ => asked.HandsOff(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        return asked.Ending.Task;
    }

    /// <inheritdoc/>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public bool WritesTree(string runner) => false;

    /// <inheritdoc/>
    public bool KeepsIssues => IgnoredEarlier;

    /// <inheritdoc/>
    public IReadOnlyList<FlowEarlierIssue> EarlierIssues()
        => !IgnoredEarlier ? [] : [new("r0", new PreExistingIssue("pe-1", Titles[0], "what it is", ["src/Parser.cs"], new("read", "abc"), "none held", "think", DateTimeOffset.UnixEpoch, new PreExistingDecision("ignore", "a person")))];

    private FlowStepResult ResultOf(FlowStepRun run)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);

        switch (run.Step.Name)
        {
            case "mend":
                if (HandlesAHandler && !_mendFailed)
                {
                    _mendFailed = true;
                    return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red");
                }

                return !InASetOrder && Of($"mend {run.Spelling} {Number(run.Attempt)}", GivesUpEarly && run.Spelling.StartsWith("recover.", StringComparison.Ordinal) && !(Full && run.Attempt > 1) ? 1 : Lean ? 2 : 4) == 0 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : ended;
            case "take-in":
                return ended;
            case "check" or "try" when Handled:
                // Red at most twice at one place, so what repairs it has put it right by then.
                return Of($"check {run.Spelling} {Number(run.Attempt)}", 5) > 2
                    || int.TryParse(run.Spelling.Split('+')[^1], CultureInfo.InvariantCulture, out var visit) && visit > 2
                    ? ended : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the check stayed red");
            case "verify" when HandlesAHandler:
                return run.Attempt == 1 && !run.Spelling.Contains('+', StringComparison.Ordinal) ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the check stayed red") : ended;
            case "beside" when HandlesAHandler:
                return ended;
            case "verify":
                return Of($"check {run.Spelling} {Number(run.Attempt)}", 4) == 0 ? ended : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the check stayed red");
            case "heal" when run.Attempt == 1 && !run.Spelling.EndsWith("+3", StringComparison.Ordinal) && Of($"heal {run.Spelling}", 3) == 0:
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
            case "beside":
                return run is { Attempt: 1, Spelling: "work.beside" } && Of("beside fails", 2) == 0 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke beside") : ended;
            case "plans":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: PlansAreStopped ? MetBy(run) : null, output: new JsonObject { ["title"] = "Mend it", ["plan"] = "Read each line whole." });
            case "plan":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(Item("one"), Item("two")) });
            case "replan":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: PlansInAGroup ? MetBy(run) : null, output: Of("what the update changes", 3) switch
                {
                    0 => Planning([Item("one"), Item("two")], "changed", Item("two")),
                    1 => Planning([Item("one"), Item("two"), Item("three")], "added", Item("three")),
                    _ => Planning([Item("two")], "removed", Item("one")),
                });
            case "make" or "fixer":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
            case "notes":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
            case "triage":
                return TriageOf(run);
            default:
                // One no triage is raised for meets none: it would take of the few the run may meet, whichever step begins first.
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: Handled && run.Step.OnPreExisting is null ? null : MetBy(run));
        }
    }

    /// <summary>The issues a step meets: one as it first runs, and now and then again after the fix of it, which did not hold then; at times two at once; none once the run has met as many as it may.</summary>
    private List<FlowPreExistingReport> MetBy(FlowStepRun run)
    {
        var before = run.Spelling.Contains('+', StringComparison.Ordinal);

        if (InASetOrder && _reported < SetIssues)
        {
            int[] set = OpenedAgain ? (run.Spelling, _reported) switch { ("planning.survey", 0) => [0, 1], ("r0", 2) => [1], ("r1", 3) or ("r2", 4) => [0], _ => [] }
                : run.Spelling == "r0" ? [0] : [];
            _reported += set.Length;
            return [.. set.Select(title => new FlowPreExistingReport(Titles[title], "what it is", "src/Parser.cs", "read the file and saw it", true))];
        }

        if (_reported >= Triages || (before && Of($"again {run.Spelling}", 3) >= (Lean ? 2 : 1)))
        {
            return [];
        }

        if (run.Step.Name == "plans")
        {
            // Mostly the issue it plans, or that of another plan.
            _reported++;
            return [new FlowPreExistingReport(Of($"plans its own {run.Spelling}", 3) == 0 ? PlannedBy(run.Spelling).Issue?.Title ?? Titles[0] : Titles[Of($"issue of {run.Spelling}", Titles.Length)], "what it is", "src/Parser.cs", "read the file and saw it", true)];
        }

        _reported++;
        var stops = WorkedAroundThenJoined ? _reported > 1 : DecidedThenListed || AskedBesideAWait || Steered ? _reported > 2 || Of($"stops {run.Spelling}", 3) == 0 : Of($"stops {run.Spelling}", 3) != 0;
        var title = Steered || DecidedThenListed ? Titles[_reported == 2 ? 1 : 0] : AskedBesideAWait && _reported <= 3 ? Titles[_reported == 1 ? 1 : 0] : Titles[Of($"issue of {(before && Of($"another {run.Spelling}", 3) != 0 ? run.Step.Name : run.Spelling)}", Lean ? 2 : Titles.Length)];
        List<FlowPreExistingReport> found = [new FlowPreExistingReport(title, "what it is", "src/Parser.cs", "read the file and saw it", stops)];

        if (Wide && _reported < Triages && Of($"two of {run.Spelling}", 4) == 0)
        {
            _reported++;
            found.Add(found[0] with { Title = Titles.Where(other => other != title).ElementAt(Of($"other of {run.Spelling}", Titles.Length - 1)), Blocks = Of($"other stops {run.Spelling}", 3) != 0 });
        }

        return found;
    }

    /// <summary>What <paramref name="step"/>, a visit of the step that makes plans, plans for: the triage of an issue, or a step that failed.</summary>
    private FlowInstance PlannedBy(string step)
        => _engine!.Instances[_engine.Questions.Single(asked => asked.Id == _engine.Instances[step].PlansFor).AskedBy(_engine)];

    private static JsonObject Item(string name) => new() { ["name"] = name, ["ownedPaths"] = new JsonArray($"src/{name}/**") };

    private static JsonObject Planning(JsonArray items, string kind, JsonObject item)
        => new() { ["items"] = items, ["scope"] = new JsonArray(new JsonObject { ["kind"] = kind, ["item"] = item, ["changed"] = "what the request says now", ["keep"] = "what stays", ["undo"] = "what is taken back", ["instead"] = "what is done instead" }) };

    /// <summary>What a triage answers: a course drawn of those it may give, naming where it names one a triage taken before it that did not end without a decision.</summary>
    private FlowStepResult TriageOf(FlowStepRun run)
    {
        var who = run.Spelling;
        var issue = run.Issue!;

        // One whose answer the run refused, or that failed, answers another way as it runs again.
        var me = Full && run.Attempt > 1 ? $"{who} {Number(run.Attempt)}" : who;

        if (Full && !(WorkedAroundThenJoined && who is "triage" or "triage+2") && !(InASetOrder && _engine!.Instances.Values.Count(step => step.Step.Name == "triage") <= SetIssues) && Of($"{who} fails {Number(run.Attempt)}", 7) == 0)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the triage broke");
        }

        var before = _engine!.Instances.Values
            .Where(step => step.Step.Name == "triage" && step.Spelling != who && step.State is FlowInstanceState.Running or FlowInstanceState.Paused or FlowInstanceState.Done && step.MadeAt < _engine.Instances[who].MadeAt)
            .OrderBy(step => step.MadeAt)
            .Select(step => step.Spelling)
            .ToList();
        string[] courses = before.Count == 0 ? ["fix", "ask", "ask", "ask", "list", "next", "unproven"] : ["fix", "ask", "ask", "list", "next", "unproven", "duplicate", "duplicate", "duplicate", "join", "join"];
        var nth = before.Count + 1;
        courses = !Steered ? courses : nth switch
        {
            1 => ["ask"],
            2 => ["fix"],
            3 => ["duplicate", "join"],
            _ => ["ask", "ask", "unproven", "list", "fix", "duplicate", "join"],
        };
        courses = DecidedThenListed ? nth switch
        {
            1 => ["ask"],
            2 => ["list", "list", "next"],
            3 => ["fix", "fix", "ask", "list", "duplicate"],
            _ => courses,
        }
            : AskedBesideAWait ? nth switch
            {
                1 => ["list", "list", "next", "unproven", "ask"],
                2 => ["join"],
                3 => ["ask", "ask", "list"],
                _ => ["list", "unproven", "ask", "duplicate", "fix"],
            }
                : courses;
        courses = !WorkedAroundThenJoined ? courses : nth switch
        {
            1 => ["ask"],
            2 => ["join"],
            _ => courses,
        };
        var set = InASetOrder && nth <= SetIssues;
        courses = !set ? courses : !OpenedAgain ? ["fix"] : nth switch
        {
            <= 2 => ["list"],
            4 => ["ask"],
            _ => ["fix"],
        };
        var planning = _engine.Instances[who].RaisedBy is { Step.Name: "plans" } plan ? PlannedBy(plan.Spelling).Spelling : null;
        courses = planning is null || before.Count == 0 ? courses : ["fix", "ask", "list", "unproven", "duplicate", "duplicate", "join"];
        var course = courses[Of($"course of {me}", courses.Length)];
        course = run.Attempt > 3 && Full ? "fix" : course;
        var ignored = run.Attempt <= 3 && IgnoredEarlier && issue.Title == Titles[0] && Of($"{me} finds it ignored", 2) == 0;
        course = ignored ? "duplicate" : course;
        var answer = new JsonObject
        {
            ["course"] = course,
            ["title"] = issue.Title,
            ["description"] = "what it is",
            ["why"] = "as it was found",
            ["where"] = new JsonArray("src/Parser.cs"),
            ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "src/Parser.cs", ["lines"] = "1", ["quote"] = "x" },
            ["solution"] = "Read each line whole",
            ["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() },
            ["priority"] = "P2",
            ["days"] = 2,
            ["workaround"] = (WorkedAroundThenJoined && nth == 1) || Of($"workaround of {me}", 2) == 0 ? new JsonObject { ["does"] = "Skip it", ["days"] = 1, ["leaves"] = "It is read twice" } : new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
            ["files"] = new JsonArray("src/Parser.cs"),
            ["build"] = "",
            ["measureFirst"] = new JsonArray(),
            ["blocks"] = set ? !OpenedAgain || nth is 3 or 5 : WorkedAroundThenJoined && nth <= 2 ? issue.Blocks : (DecidedThenListed || AskedBesideAWait) && nth <= 3 ? false : issue.Blocks ? Of($"blocks of {me}", 4) != 0 : Of($"blocks of {me}", 8) == 0,
            ["critical"] = !set && Of($"critical of {me}", 10) == 0,
        };
        string? names = null;

        if (ignored)
        {
            answer["duplicates"] = "r0/pe-1";
        }
        else if (course is "duplicate" or "join")
        {
            names = set ? before[0] : planning is not null && before.Contains(planning) && Of($"{me} names what is planned", 3) != 0 ? planning : AskedBesideAWait && nth == 2 ? before[0] : (Steered || DecidedThenListed) && nth == 3 ? before[1] : before[Of($"names of {me}", before.Count)];
            answer[course == "join" ? "joins" : "duplicates"] = Told(names);

            if (Wide && course == "join" && Of($"both of {me}", 5) == 0)
            {
                answer["duplicates"] = Told(names);
            }
        }
        else if (Wide && !(Full && run.Attempt > 3) && before.Count > 0 && course != "unproven" && !(set && !(OpenedAgain && nth == 4)) && ((DecidedThenListed && nth == 3) || (Of($"is one of {me}", 2) == 0 && !(AskedBesideAWait && nth == 3))))
        {
            names = set ? before[0] : DecidedThenListed && nth == 3 ? before[1] : before[Of($"names of {me}", before.Count)];
            answer["duplicates"] = Told(names);
        }

        // By the id the run tells it by, or by its triage.
        string Told(string triage) => Wide && Of($"told by {me}", 2) == 0 ? _view?.ToldBy(_engine.Instances[triage]) ?? triage : triage;

        Rules.Answers(who, issue, course, names, names is null ? null : _engine.Instances[names].Issue!.Title, urgent: (issue.Blocks && answer["blocks"]!.GetValue<bool>()) || answer["critical"]!.GetValue<bool>());
        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer);
    }

    /// <summary>A step the engine asked the kit to run, and what it ends as.</summary>
    private sealed record Asked(FlowStepRun Run, Lazy<FlowStepResult> Result, TaskCompletionSource<FlowStepResult> Ending)
    {
        /// <summary>Ends the step as one that was asked for its handoff: the same, whoever says it first.</summary>
        public void HandsOff() => _ = Ending.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "stopped"));
    }
}
