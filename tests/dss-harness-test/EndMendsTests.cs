using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// Who can mend an ending (<see cref="EndMends"/>): the recovery of a run is asked for what the code mends alone; what is a person's is asked of a
/// person, and what goes by itself is waited for.
/// </summary>
public sealed class EndMendsTests
{
    private const string OneBuild = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          maxVisits: 5
          steps:
            - name: diagnose
              type: orient
              when: "(source.direction ?? '') != 'nothing'"
        steps:
          - name: build
            type: build
            onFailure: recover
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Every verdict of a leg and every code of this tool's has its answer. Red where one is added and none says who mends it.</summary>
    [Fact]
    public void EveryVerdict_AndEveryCode_HasItsAnswer()
    {
        Assert.Equal(Enum.GetValues<LegVerdict>().Order(), EndMends.AnsweredVerdicts.Order());
        Assert.Equal(
            new[] { typeof(HarnessExit), typeof(LegExit) }
                .SelectMany(codes => codes.GetFields(BindingFlags.Public | BindingFlags.Static))
                .Where(field => field.IsLiteral && field.FieldType == typeof(int))
                .Select(field => (int)field.GetRawConstantValue()!)
                .Order(),
            EndMends.AnsweredCodes.Order());
    }

    /// <summary>
    /// A build that ended by this tool's own refusal is taken to no recovery, whether its leg's line says so or the whole run ended with no legs: one
    /// question is asked of a person, no advisor paid for it, and the step runs again once they answer. Red where a visit of the recovery is begun.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGitThisToolDidNotRun_IsAskedOfAPerson_WithNoVisitOfTheRecovery(bool inALegsCopy)
    {
        var refused = GitFailure.Of("git was not run in the copy", met: new GitCommandResult(128, string.Empty, "not run", TimedOut: false) { NotAsked = true });
        var ended = inALegsCopy ? OfLegs(HarnessExit.FileFailed, LegOf(refused)) : FlowStepResult.Raised(refused);
        var (coordinator, started) = Of(at => at == 1 ? ended : Done);

        _ = await coordinator.EndsAsync(Token);

        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(("failure", "fix retry abort", "engine"), (asked.Kind, string.Join(' ', asked.Options), asked.Recommendation.By));
        Assert.Contains("git was not run in the copy", asked.Problem, StringComparison.Ordinal);
        Assert.Contains("No change of the code mends that, so no agent was set to it", asked.Problem, StringComparison.Ordinal);
        Assert.Equal(["build"], started);

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(["build", "build"], started);
    }

    /// <summary>A person who answers <c>fix</c> has an agent mend it after all: the recovery is begun then, and not before.</summary>
    [Fact]
    public async Task APersonWhoAnswersFix_HasItMendedAfterAll()
    {
        var (coordinator, started) = Of(at => at == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, "ninja is not installed") : Done);

        _ = await coordinator.EndsAsync(Token);
        Assert.Equal(["build"], started);

        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "fix", "take the generator out", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(["build", "recover.diagnose", "build"], started);
    }

    /// <summary>
    /// A step stopped by what goes by itself is tried again by the run, its retries spent, as often as it takes: the question stands open from the first
    /// wait on, each wait is twice as long as the one before up to its longest, and no recovery is begun. Red where a visit of it is, or the run ends asking.
    /// </summary>
    [Fact]
    public async Task WhatGoesByItself_IsWaitedFor_AndTriedAgainByTheRun()
    {
        var clock = new JumpingClock();
        var (coordinator, started) = Of(at => at <= 16 ? OfLegs(LegExit.NotAdmitted, new FlowLeg("here", LegVerdict.NotAdmitted) { Said = "run r2 holds the last slot" }) : Done, clock);

        _ = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        // The table's three retries first, then one try after each wait; the fourth wait is the longest already.
        Assert.Equal((FlowInstanceState.Done, 17), (coordinator.Instances["build"].State, started.Count));
        Assert.All(started, step => Assert.Equal("build", step));
        Assert.All(coordinator.Questions, asked => Assert.Equal(("retry", FlowQuestions.ByTheRun), (asked.Given[^1].Answer, asked.Given[^1].By)));
        Assert.Equal(
            ["2", "4", "8", .. Enumerable.Repeat("15", 10)],
            coordinator.Questions.Select(asked => Regex.Match(asked.Problem, "tries the step again in ([0-9]+) minutes").Groups[1].Value));
        Assert.All(coordinator.Questions, asked => Assert.Contains("run r2 holds the last slot", asked.Problem, StringComparison.Ordinal));
    }

    /// <summary>
    /// A reasoning step whose agent had begun as a file another program holds ended it is not tried again by the run: each try is paid for, so a person is asked. One whose agent never began is waited for. Red where
    /// the run begins the paid one again by itself.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReasoningStepThatWasPaidFor_IsNeverTriedAgainByTheRunItself(bool began)
    {
        var (starts, runner) = (0, Substitute.For<IFlowStepRunner>());
        runner.RunAsync(Arg.Any<FlowStepRun>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<FlowStepRun>().Events?.LaunchBegan(began);
            return Task.FromResult(++starts <= 3 ? FlowStepResult.Ended(passed: false, HarnessExit.Refused, "its answer's file is held") with { Cause = OutcomeCause.FilesHeld } : Done);
        });
        var coordinator = TestAdvice.Coordinator(WorkflowFileParser.Parse("flow.yml", OneBuild.Replace("type: build", "type: reason\n    agent: worker\n    prompt: work.md\n    outputs: work.json", StringComparison.Ordinal)), runner, Substitute.For<IFlowRunnerFacts>(), new JumpingClock());

        _ = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((began ? 1 : 4, began ? 1 : 0), (starts, coordinator.OpenQuestions.Count));
    }

    /// <summary>A group that fails for what goes by itself and holds an agent's work is run again whole, so a person is asked; one that holds none is waited for. Red where the run pays for the agent again by itself.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGroupThatHoldsPaidWork_IsNeverRunAgainByTheRunItself(bool paid)
    {
        var (thought, built) = (0, 0);
        var runner = Substitute.For<IFlowStepRunner>();
        runner.RunAsync(Arg.Any<FlowStepRun>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var run = call.Arg<FlowStepRun>();

            if (run.Step.Name == "think")
            {
                thought++;
                run.Events?.LaunchBegan(paid);
                return Task.FromResult(Done);
            }

            // The table's retries of the first visit, and the group run again whole finds the place free.
            return Task.FromResult(++built <= 4 ? OfLegs(LegExit.NotAdmitted, new FlowLeg("here", LegVerdict.NotAdmitted) { Said = "run r2 holds the last slot" }) : Done);
        });
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("flow.yml", """
                name: flow
                steps:
                  - name: work
                    onFailure: pause
                    steps:
                      - name: think
                        type: reason
                        agent: worker
                        prompt: work.md
                        outputs: work.json
                      - name: build
                        type: build
                        dependsOn: [think]
                """),
            runner,
            Substitute.For<IFlowRunnerFacts>(),
            new JumpingClock());

        _ = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((paid ? 1 : 2, paid ? 1 : 0), (thought, coordinator.OpenQuestions.Count));
    }

    /// <summary>
    /// A budget that is reached as a step's own next try is due is heeded first: the run pauses and asks of it, and the step is not tried again beside. One that is not reached has the step tried. Red where the
    /// run answers itself before it looks at what the pass found.
    /// </summary>
    [Theory]
    [InlineData(45.10, true)]
    [InlineData(1.00, false)]
    public async Task ABudgetReachedAsATryIsDue_IsHeededFirst(double usd, bool reached)
    {
        // Only the waits the table gives the step's retries pass at once; the run's own try is due in the very pass that reads what the agent spent.
        var clock = new JumpingClock { Only = [.. Enumerable.Range(0, 3).Select(attempt => FlowRetry.Wait(LegExit.NotAdmitted, OutcomeCause.None, attempt)!.Value)] };
        var records = new AsTheAgentEnds(() => clock.Advance(TimeSpan.FromMinutes(3)));
        var (built, runner) = (0, Substitute.For<IFlowStepRunner>());
        runner.RunAsync(Arg.Any<FlowStepRun>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var run = call.Arg<FlowStepRun>();

            if (run.Step.Name == "build")
            {
                return ++built <= 4 ? OfLegs(LegExit.NotAdmitted, new FlowLeg("here", LegVerdict.NotAdmitted) { Said = "run r2 holds the last slot" }) : Done;
            }

            await records.Asked.WaitAsync(TestBound.Hang, Token);
            run.Events!.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), usd));
            return Done;
        });
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("flow.yml", """
                name: flow
                budget:
                  usd: 50
                steps:
                  - name: build
                    type: build
                    onFailure: pause
                  - name: think
                    type: reason
                    agent: worker
                    prompt: work.md
                    outputs: work.json
                """),
            runner,
            Substitute.For<IFlowRunnerFacts>(),
            clock,
            records: records);

        var end = await coordinator.RunAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((reached ? FlowRunStatus.Paused : FlowRunStatus.Done, reached ? 4 : 5), (end.Status, built));
        Assert.Equal(reached ? ["failure", "runBudget"] : [], coordinator.OpenQuestions.Select(asked => asked.Kind));
    }

    /// <summary>Tells once a question of the run waits, and does <paramref name="ended"/> as the first step is written done, within the run's own pass.</summary>
    /// <param name="ended">What is done then.</param>
    private sealed class AsTheAgentEnds(Action ended) : RecordsOver(null)
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _done;

        public Task Asked => _asked.Task;

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (snapshot.Said().WaitingOn.Count > 0)
            {
                _ = _asked.TrySetResult();
            }

            if (!_done && to == nameof(FlowInstanceState.Done))
            {
                _done = true;
                ended();
            }
        }
    }

    /// <summary>
    /// A build that something outside stops each time is run once more by itself, and then a person is asked: each try is the whole build again, so none is made
    /// for ever. Red where the run goes on trying, or a visit of the recovery is begun.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABuildStoppedEachTime_IsRunOnceMore_AndThenAskedOfAPerson(bool markedAsPassing)
    {
        var (coordinator, started) = Of(_ => OfLegs(HarnessExit.Incomplete, new FlowLeg("here", LegVerdict.Stopped) { Said = "the compiler was killed", Mend = markedAsPassing ? new EndMend(EndMendedBy.ItsOwnTime) : null }));

        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(["build", "build"], started);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(("failure", "engine"), (asked.Kind, asked.Recommendation.By));
        Assert.Contains("the compiler was killed", asked.Problem, StringComparison.Ordinal);
        Assert.Contains("No change of the code mends that, so no agent was set to it", asked.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A recovery that sets no agent to anything asks a person in its own words: what a person alone puts right is taken to it, and the step runs again once they answer. What goes by itself is still waited for. Red
    /// where the run asks in words of its own instead, and what the workflow says of the failure is never said.
    /// </summary>
    [Fact]
    public async Task ARecoveryThatOnlyAsks_TakesWhatIsAPersons_InItsOwnWords()
    {
        var asks = OneBuild.Replace("- name: diagnose\n      type: orient\n      when: \"(source.direction ?? '') != 'nothing'\"", "- name: put-right\n      type: pause\n      person: true\n      question: 'Put it right: {source.error}'\n      options: [retry]", StringComparison.Ordinal);
        Assert.NotEqual(OneBuild, asks);
        var (coordinator, started) = Of(at => at == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, "ninja is not installed") : Done, definition: asks);

        _ = await coordinator.EndsAsync(Token);

        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal("pause", asked.Kind);
        Assert.Contains("Put it right: ninja is not installed", asked.Problem, StringComparison.Ordinal);

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(["build", "build"], started);

        var (held, tried) = Of(at => at <= 5 ? OfLegs(LegExit.NotAdmitted, new FlowLeg("here", LegVerdict.NotAdmitted)) : Done, definition: asks);
        _ = await held.RunAsync(Token).WaitAsync(TestBound.Hang, Token);
        Assert.Equal((FlowInstanceState.Done, 6), (held.Instances["build"].State, tried.Count));
        Assert.All(held.Questions, question => Assert.Equal("failure", question.Kind));
    }

    /// <summary>
    /// A recovery whose <c>pause</c> a configuration may answer asks nobody for certain: what is a person's is asked by the run itself, and that recovery is not entered. Red where it is, and a tool that is not
    /// there is tried again for an answer no person gave.
    /// </summary>
    [Fact]
    public async Task ARecoveryWhosePauseMayBeAnsweredForAPerson_TakesNothingThatIsAPersons()
    {
        var asks = OneBuild.Replace("- name: diagnose\n      type: orient\n      when: \"(source.direction ?? '') != 'nothing'\"", "- name: put-right\n      type: pause\n      question: 'Put it right: {source.error}'\n      options: [retry]", StringComparison.Ordinal);
        Assert.NotEqual(OneBuild, asks);
        var (coordinator, started) = Of(_ => FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, "ninja is not installed"), definition: asks);

        _ = await coordinator.EndsAsync(Token);

        Assert.Equal("failure", Assert.Single(coordinator.OpenQuestions).Kind);
        Assert.Equal(["build"], started);
    }

    /// <summary>A red leg beside a refused one goes to the recovery as it did, which is told the other is none of its work.</summary>
    [Fact]
    public async Task ARedBesideARefusal_GoesToTheRecovery_ToldWhichLegWasRefused()
    {
        string? told = null;
        FlowCoordinator? run = null;
        var (coordinator, started) = Of(at => at == 1
            ? OfLegs(HarnessExit.CommandFailed, new FlowLeg("here", LegVerdict.Failed) { Said = "a test is red" }, new FlowLeg("there", LegVerdict.FileFailed) { Said = "the disk is full" })
            : Done, diagnosed: () => told = run!.Instances["build"].Error);
        run = coordinator;

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);

        Assert.Equal(["build", "recover.diagnose", "build"], started);
        Assert.Empty(coordinator.Questions);
        Assert.Equal(
            "leg 'here' ended failed (20). Beside it, no change of the code makes these pass: leg 'there' ended file-failed (16): the disk is full",
            told);
    }

    /// <summary>The mark of an end is read off what it and its cause carry, never off its words, and a defect and a stop carry none.</summary>
    [Fact]
    public void TheMarkOfAnEnd_IsReadOffItsTypes()
    {
        var notAsked = GitFailure.Of("not run", met: new GitCommandResult(128, string.Empty, "not run", TimedOut: false) { NotAsked = true });
        var unanswered = GitFailure.Of("no answer", met: new GitCommandResult(128, string.Empty, "fatal", TimedOut: false));

        Assert.Equal(EndMendedBy.Person, EndMends.Of(new HarnessException(HarnessExit.Refused, "no copy", notAsked))?.By);
        Assert.Equal(EndMendedBy.ItsOwnTime, EndMends.Of(new HarnessException(HarnessExit.Refused, "no copy", unanswered))?.By);
        Assert.Equal(new EndMend(EndMendedBy.Person) { File = "config.json" }, EndMends.Of(new HarnessException(HarnessExit.ConfigInvalid, "broken") { Mend = new(EndMendedBy.Person) { File = "config.json" } }));
        Assert.Null(EndMends.Of(new HarnessException(HarnessExit.Refused, "git was not run for another launch")));
        Assert.Null(EndMends.Of(new InvalidOperationException("a defect")));
        Assert.Null(EndMends.Of(new OperationCanceledException()));
    }

    /// <summary>
    /// The mark of a leg survives its ledger's document, as a host's answer carries it; a verdict that tells by itself writes none; and a word this
    /// build does not know reads as a person's, so nothing is paid for what it does not understand.
    /// </summary>
    [Fact]
    public void ALegsMark_SurvivesItsReport_AndOneNobodyKnowsIsAPersons()
    {
        var mend = new EndMend(EndMendedBy.ItsOwnTime) { File = "a/b.txt" };
        var written = LedgerReport.From([new LegEntry { Leg = "a", Verdict = LegVerdict.FileFailed, Mend = mend }, new LegEntry { Leg = "b", Verdict = LegVerdict.FileFailed }], 3).ToJson(cancelled: false, unfinished: []);

        var read = LedgerDocument.Read(written)!.Legs!;
        Assert.Equal([mend, null], read.Select(line => line.Entry(said => said).Mend));
        Assert.Equal("""{"by":"time","file":"a/b.txt"}""", JsonNode.Parse(written)!["legs"]![0]!["mend"]!.ToJsonString());
        Assert.Null(JsonNode.Parse(written)!["legs"]![1]!["mend"]);

        var later = JsonNode.Parse(written)!;
        later["legs"]![0]!["mend"]!["by"] = "aLaterWord";
        Assert.Equal(EndMendedBy.Person, LedgerDocument.Read(later.ToJsonString())!.Legs![0].Entry(said => said).Mend?.By);

        var stopped = LedgerReport.From([], 3).ToJson(HarnessExit.FileFailed, "git was not run", mend: new(EndMendedBy.Person));
        Assert.Equal(EndMendedBy.Person, LedgerDocument.Read(stopped)!.Mend!.Read().By);
    }

    /// <summary>
    /// A build refused for a file of the tree is the code's where the step's work item changed that file, and a person's where it was so before -
    /// whatever the refusal's code, whether it was raised before a leg ran, ended the whole run, or is one leg's line. A step of no item asks a person. Red where
    /// the item's own file is asked of a person, or another's is handed to an agent.
    /// </summary>
    [Theory]
    [InlineData("raised", HarnessExit.ConfigInvalid, true, EndMendedBy.Code)]
    [InlineData("raised", HarnessExit.ConfigInvalid, false, EndMendedBy.Person)]
    [InlineData("ended", HarnessExit.Refused, true, EndMendedBy.Code)]
    [InlineData("ended", HarnessExit.Refused, false, EndMendedBy.Person)]
    [InlineData("leg", HarnessExit.FileFailed, true, EndMendedBy.Code)]
    [InlineData("leg", HarnessExit.FileFailed, false, EndMendedBy.Person)]
    public async Task AFileThatWasRefused_IsTheCodes_WhereTheWorkItemChangedItAlone(string where, int code, bool changed, EndMendedBy by)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var items = new ItemSteps(kit);
        var worktree = await items.AgentAsync(ItemSteps.One, "a1");
        await File.WriteAllTextAsync(Path.Combine(worktree, changed ? "a.txt" : "b.txt"), "the item's own\n", Token);

        var refusal = new HarnessException(code, "'a.txt' does not read.") { Mend = EndMend.OfFile("a.txt") };
        var legs = Substitute.For<IBuildLegs>();
        var answered = legs.RunAsync(Arg.Any<BuildLegsRequest>(), Arg.Any<RunId>(), Arg.Any<CancellationToken>());

        if (where == "raised")
        {
            answered.Returns(Task.FromException<LegRunResult>(refusal));
        }
        else
        {
            var line = new LegEntry { Leg = "here", Verdict = where == "leg" ? LegVerdict.FileFailed : LegVerdict.Passed, Mend = where == "leg" ? refusal.Mend : null };
            var report = LedgerReport.From([line], 3);
            answered.Returns(new LegRunResult("build", null, null, report, code, refusal.Message, Cancelled: false, [], [], Stopped: where == "ended") { EndedBy = where == "ended" ? refusal : null });
        }

        var harness = kit.Harness;
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, changes: harness.ItemChanges);

        var ended = await runner.RunAsync(items.Run($"{ItemSteps.One}.verify", "a1", new WorkflowStep { Name = "verify", Type = "build", In = "made" }), Token);

        Assert.Equal(code, ended.Exit);
        Assert.Equal(by, where == "leg" ? Assert.Single(ended.Legs).MendedBy : EndMends.Of(ended.Exit, ended.Cause));
    }

    /// <summary>
    /// Files that moved while the tests read them are tried once more, and are the code's where they move again; a tree that moved before its copy was whole
    /// ran nothing, and is waited for as long as it moves. Red where the two are read alike.
    /// </summary>
    [Fact]
    public async Task FilesThatMovedAsTheTestsRan_AndBeforeTheCopyWasWhole_AreToldApart()
    {
        var (ran, started) = Of(at => at <= 2 ? OfLegs(LegExit.InputsMoved, new FlowLeg("here", LegVerdict.InputsMoved)) : Done);
        Assert.Equal(FlowRunStatus.Done, (await ran.EndsAsync(Token)).Status);
        Assert.Equal(["build", "build", "recover.diagnose", "build"], started);

        var before = LegOf(new HarnessException(LegExit.InputsMoved, "'tree' changed while it was read"));
        Assert.Equal((LegVerdict.InputsMoved, EndMendedBy.ItsOwnTime), (before.Verdict, before.MendedBy));

        var (waited, again) = Of(at => at <= 5 ? OfLegs(LegExit.InputsMoved, before) : Done);
        _ = await waited.RunAsync(Token).WaitAsync(TestBound.Hang, Token);
        Assert.Equal((FlowInstanceState.Done, 6), (waited.Instances["build"].State, again.Count(step => step == "build")));
        Assert.DoesNotContain("recover.diagnose", again);
    }

    /// <summary>A problem an agent reports that rests on refused calls alone begins no triage, and one shown otherwise does. Red where a triage is paid for the first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReportedProblem_ThatRestsOnARefusalAlone_BeginsNoTriage(bool refused)
    {
        var started = new List<string>();
        var runner = Substitute.For<IFlowStepRunner>();
        runner.RunAsync(Arg.Any<FlowStepRun>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            started.Add(call.Arg<FlowStepRun>().Spelling);
            return Task.FromResult(call.Arg<FlowStepRun>().Step.Name == "think"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [FlowPreExistingTests.Issue("the build is refused") with { RestsOnARefusal = refused }])
                : Done);
        });
        var definition = WorkflowFileParser.Parse("flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: p.md
                outputs: o.json
                onPreExisting: triage
              - name: triage
                type: reason
                raised: preExisting
                prompt: p.md
                outputs: o.json
            """);

        await TestAdvice.Coordinator(definition, runner, Substitute.For<IFlowRunnerFacts>(), new JumpingClock()).EndsAsync(Token);

        Assert.Equal(refused ? 1 : 2, started.Count);
    }

    private static FlowStepResult Done => FlowStepResult.Ended(passed: true, HarnessExit.Success);

    private static FlowStepResult OfLegs(int exit, params FlowLeg[] legs) => new() { Asked = null, Passed = false, Exit = exit, Legs = legs };

    /// <summary>A leg that ended on <paramref name="raised"/>, as its line is read for a step.</summary>
    private static FlowLeg LegOf(Exception raised)
    {
        var reached = Verdicts.ForFailure(raised)!;
        return new("here", reached.Verdict) { Mend = reached.Mend, Said = reached.Detail };
    }

    /// <summary>A run of one build answered by how often it ran, and each step started, in order.</summary>
    private static (FlowCoordinator Coordinator, List<string> Started) Of(Func<int, FlowStepResult> builds, TimeProvider? clock = null, Action? diagnosed = null, string definition = OneBuild)
    {
        var (started, at) = (new List<string>(), 0);
        var runner = Substitute.For<IFlowStepRunner>();
        runner.RunAsync(Arg.Any<FlowStepRun>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var run = call.Arg<FlowStepRun>();
            started.Add(run.Spelling.Split('+')[0]);

            if (run.Step.Name == "diagnose")
            {
                diagnosed?.Invoke();
            }

            return Task.FromResult(run.Step.Name == "build" ? builds(++at) : Done);
        });

        return (TestAdvice.Coordinator(WorkflowFileParser.Parse("flow.yml", definition), runner, Substitute.For<IFlowRunnerFacts>(), clock ?? new JumpingClock()), started);
    }
}
