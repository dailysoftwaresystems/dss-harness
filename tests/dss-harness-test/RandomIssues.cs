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
    }

    /// <summary>The most sessions a run may take: each answers a question, or takes a stop up, and a run of so few issues asks far fewer.</summary>
    private const int Sessions = 80;

    /// <summary>How long a session may go on with no pass of it ending: the last resort of a stall, never what a session may take.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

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
    private FlowCoordinator.ScheduleView? _view;
    private int _passes;
    private int _idle;

    private RandomIssues(int seed, Driven driven)
    {
        (_seed, _driven) = (seed, driven);
        _text = Drawn();
        _definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", _text);
        Rules = new(seed);
    }

    /// <summary>What was seen of the run, and the rules it is held to.</summary>
    private OlderIssueRules Rules { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Drives the run of <paramref name="seed"/> as <paramref name="driven"/> says, to its end, holding it to the rules at every
    /// pause and at its end. How it ended, in words that name what became of each issue, each fix and each question.
    /// </summary>
    public static async Task<string> DriveAsync(int seed, Driven driven)
    {
        var run = new RandomIssues(seed, driven);

        try
        {
            return await run.DriveAsync().ConfigureAwait(false);
        }
        catch (Exception failed) when (!Token.IsCancellationRequested)
        {
            throw new InvalidOperationException($"the issues of seed {Number(seed)}, driven {driven}: {failed.Message}\n\nWhat was done:\n{string.Join('\n', run._done)}\n\nHow it stands:\n{(run._engine is { } engine ? OlderIssueRules.Standing(engine) : "no engine")}\n\nIts steps:\n{string.Join('\n', run._definition.Steps.Where(step => step.DependsOn is { Count: > 0 }).Select(step => $"{step.Name} after {string.Join(", ", step.DependsOn!)}"))}", failed);
        }
    }

    /// <summary>Whether the run is one of fewer issues, met again more often, whose fixes fail and are given up more often: every second seed, for what comes of a decision long after it is too seldom met else.</summary>
    private bool Lean => _seed % 2 == 1;

    /// <summary>
    /// Whether the run meets its issues in the order that tries a decision longest, every fourth seed: one a person is asked of,
    /// another that is fixed, the first again as a repeat or a join of that other, and again after it; everything else is drawn.
    /// </summary>
    private bool Steered => _seed % 4 == 3;

    /// <summary>Whether, of those, the fix of the other fails and is given up while the triage that repeats or joins it still answers: every eighth seed.</summary>
    private bool GivesUpEarly => _seed % 8 == 7;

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
        var reporters = 2 + Of("reporters", 4);
        var steps = new List<string>();

        for (var at = 0; at < reporters; at++)
        {
            var after = Enumerable.Range(0, at).Where(before => (Steered && before == at - 1) || Of($"r{at} after r{before}", 3) == 0).Select(before => $"r{before}").ToList();
            steps.Add($"  - name: r{at}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n{(after.Count == 0 ? string.Empty : $"    dependsOn: [{string.Join(", ", after)}]\n")}");
        }

        return "name: flow\nmaxReasoningAgents: 6\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n"
            + $"  maxVisits: {Number(Lean ? 1 : 1 + Of("visits", 2))}\n"
            + "  steps:\n    - name: mend\n      type: orient\n      when: \"source.direction != 'none'\"\nsteps:\n"
            + string.Concat(steps)
            + $"  - name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true\n    dependsOn: [{string.Join(", ", Enumerable.Range(0, reporters).Select(at => $"r{at}"))}]\n"
            + "  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n    skippable: true\n    onFailure: continue\n    commit: abc123\n"
            + "  - name: plans\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n    onPreExisting: triage\n";
    }

    private async Task<string> DriveAsync()
    {
        using var temp = _driven == Driven.ByOne ? null : new TempDirectory();
        var harness = temp is null ? null : new HarnessFactory();
        var layout = temp is null ? null : OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var records = Kept();

        try
        {
            _engine = Engine(records, null);

            for (var session = 1; session <= Sessions; session++)
            {
                _inSession = true;
                var ended = await SessionAsync(_engine);
                _inSession = false;
                Did($"session {Number(session)} ended {ended}");
                Rules.See(_engine);

                if (ended == FlowRunStatus.Done)
                {
                    Rules.AtTheEnd(_engine);
                    return OlderIssueRules.Outcome(_engine);
                }

                Assert.True(ended is FlowRunStatus.Paused or FlowRunStatus.Stopped, $"a run whose every question is answered ended {ended}");

                if (ended == FlowRunStatus.Paused)
                {
                    Rules.AtAPause(_engine);
                }

                if (_driven == Driven.ResumedAtEachPause || (_driven == Driven.StoppedAfterTriages && ended == FlowRunStatus.Stopped))
                {
                    _asked.Clear();
                    records!.Dispose();
                    records = Kept();
                    _engine = Engine(records, new FlowResume(harness!.OrchestrationStore, layout!, harness.FileSystem).Load(_definition, harness.OrchestrationStore.ReadDefinition(layout!)!));
                    Did("another engine took the run up");
                }

                // A stop may leave nothing to run until a question is answered: whoever takes the run up answers one then too.
                if (ended == FlowRunStatus.Paused || _engine.OpenQuestions.Count > 0)
                {
                    var open = _engine.OpenQuestions.OrderBy(asked => Of($"first {Named(asked)}", 1000)).FirstOrDefault();
                    Assert.True(open is not null, "a run that waits for nobody ended paused");
                    var (answer, text) = AnswerTo(open);
                    var taken = _engine.TryAnswer(open.Id, answer, text, out var problem);
                    Did($"{Named(open)} answered '{answer}'");

                    // One a stop left without its recommendation is answered once the next session has sought that.
                    Assert.True(taken || ended == FlowRunStatus.Stopped, problem);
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
        var session = Task.Run(() => engine.RunAsync(cut.Token), Token);

        for (var (passes, since) = (-1, TimeProvider.System.GetTimestamp()); ; )
        {
            _ = await Task.WhenAny(session, Task.Delay(TimeSpan.FromSeconds(1), Token)).ConfigureAwait(false);
            Token.ThrowIfCancellationRequested();

            if (session.IsCompleted)
            {
                return (await session.ConfigureAwait(false)).Status;
            }

            if (passes != Volatile.Read(ref _passes))
            {
                (passes, since) = (Volatile.Read(ref _passes), TimeProvider.System.GetTimestamp());
            }

            if (Volatile.Read(ref _idle) > Idle || TimeProvider.System.GetElapsedTime(since) > Bound)
            {
                await cut.CancelAsync().ConfigureAwait(false);
                throw new InvalidOperationException($"the run stands still: {(Volatile.Read(ref _idle) > Idle ? $"{Number(Idle)} passes of it ended with nothing at work" : $"no pass of it ended in {Number((int)Bound.TotalSeconds)} s")}, and the kit runs [{string.Join(", ", _asked.Select(asked => asked.Run.Spelling))}]");
            }
        }
    }

    private FlowCoordinator Engine(FlowRunRecords? records, FlowResumeState? resume)
        => TestAdvice.Coordinator(_definition, this, this, _clock, records: new PassEnds(records, APassEnds), resume: resume, runName: "r1", startAsking: asking => asking(), scheduled: (_, view) => _view = view);

    private void Did(string what) => _done.Add(what);

    /// <summary>What a triage answered, in a few words.</summary>
    private static string Answered(JsonNode output)
        => $"{output["course"]} {output["duplicates"]}{output["joins"]}{(output["blocks"]!.GetValue<bool>() ? ", it stops its step" : string.Empty)}{(output["critical"]!.GetValue<bool>() ? ", critical" : string.Empty)}";

    private string Named(FlowQuestion asked) => $"{asked.Kind} of {asked.AskedBy(_engine!)}, {Number(_engine!.Questions.Count(other => other.Kind == asked.Kind && other.Instance == asked.Instance))}";

    /// <summary>What the person answers: anything a question takes that lets the run go on.</summary>
    private (string Answer, string? Text) AnswerTo(FlowQuestion asked)
    {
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
        _ = _asked.RemoveAll(asked => asked.Ending.Task.IsCompleted);

        if (_engine is not { } engine || !_inSession)
        {
            return;
        }

        Rules.See(engine);

        // What the engine keeps of which triage holds each issue is what it would read of the run now, whatever turned in the pass.
        foreach (var (what, kept, read) in _view?.StandingBeside() ?? [])
        {
            Assert.True(string.Equals(kept, read, StringComparison.Ordinal), $"the engine keeps {what} as {kept}, and a reading of the run as it stands finds {read}");
        }

        if (_driven == Driven.StoppedAfterTriages
            && engine.Instances.Values.FirstOrDefault(step => step.Step.Name == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Paused && Of($"stop after {step.Spelling}", 3) == 0 && !_stoppedFor.Contains(step.Spelling)) is { } ended)
        {
            _ = _stoppedFor.Add(ended.Spelling);
            Did($"a stop asked, {ended.Spelling} having ended");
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

        Volatile.Write(ref _idle, _asked.Count == 0 ? _idle + 1 : 0);

        if (_asked.Count == 0)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            return;
        }

        var next = _asked.OrderBy(asked => GivesUpEarly && asked.Run.Spelling == "triage+3").ThenBy(asked => Of($"ends {asked.Run.Spelling} {Number(asked.Run.Attempt)}", 1000)).ThenBy(asked => asked.Run.Spelling, StringComparer.Ordinal).First();
        _ = _asked.Remove(next);
        Did($"{next.Run.Spelling} ended {(next.Run.Issue is null ? next.Result.Passed ? "done" : "red" : Answered(next.Result.Output!))}{string.Concat((next.Result.PreExisting ?? []).Select(issue => $", reporting '{issue.Title}'{(issue.Blocks ? ", which stops it" : string.Empty)}"))}");
        next.Ending.SetResult(next.Result);
    }

    /// <inheritdoc/>
    public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        // Ends where the kit ends it: what the engine does next is done there, so the run's order is the seed's.
        var asked = new Asked(run, ResultOf(run), new());
        _asked.Add(asked);
        _ = cancellationToken.Register(() => asked.Ending.TrySetCanceled(cancellationToken));
        return asked.Ending.Task;
    }

    /// <inheritdoc/>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public bool WritesTree(string runner) => false;

    private FlowStepResult ResultOf(FlowStepRun run)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);

        switch (run.Step.Name)
        {
            case "mend":
                return Of($"mend {run.Spelling} {Number(run.Attempt)}", GivesUpEarly && run.Spelling.StartsWith("recover.", StringComparison.Ordinal) ? 1 : Lean ? 2 : 4) == 0 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : ended;
            case "plans":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["title"] = "Mend it", ["plan"] = "Read each line whole." });
            case "notes":
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
            case "triage":
                return TriageOf(run);
            default:
                // A step meets one issue as it first runs, and now and then again after the fix of it: that fix did not hold.
                var before = run.Spelling.Contains('+', StringComparison.Ordinal);

                if (_reported >= Triages || (before && Of($"again {run.Spelling}", 3) >= (Lean ? 2 : 1)))
                {
                    return ended;
                }

                _reported++;
                var stops = Steered ? _reported > 2 || Of($"stops {run.Spelling}", 3) == 0 : Of($"stops {run.Spelling}", 3) != 0;
                var title = Steered ? Titles[_reported == 2 ? 1 : 0] : Titles[Of($"issue of {(before && Of($"another {run.Spelling}", 3) != 0 ? run.Step.Name : run.Spelling)}", Lean ? 2 : Titles.Length)];
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport(title, "what it is", "src/Parser.cs", "read the file and saw it", stops)]);
        }
    }

    /// <summary>What a triage answers: a course drawn of those it may give, naming where it names one a triage taken before it that did not end without a decision.</summary>
    private FlowStepResult TriageOf(FlowStepRun run)
    {
        var who = run.Spelling;
        var issue = run.Issue!;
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
        var course = courses[Of($"course of {who}", courses.Length)];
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
            ["workaround"] = Of($"workaround of {who}", 2) == 0 ? new JsonObject { ["does"] = "Skip it", ["days"] = 1, ["leaves"] = "It is read twice" } : new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
            ["files"] = new JsonArray("src/Parser.cs"),
            ["build"] = "",
            ["measureFirst"] = new JsonArray(),
            ["blocks"] = issue.Blocks ? Of($"blocks of {who}", 4) != 0 : Of($"blocks of {who}", 8) == 0,
            ["critical"] = Of($"critical of {who}", 10) == 0,
        };
        string? names = null;

        if (course is "duplicate" or "join")
        {
            names = Steered && nth == 3 ? before[1] : before[Of($"names of {who}", before.Count)];
            answer[course == "join" ? "joins" : "duplicates"] = names;
        }

        Rules.Answers(who, issue, course, names, urgent: (issue.Blocks && answer["blocks"]!.GetValue<bool>()) || answer["critical"]!.GetValue<bool>());
        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer);
    }

    /// <summary>A step the engine asked the kit to run, and what it ends as.</summary>
    private sealed record Asked(FlowStepRun Run, FlowStepResult Result, TaskCompletionSource<FlowStepResult> Ending);
}
