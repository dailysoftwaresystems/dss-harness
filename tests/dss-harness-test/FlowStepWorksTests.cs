using System.Globalization;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Help;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Of steps that may start together the one that took longest in the repository's earlier runs goes first: how each step's turn is told of how long its
/// siblings took, and how the runs' own records keep that from one run to the next.
/// </summary>
public sealed class FlowStepWorksTests
{
    private const string Flow = """
        name: flow
        steps:
          - name: a
            type: orient
          - name: b
            type: orient
          - name: c
            type: orient
        """;

    private static readonly DateTimeOffset Began = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary><paramref name="definition"/> with how long each step took, as <paramref name="took"/> says; null for one no run says it of.</summary>
    internal static WorkflowDefinition Timed(WorkflowDefinition definition, Func<WorkflowStep, double?> took)
    {
        var frozen = FrozenSteps.Of(definition);
        return (frozen with { Steps = [.. frozen.Steps.Select(entry => entry.Step.Type is null ? entry : entry with { Step = entry.Step with { Took = took(entry.Step) } })] }).Whole();
    }

    private static WorkflowDefinition Parse(string text) => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The steps of <paramref name="definition"/> as their turns order them.</summary>
    private static string InTurn(WorkflowDefinition definition) => string.Join(' ', FlowScope.Of(definition).All.OrderBy(step => step.Turn).Select(step => step.Name));

    /// <summary>
    /// Siblings that wait on the same steps take the places they hold among them the longest first, alike ones as declared, and where no run says how long one of
    /// them takes they all stand as declared; a step beside them that waits on another, a group and what stands in it, and a step another's ending raises hold their own. Red
    /// where only the place is asked, and where a step with no length moves another.
    /// </summary>
    [Theory]
    [InlineData("a=1 b=2 c=3 d=9 e=1 f=2 on=9 g=1", "c b in f e a d on g")]
    [InlineData("a=3 b=3 c=3", "a b in e f c d on g")]
    [InlineData("a=1 b=2 e=1 f=2", "a b in f e c d on g")]
    [InlineData("a=1 b=2 c=3 e=1", "c b in e f a d on g")]
    [InlineData("", "a b in e f c d on g")]
    public void StepsThatMayStartTogether_GoTheLongestFirst(string took, string turns)
    {
        var seconds = took.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(step => step.Split('=')).ToDictionary(step => step[0], step => double.Parse(step[1], CultureInfo.InvariantCulture));
        var definition = Parse("""
            name: flow
            steps:
              - name: a
                type: orient
              - name: b
                type: orient
              - name: in
                steps:
                  - name: e
                    type: orient
                  - name: f
                    type: orient
              - name: c
                type: orient
              - name: d
                type: orient
                dependsOn: [a]
              - name: on
                type: orient
                on: {step: a, outcome: failure}
              - name: g
                type: orient
                dependsOn: [b]
            """);

        Assert.Equal(turns, InTurn(Timed(definition, step => seconds.TryGetValue(step.Name, out var its) ? its : null)));
    }

    /// <summary>
    /// Siblings two of which cannot run at once stand as declared however long each took, for the second works on what the first left; those that share what they hold go the longest first. Red where only their
    /// lengths are asked.
    /// </summary>
    [Theory]
    [InlineData("{name: x, type: push}|{name: y, type: pull-request}", false)]
    [InlineData("{name: x, type: reason, in: add}|{name: y, type: reason, in: add}", false)]
    [InlineData("{name: x, type: reason, in: add}|{name: y, type: reason, in: other}", true)]
    [InlineData("{name: x, type: fold, of: add}|{name: y, type: fold, of: other}", false)]
    [InlineData("{name: x, type: build, in: add}|{name: y, type: test, in: add}", false)]
    [InlineData("{name: x, type: build, in: add}|{name: y, type: test, in: other}", true)]
    [InlineData("{name: x, type: run, runner: r, in: add}|{name: y, type: run, runner: r, in: add}", false)]
    [InlineData("{name: x, type: reason, resume: before}|{name: y, type: reason, resume: before}", false)]
    [InlineData("{name: x, type: orient, alone: true}|{name: y, type: orient}", false)]
    [InlineData("{name: x, type: orient}|{name: z, type: fold, of: add}|{name: y, type: orient}", false)]
    [InlineData("{name: x, type: orient}|{name: y, type: orient}", true)]
    [InlineData("{name: x, type: reason}|{name: y, type: reason}", true)]
    public void StepsThatCannotRunAtOnce_KeepTheOrderDeclared(string steps, bool longestFirst)
    {
        var seconds = 0;
        var declared = steps.Split('|').Select(step => step.Trim('{', '}').Split(", ").Select(key => key.Split(": ")).ToDictionary(key => key[0], key => key[1])).Select(step => new WorkflowStep
        {
            Name = step["name"],
            Type = step["type"],
            In = step.GetValueOrDefault("in"),
            Of = step.GetValueOrDefault("of"),
            Runner = step.GetValueOrDefault("runner"),
            Resume = step.GetValueOrDefault("resume"),
            Alone = step.ContainsKey("alone") ? true : null,
            DependsOn = ["before"],
            Took = ++seconds,
        }).ToList();
        var definition = Parse(Flow) with { Steps = [new WorkflowStep { Name = "before", Type = "reason", Took = 1 }, .. declared] };
        var names = declared.Select(step => step.Name).ToList();

        Assert.Equal(["before", .. longestFirst ? names.AsEnumerable().Reverse() : names], InTurn(definition).Split(' '));
    }

    /// <summary>Giving every step of a flow its turn costs its steps, twice as many twice the work. Red where each step looks at every sibling.</summary>
    [Fact]
    public void TheTurnsOfTwiceTheSteps_TakeTwiceTheWork()
    {
        LinearWork.Holds(
            count =>
            {
                var definition = Timed(Parse(string.Join('\n', ["name: flow", "steps:", .. Enumerable.Range(0, count).Select(at => $"  - name: s{at}\n    type: orient")])), step => step.Name.Length);
                return () => _ = FlowScope.Of(definition);
            },
            400);
    }

    /// <summary>
    /// A run that ends keeps how long each of its steps worked, and the next starts those that took longest first: its frozen definition says how long each took, its records alone the
    /// order it goes by, and a resume holds the workflow to be the one it began with. Red where the next run reads none of it, and where a resume takes a length for a change of the workflow.
    /// </summary>
    [Fact]
    public async Task TheNextRun_StartsTheLongestFirst_AsItsOwnDefinitionSays()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Flow);
        using var owned = repository;

        Assert.Equal(HarnessExit.Success, await RunAsync(repository, runner));
        Assert.Equal(["a", "b", "c"], runner.Started);

        var kept = Kept(repository);
        Assert.Equal(["a", "b", "c"], kept.Steps.Select(step => step.Step));
        Assert.All(kept.Steps, step => Assert.Equal(("flow", "orient", null, null, "r1"), (step.Workflow, step.Type, step.Model, step.Effort, Assert.Single(step.Runs).Run)));
        Took(repository, kept, ("a", 1), ("b", 2), ("c", 3));

        var next = new FlowServiceTests.SteppedRunner();
        Assert.Equal(HarnessExit.Success, await RunAsync(repository, next));
        Assert.Equal(["c", "b", "a"], next.Started);

        var run = OrchestratorLayout.Of(Layout(repository), "r2");
        var store = repository.Harness.OrchestrationStore;
        var frozen = store.ReadDefinition(run)!;
        Assert.Equal([1d, 2d, 3d], frozen.Steps.Select(step => step.Took));
        Assert.Equal(FlowRunContext.DigestOf(frozen), store.ReadFlow(run)!.DefinitionDigest);
        Assert.Equal([2, null, 0], store.ReadFlow(run)!.Steps.OrderBy(step => step.Place).Select(step => step.Turn));
        Assert.Equal(FlowResume.Said(Parse(Flow)), FlowResume.Said(Timed(Parse(Flow), step => 7)));
        Assert.Equal(["r1", "r2"], Kept(repository).Steps[0].Runs.Select(one => one.Run));
    }

    /// <summary>
    /// A record that cannot be read or written changes nothing of a run: it ends as it would, in the workflow's order, and says which file and why. One that is no record of steps is begun anew by
    /// the run's own. Red where the run fails for it, where nothing says it, and where a damaged file stands for ever.
    /// </summary>
    [Theory]
    [InlineData("damaged")]
    [InlineData("other")]
    [InlineData("endless")]
    [InlineData("full")]
    [InlineData("unseen")]
    public async Task ARecordThatCannotBeReadOrWritten_IsSaid_AndTheWorkflowsOrderHolds(string how)
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Flow);
        using var owned = repository;
        var file = FlowStepWorks.FileOf(Layout(repository));
        var output = new FlowServiceTests.Warned(repository.Harness.Output);
        IFileSystem? files = how switch
        {
            "full" => new FullDisk(repository.Harness.FileSystem, FlowStepWorks.FileName) { IsFull = true },
            "unseen" => new Unseen(repository.Harness.FileSystem, file),
            _ => null,
        };

        if (files is null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, how switch
            {
                "damaged" => "{ no",
                "other" => "{\"schema\":2,\"steps\":[]}",
                _ => $"{{\"schema\":1,\"steps\":[{{\"workflow\":\"flow\",\"at\":\"{FlowStepWorks.Under("flow", "a")}\",\"step\":\"a\",\"type\":\"orient\",\"runs\":[{{\"run\":\"r0\",\"startedAt\":\"2026-12-01T00:00:00+00:00\",\"endedAt\":\"2026-12-01T00:00:00+00:00\",\"seconds\":1e13}}]}}]}}",
            });
        }

        var ended = await FlowServiceTests.Service(repository.Harness, runner, output: output, fileSystem: files).RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.Success, ended.ExitCode);
        Assert.Equal(["a", "b", "c"], runner.Started);
        var unread = $"the record of how long steps worked, '{file}', could not be read, so the steps of this run start in the workflow's own order: ";
        var unkept = $"how long the steps of run 'r1' worked could not be kept in '{file}', so the next run orders its steps without it: ";
        var said = output.Warnings.Where(line => line.Contains(file, StringComparison.Ordinal)).ToList();

        switch (how)
        {
            case "damaged":
                Assert.StartsWith(unread, Assert.Single(said), StringComparison.Ordinal);
                break;
            case "other":
                Assert.Equal([unread + "it is of schema 2, and this build reads 1"], said);
                break;
            case "endless":
                Assert.Equal([unread + "it says step 'a' worked for no length of time"], said);
                break;
            case "full":
                Assert.Equal([unkept + FullDisk.Why], said);
                break;
            default:
                Assert.Equal(2, said.Count);
                Assert.StartsWith(unread, said[0], StringComparison.Ordinal);
                Assert.StartsWith(unkept, said[1], StringComparison.Ordinal);
                break;
        }

        if (files is null)
        {
            Assert.Equal(["a", "b", "c"], Kept(repository).Steps.Select(step => step.Step));
        }
    }

    /// <summary>
    /// Runs that end at once each count, one that ends twice counts once, a step keeps its newest runs, one of a name taken again is another run, and a step the workflow declares no more is let go while another workflow's
    /// stands. Red where two ends write over one another.
    /// </summary>
    [Fact]
    public async Task EachRunThatEnds_CountsOnce_HoweverManyEndAtOnce()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Flow);
        using var owned = repository;
        await RunAsync(repository, runner);
        var layout = Layout(repository);
        File.Delete(FlowStepWorks.FileOf(layout));
        var warned = new System.Collections.Concurrent.ConcurrentQueue<string>();

        Parallel.For(1, 9, number => Works(repository, warned.Enqueue).Record(layout, Placed(repository, $"r{number}", _ => number), Began.AddHours(number)));

        Assert.Empty(warned);
        Assert.All(Kept(repository).Steps, step => Assert.Equal(Enumerable.Range(1, 8).Select(number => ($"r{number}", (double)number)), step.Runs.Select(run => (run.Run, run.Seconds))));

        Works(repository, warned.Enqueue).Record(layout, Placed(repository, "r8", _ => 80), Began.AddHours(9));
        Works(repository, warned.Enqueue).Record(layout, Placed(repository, "r1", _ => 90, Began.AddDays(1)), Began.AddDays(2));
        Works(repository, warned.Enqueue).Record(layout, Placed(repository, "r9", _ => 100), Began.AddDays(3));
        Works(repository, warned.Enqueue).Record(layout, Placed(repository, "r10", _ => 110), Began.AddDays(4));
        var newest = Kept(repository);
        Assert.Equal([2d, 3, 4, 5, 6, 7, 80, 90, 100, 110], newest.Steps[0].Runs.Select(run => run.Seconds));

        // What a run of another shape of the workflow leaves: its own steps, and every other workflow's.
        var other = newest.Steps[0] with { Workflow = "other" };
        Write(repository, newest with { Steps = [.. newest.Steps, other] });
        Works(repository, warned.Enqueue).Record(layout, Placed(repository, "r11", _ => 1, flow: Parse(Flow.Replace("name: b", "name: z", StringComparison.Ordinal))), Began.AddDays(5));
        Assert.Equal(["flow a", "flow c", "other a", "flow z"], Kept(repository).Steps.Select(step => $"{step.Workflow} {step.Step}"));
        Assert.Empty(warned);
    }

    /// <summary>
    /// A step's work is the middle of what its instances that ended done ran, each whole on one model at one effort: a failed one, and one that went on with another model, say nothing. The next run is told by the
    /// model and effort the step begins with alone. Red where a step is told by its place alone.
    /// </summary>
    [Fact]
    public async Task AWork_IsOfOneModelAndEffort_AndTellsAStepThatBeginsWithThem()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Flow);
        using var owned = repository;
        await RunAsync(repository, runner);
        var layout = Layout(repository);
        File.Delete(FlowStepWorks.FileOf(layout));
        var providers = AgentProviders.Resolve(TestAdvice.Config(FlowServiceTests.Workflow)).Providers!;
        var model = providers.ModelsFor(null, null)[0].Model.Code;
        var reasons = Parse($$"""
            name: flow
            steps:
              - name: a
                type: reason
                prompt: a.md
                outputs: a.json
                model: {{model}}
                effort: high
              - name: b
                type: reason
                prompt: b.md
                outputs: b.json
                model: {{model}}
                effort: medium
            """);
        var works = Works(repository, line => Assert.Fail(line));
        var one = Placed(repository, "r1", _ => 4, flow: reasons, attempts: [new(1, Model: model, Effort: "high"), new(2, Model: model, Effort: "high")]);

        works.Record(layout, one, Began);
        Assert.Equal([("a", model, "high", 4d), ("b", model, "high", 4d)], Kept(repository).Steps.Select(step => (step.Step, step.Model, step.Effort, step.Runs[0].Seconds)));
        Assert.Equal([4d, null], works.Given(layout, reasons, providers, (_, _) => null).Steps.Select(step => step.Took));
        Assert.Equal([null, null], works.Given(layout, reasons, null, (_, _) => null).Steps.Select(step => step.Took));

        works.Record(layout, Placed(repository, "r2", _ => 9, flow: reasons, attempts: [new(1, Model: model, Effort: "high"), new(2, Model: "another", Effort: "high")]), Began.AddHours(1));
        works.Record(layout, Placed(repository, "r3", _ => 9, flow: reasons, state: nameof(FlowInstanceState.Failed)), Began.AddHours(2));
        Assert.All(Kept(repository).Steps, step => Assert.Equal(["r1"], step.Runs.Select(run => run.Run)));

        // Three instances of a step in one run are one work: the middle one's.
        var many = Placed(repository, "r4", _ => 0, flow: reasons, attempts: [new(1, Model: model, Effort: "high")]);
        var steps = many.Flow.Steps.Where(step => step.Step == "a").SelectMany(step => new[] { 30d, 10, 20 }.Select(seconds => step with { Measure = step.Measure! with { Ran = seconds } })).ToList();
        works.Record(layout, FlowPlaced.Of(many.Flow with { Steps = steps }, reasons, OrchestratorLayout.Of(layout, "r1")), Began.AddHours(3));
        Assert.Equal([4d, 20d], Kept(repository).Steps[0].Runs.Select(run => run.Seconds));
        Assert.Equal(12d, works.Given(layout, reasons, providers, (_, _) => null).Steps[0].Took);
    }

    /// <summary>The README, the architecture and the workflows topic say which step goes first, where that is kept and what a record that cannot be read comes to.</summary>
    [Fact]
    public void TheDocuments_SayWhichStepGoesFirst()
    {
        Assert.Contains($"Of steps of one group that wait on the same steps, the one that took longest in the repository's earlier runs starts first, where limits leave no room for them all: a run keeps how long each of its steps worked as it ends, in `.orchestrators/{FlowStepWorks.FileName}`, by its model and effort, and the next run reads the median of the newest {FlowStepWorks.Kept} runs once, as it begins.", Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains($"Of steps of one group that wait on the same steps, the one that took longest in the repository's earlier runs starts first, where limits leave no room for them all: a run keeps how long each of its steps worked as it ends, in .orchestrators/{FlowStepWorks.FileName}, by its model and effort, and the next run reads the median of the newest {FlowStepWorks.Kept} runs once, as it begins.", Prose.Words(HelpTopics.Render("workflows")), StringComparison.Ordinal);
        Assert.Contains($"(`FlowStepWorks`, `.orchestrators/{FlowStepWorks.FileName}`)", Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    private static HarnessLayout Layout(FlowServiceTests.Repository repository) => new(repository.Path, repository.Path);

    private static async Task<int> RunAsync(FlowServiceTests.Repository repository, IFlowStepRunner runner)
        => (await FlowServiceTests.Service(repository.Harness, runner).RunAsync(repository.Path, FlowServiceTests.Workflow, run: null, inputs: null, json: false, cancellationToken: Token)).ExitCode;

    private static FlowStepWorks Works(FlowServiceTests.Repository repository, Action<string> warn) => new(repository.Harness.FileSystem, repository.Harness.OrchestrationStore, warn);

    private static FlowStepWorksFile Kept(FlowServiceTests.Repository repository) => JsonStateFile.Read<FlowStepWorksFile>(repository.Harness.FileSystem, FlowStepWorks.FileOf(Layout(repository)))!;

    private static void Write(FlowServiceTests.Repository repository, FlowStepWorksFile file) => JsonStateFile.Write(repository.Harness.FileSystem, FlowStepWorks.FileOf(Layout(repository)), file, Token);

    /// <summary>Writes that each step named took the seconds beside it in its one run.</summary>
    private static void Took(FlowServiceTests.Repository repository, FlowStepWorksFile kept, params (string Step, double Seconds)[] took)
        => Write(repository, kept with { Steps = [.. kept.Steps.Zip(took, (step, one) => step with { Runs = [step.Runs[0] with { Seconds = one.Seconds }] })] });

    /// <summary>The records of the repository's first run, as those of a run named <paramref name="run"/> of <paramref name="flow"/>, each step's work what <paramref name="ran"/> says.</summary>
    private static FlowPlaced Placed(FlowServiceTests.Repository repository, string run, Func<int, double> ran, DateTimeOffset? began = null, WorkflowDefinition? flow = null, IReadOnlyList<FlowStepAttempt>? attempts = null, string state = nameof(FlowInstanceState.Done))
    {
        var layout = OrchestratorLayout.Of(Layout(repository), "r1");
        var definition = flow ?? Parse(Flow);
        var held = repository.Harness.OrchestrationStore.ReadFlow(layout)!;

        return FlowPlaced.Of(
            held with
            {
                Run = run,
                StartedAt = began ?? Began,
                Steps = [.. definition.Steps.Select((step, at) => held.Steps.First(one => one.Place == at) with { Step = step.Name, Type = step.Type, State = state, Measure = new FlowStepMeasure(Ran: ran(at), Attempts: attempts ?? [new(1)]) })],
            },
            definition,
            layout);
    }

    /// <summary>A machine's files on which one file cannot be looked at, for a place on the way to it.</summary>
    private sealed class Unseen(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => path == file ? throw new UntoldPathException(path, Path.GetDirectoryName(path)!, UntoldPast.Why) : base.KindOf(path);
    }
}
