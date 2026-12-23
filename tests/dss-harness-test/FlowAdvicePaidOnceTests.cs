using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

/// <summary>
/// An asking of the advisor is paid for once and charged once, wherever the process or the session ends around it: while it
/// is sought, once it answered and before the engine took it, and between the two writes that take it. Over the advisor's
/// real runner, the run's real records and a resume from the disk; the client alone is a fake, which keeps what a real one keeps.
/// </summary>
public sealed class FlowAdvicePaidOnceTests
{
    /// <summary>What one asking costs: 15,625 output tokens at 50 USD a million.</summary>
    private const double AskingUsd = 0.78125;

    /// <summary>The agent the step works as.</summary>
    private const string Agent = "a1";

    private const string Recommends = """{"answer":"more","why":"it was nearly done"}""";

    private const string Holds = """{"outcome":"holds","answer":"retry","why":"the log shows it"}""";

    private const string DoesNotHold = """{"outcome":"doesNotHold","why":"there is no cache","shown":["src/a.cs:12"]}""";

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        advisor:
          agent: advisor
          prompt: prompts/recommend.md
          tier: best
        inputs:
          - name: request
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
        """);

    /// <summary>Where the first engine ends.</summary>
    public enum Cut
    {
        /// <summary>The session is ended in order while the advisor works.</summary>
        StoppedWhileSought,

        /// <summary>The process ends while the advisor works.</summary>
        CrashedWhileSought,

        /// <summary>The session is ended once the advisor answered and before the engine took its answer.</summary>
        StoppedOnceAnswered,

        /// <summary>The process ends once the advisor answered and before anything of it is written.</summary>
        CrashedOnceAnswered,

        /// <summary>The process ends between the two writes that take an answer: the question's and the step's.</summary>
        CrashedBetweenTheWrites,
    }

    /// <summary>
    /// A recommendation cut off anywhere is charged once: asked again only where the advisor had not answered, both askings
    /// charged then; else the answer it gave is the question's, and the resume asks nobody.
    /// </summary>
    [Theory]
    [InlineData(Cut.StoppedWhileSought, 2)]
    [InlineData(Cut.CrashedWhileSought, 2)]
    [InlineData(Cut.StoppedOnceAnswered, 1)]
    [InlineData(Cut.CrashedOnceAnswered, 1)]
    [InlineData(Cut.CrashedBetweenTheWrites, 1)]
    public async Task ARecommendationCutOff_IsPaidForOnce_AndChargedOnce(Cut cut, int askings)
    {
        using var temp = new TempDirectory();
        var run = await CutRun.MakeAsync(temp);

        await run.FirstAsync(cut, idea: null);
        await run.ResumeAsync(asksAgain: cut is not (Cut.StoppedOnceAnswered or Cut.CrashedBetweenTheWrites));

        run.IsPaidOnce(askings, ideas: [null, null]);
    }

    /// <summary>
    /// A person's idea whose weighing is cut off anywhere is charged once, and weighed again only where the advisor had not
    /// answered: what it had said of it is carried out at the resume, whether it holds or not.
    /// </summary>
    [Theory]
    [InlineData(Cut.StoppedWhileSought, true, 3)]
    [InlineData(Cut.CrashedWhileSought, true, 3)]
    [InlineData(Cut.StoppedOnceAnswered, true, 2)]
    [InlineData(Cut.StoppedOnceAnswered, false, 2)]
    [InlineData(Cut.CrashedOnceAnswered, true, 2)]
    [InlineData(Cut.CrashedBetweenTheWrites, true, 2)]
    [InlineData(Cut.CrashedBetweenTheWrites, false, 2)]
    public async Task AWeighingCutOff_IsPaidForOnce_AndChargedOnce(Cut cut, bool holds, int askings)
    {
        using var temp = new TempDirectory();
        var run = await CutRun.MakeAsync(temp);

        await run.FirstAsync(cut, idea: holds ? Holds : DoesNotHold);
        await run.ResumeAsync(asksAgain: holds || cut is not Cut.CrashedBetweenTheWrites);

        run.IsPaidOnce(askings, ideas: [null, 1, 1]);
        Assert.Equal(holds ? FlowIdea.Taken : FlowIdea.DoesNotHold, run.Question.Ideas!.Single().State);
    }

    /// <summary>
    /// A weighing a crash cut off was paid for whatever the person does next: answered another way before the run is taken up,
    /// nothing asks the same again, and what it spent is counted on the step, on the run and on the question all the same.
    /// </summary>
    [Theory]
    [InlineData(Cut.CrashedWhileSought)]
    [InlineData(Cut.CrashedOnceAnswered)]
    public async Task AWeighingCutOff_WhoseQuestionIsThenAnsweredAnotherWay_IsCountedAllTheSame(Cut cut)
    {
        using var temp = new TempDirectory();
        var run = await CutRun.MakeAsync(temp);
        await run.FirstAsync(cut, idea: Holds);
        Assert.Equal(AskingUsd, run.Spent);

        await run.ResumeAsync(asksAgain: false);

        run.IsPaidOnce(2, ideas: [null, 1]);
        Assert.Equal(FlowIdea.Overtaken, run.Question.Ideas!.Single().State);
    }

    /// <summary>
    /// A defect that ends the session while an advice is under way charges nothing no record will say: the step stands as it was
    /// last said, as every engine a row makes is held to as it is done with, and the resume counts the asking and takes up what
    /// its advisor answered.
    /// </summary>
    [Fact]
    public async Task AnAdviceADefectEnded_IsChargedByTheResume_NeverUnsaid()
    {
        using var temp = new TempDirectory();
        var run = await CutRun.MakeAsync(temp);

        await run.BreakAsync();
        Assert.Equal(0, run.Spent);
        await run.ResumeAsync(asksAgain: true);

        run.IsPaidOnce(1, ideas: [null]);
    }

    /// <summary>
    /// An advice a release up to 0.7.2 left says not what it was asked for, nor whether the run was charged for it: it is taken
    /// for no question's and charged to none, and the question is asked again, in a directory of its own.
    /// </summary>
    [Fact]
    public async Task AnAdviceAnEarlierReleaseLeftCutOff_IsNobodys_AndTheQuestionIsAskedAgain()
    {
        using var temp = new TempDirectory();
        var run = await CutRun.MakeAsync(temp);
        await run.FirstAsync(Cut.CrashedWhileSought, idea: null);
        var left = run.Client.Asked.Single().RecordDirectory!;
        File.Delete(Path.Combine(left, AdvisorRunner.AskedFileName));

        await run.ResumeAsync(asksAgain: true);

        Assert.Equal(2, run.Client.Asked.Count);
        var asking = Assert.Single(run.Question.Askings!);
        Assert.Equal((Path.Combine(Path.GetDirectoryName(left)!, "2"), AskingUsd), (asking.Advice, asking.Usd));
        Assert.Equal(AskingUsd, run.Spent);
        Assert.Equal([new FlowAdvicesCharged(2, 2, Agent)], run.Charged);
    }

    /// <summary>One run cut off and taken up again, from its records alone.</summary>
    private sealed class CutRun(OrchestrationKit kit)
    {
        public Client Client { get; } = new(kit.Harness.FileSystem);

        public FlowQuestionEntry Question => kit.Harness.OrchestrationStore.ReadFlowQuestions(kit.Layout)!.Questions.Single();

        public double Spent => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.Layout)!.Spent.Usd;

        public IReadOnlyList<FlowAdvicesCharged>? Charged => Advice?.Charged;

        private FlowStepAdvice? Advice => kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.Layout)!.Steps.Single().Measure!.Advice;

        public static async Task<CutRun> MakeAsync(TempDirectory temp) => new((await AdvisorRunnerTests.ReadyAsync(temp)).Kit);

        /// <summary>The first engine, cut off at the recommendation, or - the recommendation given - at the weighing of an idea the advisor says <paramref name="idea"/> of.</summary>
        public async Task FirstAsync(Cut cut, string? idea)
        {
            var at = idea is null ? 1 : 2;
            var between = false;
            using var written = Records();
            var crashing = new CrashingRecords(
                written,
                _ => false,
                lands: cut is not Cut.CrashedOnceAnswered,
                picksRun: snapshot => cut is Cut.CrashedOnceAnswered or Cut.CrashedBetweenTheWrites && idea == Holds && snapshot.Spent.Usd > AskingUsd,
                picksQuestions: questions => questions.Single() is var asked && cut switch
                {
                    Cut.CrashedWhileSought => idea is null ? asked.Recommendation!.State == "sought" : asked.Ideas?.Count == 1,
                    Cut.CrashedOnceAnswered => asked.Askings?.Count == at,
                    Cut.CrashedBetweenTheWrites => idea != Holds && asked.Askings?.Count == at,
                    _ => false,
                });
            Client.Answers = asking => idea is not null && asking == 2 ? idea : Recommends;
            Client.Held = asking => asking != at ? Hold.None
                : cut is Cut.StoppedWhileSought or Cut.CrashedWhileSought ? Hold.BeforeItAnswers
                : cut is Cut.StoppedOnceAnswered ? Hold.OnceItAnswered
                : Hold.None;
            var runner = new Steps(limited: true);
            var coordinator = Engine(runner, crashing, resume: null);
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

            if (idea is not null)
            {
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
                Assert.True(coordinator.TryAnswer("q1", "idea", "clear the cache", out var problem), problem);
            }

            var session = coordinator.RunAsync(ending.Token);

            if (Client.Held(at) is Hold.None)
            {
                _ = await session.WaitAsync(Bound, Token);
                between = true;
            }
            else
            {
                await Client.Holding.Task.WaitAsync(Bound, Token);
                await ending.CancelAsync();
                _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
            }

            Assert.Equal(at, Client.Asked.Count);
            Assert.Equal(cut is not (Cut.StoppedWhileSought or Cut.StoppedOnceAnswered), crashing.Ended);
            Assert.Equal(cut is Cut.CrashedOnceAnswered or Cut.CrashedBetweenTheWrites, between);
        }

        /// <summary>The first engine, ended by a defect of its records while the advisor, which has answered, is still held.</summary>
        public async Task BreakAsync()
        {
            Client.Held = _ => Hold.OnceItAnswered;
            using var written = Records();
            var coordinator = Engine(new Steps(limited: true), new BreaksAtAPause(written), resume: null);
            var session = coordinator.RunAsync(Token);

            await Client.Holding.Task.WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            var defect = await Assert.ThrowsAsync<InvalidOperationException>(() => session.WaitAsync(Bound, Token));
            Assert.Equal(BreaksAtAPause.Defect, defect.Message);
        }

        /// <summary>
        /// A new engine takes the run up from the disk, and the question is answered: by the idea that holds, or by the person
        /// once the session gave it what it owed - at once where <paramref name="asksAgain"/> says the cut left it owing nothing.
        /// </summary>
        public async Task ResumeAsync(bool asksAgain)
        {
            Client.Held = _ => Hold.None;
            Client.Answers = asking => asking > 1 && Question.Ideas is not null ? Holds : Recommends;
            using var records = Records();
            var resume = new FlowResume(kit.Harness.OrchestrationStore, kit.Layout, kit.Harness.FileSystem).Load(Definition, kit.Harness.OrchestrationStore.ReadDefinition(kit.Layout)!);

            var engine = Engine(new Steps(limited: false), records, resume);
            var status = asksAgain ? (await engine.RunAsync(Token).WaitAsync(Bound, Token)).Status : FlowRunStatus.Paused;

            if (status is FlowRunStatus.Paused)
            {
                Assert.Equal("open", Question.State);
                Assert.True(engine.TryAnswer("q1", "retry", null, out var problem), problem);
                status = (await engine.RunAsync(Token).WaitAsync(Bound, Token)).Status;
            }

            Assert.Equal(FlowRunStatus.Done, status);
        }

        /// <summary>The advisor was asked <paramref name="askings"/> times in all, each charged once to the step and to the run, and said once on the question.</summary>
        public void IsPaidOnce(int askings, int?[] ideas)
        {
            Assert.Equal(askings, Client.Asked.Count);
            Assert.Equal((askings * AskingUsd, askings * AskingUsd), (Spent, Advice!.Usd));
            Assert.Equal([new FlowAdvicesCharged(1, askings, Agent)], Charged);

            var asked = Question;
            Assert.Equal(("answered", "given", "more"), (asked.State, asked.Recommendation!.State, asked.Recommendation.Answer));
            Assert.Equal(
                Client.Asked.Zip(ideas).Select(pair => ((string?)pair.First.RecordDirectory, pair.Second, (double?)AskingUsd)),
                asked.Askings!.Select(asking => ((string?)asking.Advice, asking.Idea, asking.Usd)));
        }

        private FlowRunRecords Records() => new(kit.Harness.FileSystem, kit.Harness.OrchestrationStore, kit.Layout, FlowRunContext.Of(kit.Layout.Name, Definition));

        private FlowCoordinator Engine(IFlowStepRunner runner, IFlowRecords records, FlowResumeState? resume)
        {
            var folder = Path.Combine(kit.Main, ".harness-config", "workflows", "flow");
            string? Text(string named) => File.Exists(Path.Combine(folder, named)) ? File.ReadAllText(Path.Combine(folder, named)) : null;

            return TestAdvice.Coordinator(
                Definition,
                runner,
                new RunnerFacts(),
                inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["request"] = "build the login" },
                records: records,
                resume: resume,
                runName: kit.Layout.Name,
                place: new FlowRunPlace(kit.Main, kit.Layout.Name, StartCommit: null, Definition),
                advisor: AdvisorRunnerTests.Runner(kit, Client),
                workflowFile: (_, named) => Text(named) ?? "Do the work.",
                workflowFileIfThere: Text);
        }
    }

    /// <summary>Records whose write of a pause's beginning is a defect.</summary>
    private sealed class BreaksAtAPause(IFlowRecords inner) : RecordsOver(inner)
    {
        public const string Defect = "a record was written out of order";

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (kind is FlowChangeKind.PauseBegan)
            {
                throw new InvalidOperationException(Defect);
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>Where an asking of the client is held until its token ends it.</summary>
    private enum Hold
    {
        None,
        BeforeItAnswers,
        OnceItAnswered,
    }

    /// <summary>The client as a fake that keeps what the real one keeps of each run: its stream as it goes, its result once it answered.</summary>
    private sealed class Client(IFileSystem fileSystem) : IAgentRunner
    {
        private static readonly AgentUsage Turn = new(0, 15_625, 0, 0, 0, 0);

        public List<AgentStepRequest> Asked { get; } = [];

        /// <summary>What each asking answers, by its place from 1.</summary>
        public Func<int, string> Answers { get; set; } = _ => Recommends;

        /// <summary>Where each asking is held, by its place from 1.</summary>
        public Func<int, Hold> Held { get; set; } = _ => Hold.None;

        /// <summary>Done once an asking is held.</summary>
        public TaskCompletionSource Holding { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
        {
            Asked.Add(step);
            var place = Asked.Count;
            var held = Held(place);
            var used = new UsageReported(Turn, Turn);

            using (var stream = StoredStream.Open(fileSystem, step.RecordDirectory!, new Masking()))
            {
                await stream.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, "anthropic"));
                await stream.EmitAsync(used);
            }

            await events!.EmitAsync(used);

            if (held is Hold.BeforeItAnswers)
            {
                Holding.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            var result = new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Answers(place), Model: step.Model);
            JsonStateFile.Write(fileSystem, Path.Combine(step.RecordDirectory!, AgentRunner.ResultFileName), result, Token);

            if (held is Hold.OnceItAnswered)
            {
                Holding.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ContinueWith(_ => { }, Token, TaskContinuationOptions.None, TaskScheduler.Default);
            }

            return result;
        }

        /// <inheritdoc/>
        public IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("the advisor's runner asks for the result alone");
    }

    /// <summary>The run's one step: its first attempt reaches its turns where <paramref name="limited"/>, which the run asks of; every other passes.</summary>
    private sealed class Steps(bool limited) : IFlowStepRunner
    {
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(limited && run.Attempt == 1 ? FlowStepResult.AtLimit("turns", "12 turns") : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }
}
