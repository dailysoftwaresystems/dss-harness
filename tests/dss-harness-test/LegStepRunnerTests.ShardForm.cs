using System.Text.Json.Nodes;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Schemas;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The shard-form step: an agent's form written into the configuration of its worktree, for every leg that would use it,
/// and kept there only where each was shown to run in its shards what its whole command does.
/// </summary>
public sealed partial class LegStepRunnerTests
{
    private const string Form = """{ "list": ["--list"], "run": ["--only={units}"], "env": [], "report": ["--report={resultsDir}"] }""";

    /// <summary>
    /// A form is written for the leg the step names and each other that would use it, which are then tested in as many
    /// shards as any of them is asked for, each held to its whole command, as many at once as the step took processes.
    /// Where each held, the form is kept, in the agent's worktree alone, and the step answers what its legs reached.
    /// </summary>
    [Fact]
    public async Task AShardForm_IsKept_WhereEachLegItIsForWasShownToRunWhatItsWholeCommandDoes()
    {
        var (harness, repository) = await RepositoryAsync(Unsplit());
        var (_, worktree) = await AgentAsync(harness, repository);
        var main = await File.ReadAllBytesAsync(HarnessFactory.ConfigPath(repository.Path), Token);
        var wrote = new List<string?>();
        var legs = new FakeLegs
        {
            Answer = Result([Shown("second"), Shown("native")], HarnessExit.Success, "passed"),
            WhileItRuns = _ => wrote.Add(FormOf(harness, worktree)),
        };
        var testing = new FlowRunPlace(repository.Path, "r1", null, WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: tests
                type: test
                legs: [second]
                shards: 5
            """));

        var result = await Keeper(harness, legs).RunAsync(Keep(repository) with { Place = testing, Processes = 4 }, Token);

        wrote.Add(FormOf(harness, worktree));

        const string Written = """{"list":["--list"],"run":["--only={units}"],"report":["--report={resultsDir}"]}""";

        Assert.True(result.Passed, result.Error);
        Assert.Equal([Written, Written], wrote);
        Assert.Equal(main, await File.ReadAllBytesAsync(HarnessFactory.ConfigPath(repository.Path), Token));
        Assert.Equivalent(
            new TestLegsRequest
            {
                Directory = worktree,
                LegNames = ["second", "native"],
                Split = new ShardSplit(5, Proves: true),
                ShardsAtOnce = 4,
                Watch = legs.Asked[0].Watch,
                WaitsForLocks = true,
                Isolation = legs.Asked[0].Isolation,
            },
            Assert.Single(legs.Asked),
            strict: true);
        Assert.Equal([new FlowLeg("second", LegVerdict.Passed), new FlowLeg("native", LegVerdict.Passed)], result.Legs);
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find(WorkflowStepTypes.ShardForm)!.Output!)!, result.Output!));
    }

    /// <summary>
    /// A form that was not shown to hold on each of its legs is taken back, and the configuration is as it was to the byte:
    /// where a leg failed, or could not be run, which decides the step as it does any; where none failed and one was not
    /// held to its whole command, or has no line, which the step refuses, with what its legs reached; and where something
    /// else ended their run, whose own code and line are the step's.
    /// </summary>
    [Fact]
    public async Task AFormThatWasNotShownToHold_IsTakenBack_AndNeverPassesForOneThatWas()
    {
        const string Unproved = "'keep' did not keep its form: none of 'native', 'second' failed, and not each was shown to run in its shards what its whole command does. "
            + "One that was not run never is, and nor is one whose machine has an older dssharness.";
        (string How, LegRunResult Answer, int Exit, string? Error)[] cases =
        [
            ("failed", Result([Shown("native"), Line("second", LegVerdict.Failed)], HarnessExit.CommandFailed, "a leg failed"), HarnessExit.CommandFailed, null),
            ("unreachable", Result([Shown("native"), Line("second", LegVerdict.SkippedUnavailable)], HarnessExit.Incomplete, "a leg could not run"), HarnessExit.Incomplete, null),
            ("not held to its command", Result([Shown("native"), Line("second")], HarnessExit.Success, "passed"), HarnessExit.Refused, Unproved),
            ("differs", Result([Shown("native"), Line("second", whole: new LegWhole(2, 1, "failed"))], HarnessExit.Success, "passed"), HarnessExit.Refused, Unproved),
            ("not asked for", Result([Shown("native"), Line("second", LegVerdict.SkippedNotSelected)], HarnessExit.Success, "passed"), HarnessExit.Refused, Unproved),
            ("no line", Result([Shown("native")], HarnessExit.Success, "passed"), HarnessExit.Refused, Unproved),
            ("refused", Result([Shown("native"), Shown("second")], HarnessExit.ConfigInvalid, "it changed under the run") with { Stopped = true }, HarnessExit.ConfigInvalid, "it changed under the run"),
            ("interrupted", Result([Shown("native"), Shown("second")], HarnessExit.Cancelled, "interrupted") with { Cancelled = true }, HarnessExit.Cancelled, "interrupted"),
        ];

        var (harness, repository) = await RepositoryAsync(Unsplit());
        var (_, worktree) = await AgentAsync(harness, repository);
        var file = HarnessFactory.ConfigPath(worktree);
        var before = await File.ReadAllBytesAsync(file, Token);
        var ended = new List<(string How, bool Wrote, bool PutBack, bool Passed, int Exit, string? Error, int Measured)>();

        foreach (var (how, answer, _, error) in cases)
        {
            var wrote = false;
            var legs = new FakeLegs { Answer = answer, WhileItRuns = _ => wrote = FormOf(harness, worktree) is not null };
            var result = await Keeper(harness, legs).RunAsync(Keep(repository), Token);
            var after = await File.ReadAllBytesAsync(file, Token);

            ended.Add((how, wrote, before.SequenceEqual(after), result.Passed, result.Exit, error is null ? null : result.Error, result.Attempt!.Legs!.Count));
        }

        Assert.Equal(cases.Select(expected => (expected.How, true, true, false, expected.Exit, expected.Error, expected.Answer.Report.Lines.Count)), ended);
    }

    /// <summary>A stop, and whatever else its legs' run throws, takes the form back before it ends the step.</summary>
    [Fact]
    public async Task AStopWhileItsLegsRun_TakesTheFormBack()
    {
        var (harness, repository) = await RepositoryAsync(Unsplit());
        var (_, worktree) = await AgentAsync(harness, repository);
        var file = HarnessFactory.ConfigPath(worktree);
        var before = await File.ReadAllBytesAsync(file, Token);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var legs = new FakeLegs
        {
            WhileItRuns = _ =>
            {
                Assert.NotNull(FormOf(harness, worktree));
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Keeper(harness, legs).RunAsync(Keep(repository), stop.Token));

        Assert.Single(legs.Asked);
        Assert.Equal(before, await File.ReadAllBytesAsync(file, Token));
    }

    /// <summary>A configuration that cannot be read once the form is in it is put back, and no leg is run by it.</summary>
    [Fact]
    public async Task AConfigurationThatCannotBeReadWithTheFormInIt_IsPutBack()
    {
        var (harness, repository) = await RepositoryAsync(Unsplit());
        var (_, worktree) = await AgentAsync(harness, repository);
        var file = HarnessFactory.ConfigPath(worktree);
        var before = await File.ReadAllBytesAsync(file, Token);
        var legs = new FakeLegs();

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => Keeper(harness, legs, new RefusesForms(harness.ConfigStore)).RunAsync(Keep(repository), Token));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, "the configuration 'keep' writes its form into cannot be read with the form in it, so it was put back as it was: no form is taken here."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(legs.Asked);
        Assert.Equal(before, await File.ReadAllBytesAsync(file, Token));
    }

    /// <summary>
    /// What the step cannot do is refused before anything is written or run: a count that splits nothing, or that is none;
    /// a leg that runs no tests, or is none; a form that could not be used; none at all, which is what an agent that found
    /// no way answers; and a worktree with no configuration of its own, whose legs would run by another's, or with one that
    /// cannot be read.
    /// </summary>
    [Fact]
    public async Task WhatAShardFormStepCannotDo_IsRefused_WithNothingWrittenOrRun()
    {
        var (harness, repository) = await RepositoryAsync(Unsplit());
        var (_, worktree) = await AgentAsync(harness, repository);
        var file = HarnessFactory.ConfigPath(worktree);
        var before = await File.ReadAllBytesAsync(file, Token);
        var legs = new FakeLegs();

        async Task<string> RefusedAsync(FlowStepRun run)
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => Keeper(harness, legs).RunAsync(run.ByKey(), Token));

            return $"{refused.ExitCode}: {refused.Message.Replace(worktree, "<tree>", StringComparison.Ordinal)}";
        }

        Assert.Equal(
            [
                "12: 'keep' splits tests into as many shards as its 'shards' yields, and it yields '1': it is an integer from 1 to 64, and more than 1. No test was run.",
                "12: 'keep' splits tests into as many shards as its 'shards' yields, and it yields 'many': it is an integer from 1 to 64, and more than 1. No test was run.",
                "12: 'keep' splits the tests of the leg its 'leg' yields, and 'silent' is no leg that runs tests. No test was run.",
                "12: 'keep' splits the tests of the leg its 'leg' yields, and 'none' is no leg that runs tests. No test was run.",
                "12: 'keep' cannot keep the form its 'form' yields: what was answered is no shard form: it is no object. No test was run.",
                "12: 'keep' cannot keep the form its 'form' yields: " + NoReport + ". No test was run.",
                "13: 'keep' keeps the form its 'form' yields, and it yields none: no way was found to split the tests of 'native', 'second'. No test was run.",
            ],
            [
                await RefusedAsync(Keep(repository, shards: "1")),
                await RefusedAsync(Keep(repository, shards: "many")),
                await RefusedAsync(Keep(repository, leg: "silent")),
                await RefusedAsync(Keep(repository, leg: "none")),
                await RefusedAsync(Keep(repository, form: "[]")),
                await RefusedAsync(Keep(repository, form: Unreported)),
                await RefusedAsync(Keep(repository, form: "null")),
            ]);
        Assert.Equal(before, await File.ReadAllBytesAsync(file, Token));

        await File.WriteAllTextAsync(file, "{", Token);
        Assert.StartsWith("12: the configuration 'keep' writes its form into cannot be read: ", await RefusedAsync(Keep(repository)), StringComparison.Ordinal);

        File.Delete(file);
        Assert.Equal(
            "13: 'keep' writes a form into the configuration of the worktree it works in, and '<tree>' has no '.harness-config/config.json'. Commit that file, and run the step again. No test was run.",
            await RefusedAsync(Keep(repository)));
        Assert.Empty(legs.Asked);
    }

    /// <summary>
    /// An agent is told at its answer what the step would find wrong with the form it gives. It is told nothing of none,
    /// which says that it found no way, nor where the step could not tell which legs its form is for, which is nothing its
    /// answer can put right.
    /// </summary>
    [Fact]
    public async Task AnAgentIsTold_WhatTheStepWouldFindWrongWithItsForm()
    {
        var (harness, repository) = await RepositoryAsync(Unsplit());
        var keeper = Keeper(harness, new FakeLegs());

        Task<IReadOnlyList<string>> ToldAsync(FlowStepRun check) => keeper.AnswerProblemsAsync(check with { WorksIn = null }, Token);

        Assert.Equal(["what was answered is no shard form: it is no object"], await ToldAsync(Keep(repository, form: "[]")));
        Assert.Equal([NoReport], await ToldAsync(Keep(repository, form: Unreported)));
        Assert.Empty(await ToldAsync(Keep(repository)));
        Assert.Empty(await ToldAsync(Keep(repository, form: "null")));
        Assert.Empty(await ToldAsync(Keep(repository, leg: "silent", form: "[]")));
        Assert.Empty(await ToldAsync(Keep(repository, shards: "1", form: "[]")));
    }

    private const string Unreported = """{ "list": ["--list"], "run": ["{units}"] }""";

    private const string NoReport = "nothing of it names {resultsDir}, where the report that shows what a process ran must go; name it in args, "
        + "in its shard form's report, or in a value of the form's env that does not name {units}";

    /// <summary>Two legs of a project whose tests 'ownrunner' runs, which no strategy knows, and one of a project with none.</summary>
    private static HarnessConfig Unsplit()
    {
        var config = Config(localCopy: false);
        var platform = new HostPlatform();

        config.Projects.Add(new ProjectConfig
        {
            Name = "app",
            Type = "dotnet",
            Path = "app.csproj",
            Test = new TestConfig { All = new TestInvocation { Runner = "ownrunner", SuccessPattern = "ok" } },
        });
        config.Projects.Add(new ProjectConfig { Name = "tool", Type = "dotnet", Path = "tool.csproj" });

        foreach (var (leg, project) in new[] { ("native", "app"), ("second", "app"), ("silent", "tool") })
        {
            config.Legs[leg] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", LocalCopy = false, Project = project };
        }

        return config;
    }

    private static ShardFormStepRunner Keeper(HarnessFactory harness, FakeLegs legs, IConfigStore? configs = null)
        => new(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, configs ?? harness.ConfigStore);

    /// <summary>The step in agent a1's worktree, its keys read as <paramref name="leg"/>, <paramref name="shards"/> and <paramref name="form"/>, JSON.</summary>
    private static FlowStepRun Keep(TempDirectory repository, string leg = "native", string shards = "3", string form = Form)
        => Run(
            new WorkflowStep { Name = "keep", Type = WorkflowStepTypes.ShardForm, In = "make", Leg = "input.leg", ShardsYielded = "input.shards", Form = "find.form" },
            repository.Path,
            worksIn: "a1",
            read: new Dictionary<string, FlowValue>
            {
                [ShardFormStepRunner.LegKey] = FlowValue.Of(leg),
                [ShardSplit.ShardsKey] = FlowValue.Of(shards),
                [ShardFormStepRunner.FormKey] = FlowValue.Of(JsonNode.Parse(form)),
            });

    /// <summary>The form the legs that are alike with 'native' take by the configuration of <paramref name="tree"/>; null for none.</summary>
    private static string? FormOf(HarnessFactory harness, string tree)
        => ShardForms.Written(Assert
            .Single(UnshardedLegs.Alike(harness.ConfigStore.Load(HarnessFactory.ConfigPath(tree)), tree, harness.FileSystem, [new LegAsked("native", 2)]))
            .Invocation.Shard);

    /// <summary>A leg's line: its shards ran, where its whole command was run after them.</summary>
    private static LegEntry Line(string leg, LegVerdict verdict = LegVerdict.Passed, LegWhole? whole = null)
        => new()
        {
            Leg = leg,
            Verdict = verdict,
            Shards = whole is null
                ? null
                : new LegShards(2, null, 2, [new LegShard(1, 2, 1, 1, 1, "passed"), new LegShard(2, 2, 1, 1, 1, "passed")], "94631fb7167375ad", Whole: whole),
        };

    /// <summary>The line of a leg that was shown to run in its shards what its whole command does.</summary>
    private static LegEntry Shown(string leg) => Line(leg, whole: new LegWhole(2, 1, "passed"));

    /// <summary>Another store, but that it cannot read a configuration with a form in it.</summary>
    private sealed class RefusesForms(IConfigStore configs) : IConfigStore
    {
        public HarnessConfig Load(string path)
        {
            var config = configs.Load(path);

            return config.Projects.Any(project => project.Test is { } test && new[] { test.Windows, test.Linux, test.Macos }.Any(section => section?.Shard is not null))
                ? throw new ConfigException("no form is taken here")
                : config;
        }

        public void Save(string path, HarnessConfig config) => configs.Save(path, config);

        public string Serialize(HarnessConfig config) => configs.Serialize(config);
    }
}
